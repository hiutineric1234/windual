use super::*;
use std::{
    fs,
    os::windows::ffi::OsStrExt,
    path::{Path, PathBuf},
};
use windows::{
    core::{GUID, PCWSTR},
    Win32::Media::MediaFoundation::*,
};

struct TestFile(PathBuf);
impl TestFile {
    fn new(tag: &str) -> Self {
        Self(std::env::temp_dir().join(format!(
            "Windual-test-{tag}-{:032x}-畫面.mp4",
            GUID::new().unwrap().to_u128()
        )))
    }
}
impl Drop for TestFile {
    fn drop(&mut self) {
        let _ = fs::remove_file(&self.0);
    }
}
#[test]
fn selection_resolution_and_encoder_layout() {
    let mut opts = Options::default();
    assert_eq!(opts.sound, Sound::Silent);
    assert_eq!(opts.quality, Quality::Original);
    opts.quality = Quality::Full;
    assert_eq!(
        opts.format(Area::new(-1800, -1600, 3840, 2160)).size(),
        (1920, 1080)
    );
    assert_eq!(
        opts.format(Area::new(0, 0, 1440, 2560)).size(),
        (1080, 1920)
    );
    assert_eq!(opts.format(Area::new(0, 0, 441, 229)).size(), (440, 228));
    opts.quality = Quality::Original;
    assert_eq!(
        opts.format(Area::new(0, 0, 3840, 2160)).size(),
        (3840, 2160)
    );
    let input = [
        0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 0, 255, 255, 255, 255, 255,
    ];
    let mut nv = [0; 6];
    encoder::nv12(&input, &mut nv, 2);
    assert_eq!(nv, [16, 235, 16, 235, 128, 128]);
    let red = [0, 0, 255, 255].repeat(4);
    encoder::nv12(&red, &mut nv, 2);
    assert!(nv[4] < 110 && nv[5] > 235);
}

unsafe fn reader(path: &Path) -> IMFSourceReader {
    let file: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    MFCreateSourceReaderFromURL(PCWSTR(file.as_ptr()), None).unwrap()
}
struct Stream {
    count: usize,
    end: i64,
    first: Vec<u8>,
    peak: i16,
}
unsafe fn decode(reader: &IMFSourceReader, idx: u32, major: GUID, sub: GUID) -> Stream {
    reader
        .SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS.0 as u32, false)
        .unwrap();
    reader.SetStreamSelection(idx, true).unwrap();
    let output = MFCreateMediaType().unwrap();
    output.SetGUID(&MF_MT_MAJOR_TYPE, &major).unwrap();
    output.SetGUID(&MF_MT_SUBTYPE, &sub).unwrap();
    reader.SetCurrentMediaType(idx, None, &output).unwrap();
    let mut stats = Stream {
        count: 0,
        end: 0,
        first: vec![],
        peak: 0,
    };
    let mut last = i64::MIN;
    for _ in 0..500 {
        let (mut bits, mut ts, mut sample) = (0, 0, None);
        reader
            .ReadSample(
                idx,
                0,
                None,
                Some(&mut bits),
                Some(&mut ts),
                Some(&mut sample),
            )
            .unwrap();
        assert_eq!(bits & MF_SOURCE_READERF_ERROR.0 as u32, 0);
        if let Some(s) = sample {
            assert!(ts >= last);
            last = ts;
            stats.end = ts + s.GetSampleDuration().unwrap_or(0);
            let buf = s.ConvertToContiguousBuffer().unwrap();
            let mut p = std::ptr::null_mut();
            let mut n = 0;
            buf.Lock(&mut p, None, Some(&mut n)).unwrap();
            let data = std::slice::from_raw_parts(p, n as usize);
            if stats.count == 0 {
                stats.first = data.to_vec()
            }
            if major == MFMediaType_Audio {
                for x in data.chunks_exact(2) {
                    stats.peak = stats
                        .peak
                        .max(i16::from_le_bytes([x[0], x[1]]).saturating_abs());
                }
            }
            buf.Unlock().unwrap();
            stats.count += 1;
        }
        if bits & MF_SOURCE_READERF_ENDOFSTREAM.0 as u32 != 0 {
            break;
        }
    }
    stats
}
#[test]
fn timed_recording_pauses_without_capturing_and_releases_output() {
    use crate::document::Signal;
    use std::{sync::mpsc, thread, time::Duration};
    struct Synthetic {
        data: Vec<u8>,
        count: usize,
        tx: mpsc::Sender<Signal>,
    }
    impl recording::Frames for Synthetic {
        fn next(&mut self) -> Reply<&[u8]> {
            self.count += 1;
            let offset = (self.count % 120) * 4;
            self.data[offset] = self.count as u8;
            if self.count == 5 {
                let tx = self.tx.clone();
                tx.send(Signal::Pause).unwrap();
                thread::spawn(move || {
                    thread::sleep(Duration::from_millis(450));
                    let _ = tx.send(Signal::Resume);
                });
            }
            if self.count == 15 {
                self.tx.send(Signal::Finish).unwrap();
            }
            Ok(&self.data)
        }
    }
    let _mf = encoder::Media::start().unwrap();
    let (tx, rx) = mpsc::channel();
    let dir = std::env::temp_dir().join(format!("Windual-movie-check-{}", std::process::id()));
    let fmt = Format {
        width: 320,
        height: 180,
        fps: 30,
        sound: Sound::Silent,
    };
    let progress = Progress::default();
    let start = std::time::Instant::now();
    let (mut clip, image) = recording::run(
        Synthetic {
            data: vec![50; 320 * 180 * 4],
            count: 0,
            tx,
        },
        fmt,
        &dir,
        rx,
        &progress,
    )
    .unwrap();
    let temp = clip.path().to_owned();
    assert!(clip.cached() && temp.is_file());
    assert!(clip.warning.is_none() && progress.running());
    assert_eq!((image.w, image.h), (320, 180));
    assert!(start.elapsed().as_millis() >= clip.ms as u128 + 275);
    assert!(clip.ms >= 380);
    let decoded = unsafe {
        decode(
            &reader(&temp),
            MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32,
            MFMediaType_Video,
            MFVideoFormat_NV12,
        )
    };
    assert_eq!(decoded.count, 15);
    assert!((decoded.end / 10000 - clip.ms as i64).abs() < 90);
    let saved = TestFile::new("saved-preview");
    let original = fs::read(&temp).unwrap();
    save_as(clip.path(), &saved.0, clip.cached()).unwrap();
    clip.saved_as(saved.0.clone());
    assert!(!clip.cached() && !temp.exists());
    drop(clip);
    assert_eq!(fs::read(&saved.0).unwrap(), original);
    let kept = unsafe {
        decode(
            &reader(&saved.0),
            MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32,
            MFMediaType_Video,
            MFVideoFormat_NV12,
        )
    };
    assert_eq!(kept.count, decoded.count);
    assert_eq!(kept.end, decoded.end);
    let _ = fs::remove_dir(dir);
}
#[test]
fn cache_replacement_and_save_as_keep_only_requested_files() {
    let folder = std::env::temp_dir().join(format!("Windual-cache-check-{}", std::process::id()));
    let cache = folder.join("cache");
    let keep = folder.join("錄影.MP4");
    let other = folder.join("second.mp4");
    let original = b"video payload";
    let file = files::Output::reserve(&cache).unwrap();
    let name = file.path.clone();
    fs::write(&name, original).unwrap();
    // A second in-progress recording can't clear the live preview.
    let new = files::Output::reserve(&cache).unwrap();
    assert!(file.cached() && name.is_file());
    let next = new.path.clone();
    drop(new);
    assert!(!next.exists() && name.exists());
    assert!(save_as(&name, &folder.join("missing").join("video.mp4"), true).is_err());
    assert!(save_as(&name, &folder.join("video.png"), true).is_err());
    assert!(save_as(&name, &cache.join("mine.mp4"), true).is_err());
    assert_eq!(fs::read(&name).unwrap(), original);
    save_as(&name, &keep, true).unwrap();
    drop(file);
    assert!(!name.exists());
    assert_eq!(fs::read(&keep).unwrap(), original);
    let saved = files::Output::saved(keep.clone());
    assert!(!saved.cached());
    fs::write(&other, b"prior content").unwrap();
    save_as(&keep, &other, false).unwrap();
    assert_eq!(fs::read(&other).unwrap(), original);
    drop(saved);
    assert_eq!(fs::read(&keep).unwrap(), original);
    fs::remove_file(keep).unwrap();
    fs::remove_file(other).unwrap();
    fs::remove_dir(cache).unwrap();
    fs::remove_dir(folder).unwrap();
}

#[test]
fn cache_cleanup_ignores_other_files_and_active_recordings() {
    let dir = std::env::temp_dir().join(format!("Windual-orphan-check-{}", std::process::id()));
    let held = files::Output::reserve(&dir).unwrap();
    let orphan = dir.join("Windual-0123456789abcdef0123456789abcdef.mp4");
    let user = dir.join("my unrelated video.mp4");
    for path in [&orphan, &user] {
        fs::write(path, b"test").unwrap();
    }
    let fresh = files::Output::reserve(&dir).unwrap();
    assert!(held.path.exists() && fresh.path.exists() && user.exists() && !orphan.exists());
    drop(fresh);
    drop(held);
    fs::remove_file(user).unwrap();
    fs::remove_dir(dir).unwrap();
}

#[test]
fn cache_retries_cleanup_after_player_unlocks_the_preview() {
    use std::os::windows::fs::OpenOptionsExt;
    use windows::Win32::Storage::FileSystem::FILE_SHARE_READ;
    let dir = std::env::temp_dir().join(format!("Windual-player-test-{}", std::process::id()));
    let cached = files::Output::reserve(&dir).unwrap();
    let source = cached.path.clone();
    let player = fs::OpenOptions::new()
        .read(true)
        .share_mode(FILE_SHARE_READ.0)
        .open(&source)
        .unwrap();
    drop(cached);
    assert!(source.exists());
    drop(player);
    let fresh = files::Output::reserve(&dir).unwrap();
    assert!(!source.exists());
    drop(fresh);
    fs::remove_dir(dir).unwrap();
}

#[test]
fn mp4_decodes_with_correct_orientation_duration_and_optional_aac() {
    let _mf = encoder::Media::start().unwrap();
    for sound in [Sound::Silent, Sound::Both] {
        let file = TestFile::new("encode");
        let fmt = Format {
            width: 320,
            height: 180,
            fps: 30,
            sound,
        };
        let writer = encoder::Writer::create(&file.0, fmt).unwrap();
        let mut pixels = vec![255; 320 * 180 * 4];
        pixels[320 * 90 * 4..].fill(0);
        let beep: Vec<_> = (0..1600)
            .flat_map(|n| {
                let peak = if n % 100 < 50 { 5000i16 } else { -5000 };
                [peak, -peak]
            })
            .collect();
        for i in 0..30 {
            let time = i * TICKS / 30;
            let dt = (i + 1) * TICKS / 30 - time;
            pixels[(i * 4) as usize] = 0;
            writer.write_video(&pixels, time, dt).unwrap();
            if sound != Sound::Silent {
                writer.write_audio(&beep, time, dt).unwrap();
            }
        }
        writer.finish().unwrap();
        unsafe {
            let video = MF_SOURCE_READER_FIRST_VIDEO_STREAM.0 as u32;
            let audio = MF_SOURCE_READER_FIRST_AUDIO_STREAM.0 as u32;
            let read = reader(&file.0);
            let ty = read.GetNativeMediaType(video, 0).unwrap();
            assert_eq!(ty.GetGUID(&MF_MT_SUBTYPE).unwrap(), MFVideoFormat_H264);
            assert_eq!(ty.GetUINT64(&MF_MT_FRAME_SIZE).unwrap(), 320u64 << 32 | 180);
            let decoded = decode(&read, video, MFMediaType_Video, MFVideoFormat_NV12);
            assert_eq!(decoded.count, 30);
            assert!(
                (decoded.end - TICKS as i64).abs() < 400_000,
                "video end {}",
                decoded.end
            );
            assert!(decoded.first[320 * 12 + 32] > 210 && decoded.first[320 * 151 + 32] < 40);
            if sound == Sound::Silent {
                assert!(read.GetNativeMediaType(audio, 0).is_err());
            } else {
                let read = reader(&file.0);
                let ty = read.GetNativeMediaType(audio, 0).unwrap();
                assert_eq!(ty.GetGUID(&MF_MT_SUBTYPE).unwrap(), MFAudioFormat_AAC);
                assert_eq!(ty.GetUINT32(&MF_MT_AUDIO_NUM_CHANNELS).unwrap(), 2);
                assert_eq!(ty.GetUINT32(&MF_MT_AUDIO_SAMPLES_PER_SECOND).unwrap(), RATE);
                let pcm = decode(&read, audio, MFMediaType_Audio, MFAudioFormat_PCM);
                assert!(
                    pcm.peak > 1200 && pcm.count > 10,
                    "audio peak {} samples {}",
                    pcm.peak,
                    pcm.count
                );
                assert!(
                    (pcm.end - decoded.end).abs() < 750_000,
                    "audio end {}",
                    pcm.end
                );
            }
        }
    }
}
