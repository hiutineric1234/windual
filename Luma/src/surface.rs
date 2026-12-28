//! A single sleeping worker prepares immutable backdrops and optical tiles.
//! All Direct2D objects and uploads stay on the UI thread.
use crate::{
    paint::{Canvas, Rect, Uploaded},
    state::State,
    wallpaper,
    widgets::{Bounds, BAR},
};
use std::{
    cell::{Cell, RefCell},
    collections::VecDeque,
    io::Read,
    path::PathBuf,
    rc::Rc,
    sync::{mpsc, Arc, Mutex, Weak},
};
use windows::Win32::{
    Foundation::HWND,
    System::Com::{CoInitializeEx, CoUninitialize, COINIT_APARTMENTTHREADED},
    UI::WindowsAndMessaging::{PostMessageW, WM_APP},
};
use windual_glass::liquid::{Finish, Source, Surface};
use windual_optics::{Backdrop, Lens};

pub const READY: u32 = WM_APP + 88;

fn preferences() -> Option<Finish> {
    let path = PathBuf::from(std::env::var_os("LOCALAPPDATA")?).join("Windual/appearance-v1.json");
    let mut b = Vec::new();
    std::fs::File::open(path)
        .ok()?
        .take(4097)
        .read_to_end(&mut b)
        .ok()?;
    if b.len() > 4096 {
        return None;
    }
    Finish::parse(&serde_json::from_slice(&b).ok()?)
}

#[derive(Clone, Copy, PartialEq, Debug)]
struct Key {
    rect: Bounds,
    surface: Surface,
    revision: u64,
    viewport: Option<Bounds>,
}
struct Reply {
    key: Key,
    frame: Option<Vec<u8>>,
}
type Mailbox = Mutex<Option<Reply>>;
struct Job {
    key: Key,
    to: Weak<Mailbox>,
}
type Pending = Arc<Mutex<VecDeque<Job>>>;

struct Scene {
    screen: Bounds,
    scale: f32,
    source: Source,
    image: Option<Backdrop>,
}
#[derive(Default)]
struct Cache {
    scenes: VecDeque<Scene>,
    lens: Option<(Surface, Lens)>,
}
impl Cache {
    fn produce(&mut self, key: Key) -> Option<Vec<u8>> {
        let Key { rect, surface, .. } = key;
        let screen = match key.viewport {
            Some(viewport) => viewport,
            None => wallpaper::monitor_at(rect)?,
        };
        let [x, y] = wallpaper::relative(rect, screen)?;
        let scale = surface.shape.scale;
        let source = surface.finish.source;
        let found = self
            .scenes
            .iter()
            .position(|s| s.screen == screen && s.scale == scale && s.source == source);
        if let Some(i) = found {
            if i != 0 {
                let old = self.scenes.remove(i)?;
                self.scenes.push_front(old);
            }
        } else {
            if key.viewport.is_some() {
                self.scenes.clear();
            }
            // Two 4K monitors fit within this cap. An invalid/missing source
            // is cached too, so failure can't cause retries on every graph tick.
            let needed = (screen[2] as i64) * (screen[3] as i64);
            if !(1..=9_000_000).contains(&needed) {
                return None;
            }
            while self.scenes.len() >= 4
                || self
                    .scenes
                    .iter()
                    .filter(|s| s.image.is_some())
                    .map(|s| s.screen[2] as i64 * s.screen[3] as i64)
                    .sum::<i64>()
                    + needed
                    > 16_800_000
            {
                self.scenes.pop_back()?;
            }
            let image = wallpaper::prepare(screen, scale, source);
            self.scenes.push_front(Scene {
                screen,
                scale,
                source,
                image,
            });
        }
        let bg = self.scenes.front()?.image.as_ref()?;
        if key.viewport == Some(rect) {
            // A dim, translucent copy of the exact source beneath the cards.
            let mut base = bg.original().to_vec();
            for p in base.chunks_exact_mut(4) {
                for c in &mut p[..3] {
                    *c = (*c as u16 * 112 / 255) as u8;
                }
                p[3] = 112;
            }
            return Some(base);
        }
        // Keep one geometry while dragging. Static nodes only retain their
        // final bitmap, never an entire tap map per desktop widget.
        if !self.lens.as_ref().is_some_and(|(k, _)| *k == surface) {
            self.lens = None;
            self.lens = Some((surface, surface.lens()?));
        }
        let lens = &self.lens.as_ref()?.1;
        let mut frame = vec![0; lens.byte_len()];
        lens.draw(bg, x, y, &mut frame).ok()?;
        surface.grade(&mut frame, if key.viewport.is_some() { 198 } else { 255 });
        Some(frame)
    }
}

struct Worker {
    pending: Pending,
    wake: mpsc::SyncSender<()>,
}
impl Worker {
    fn new(window: usize) -> Option<Self> {
        let (wake, receive) = mpsc::sync_channel(1);
        let pending: Pending = Default::default();
        let queue = pending.clone();
        std::thread::Builder::new()
            .name("Windual glass".into())
            .spawn(move || {
                if unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) }.is_err() {
                    return;
                }
                let mut cache = Cache::default();
                while receive.recv().is_ok() {
                    loop {
                        let job = queue.lock().ok().and_then(|mut q| q.pop_front());
                        let Some(job) = job else { break };
                        let Some(mail) = job.to.upgrade() else {
                            continue;
                        };
                        let frame = cache.produce(job.key);
                        if let Ok(mut slot) = mail.lock() {
                            *slot = Some(Reply {
                                key: job.key,
                                frame,
                            });
                        }
                        // A notification only. No pointer or pixel data in a message.
                        if window != 0 {
                            unsafe {
                                let _ = PostMessageW(
                                    Some(HWND(window as _)),
                                    READY,
                                    Default::default(),
                                    Default::default(),
                                );
                            }
                        }
                    }
                }
                unsafe {
                    CoUninitialize();
                }
            })
            .ok()?;
        Some(Self { pending, wake })
    }
    fn request(&self, job: Job) {
        if let Ok(mut q) = self.pending.lock() {
            // Coalesce rapid pointer events instead of rendering obsolete frames.
            q.retain(|p| p.to.strong_count() != 0 && !p.to.ptr_eq(&job.to));
            q.push_back(job);
            let _ = self.wake.try_send(());
        }
    }
}
impl Drop for Worker {
    fn drop(&mut self) {
        if let Ok(mut q) = self.pending.lock() {
            q.clear();
        }
    }
}

pub struct Pipeline {
    window: usize,
    finish: Rc<Cell<Finish>>,
    revision: Cell<u64>,
    worker: RefCell<Option<Worker>>,
}
impl Pipeline {
    pub fn new(hwnd: HWND) -> Rc<Self> {
        Rc::new(Self {
            window: hwnd.0 as usize,
            finish: Rc::new(Cell::new(preferences().unwrap_or(Finish::DEFAULT))),
            revision: Cell::new(0),
            worker: RefCell::new(None),
        })
    }
    pub fn reset(&self) {
        self.revision.set(self.revision.get().wrapping_add(1));
        self.worker.borrow_mut().take();
    }
    pub fn reload(&self) -> bool {
        let Some(finish) = preferences() else {
            return false;
        };
        let old = self.finish.replace(finish);
        if !finish.enabled || finish.source != old.source {
            self.reset();
        }
        old != finish
    }
    pub fn tile(self: &Rc<Self>) -> Tile {
        Tile {
            pipeline: self.clone(),
            mail: Default::default(),
            key: None,
            bitmap: None,
        }
    }
}

pub struct Tile {
    pipeline: Rc<Pipeline>,
    mail: Arc<Mailbox>,
    key: Option<Key>,
    bitmap: Option<Uploaded>,
}
impl Tile {
    pub fn request(&mut self, s: &State, rect: Bounds, dpi: f32) {
        let finish = self.pipeline.finish.get();
        if !s.glass() || !finish.enabled {
            self.key = None;
            self.bitmap = None;
            return;
        }
        let style = crate::view::theme(s);
        let folded = rect[3] as f32 / dpi <= BAR + 2.;
        let shape = windual_glass::Lens {
            width: rect[2] as u32,
            height: rect[3] as u32,
            radius: if folded { 10. } else { 18. } * dpi,
            scale: dpi,
            accent: style.accent,
            secondary: style.secondary,
            material: s.book.material,
        };
        let surface = Surface {
            shape,
            header: if folded { BAR } else { 36. },
            finish,
        };
        self.queue(Key {
            surface,
            rect,
            revision: self.pipeline.revision.get(),
            viewport: None,
        });
    }
    fn queue(&mut self, key: Key) {
        if self.key == Some(key) {
            return;
        }
        if !self.key.is_some_and(|k| k.revision == key.revision) {
            // A worker finishing an old wallpaper must not overwrite a newer
            // worker's answer in the same mailbox.
            self.mail = Default::default();
        }
        if !self.key.is_some_and(|k| {
            k.surface == key.surface && k.revision == key.revision && k.viewport == key.viewport
        }) {
            self.bitmap = None;
        }
        self.key = Some(key);
        if key.viewport != Some(key.rect) && key.surface.byte_len().is_none() {
            return;
        }
        let mut slot = self.pipeline.worker.borrow_mut();
        if slot.is_none() {
            *slot = Worker::new(self.pipeline.window);
        }
        if let Some(worker) = slot.as_ref() {
            worker.request(Job {
                key,
                to: Arc::downgrade(&self.mail),
            });
        }
    }
    pub fn accept(&mut self, c: &Canvas) -> bool {
        let Some(reply) = self.mail.lock().ok().and_then(|mut m| m.take()) else {
            return false;
        };
        if Some(reply.key) != self.key || reply.key.revision != self.pipeline.revision.get() {
            return false;
        }
        let s = reply.key.surface.shape;
        let old = self.bitmap.is_some();
        self.bitmap = reply
            .frame
            .and_then(|frame| c.upload(s.width, s.height, &frame));
        old || self.bitmap.is_some()
    }
    pub fn image(&self) -> Option<&Uploaded> {
        self.bitmap.as_ref()
    }
}

/// The launcher and its cards share an immutable window-local illustration.
/// Its worker and large bitmaps are released when the launcher is dismissed.
pub struct Launcher {
    pipeline: Rc<Pipeline>,
    slots: RefCell<Vec<Tile>>,
    next: Cell<usize>,
    viewport: Cell<Bounds>,
    scale: Cell<f32>,
}
impl Launcher {
    pub fn new(desktop: &Pipeline) -> Self {
        let pipeline = Rc::new(Pipeline {
            window: desktop.window,
            finish: desktop.finish.clone(),
            worker: RefCell::new(None),
            revision: Cell::new(0),
        });
        Self {
            pipeline,
            slots: Default::default(),
            next: Cell::new(0),
            viewport: Cell::new([0; 4]),
            scale: Cell::new(1.),
        }
    }
    pub fn clear(&self) {
        if !self.slots.borrow().is_empty() {
            self.slots.borrow_mut().clear();
            self.pipeline.reset();
        }
        self.viewport.set([0; 4]);
    }
    pub fn begin(&self, s: &State, w: i32, h: i32, dpi: f32) {
        let f = self.pipeline.finish.get();
        if !s.glass()
            || !f.enabled
            || f.source == Source::Wallpaper
            || (w as i64) * (h as i64) > 4_194_304
        {
            self.clear();
            return;
        }
        self.scale.set(dpi);
        self.viewport.set([0, 0, w, h]);
        self.next.set(0);
    }
    pub fn accept(&self, p: &Canvas) -> bool {
        let mut changed = false;
        for slot in self.slots.borrow_mut().iter_mut() {
            changed |= slot.accept(p);
        }
        changed
    }
    pub fn draw(&self, p: &Canvas, s: &State, r: Rect, radius: f32) -> bool {
        let viewport = self.viewport.get();
        let i = self.next.get();
        if viewport[2] <= 0 || i >= 32 {
            return false;
        }
        let scale = self.scale.get();
        let pixel = |v: f32| (v * scale).round() as i32;
        let rect = [pixel(r.x), pixel(r.y), pixel(r.w), pixel(r.h)];
        if wallpaper::relative(rect, viewport).is_none() {
            return false;
        }
        self.next.set(i + 1);
        let mut slots = self.slots.borrow_mut();
        if i == slots.len() {
            slots.push(self.pipeline.tile());
        }
        let style = crate::view::theme(s);
        let shape = windual_glass::Lens {
            width: rect[2] as u32,
            height: rect[3] as u32,
            radius: radius * scale,
            scale,
            accent: style.accent,
            secondary: style.secondary,
            material: s.book.material,
        };
        let surface = Surface {
            shape,
            header: 0.,
            finish: Finish {
                source: Source::Artwork,
                ..self.pipeline.finish.get()
            },
        };
        let key = Key {
            rect,
            surface,
            revision: self.pipeline.revision.get(),
            viewport: Some(viewport),
        };
        let slot = &mut slots[i];
        slot.queue(key);
        if let Some(bitmap) = slot.image() {
            p.draw_upload(r, bitmap);
            return true;
        }
        false
    }
    pub fn end(&self) {
        self.slots.borrow_mut().truncate(self.next.get());
    }
    #[cfg(test)]
    pub fn loaded(&self) -> usize {
        self.slots
            .borrow()
            .iter()
            .filter(|t| t.image().is_some())
            .count()
    }
    #[cfg(test)]
    pub fn requested(&self) -> usize {
        self.slots.borrow().len()
    }
    #[cfg(test)]
    pub fn fixture() -> Self {
        Self::new(&Pipeline {
            window: 0,
            finish: Rc::new(Cell::new(Finish::DEFAULT)),
            revision: Cell::new(0),
            worker: RefCell::new(None),
        })
    }
}

#[test]
#[ignore = "Requires a local static wallpaper on every connected display"]
fn connected_wallpapers() {
    use std::time::Instant;
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    let screens = unsafe { crate::displays::Display::all() };
    assert!(!screens.is_empty());
    let mut cache = Cache::default();
    for display in &screens {
        let [x, y, w, h] = display.work;
        let scale = display.frame.scale();
        let (tw, th) = ((430. * scale) as i32, (152. * scale) as i32);
        let surface = Surface {
            shape: windual_glass::Lens {
                width: tw as u32,
                height: th as u32,
                scale,
                radius: 18. * scale,
                accent: 0x7dccff,
                secondary: 0x69e5d1,
                material: 0,
            },
            header: 36.,
            finish: Finish {
                source: Source::Wallpaper,
                ..Finish::DEFAULT
            },
        };
        let mut key = Key {
            rect: [x + (w - tw) / 2, y + (h - th) / 2, tw, th],
            surface,
            revision: 1,
            viewport: None,
        };
        let t = Instant::now();
        let before = cache
            .produce(key)
            .expect("IDesktopWallpaper, WIC, signed origin and first draw");
        let build = t.elapsed();
        let t = Instant::now();
        for _ in 0..25 {
            key.rect[0] += 1;
            assert_ne!(cache.produce(key).unwrap(), before);
        }
        println!(
            "work={:?}, scale={scale}, prepare {:?}, warm draw {:?}",
            display.work,
            build,
            t.elapsed() / 25
        );
        key.rect[0] -= 25;
        assert_eq!(cache.produce(key).unwrap(), before);
    }
    assert_eq!(cache.scenes.len(), screens.len());
    unsafe {
        CoUninitialize();
    }
}
