use super::{
    audio::Audio,
    encoder::{Media, Writer},
    files::{self, Output},
    Format, Options, Reply, TICKS,
};
use crate::{
    document::Signal,
    link,
    screen::{Area, Grabber, Image},
};
use std::{
    path::{Path, PathBuf},
    sync::{
        atomic::{AtomicBool, AtomicU64, Ordering},
        mpsc::{Receiver, RecvTimeoutError},
        Arc,
    },
    time::Duration,
};
use windows::Win32::System::Performance::{QueryPerformanceCounter, QueryPerformanceFrequency};

#[derive(Default)]
pub struct Progress {
    pub ready: AtomicBool,
    ms: AtomicU64,
}
impl Progress {
    pub fn elapsed(&self) -> u64 {
        self.ms.load(Ordering::Relaxed)
    }
    pub fn running(&self) -> bool {
        self.ready.load(Ordering::Acquire)
    }
}

pub struct Clip {
    file: Output,
    pub fmt: Format,
    pub ms: u32,
    pub warning: Option<String>,
}
impl Clip {
    pub fn path(&self) -> &Path {
        &self.file.path
    }
    pub fn cached(&self) -> bool {
        self.file.cached()
    }
    pub fn saved_as(&mut self, path: PathBuf) {
        self.file = Output::saved(path);
    }
    pub fn open(&self, folder: bool) -> Reply<()> {
        if folder && self.cached() {
            return Err("Use Save as to keep the video first.".into());
        }
        files::open(self.path(), folder)
    }
    #[cfg(test)]
    pub fn fixture(fmt: Format) -> Self {
        let dir = std::env::temp_dir().join(format!("Windual-movie-ui-{}", std::process::id()));
        Self {
            file: Output::reserve(&dir).unwrap(),
            fmt,
            ms: 65_000,
            warning: None,
        }
    }
}
struct Clock(i64);
impl Clock {
    fn new() -> Reply<Self> {
        let mut rate = 0;
        unsafe { QueryPerformanceFrequency(&mut rate) }.map_err(|e| e.to_string())?;
        if rate <= 0 {
            return Err("The recording clock is unavailable.".into());
        }
        Ok(Self(rate))
    }
    fn now(&self) -> i64 {
        let mut t = 0;
        unsafe {
            let _ = QueryPerformanceCounter(&mut t);
        }
        (t as i128 * TICKS as i128 / self.0 as i128) as i64
    }
}
fn poster(pixels: &[u8], fmt: Format) -> Image {
    let scale = (link::MAX_W as f64 / fmt.width as f64)
        .min(link::MAX_H as f64 / fmt.height as f64)
        .min(1.);
    let w = (fmt.width as f64 * scale).round().max(1.) as u32;
    let h = (fmt.height as f64 * scale).round().max(1.) as u32;
    let mut out = Vec::with_capacity((w * h * 4) as usize);
    for y in 0..h {
        for x in 0..w {
            let i = ((y * fmt.height / h) * fmt.width + x * fmt.width / w) as usize * 4;
            out.extend_from_slice(&pixels[i..i + 3]);
            out.push(255);
        }
    }
    Image { w, h, pixels: out }
}

pub(super) trait Frames {
    fn next(&mut self) -> Reply<&[u8]>;
}
impl Frames for Grabber {
    fn next(&mut self) -> Reply<&[u8]> {
        self.grab()
    }
}

pub fn record(
    area: Area,
    pointer: bool,
    options: Options,
    rx: Receiver<Signal>,
    progress: Arc<Progress>,
) -> Reply<(Clip, Image)> {
    let _media = Media::start()?;
    let fmt = options.format(area);
    let source = Grabber::new(area, fmt.size(), pointer)?;
    run(source, fmt, &files::cache_dir(), rx, &progress)
}

/// Use elapsed time for video presentation and the same clock for both WASAPI
/// streams. A slow encoder skips deadlines without speeding up the movie.
pub(super) fn run(
    mut frames: impl Frames,
    fmt: Format,
    folder: &Path,
    rx: Receiver<Signal>,
    progress: &Progress,
) -> Reply<(Clip, Image)> {
    let file = Output::reserve(folder)?;
    let writer = Writer::create(&file.path, fmt)?;
    let clock = Clock::new()?;
    if matches!(
        rx.try_recv(),
        Ok(Signal::Finish | Signal::Cancel) | Err(std::sync::mpsc::TryRecvError::Disconnected)
    ) {
        return Err("Cancelled".into());
    }
    let mut audio = Audio::open(fmt.sound)?;
    let mut epoch = clock.now();
    audio.start()?;
    let tick = TICKS / fmt.fps as u64;
    let mut next = 0u64;
    let mut elapsed = 0;
    let mut last_end = 0;
    let mut check_space = 2 * TICKS;
    let mut preview = None;
    let mut warning = None;
    let mut paused = false;
    progress.ready.store(true, Ordering::Release);
    loop {
        let now = clock.now();
        if !paused {
            elapsed = (now - epoch).max(0) as u64;
        }
        let msg = if paused {
            Some(rx.recv().unwrap_or(Signal::Finish))
        } else {
            let timeout = Duration::from_nanos(next.saturating_sub(elapsed) * 100);
            match rx.recv_timeout(timeout.min(Duration::from_millis(16))) {
                Ok(cmd) => Some(cmd),
                Err(RecvTimeoutError::Disconnected) => Some(Signal::Finish),
                Err(RecvTimeoutError::Timeout) => None,
            }
        };
        let now = clock.now();
        if !paused {
            elapsed = (now - epoch).max(0) as u64;
            progress.ms.store(elapsed / 10_000, Ordering::Relaxed);
            if let Err(err) = audio.poll(epoch, now) {
                warning = Some(err);
                break;
            }
        }
        match msg {
            Some(Signal::Finish | Signal::Cancel) => break,
            Some(Signal::Pause) if !paused => {
                audio.stop();
                paused = true;
                elapsed = elapsed.max(last_end);
                if let Err(err) = audio.flush(&writer, elapsed) {
                    warning = Some(err);
                    break;
                }
                progress.ms.store(elapsed / 10_000, Ordering::Relaxed);
                continue;
            }
            Some(Signal::Resume) if paused => {
                epoch = clock.now() - elapsed as i64;
                if let Err(err) = audio.start() {
                    warning = Some(err);
                    break;
                }
                next = elapsed;
                paused = false;
                continue;
            }
            _ => {}
        }
        if paused || elapsed < next {
            continue;
        }
        if elapsed >= check_space {
            match files::free_space(folder) {
                Ok(free) if free < 192 * 1024 * 1024 => {
                    warning = Some("Recording stopped because disk space is low.".into());
                    break;
                }
                Err(err) => {
                    warning = Some(err);
                    break;
                }
                _ => {}
            }
            check_space = elapsed + 2 * TICKS;
        }
        let pixels = match frames.next() {
            Ok(frame) => frame,
            Err(err) => {
                warning = Some(err);
                break;
            }
        };
        if pixels.len() != fmt.width as usize * fmt.height as usize * 4 {
            warning = Some("The screen size changed.".into());
            break;
        }
        let time = if preview.is_none() { 0 } else { elapsed };
        if let Err(e) = writer.write_video(pixels, time, tick) {
            warning = Some(e);
            break;
        }
        if preview.is_none() {
            preview = Some(poster(pixels, fmt));
        }
        last_end = time + tick;
        if let Err(err) = audio.flush(&writer, elapsed.saturating_sub(TICKS / 25)) {
            warning = Some(err);
            break;
        }
        next += tick;
        if next <= elapsed {
            next = elapsed + tick;
        }
        if elapsed >= 24 * 3600 * TICKS {
            break;
        }
    }
    audio.stop();
    let Some(image) = preview else {
        return Err(warning.unwrap_or_else(|| "Cancelled".into()));
    };
    let duration = elapsed.max(last_end);
    if let Err(err) = audio.flush(&writer, duration) {
        warning = Some(err);
    }
    drop(audio);
    writer.finish()?;
    let clip = Clip {
        file,
        fmt,
        ms: (duration / 10_000) as u32,
        warning,
    };
    Ok((clip, image))
}
