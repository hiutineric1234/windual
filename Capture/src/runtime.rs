//! One Rust process owns the selector, recording controls, preview and editor.
//! The desktop receives only a display-sized copy, via a bounded local message.
use crate::{
    document::{self, Document, Signal},
    editor::Editor,
    library::wide,
    link::{self, Command},
    output::{self, Payload},
    paint::Canvas,
    screen::{Area, Image, Screen},
    ui::{Action, Mode, Phase, Setup, Ui},
    video,
};
use std::{
    cell::RefCell,
    mem::size_of,
    sync::{
        mpsc::{self, Receiver, Sender, TryRecvError},
        Arc,
    },
    time::{Duration, Instant},
};
use windows::{
    core::{w, PCWSTR},
    Win32::{
        Foundation::*,
        Graphics::{Dwm::*, Gdi::*},
        System::{
            Com::*, DataExchange::COPYDATASTRUCT, LibraryLoader::GetModuleHandleW, RemoteDesktop::*,
        },
        UI::{
            Controls::{SetWindowTheme, EM_SETLIMITTEXT, WM_MOUSELEAVE},
            HiDpi::*,
            Input::KeyboardAndMouse::*,
            WindowsAndMessaging::*,
        },
    },
};
const OVERLAY: PCWSTR = w!("Windual.Capture.Picker.1");
const HUD: PCWSTR = w!("Windual.Capture.Recorder.1");
const TICK: usize = 31;
type Reply<T = ()> = Result<T, String>;
fn point(lp: LPARAM) -> (i32, i32) {
    (lp.0 as i16 as i32, (lp.0 >> 16) as i16 as i32)
}
fn update(hwnd: HWND) {
    unsafe {
        let _ = InvalidateRect(Some(hwnd), None, false);
    }
}
fn message(text: &str) {
    unsafe {
        let _ = MessageBoxW(
            None,
            PCWSTR(wide(text).as_ptr()),
            w!("Windual Capture"),
            MB_OK | MB_ICONINFORMATION,
        );
    }
}
fn instance() -> Reply<HINSTANCE> {
    unsafe {
        GetModuleHandleW(None)
            .map(|m| HINSTANCE(m.0))
            .map_err(|e| e.to_string())
    }
}
fn send_preview(owner: HWND, preview: &link::Preview) -> bool {
    let Some(target) = link::peer(link::LUMA, link::LAUNCHER) else {
        return false;
    };
    let mut bytes = preview.packet();
    let data = COPYDATASTRUCT {
        dwData: link::TAG,
        cbData: bytes.len() as u32,
        lpData: bytes.as_mut_ptr().cast(),
    };
    let mut result = 0;
    unsafe {
        let ok = SendMessageTimeoutW(
            target,
            WM_COPYDATA,
            WPARAM(owner.0 as _),
            LPARAM(&data as *const _ as _),
            SMTO_ABORTIFHUNG | SMTO_BLOCK,
            1100,
            Some(&mut result),
        );
        ok.0 != 0 && result == 1
    }
}
fn client(h: HWND) -> Area {
    let mut r = RECT::default();
    unsafe {
        let _ = GetClientRect(h, &mut r);
    }
    Area::from(r)
}
struct Popup(HWND);
impl Popup {
    unsafe fn new(class: PCWSTR, title: PCWSTR, area: Area) -> Reply<Self> {
        let h = CreateWindowExW(
            WS_EX_TOOLWINDOW | WS_EX_TOPMOST,
            class,
            title,
            WS_POPUP,
            area.x,
            area.y,
            area.w,
            area.h,
            None,
            None,
            Some(instance()?),
            None,
        )
        .map_err(|e| e.to_string())?;
        Ok(Self(h))
    }
    unsafe fn show(&self, r: Area) {
        let _ = SetWindowPos(
            self.0,
            Some(HWND_TOPMOST),
            r.x,
            r.y,
            r.w,
            r.h,
            SWP_SHOWWINDOW | SWP_NOACTIVATE,
        );
        update(self.0);
    }
}
impl Drop for Popup {
    fn drop(&mut self) {
        unsafe {
            let _ = DestroyWindow(self.0);
        }
    }
}
struct Picker {
    window: Popup,
    screen: Screen,
    scale: f32,
    image: Image,
    frozen: Option<crate::paint::Uploaded>,
    ui: Ui,
    anchor: Option<(i32, i32)>,
    selection: Option<Area>,
}
enum Recorded {
    Gif(Vec<gif::Frame<'static>>, bool),
    Movie(video::Clip, Image),
}
struct Recording {
    window: Popup,
    ui: Ui,
    source: Area,
    work: Area,
    exclude: bool,
    scale: f32,
    setup: Setup,
    countdown: Option<Instant>,
    started: Option<Instant>,
    result: Option<Receiver<Reply<Recorded>>>,
    control: Option<Sender<Signal>>,
    progress: Arc<video::Progress>,
    paused: bool,
}
impl Recording {
    fn phase(&self) -> Phase {
        if let Some(start) = self.started {
            if self.control.is_none() {
                return Phase::Finishing;
            }
            if self.setup.mode == Mode::Video {
                if !self.progress.running() {
                    return Phase::Starting;
                }
                if self.paused {
                    return Phase::Paused(self.progress.elapsed());
                }
                return Phase::Live(self.progress.elapsed());
            }
            return Phase::Live(start.elapsed().as_millis() as u64);
        }
        if let Some(end) = self.countdown {
            return Phase::Armed(
                end.saturating_duration_since(Instant::now())
                    .as_secs()
                    .min(1) as u8
                    + 1,
            );
        }
        Phase::Ready
    }
    unsafe fn position(&mut self) -> Reply {
        let (w, h) = self.setup.size(self.phase());
        let bounds = self.source.controls(
            self.work,
            (w as f32 * self.scale).round() as i32,
            (h as f32 * self.scale).round() as i32,
        );
        if !self.exclude && self.source.bottom() > bounds.y && bounds.bottom() > self.source.y {
            return Err("Leave space above or below the recording for its controls.".into());
        }
        self.ui = Ui::default();
        self.window.show(bounds);
        Ok(())
    }
    fn finish(&mut self) {
        if let Some(tx) = self.control.take() {
            let _ = tx.send(Signal::Finish);
        }
        update(self.window.0);
    }
}
impl Drop for Recording {
    fn drop(&mut self) {
        if let Some(tx) = self.control.take() {
            let _ = tx.send(Signal::Cancel);
        }
    }
}
struct Session {
    main: HWND,
    text: HWND,
    font: HFONT,
    canvas: Canvas,
    pickers: Vec<Picker>,
    recorder: Option<Recording>,
    editor: Option<Editor>,
    movie: Option<video::Clip>,
    monitor: Screen,
    was_visible: bool,
    send_at: Option<Instant>,
    preparing: Option<Instant>,
    setup: Setup,
    lower: bool,
    output: Option<Receiver<Reply<Payload>>>,
    save_frame: bool,
    thumb: Option<link::Preview>,
    last_id: u32,
    editor_scale: f32,
    timer: u32,
}
impl Drop for Session {
    fn drop(&mut self) {
        unsafe {
            let _ = KillTimer(Some(self.main), TICK);
            let _ = WTSUnRegisterSessionNotification(self.main);
            let _ = DestroyWindow(self.main);
            if !self.font.is_invalid() {
                let _ = DeleteObject(self.font.into());
            }
        }
    }
}
thread_local! {static STATE:RefCell<Option<Session>>=const{RefCell::new(None)};}
fn access<T>(f: impl FnOnce(&mut Session) -> T) -> Option<T> {
    STATE.with(|s| s.try_borrow_mut().ok()?.as_mut().map(f))
}
impl Session {
    unsafe fn create() -> Reply<Self> {
        let screen = Screen::cursor();
        let r = screen.work.fit(1020, 734);
        let main = CreateWindowExW(
            WS_EX_APPWINDOW,
            link::APP,
            w!("Windual Capture"),
            WS_OVERLAPPEDWINDOW | WS_CLIPCHILDREN,
            r.x,
            r.y,
            r.w,
            r.h,
            None,
            None,
            Some(instance()?),
            None,
        )
        .map_err(|e| e.to_string())?;
        let text = CreateWindowExW(
            WINDOW_EX_STYLE::default(),
            w!("EDIT"),
            w!(""),
            WS_CHILD | WINDOW_STYLE(ES_AUTOHSCROLL as _),
            0,
            0,
            100,
            30,
            Some(main),
            Some(HMENU(28 as _)),
            None,
            None,
        )
        .map_err(|e| e.to_string())?;
        let _ = SetWindowTheme(text, w!(""), w!(""));
        SendMessageW(text, EM_SETLIMITTEXT, Some(WPARAM(220)), None);
        let font = CreateFontW(
            -19,
            0,
            0,
            0,
            500,
            0,
            0,
            0,
            DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,
            CLIP_DEFAULT_PRECIS,
            CLEARTYPE_QUALITY,
            0,
            w!("Segoe UI"),
        );
        SendMessageW(text, WM_SETFONT, Some(WPARAM(font.0 as _)), Some(LPARAM(0)));
        let dark = 1u32;
        let _ = DwmSetWindowAttribute(
            main,
            DWMWA_USE_IMMERSIVE_DARK_MODE,
            (&dark as *const u32).cast(),
            4,
        );
        let _ = WTSRegisterSessionNotification(main, 0);
        Ok(Self {
            main,
            text,
            font,
            canvas: Canvas::new().map_err(|e| e.to_string())?,
            pickers: vec![],
            recorder: None,
            editor: None,
            movie: None,
            monitor: screen,
            was_visible: false,
            send_at: None,
            preparing: None,
            setup: Setup::new(Mode::Video),
            lower: false,
            output: None,
            save_frame: false,
            thumb: None,
            last_id: std::process::id().wrapping_mul(0x9e37),
            editor_scale: 1.,
            timer: 0,
        })
    }
    fn selecting(&self) -> bool {
        self.preparing.is_some() || !self.pickers.is_empty() || self.recorder.is_some()
    }
    unsafe fn timer(&mut self) {
        let delay = if self.preparing.is_some() || self.output.is_some() || self.send_at.is_some() {
            24
        } else if self.recorder.is_some() {
            55
        } else if self.editor.as_ref().is_some_and(|e| e.tick_needed())
            && IsWindowVisible(self.main).as_bool()
            && !IsIconic(self.main).as_bool()
        {
            32
        } else {
            0
        };
        if delay != self.timer {
            if delay == 0 {
                let _ = KillTimer(Some(self.main), TICK);
            } else {
                SetTimer(Some(self.main), TICK, delay, None);
            }
            self.timer = delay;
        }
    }
    fn publish(&mut self, status: u32) -> bool {
        let Some(e) = self.editor.as_ref() else {
            return false;
        };
        if status == link::CLEAR {
            return send_preview(
                self.main,
                &link::Preview {
                    id: e.doc.id,
                    status,
                    ..Default::default()
                },
            );
        }
        if link::peer(link::LUMA, link::LAUNCHER).is_none() {
            return false;
        }
        if self.thumb.is_none() {
            self.thumb = e.doc.preview(status).ok();
        }
        let Some(pic) = self.thumb.as_mut() else {
            return false;
        };
        if let Some(clip) = &self.movie {
            pic.kind = if clip.cached() {
                link::Kind::CachedMovie
            } else {
                link::Kind::Movie
            };
            pic.width = clip.fmt.width;
            pic.height = clip.fmt.height;
            pic.duration = clip.ms;
        }
        pic.status = status;
        send_preview(self.main, pic)
    }
    unsafe fn edit(&mut self) {
        crate::appearance::refresh();
        let Some(e) = self.editor.as_mut() else {
            return;
        };
        let sc = self.monitor;
        if !IsWindowVisible(self.main).as_bool() {
            let work = sc.work;
            let scale = sc.scale.min(work.w as f32 / 882.).min(work.h as f32 / 560.);
            let width = ((e.doc.w as f32 + 94. * scale).clamp(950. * scale, 1144. * scale)) as i32;
            let height = ((e.doc.h as f32 + 242. * scale).clamp(612. * scale, 829. * scale)) as i32;
            let r = work.fit(
                width.min((work.w - 18).max(1)),
                height.min((work.h - 22).max(1)),
            );
            let _ = SetWindowPos(
                self.main,
                Some(HWND_TOP),
                r.x,
                r.y,
                r.w,
                r.h,
                SWP_NOACTIVATE | SWP_SHOWWINDOW,
            );
        }
        let _ = ShowWindow(
            self.main,
            if IsIconic(self.main).as_bool() {
                SW_RESTORE
            } else {
                SW_SHOW
            },
        );
        let _ = SetForegroundWindow(self.main);
        if e.doc.video() {
            e.play(true);
        }
        update(self.main);
        self.timer();
    }
    unsafe fn may_drop(&mut self) -> bool {
        if self.output.is_some() {
            return false;
        }
        self.end_text(true);
        // An unsaved MP4 is a replaceable preview. Keep it until a new
        // capture actually succeeds so cancelling the picker is harmless.
        if self.movie.is_some() || self.editor.as_ref().is_none_or(|e| !e.unsaved()) {
            return true;
        }
        MessageBoxW(
            Some(self.main),
            w!("Discard the current capture? Copy or save it first if you want to keep it."),
            w!("Windual Capture"),
            MB_YESNO | MB_DEFBUTTON2 | MB_ICONQUESTION,
        ) == IDYES
    }
    unsafe fn close(&mut self, clear: bool) {
        if self.selecting() {
            self.cancel();
            return;
        }
        if self.output.is_some() {
            return;
        }
        self.end_text(true);
        if !clear && self.publish(link::REFRESH) {
            if let Some(e) = &mut self.editor {
                e.play(false);
            }
            let _ = ShowWindow(self.main, SW_HIDE);
            self.timer();
            return;
        }
        if self.may_drop() {
            self.publish(link::CLEAR);
            PostQuitMessage(0);
        }
    }
    unsafe fn cancel(&mut self) {
        // Once an MP4 is live, closing the HUD or locking Windows keeps
        // the part already recorded. Keep the worker alive through Finalize.
        if let Some(r) = self.recorder.as_mut() {
            if r.setup.mode == Mode::Video && r.started.is_some() {
                r.finish();
                return;
            }
        }
        self.preparing = None;
        self.pickers.clear();
        self.recorder = None;
        if self.editor.is_none() {
            PostQuitMessage(0);
        } else if self.was_visible || !self.publish(link::REFRESH) {
            self.edit();
        }
        self.timer();
    }
    unsafe fn start(&mut self, mode: Mode) {
        crate::appearance::refresh();
        if let Some(rec) = self.recorder.as_ref() {
            let _ = SetForegroundWindow(rec.window.0);
            return;
        }
        if !self.pickers.is_empty() || self.preparing.is_some() {
            self.setup = Setup::new(mode);
            for p in &self.pickers {
                update(p.window.0);
            }
            return;
        }
        if !self.may_drop() {
            return;
        }
        self.was_visible = IsWindowVisible(self.main).as_bool() && !IsIconic(self.main).as_bool();
        if let Some(e) = &mut self.editor {
            e.play(false);
            e.gesture = None;
        }
        if IsWindowVisible(self.main).as_bool() {
            let _ = ShowWindow(self.main, SW_HIDE);
        }
        self.setup = Setup::new(mode);
        self.lower = false;
        self.preparing = Some(Instant::now() + Duration::from_millis(135));
        self.timer();
    }
    unsafe fn pick(&mut self) -> Reply {
        self.preparing = None;
        let current = Screen::cursor();
        let mut displays = Screen::all();
        if displays.is_empty() {
            return Err("Windows reported no active display.".into());
        }
        displays.sort_by_key(|s| s.bounds == current.bounds);
        // Freeze every screen before opening any overlay.
        for screen in displays {
            let image = Image::capture(screen.bounds, false, false)?;
            let window = Popup::new(
                OVERLAY,
                w!("Windual Capture · Select an area"),
                screen.bounds,
            )?;
            let scale = screen
                .scale
                .min(screen.bounds.w as f32 / 644.)
                .min(screen.bounds.h as f32 / 202.);
            self.pickers.push(Picker {
                window,
                screen,
                image,
                frozen: None,
                scale,
                ui: Ui::default(),
                anchor: None,
                selection: None,
            });
        }
        for view in &self.pickers {
            view.window.show(view.screen.bounds);
        }
        if let Some(active) = self.pickers.last() {
            let _ = SetForegroundWindow(active.window.0);
        }
        Ok(())
    }
    fn next_id(&mut self) -> u32 {
        self.last_id = self.last_id.wrapping_add(1).max(1);
        self.last_id
    }
    unsafe fn select(&mut self, i: usize, r: Area) -> Reply {
        if r.w < 2 || r.h < 2 || i >= self.pickers.len() {
            return Ok(());
        }
        self.monitor = self.pickers[i].screen;
        if self.setup.mode == Mode::Screenshot {
            let image = self.pickers[i].image.crop(r);
            self.pickers.clear();
            let id = self.next_id();
            self.finish(Document::still(id, image), None)?;
        } else {
            self.pickers.clear();
            let s = self.monitor;
            let source = r.move_by(s.bounds.x, s.bounds.y);
            let scale = s
                .scale
                .min(s.work.w as f32 / 640.)
                .min(s.work.h as f32 / 186.);
            let window = Popup::new(
                HUD,
                w!("Windual Capture · Recorder"),
                source.controls(s.work, 400, 66),
            )?;
            let exclude = SetWindowDisplayAffinity(window.0, WDA_EXCLUDEFROMCAPTURE).is_ok();
            let mut recorder = Recording {
                window,
                scale,
                ui: Ui::default(),
                source,
                setup: self.setup,
                work: s.work,
                exclude,
                countdown: None,
                started: None,
                result: None,
                control: None,
                paused: false,
                progress: Arc::new(video::Progress::default()),
            };
            recorder.position()?;
            let _ = SetForegroundWindow(recorder.window.0);
            self.recorder = Some(recorder);
            self.release_display_surface();
            self.timer();
        }
        Ok(())
    }
    unsafe fn finish(&mut self, doc: Document, movie: Option<video::Clip>) -> Reply {
        self.editor = Some(Editor::new(doc)?);
        self.movie = movie;
        self.recorder = None;
        self.pickers.clear();
        self.preparing = None;
        self.send_at = None;
        self.thumb = None;
        self.release_display_surface();
        if let Some(warning) = self.movie.as_ref().and_then(|m| m.warning.as_ref()) {
            message(&format!(
                "{warning}\nThe recorded portion is in the preview. Choose Save as to keep it."
            ));
        }
        if !self.publish(link::READY) {
            self.edit();
        }
        self.timer();
        Ok(())
    }
    fn release_display_surface(&mut self) {
        // Release any full-display render target when the result is just a thumbnail.
        if let Ok(c) = Canvas::new() {
            self.canvas = c;
        }
    }
    unsafe fn movie_action(&mut self, folder: bool) {
        if let Some(clip) = &self.movie {
            if let Err(err) = clip.open(folder) {
                message(&err);
            }
        }
    }
    unsafe fn begin_output(&mut self, save: bool, single: bool) {
        use output::FileType;
        if self.output.is_some() {
            return;
        }
        self.end_text(true);
        let Some(e) = &mut self.editor else { return };
        e.play(false);
        if self.movie.is_none() {
            if let Some(hint) = e.export_guard() {
                e.notify(hint);
                if !IsWindowVisible(self.main).as_bool() {
                    self.edit();
                }
                update(self.main);
                self.timer();
                return;
            }
        }
        let movie = self
            .movie
            .as_ref()
            .map(|m| (m.path().to_owned(), m.cached()));
        let path = if save {
            let kind = if movie.is_some() {
                FileType::Mp4
            } else if !single && e.doc.sticker {
                FileType::Sticker
            } else if !single && e.doc.video() {
                FileType::Gif
            } else {
                FileType::Png
            };
            match output::choose(self.main, kind) {
                Ok(Some(p)) => Some(p),
                Ok(None) => return,
                Err(msg) => {
                    message(&msg);
                    return;
                }
            }
        } else {
            None
        };
        let doc = e.doc.clone();
        let frame = single.then_some(e.frame);
        let (tx, rx) = mpsc::channel();
        self.save_frame = single;
        self.output = Some(rx);
        e.busy = true;
        update(self.main);
        self.publish(link::BUSY);
        std::thread::spawn(move || {
            if let Some((src, cached)) = movie {
                let result = if let Some(dest) = path {
                    video::save_as(&src, &dest, cached).map(|_| Payload::MovieSaved(dest))
                } else {
                    Ok(Payload::Movie(src))
                };
                let _ = tx.send(result);
                return;
            }
            let init = CoInitializeEx(None, COINIT_MULTITHREADED).is_ok();
            let result = output::prepare(&doc, path, frame);
            if init {
                CoUninitialize();
            }
            let _ = tx.send(result);
        });
        self.timer();
    }
    unsafe fn complete_output(&mut self, result: Reply<Payload>) {
        self.output = None;
        if let (Some(clip), Ok(Payload::MovieSaved(path))) = (&mut self.movie, &result) {
            clip.saved_as(path.clone());
        }
        let save = matches!(&result, Ok(Payload::Saved | Payload::MovieSaved(_)));
        let ok = result.and_then(|p| output::deliver(self.main, p));
        let Some(e) = self.editor.as_mut() else {
            return;
        };
        e.busy = false;
        if let Err(err) = ok {
            self.publish(link::REFRESH);
            message(&err);
        } else {
            if !self.save_frame {
                e.saved = e.doc.revision;
            }
            let redacted = e.doc.redactions() > 0;
            e.notify(if save && redacted {
                "Saved with redactions"
            } else if save {
                "Saved"
            } else if self.save_frame {
                "Frame copied"
            } else if self.movie.is_some() {
                "Video file copied"
            } else if e.doc.sticker {
                "WebP sticker copied as a file"
            } else if e.doc.video() {
                "GIF copied as a file"
            } else {
                if redacted {
                    "Redacted image copied. Paste with Ctrl + V."
                } else {
                    "Image copied. Paste with Ctrl + V."
                }
            });
            self.publish(if save { link::SAVED } else { link::COPIED });
        }
        update(self.main);
    }
    unsafe fn tick(&mut self) -> Reply {
        let now = Instant::now();
        if self.preparing.is_some_and(|due| now >= due) {
            self.pick()?;
        }
        if self.send_at.is_some_and(|due| now >= due) {
            self.send_at = None;
            self.publish(link::EDITED);
        }
        if let Some(r) = self.recorder.as_mut() {
            if r.countdown.is_some_and(|t| t <= now) {
                let (tx, rx) = mpsc::channel();
                let (done, result) = mpsc::channel();
                let area = r.source;
                let setup = r.setup;
                let progress = r.progress.clone();
                r.countdown = None;
                r.started = Some(now);
                r.result = Some(result);
                r.control = Some(tx);
                std::thread::spawn(move || {
                    let result = if setup.mode == Mode::Video {
                        video::record(area, setup.pointer, setup.video, rx, progress)
                            .map(|(clip, poster)| Recorded::Movie(clip, poster))
                    } else {
                        document::record(area, setup.pointer, setup.gif, rx).map(|frames| {
                            Recorded::Gif(frames, setup.gif == document::GifPreset::Sticker)
                        })
                    };
                    let _ = done.send(result);
                });
            }
            update(r.window.0);
            if let Some(rx) = &r.result {
                match rx.try_recv() {
                    Ok(result) => {
                        self.recorder = None;
                        let id = self.next_id();
                        match result? {
                            Recorded::Movie(clip, poster) => {
                                self.finish(Document::still(id, poster), Some(clip))?
                            }
                            Recorded::Gif(frames, sticker) => {
                                let mut doc = Document::clip(id, frames)?;
                                doc.sticker = sticker;
                                self.finish(doc, None)?;
                            }
                        }
                    }
                    Err(TryRecvError::Disconnected) => {
                        self.recorder = None;
                        return Err("The recorder stopped unexpectedly.".into());
                    }
                    Err(TryRecvError::Empty) => {}
                }
            }
        }
        if let Some(rx) = &self.output {
            match rx.try_recv() {
                Ok(result) => self.complete_output(result),
                Err(TryRecvError::Disconnected) => {
                    self.complete_output(Err("Could not prepare the capture.".into()))
                }
                Err(TryRecvError::Empty) => {}
            }
        }
        if IsWindowVisible(self.main).as_bool() && !IsIconic(self.main).as_bool() {
            if self.editor.as_mut().is_some_and(|e| e.advance()) {
                update(self.main);
            }
        }
        self.timer();
        Ok(())
    }
    unsafe fn mark_changed(&mut self) {
        if let Some(e) = self.editor.as_mut() {
            // Undoing a trim can move a clip outside the sticker limit again.
            if e.doc.sticker && e.doc.duration() > crate::sticker::LIMIT {
                e.doc.sticker = false;
                e.notify("GIF selected. Trim to 10 seconds to export a sticker.");
            }
        }
        self.thumb = None;
        self.send_at = Some(Instant::now() + Duration::from_millis(110));
        self.timer();
    }
    unsafe fn end_text(&mut self, commit: bool) {
        let Some(e) = self.editor.as_mut() else {
            return;
        };
        if e.writing.is_none() {
            return;
        }
        let mut buf = [0u16; 240];
        let n = if commit {
            GetWindowTextW(self.text, &mut buf)
        } else {
            0
        };
        let prior = e.doc.revision;
        e.commit_text(String::from_utf16_lossy(&buf[..n.max(0) as usize]));
        if prior != e.doc.revision {
            self.mark_changed();
        }
        let _ = ShowWindow(self.text, SW_HIDE);
        let _ = SetFocus(Some(self.main));
        update(self.main);
    }
    unsafe fn text_input(&self, xy: (i32, i32)) {
        let size = client(self.main);
        let width = (312. * self.editor_scale).round() as i32;
        let _ = SetWindowTextW(self.text, w!(""));
        let _ = SetWindowPos(
            self.text,
            Some(HWND_TOP),
            xy.0.clamp(5, (size.w - width - 8).max(5)),
            xy.1.clamp(5, (size.h - 44).max(5)),
            width,
            30,
            SWP_SHOWWINDOW,
        );
        let _ = SetFocus(Some(self.text));
    }
    unsafe fn command(&mut self, cmd: Command, id: u32) {
        if id == 0
            && matches!(
                cmd,
                Command::Copy
                    | Command::Save
                    | Command::Dismiss
                    | Command::Play
                    | Command::Folder
                    | Command::Redact
            )
        {
            return;
        }
        if id != 0 && !self.editor.as_ref().is_some_and(|e| e.doc.id == id) {
            return;
        }
        if self.selecting() && !matches!(cmd, Command::Screenshot | Command::Gif | Command::Video) {
            return;
        }
        match cmd {
            Command::Screenshot => self.start(Mode::Screenshot),
            Command::Gif => self.start(Mode::Gif),
            Command::Video => self.start(Mode::Video),
            Command::Play => self.movie_action(false),
            Command::Folder => self.movie_action(true),
            Command::Edit => self.edit(),
            Command::Redact => {
                if self.movie.is_none() && self.output.is_none() {
                    self.end_text(true);
                    if let Some(e) = &mut self.editor {
                        e.key_action(Action::Tool(crate::document::Tool::Redact));
                        self.edit();
                        update(self.main);
                    }
                }
            }
            Command::Copy => self.begin_output(false, false),
            Command::Save => self.begin_output(true, false),
            Command::Dismiss => self.close(true),
            Command::Sync => {
                if !self.publish(link::REFRESH) {
                    self.edit();
                }
            }
        }
    }
    unsafe fn act(&mut self, h: HWND, a: Action) -> Reply {
        match a {
            Action::Mode(..)
            | Action::GifQuality(..)
            | Action::Size(..)
            | Action::Fps(..)
            | Action::Sound(..)
            | Action::Pointer => {
                if let Some(rec) = self.recorder.as_mut() {
                    if matches!(rec.phase(), Phase::Ready)
                        && !matches!(a, Action::Mode(Mode::Screenshot))
                    {
                        rec.setup.adjust(a);
                        rec.position()?;
                    }
                } else {
                    self.setup.adjust(a);
                    for view in &mut self.pickers {
                        view.ui = Ui::default();
                        update(view.window.0);
                    }
                }
            }
            Action::Full => {
                if let Some(i) = self.pickers.iter().position(|v| v.window.0 == h) {
                    self.select(i, self.pickers[i].screen.bounds.local())?;
                }
            }
            Action::Cancel => self.cancel(),
            Action::Record | Action::Stop | Action::Pause => {
                if let Some(rec) = self.recorder.as_mut() {
                    match a {
                        Action::Record if matches!(rec.phase(), Phase::Ready) => {
                            let (w, h) = rec.setup.dimensions(rec.source);
                            if rec.setup.mode == Mode::Video && (w < 64 || h < 64) {
                                return Err("For video, select a larger area at least 64 pixels wide and tall.".into());
                            }
                            rec.countdown = Some(Instant::now() + Duration::from_secs(2));
                            rec.position()?;
                        }
                        Action::Stop => rec.finish(),
                        Action::Pause
                            if rec.setup.mode == Mode::Video
                                && matches!(rec.phase(), Phase::Live(_) | Phase::Paused(_)) =>
                        {
                            if let Some(tx) = &rec.control {
                                rec.paused = !rec.paused;
                                let _ = tx.send(if rec.paused {
                                    Signal::Pause
                                } else {
                                    Signal::Resume
                                });
                            }
                        }
                        _ => {}
                    }
                    update(rec.window.0);
                }
            }
            Action::New(mode) => self.start(mode),
            Action::Folder => self.movie_action(true),
            Action::Play if self.movie.is_some() => self.movie_action(false),
            Action::Sticker => {
                if let Some(e) = self.editor.as_mut().filter(|e| e.doc.video() && !e.busy) {
                    if !e.doc.sticker && e.doc.duration() > crate::sticker::LIMIT {
                        e.notify("Trim to 10 seconds or less for a WhatsApp sticker.");
                    } else {
                        e.doc.sticker = !e.doc.sticker;
                        e.doc.revision = e.doc.revision.wrapping_add(1);
                        e.notify(if e.doc.sticker {
                            "Saving as a 512 × 512 WebP sticker"
                        } else {
                            "Saving as an animated GIF"
                        });
                        self.mark_changed();
                    }
                    update(self.main);
                }
            }
            Action::Save | Action::Copy | Action::CopyFrame => {
                self.begin_output(a == Action::Save, a == Action::CopyFrame)
            }
            _ => {
                if let Some(e) = &mut self.editor {
                    let rev = e.doc.revision;
                    e.key_action(a);
                    if rev != e.doc.revision {
                        self.mark_changed();
                    }
                    update(self.main);
                }
            }
        }
        self.timer();
        Ok(())
    }
    unsafe fn paint(&mut self, h: HWND, dc: HDC) -> Reply {
        let size = client(h);
        if size.w <= 1 || size.h <= 1 {
            return Ok(());
        }
        let p = &mut self.canvas;
        let begin = |p: &mut Canvas, scale: f32| {
            p.begin(size.w, size.h, scale * 96.)
                .map_err(|e| e.to_string())
        };
        if let Some(pick) = self.pickers.iter_mut().find(|v| v.window.0 == h) {
            let scale = pick.scale;
            begin(p, scale)?;
            let (w, h) = (size.w as f32 / scale, size.h as f32 / scale);
            if pick.frozen.is_none() {
                pick.frozen = p.upload(pick.image.w, pick.image.h, &pick.image.pixels);
            }
            let Some(frame) = &pick.frozen else {
                let _ = p.finish();
                return Err("Could not display the capture surface.".into());
            };
            p.draw_upload(crate::paint::rect(0., 0., w, h), frame);
            pick.ui.selection(
                p,
                w,
                h,
                self.lower,
                self.setup,
                pick.selection,
                scale,
                &pick.image,
            );
        } else if let Some(rec) = self.recorder.as_mut().filter(|r| r.window.0 == h) {
            begin(p, rec.scale)?;
            rec.ui.recording(p, rec.source, rec.setup, rec.phase());
        } else if h == self.main {
            let Some(e) = self.editor.as_mut() else {
                return Ok(());
            };
            let scale = (GetDpiForWindow(self.main) as f32 / 96.)
                .min(size.w as f32 / 842.)
                .min(size.h as f32 / 408.)
                .max(0.2);
            self.editor_scale = scale;
            e.set_display_scale(scale);
            begin(p, scale)?;
            let (w, h) = (size.w as f32 / scale, size.h as f32 / scale);
            let result = if let Some(clip) = self.movie.as_ref() {
                e.draw_movie(p, w, h, clip)
            } else {
                e.draw(p, w, h)
            };
            if let Err(msg) = result {
                let _ = p.finish();
                return Err(msg);
            }
        } else {
            return Ok(());
        }
        p.finish().map_err(|e| e.to_string())?;
        p.blit(dc);
        Ok(())
    }
    unsafe fn mouse(&mut self, h: HWND, msg: u32, at: (i32, i32)) -> Reply {
        let down = matches!(msg, WM_LBUTTONDOWN | WM_MBUTTONDOWN);
        let up = matches!(msg, WM_LBUTTONUP | WM_MBUTTONUP);
        if msg == WM_RBUTTONDOWN {
            if self.selecting() {
                self.cancel();
            }
            return Ok(());
        }
        if up {
            let _ = ReleaseCapture();
        }
        if msg == WM_MOUSEMOVE {
            let _ = TrackMouseEvent(&mut TRACKMOUSEEVENT {
                cbSize: size_of::<TRACKMOUSEEVENT>() as _,
                dwFlags: TME_LEAVE,
                hwndTrack: h,
                ..Default::default()
            });
        }
        if let Some(i) = self.pickers.iter().position(|v| v.window.0 == h) {
            let view = &mut self.pickers[i];
            let hit = view
                .ui
                .hit(at.0 as f32 / view.scale, at.1 as f32 / view.scale);
            let mut dirty = view.ui.hot != hit;
            view.ui.hot = hit;
            if down {
                view.ui.pressed = hit;
                if hit.is_none() {
                    view.anchor = Some(at);
                }
                SetCapture(h);
                dirty = true;
            } else if up {
                if let Some(start) = view.anchor.take() {
                    let r = view.screen.bounds.local().drag(start, at);
                    view.selection = None;
                    if r.w >= 2 && r.h >= 2 {
                        return self.select(i, r);
                    }
                }
                if let Some(a) = view.ui.pressed.take().filter(|a| Some(*a) == hit) {
                    return self.act(h, a);
                }
                dirty = true;
            } else if let Some(start) = view.anchor {
                view.selection = Some(view.screen.bounds.local().drag(start, at));
                dirty = true;
            }
            if dirty {
                update(h);
            }
        } else if let Some(rec) = self.recorder.as_mut().filter(|r| r.window.0 == h) {
            let hit = rec.ui.hit(at.0 as f32 / rec.scale, at.1 as f32 / rec.scale);
            rec.ui.hot = hit;
            if down {
                rec.ui.pressed = hit;
                SetCapture(h);
            }
            if up {
                if let Some(a) = rec.ui.pressed.take().filter(|a| Some(*a) == hit) {
                    return self.act(h, a);
                }
            }
            update(h);
        } else if h == self.main {
            if down {
                self.end_text(true);
            }
            let Some(e) = self.editor.as_mut() else {
                return Ok(());
            };
            let pt = (
                at.0 as f32 / self.editor_scale,
                at.1 as f32 / self.editor_scale,
            );
            if down {
                e.down(pt, msg == WM_MBUTTONDOWN);
                if e.writing.is_some() {
                    self.text_input(at);
                } else {
                    SetCapture(h);
                }
            } else if up {
                let prior = e.doc.revision;
                let action = e.up(pt);
                if e.doc.revision != prior {
                    self.mark_changed();
                }
                if let Some(a) = action {
                    return self.act(h, a);
                }
            } else if !e.moving(pt) {
                return Ok(());
            }
            update(h);
        }
        Ok(())
    }
    unsafe fn key(&mut self, h: HWND, key: VIRTUAL_KEY) -> Reply<bool> {
        let ctrl = GetKeyState(VK_CONTROL.0 as i32) < 0;
        let shift = GetKeyState(VK_SHIFT.0 as i32) < 0;
        if h == self.text {
            if matches!(key, VK_ESCAPE | VK_RETURN) {
                self.end_text(key == VK_RETURN);
                return Ok(true);
            }
            return Ok(false);
        }
        if self.recorder.is_some() {
            match key {
                VK_ESCAPE => self.cancel(),
                VK_SPACE => self.act(h, Action::Pause)?,
                VK_RETURN => {
                    if let Some(r) = self.recorder.as_ref() {
                        match r.phase() {
                            Phase::Ready => self.act(h, Action::Record)?,
                            Phase::Live(_) | Phase::Paused(_) => self.act(h, Action::Stop)?,
                            _ => {}
                        }
                    }
                }
                _ => {}
            }
            return Ok(true);
        }
        if self.selecting() {
            match key {
                VK_ESCAPE => self.cancel(),
                VK_SPACE => {
                    self.lower = !self.lower;
                    for p in &self.pickers {
                        update(p.window.0);
                    }
                }
                VK_TAB | VK_S | VK_G | VK_V => self.act(
                    h,
                    Action::Mode(match key {
                        VK_S => Mode::Screenshot,
                        VK_G => Mode::Gif,
                        VK_V => Mode::Video,
                        _ => self.setup.mode.next(),
                    }),
                )?,
                VK_RETURN => self.act(h, Action::Full)?,
                _ => {}
            }
            return Ok(true);
        }
        if h != self.main {
            return Ok(false);
        }
        let action = match key {
            VK_ESCAPE => {
                if self
                    .editor
                    .as_mut()
                    .is_some_and(|e| e.gesture.take().is_some())
                {
                    let _ = ReleaseCapture();
                    update(self.main);
                } else {
                    self.close(false);
                }
                return Ok(true);
            }
            VK_R if !ctrl && self.movie.is_none() => Action::Tool(crate::document::Tool::Redact),
            VK_S if ctrl => Action::Save,
            VK_C if ctrl => Action::Copy,
            VK_N if ctrl => Action::New(if shift { Mode::Gif } else { Mode::Screenshot }),
            VK_V if ctrl && shift => Action::New(Mode::Video),
            VK_Z if ctrl && shift => Action::Redo,
            VK_Y if ctrl => Action::Redo,
            VK_Z if ctrl => Action::Undo,
            VK_0 if ctrl => Action::Fit,
            VK_1 if ctrl => Action::Actual,
            VK_SPACE => Action::Play,
            _ => return Ok(false),
        };
        self.act(h, action)?;
        Ok(true)
    }
    unsafe fn event(
        &mut self,
        h: HWND,
        msg: u32,
        wp: WPARAM,
        lp: LPARAM,
    ) -> Reply<Option<LRESULT>> {
        let zero = Some(LRESULT(0));
        match msg {
            WM_ACTIVATE if h == self.main && wp.0 & 0xffff != 0 => {
                let previous = crate::appearance::current();
                crate::appearance::refresh();
                if previous != crate::appearance::current() {
                    update(self.main);
                }
                return Ok(None);
            }
            WM_TIMER if wp.0 == TICK => self.tick()?,
            WM_DISPLAYCHANGE | WM_WTSSESSION_CHANGE
                if msg == WM_DISPLAYCHANGE || wp.0 == WTS_SESSION_LOCK as usize =>
            {
                if self.selecting() {
                    self.cancel();
                }
                if msg == WM_DISPLAYCHANGE {
                    self.monitor = Screen::cursor();
                }
            }
            WM_CLOSE => {
                if h != self.main {
                    self.cancel();
                } else {
                    self.close(false);
                }
            }
            link::COMMAND if h == self.main => {
                if let Some(cmd) = Command::from_code(wp.0) {
                    self.command(cmd, lp.0 as u32);
                }
            }
            WM_SIZE => {
                if h == self.main {
                    self.timer();
                }
                update(h);
            }
            WM_DPICHANGED if h == self.main && lp.0 != 0 => {
                let r = Area::from(*(lp.0 as *const RECT));
                let _ = SetWindowPos(h, None, r.x, r.y, r.w, r.h, SWP_NOZORDER | SWP_NOACTIVATE);
                update(h);
            }
            WM_MOUSELEAVE => {
                if let Some(e) = self.editor.as_mut().filter(|_| h == self.main) {
                    e.ui.hot = None;
                }
                if let Some(p) = self.pickers.iter_mut().find(|p| p.window.0 == h) {
                    p.ui.hot = None;
                }
                if let Some(r) = self.recorder.as_mut().filter(|r| r.window.0 == h) {
                    r.ui.hot = None;
                }
                update(h);
            }
            WM_SETCURSOR if lp.0 & 65535 == HTCLIENT as isize => {
                let cursor = if let Some(p) = self.pickers.iter().find(|p| p.window.0 == h) {
                    if p.ui.hot.is_some() {
                        IDC_HAND
                    } else {
                        IDC_CROSS
                    }
                } else if let Some(rec) = self.recorder.as_ref() {
                    if rec.ui.hot.is_some() {
                        IDC_HAND
                    } else {
                        IDC_ARROW
                    }
                } else if let Some(e) = self.editor.as_ref() {
                    if e.ui.hot.is_some() {
                        IDC_HAND
                    } else if e.busy {
                        IDC_WAIT
                    } else {
                        IDC_ARROW
                    }
                } else {
                    IDC_ARROW
                };
                let _ = SetCursor(LoadCursorW(None, cursor).ok());
                return Ok(Some(LRESULT(1)));
            }
            WM_MOUSEMOVE | WM_LBUTTONDOWN | WM_LBUTTONUP | WM_MBUTTONDOWN | WM_MBUTTONUP
            | WM_RBUTTONDOWN => self.mouse(h, msg, point(lp))?,
            WM_MOUSEWHEEL if h == self.main => {
                if let Some(e) = &mut self.editor {
                    let (x, y) = point(lp);
                    let mut xy = POINT { x, y };
                    let _ = ScreenToClient(h, &mut xy);
                    let xy = (
                        xy.x as f32 / self.editor_scale,
                        xy.y as f32 / self.editor_scale,
                    );
                    if e.view.contains(xy.0, xy.1) {
                        e.zoom_at(
                            xy,
                            if (wp.0 >> 16) as i16 > 0 {
                                1.16
                            } else {
                                1. / 1.16
                            },
                        );
                        update(h);
                    }
                }
            }
            WM_EXITSIZEMOVE if h == self.main => self.monitor = Screen::cursor(),
            _ => return Ok(None),
        }
        Ok(zero)
    }
    unsafe fn fail(&mut self, msg: String) {
        if self.selecting() || self.editor.is_none() || !IsWindowVisible(self.main).as_bool() {
            self.cancel();
        } else {
            self.timer();
        }
        if msg != "Cancelled" {
            message(&msg);
        }
    }
}

unsafe extern "system" fn window_proc(hwnd: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    // The edit control requests colors while it is being created, when
    // the parent may already have the session borrowed.
    if msg == WM_CTLCOLOREDIT {
        let dc = HDC(wp.0 as _);
        let color = COLORREF(0x00402a30);
        SetTextColor(dc, COLORREF(0x00fffaff));
        SetBkColor(dc, color);
        SetDCBrushColor(dc, color);
        return LRESULT(GetStockObject(DC_BRUSH).0 as _);
    }
    if msg == WM_ERASEBKGND {
        return LRESULT(1);
    }
    if msg == WM_PAINT {
        let mut paint = PAINTSTRUCT::default();
        let dc = BeginPaint(hwnd, &mut paint);
        let render = access(|s| s.paint(hwnd, dc));
        let _ = EndPaint(hwnd, &paint);
        if let Some(Err(msg)) = render {
            access(|s| s.fail(msg));
        }
        return LRESULT(0);
    }
    if msg == WM_GETMINMAXINFO && lp.0 != 0 {
        if access(|s| s.main == hwnd).unwrap_or(false) {
            let info = &mut *(lp.0 as *mut MINMAXINFO);
            let dpi = GetDpiForWindow(hwnd).max(96) as f32 / 96.;
            let sc = Screen::cursor();
            info.ptMinTrackSize = POINT {
                x: ((860. * dpi) as i32).min(sc.work.w),
                y: ((482. * dpi) as i32).min(sc.work.h),
            };
            return LRESULT(0);
        }
    }
    if let Some(out) = access(|s| s.event(hwnd, msg, wp, lp)) {
        match out {
            Ok(Some(result)) => return result,
            Err(msg) => {
                access(|s| s.fail(msg));
                return LRESULT(0);
            }
            _ => {}
        }
    }
    DefWindowProcW(hwnd, msg, wp, lp)
}
#[test]
fn nested_repaint_fills_annotation_field() {
    STATE.with(|state| {
        let _busy = state.borrow_mut();
        crate::paint::check_edit_padding(window_proc, 28, COLORREF(0x00402a30));
    });
}
unsafe fn register() -> Reply {
    let handle = instance()?;
    let icon = LoadIconW(Some(handle), PCWSTR(1 as _)).unwrap_or_default();
    for class in [link::APP, OVERLAY, HUD] {
        let wc = WNDCLASSEXW {
            cbSize: size_of::<WNDCLASSEXW>() as _,
            lpfnWndProc: Some(window_proc),
            hInstance: handle,
            hIcon: icon,
            hIconSm: icon,
            hCursor: LoadCursorW(None, IDC_ARROW).unwrap_or_default(),
            style: CS_HREDRAW | CS_VREDRAW,
            lpszClassName: class,
            ..Default::default()
        };
        if RegisterClassExW(&wc) == 0 {
            return Err("Could not register the capture windows.".into());
        }
    }
    Ok(())
}
unsafe fn run() -> Reply {
    let arg = std::env::args_os().nth(1);
    let action = match arg.as_deref().and_then(|a| a.to_str()) {
        Some("--capture") => Command::Screenshot,
        Some("--gif") => Command::Gif,
        Some("--edit") => Command::Edit,
        _ => Command::Video,
    };
    if let Ok(app) = FindWindowW(link::APP, PCWSTR::null()) {
        let mut pid = 0;
        GetWindowThreadProcessId(app, Some(&mut pid));
        if pid != 0 {
            let _ = AllowSetForegroundWindow(pid);
        }
        PostMessageW(Some(app), link::COMMAND, WPARAM(action as _), LPARAM(0))
            .map_err(|e| e.to_string())?;
        return Ok(());
    }
    register()?;
    let session = Session::create()?;
    STATE.with(|s| *s.borrow_mut() = Some(session));
    access(|s| {
        s.start(match action {
            Command::Screenshot => Mode::Screenshot,
            Command::Gif => Mode::Gif,
            _ => Mode::Video,
        })
    });
    let mut msg = MSG::default();
    while GetMessageW(&mut msg, None, 0, 0).0 > 0 {
        if msg.message == WM_KEYDOWN {
            if msg.wParam.0 == VK_RETURN.0 as usize && msg.lParam.0 & (1 << 30) != 0 {
                continue;
            }
            let handled = access(|s| s.key(msg.hwnd, VIRTUAL_KEY(msg.wParam.0 as u16)));
            match handled {
                Some(Ok(true)) => continue,
                Some(Err(err)) => {
                    access(|s| s.fail(err));
                    continue;
                }
                _ => {}
            }
        }
        let _ = TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    STATE.with(|s| s.borrow_mut().take());
    Ok(())
}
pub fn launch() {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let ready = CoInitializeEx(None, COINIT_APARTMENTTHREADED).is_ok();
        if let Err(e) = run() {
            message(&e);
        }
        if ready {
            CoUninitialize();
        }
    }
}
