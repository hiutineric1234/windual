//! One Rust process owns the selector, GIF controls, original pixels and editor.
//! The desktop receives only a display-sized copy, via a bounded local message.
use crate::{
    document::{self, Document, Signal},
    editor::Editor,
    library::wide,
    link::{self, Command},
    output::{self, Payload},
    paint::Canvas,
    screen::{Area, Image, Screen},
    ui::{Action, Phase, Ui},
};
use std::{
    cell::RefCell,
    mem::size_of,
    sync::mpsc::{self, Receiver, Sender, TryRecvError},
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
    ui: Ui,
    anchor: Option<(i32, i32)>,
    selection: Option<Area>,
}
struct Recording {
    window: Popup,
    ui: Ui,
    source: Area,
    scale: f32,
    show_cursor: bool,
    countdown: Option<Instant>,
    started: Option<Instant>,
    result: Option<Receiver<Reply<Vec<gif::Frame<'static>>>>>,
    control: Option<Sender<Signal>>,
}
impl Recording {
    fn phase(&self) -> Phase {
        if let Some(start) = self.started {
            return if self.control.is_some() {
                Phase::Live(start.elapsed().as_millis() as u64)
            } else {
                Phase::Finishing
            };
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
    monitor: Screen,
    was_visible: bool,
    send_at: Option<Instant>,
    preparing: Option<Instant>,
    video: bool,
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
            monitor: screen,
            was_visible: false,
            send_at: None,
            preparing: None,
            video: false,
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
        pic.status = status;
        send_preview(self.main, pic)
    }
    unsafe fn edit(&mut self) {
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
        if self.editor.as_ref().is_none_or(|e| !e.unsaved()) {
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
    unsafe fn start(&mut self, video: bool) {
        if let Some(rec) = self.recorder.as_ref() {
            let _ = SetForegroundWindow(rec.window.0);
            return;
        }
        if !self.pickers.is_empty() || self.preparing.is_some() {
            self.video = video;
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
        self.video = video;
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
            let scale = screen.scale.min(screen.bounds.w as f32 / 492.);
            self.pickers.push(Picker {
                window,
                screen,
                image,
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
        if !self.video {
            let image = self.pickers[i].image.crop(r);
            self.pickers.clear();
            let id = self.next_id();
            self.finish(Document::still(id, image))?;
        } else {
            self.pickers.clear();
            let s = self.monitor;
            let source = r.move_by(s.bounds.x, s.bounds.y);
            let scale = s.scale.min(s.work.w as f32 / 454.);
            let bounds = source.controls(
                s.work,
                (448. * scale).round() as i32,
                (66. * scale).round() as i32,
            );
            let window = Popup::new(HUD, w!("Windual Capture · GIF recorder"), bounds)?;
            let exclude = SetWindowDisplayAffinity(window.0, WDA_EXCLUDEFROMCAPTURE).is_ok();
            if !exclude && source.bottom() > bounds.y && bounds.bottom() > source.y {
                return Err("Leave space above or below the recording for its controls.".into());
            }
            window.show(bounds);
            let _ = SetForegroundWindow(window.0);
            self.recorder = Some(Recording {
                window,
                scale,
                ui: Ui::default(),
                source,
                show_cursor: true,
                countdown: None,
                started: None,
                result: None,
                control: None,
            });
            self.timer();
        }
        Ok(())
    }
    unsafe fn finish(&mut self, doc: Document) -> Reply {
        self.editor = Some(Editor::new(doc)?);
        self.recorder = None;
        self.pickers.clear();
        self.preparing = None;
        self.send_at = None;
        self.thumb = None;
        self.release_display_surface();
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
    unsafe fn begin_output(&mut self, save: bool, single: bool) {
        if self.output.is_some() {
            return;
        }
        self.end_text(true);
        let Some(e) = &mut self.editor else { return };
        e.play(false);
        let path = if save {
            match output::choose(self.main, e.doc.video() && !single) {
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
        let save = matches!(&result, Ok(Payload::Saved));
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
            e.notify(if save {
                "Saved"
            } else if self.save_frame {
                "Frame copied"
            } else if e.doc.video() {
                "GIF copied as a file"
            } else {
                "Image copied. Paste with Ctrl + V."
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
                let cursor = r.show_cursor;
                r.countdown = None;
                r.started = Some(now);
                r.result = Some(result);
                r.control = Some(tx);
                std::thread::spawn(move || {
                    let _ = done.send(document::record(area, cursor, rx));
                });
            }
            update(r.window.0);
            if let Some(rx) = &r.result {
                match rx.try_recv() {
                    Ok(result) => {
                        let frames = result?;
                        let id = self.next_id();
                        self.finish(Document::clip(id, frames)?)?;
                    }
                    Err(TryRecvError::Disconnected) => {
                        return Err("The recorder stopped unexpectedly.".into())
                    }
                    Err(TryRecvError::Empty) => {}
                }
            }
        }
        if let Some(rx) = &self.output {
            match rx.try_recv() {
                Ok(result) => self.complete_output(result),
                Err(TryRecvError::Disconnected) => {
                    self.complete_output(Err("Could not prepare the image.".into()))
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
        if id == 0 && matches!(cmd, Command::Copy | Command::Save | Command::Dismiss) {
            return;
        }
        if id != 0 && !self.editor.as_ref().is_some_and(|e| e.doc.id == id) {
            return;
        }
        if self.selecting() && !matches!(cmd, Command::Screenshot | Command::Gif) {
            return;
        }
        match cmd {
            Command::Screenshot => self.start(false),
            Command::Gif => self.start(true),
            Command::Edit => self.edit(),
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
            Action::Mode(v) => {
                self.video = v;
                for view in &self.pickers {
                    update(view.window.0);
                }
            }
            Action::Full => {
                if let Some(i) = self.pickers.iter().position(|v| v.window.0 == h) {
                    self.select(i, self.pickers[i].screen.bounds.local())?;
                }
            }
            Action::Cancel => self.cancel(),
            Action::Record | Action::Pointer | Action::Stop => {
                if let Some(rec) = self.recorder.as_mut() {
                    match a {
                        Action::Record if matches!(rec.phase(), Phase::Ready) => {
                            rec.countdown = Some(Instant::now() + Duration::from_secs(2))
                        }
                        Action::Pointer if matches!(rec.phase(), Phase::Ready) => {
                            rec.show_cursor = !rec.show_cursor
                        }
                        Action::Stop => {
                            if let Some(tx) = rec.control.take() {
                                let _ = tx.send(Signal::Finish);
                            }
                        }
                        _ => {}
                    }
                    update(rec.window.0);
                }
            }
            Action::New(gif) => self.start(gif),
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
            if !p.image(
                crate::paint::rect(0., 0., w, h),
                pick.image.w,
                pick.image.h,
                &pick.image.pixels,
            ) {
                let _ = p.finish();
                return Err("Could not display the capture surface.".into());
            }
            pick.ui
                .selection(p, w, h, self.lower, self.video, pick.selection, scale);
        } else if let Some(rec) = self.recorder.as_mut().filter(|r| r.window.0 == h) {
            begin(p, rec.scale)?;
            rec.ui
                .recording(p, rec.source.gif_size(), rec.show_cursor, rec.phase());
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
            let result = e.draw(p, size.w as f32 / scale, size.h as f32 / scale);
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
                VK_RETURN => {
                    if let Some(r) = self.recorder.as_ref() {
                        match r.phase() {
                            Phase::Ready => self.act(h, Action::Record)?,
                            Phase::Live(_) => self.act(h, Action::Stop)?,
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
                VK_TAB | VK_S | VK_G => self.act(
                    h,
                    Action::Mode(if key == VK_TAB {
                        !self.video
                    } else {
                        key == VK_G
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
            VK_S if ctrl => Action::Save,
            VK_C if ctrl => Action::Copy,
            VK_N if ctrl => Action::New(shift),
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
        if self.selecting() || self.editor.is_none() {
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
        Some("--gif") => Command::Gif,
        Some("--edit") => Command::Edit,
        _ => Command::Screenshot,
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
    access(|s| s.start(action == Command::Gif));
    let mut msg = MSG::default();
    while GetMessageW(&mut msg, None, 0, 0).0 > 0 {
        if msg.message == WM_KEYDOWN {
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
