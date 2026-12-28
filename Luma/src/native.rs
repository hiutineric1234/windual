use crate::{
    library::{self, wide, Library},
    paint::Canvas,
    shell,
    state::{Hit, Page, Panel, Request, State},
    view::{edit_color, render_launcher, Layout},
};
use std::{cell::RefCell, mem::size_of, path::PathBuf, time::Instant};
use windows::{
    core::{w, Result, PCWSTR},
    Win32::{
        Foundation::*,
        Graphics::Gdi::*,
        System::{
            LibraryLoader::GetModuleHandleW,
            RemoteDesktop::{
                WTSRegisterSessionNotification, WTSUnRegisterSessionNotification,
                NOTIFY_FOR_THIS_SESSION,
            },
        },
        UI::{
            Controls::{SetWindowTheme, EM_SETLIMITTEXT, EM_SETSEL, WM_MOUSELEAVE},
            HiDpi::*,
            Input::KeyboardAndMouse::*,
            Shell::{DragAcceptFiles, DragFinish, DragQueryFileW, DragQueryPoint, HDROP},
            WindowsAndMessaging::*,
        },
    },
};

#[path = "widget_shell.rs"]
mod widget_shell;
use widget_shell::Desktop;

#[cfg(not(debug_assertions))]
const CLASS: PCWSTR = w!("Luma.Desktop.Launcher.1");
#[cfg(debug_assertions)]
const CLASS: PCWSTR = w!("Luma.Desktop.Launcher.Debug.2");
const WM_WAKE: u32 = WM_APP + 37;
const TICK: usize = 17;
const RELOCATE: usize = 18;
thread_local! {
    static WINDOW:RefCell<Option<App>>=const{RefCell::new(None)};
}
fn access<R>(f: impl FnOnce(&mut App) -> R) -> Option<R> {
    WINDOW.with(|slot| slot.try_borrow_mut().ok()?.as_mut().map(f))
}
fn colorref(rgb: u32) -> COLORREF {
    COLORREF(((rgb >> 16) & 255) | (rgb & 0xff00) | ((rgb & 255) << 16))
}
#[test]
fn nested_repaint_fills_search_and_form_fields() {
    WINDOW.with(|window| {
        let _busy = window.borrow_mut();
        for i in 0..3 {
            crate::paint::check_edit_padding(proc, 200 + i, colorref(edit_color(i)));
        }
    });
}
fn redraw(h: HWND) {
    unsafe {
        let _ = InvalidateRect(Some(h), None, false);
    }
}
fn read_text(h: HWND) -> String {
    unsafe {
        let mut t = vec![0u16; GetWindowTextLengthW(h).max(0) as usize + 1];
        let n = GetWindowTextW(h, &mut t);
        String::from_utf16_lossy(&t[..n.max(0) as usize])
    }
}
fn work(mon: HMONITOR) -> (RECT, f32) {
    unsafe {
        let mut info = MONITORINFO {
            cbSize: size_of::<MONITORINFO>() as u32,
            ..Default::default()
        };
        let _ = GetMonitorInfoW(mon, &mut info);
        let (mut x, mut y) = (96, 96);
        let _ = GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, &mut x, &mut y);
        (info.rcWork, (x as f32 / 96.).max(1.))
    }
}
fn desk(book: &Library) -> RECT {
    unsafe {
        let home = FindWindowW(PCWSTR::null(), w!("Hardware Bar"))
            .map(|bar| MonitorFromWindow(bar, MONITOR_DEFAULTTONEAREST))
            .unwrap_or_else(|_| {
                MonitorFromPoint(POINT { x: 1, y: -128 }, MONITOR_DEFAULTTONEAREST)
            });
        let saved = book.position;
        let preferred = saved
            .map(|a| {
                MonitorFromPoint(
                    POINT {
                        x: a[0].saturating_add(a[2] / 2),
                        y: a[1].saturating_add(a[3] / 2),
                    },
                    MONITOR_DEFAULTTONULL,
                )
            })
            .filter(|m| !m.is_invalid())
            .unwrap_or(home);
        let (area, scale) = work(preferred);
        let w = area.right - area.left;
        let h = area.bottom - area.top;
        let width = (1144. * scale).round() as i32;
        let height = (732. * scale).round() as i32;
        let default = [
            area.left + (w - width) / 2,
            area.top + (h - height) / 2,
            width,
            height,
        ];
        let [x, y, a, b] = saved
            .filter(|p| {
                p[0] < area.right
                    && p[1] < area.bottom
                    && p[0].saturating_add(p[2]) > area.left
                    && p[1].saturating_add(p[3]) > area.top
            })
            .unwrap_or(default);
        let dx = a.max((923. * scale) as i32).min(w);
        let dy = b.max((630. * scale) as i32).min(h);
        let left = x.clamp(area.left, area.right - dx);
        let top = y.clamp(area.top, area.bottom - dy);
        RECT {
            left,
            top,
            right: left + dx,
            bottom: top + dy,
        }
    }
}
fn point(l: LPARAM) -> POINT {
    POINT {
        x: l.0 as i16 as i32,
        y: (l.0 >> 16) as i16 as i32,
    }
}
fn local(h: HWND, l: LPARAM) -> POINT {
    unsafe {
        let mut xy = point(l);
        let _ = ScreenToClient(h, &mut xy);
        xy
    }
}
struct App {
    hwnd: HWND,
    desktop: Desktop,
    launcher: crate::surface::Launcher,
    s: State,
    canvas: Canvas,
    l: Layout,
    scale: f32,
    edit: [HWND; 3],
    font: HFONT,
    typing: Option<usize>,
    drag_start: (f32, f32),
    select_input: bool,
}
impl Drop for App {
    fn drop(&mut self) {
        unsafe {
            let _ = DeleteObject(self.font.into());
        }
    }
}
impl App {
    unsafe fn new(hwnd: HWND, mut s: State) -> Result<Self> {
        let canvas = Canvas::new()?;
        let mut edit = [HWND::default(); 3];
        for (i, e) in edit.iter_mut().enumerate() {
            *e = CreateWindowExW(
                WS_EX_LAYERED,
                w!("EDIT"),
                w!(""),
                WS_CHILD | WS_TABSTOP | WINDOW_STYLE(ES_AUTOHSCROLL as u32),
                0,
                0,
                10,
                10,
                Some(hwnd),
                Some(HMENU((200 + i) as _)),
                None,
                None,
            )?;
            // The rounded focus ring belongs to the surrounding Luma field.
            let _ = SetWindowTheme(*e, w!(""), w!(""));
            let _ = SetLayeredWindowAttributes(*e, COLORREF(0), 255, LWA_ALPHA);
            SendMessageW(*e, EM_SETLIMITTEXT, Some(WPARAM([180, 64, 4096][i])), None);
        }
        shell::theme(hwnd, &mut s);
        let desktop = Desktop::new(hwnd)?;
        let mut instance = Self {
            hwnd,
            launcher: crate::surface::Launcher::new(&desktop.pipeline),
            desktop,
            s,
            canvas,
            l: Layout::default(),
            scale: 1.,
            edit,
            font: HFONT::default(),
            typing: None,
            drag_start: (0., 0.),
            select_input: true,
        };
        instance.dpi();
        Ok(instance)
    }
    unsafe fn sync_desktop(&mut self) {
        self.desktop.check(&mut self.s, &mut self.canvas, true);
    }
    unsafe fn dpi(&mut self) {
        self.scale = GetDpiForWindow(self.hwnd).max(96) as f32 / 96.;
        let font = CreateFontW(
            -(15. * self.scale).round() as i32,
            0,
            0,
            0,
            400,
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
        for e in self.edit {
            SendMessageW(e, WM_SETFONT, Some(WPARAM(font.0 as _)), Some(LPARAM(1)));
        }
        if !self.font.is_invalid() {
            let _ = DeleteObject(self.font.into());
        }
        self.font = font;
    }
    unsafe fn persist_rect(&mut self) {
        if IsIconic(self.hwnd).as_bool() || IsZoomed(self.hwnd).as_bool() {
            return;
        }
        let mut r = RECT::default();
        if GetWindowRect(self.hwnd, &mut r).is_ok() {
            let next = [r.left, r.top, r.right - r.left, r.bottom - r.top];
            if self.s.book.position != Some(next) {
                self.s.book.position = Some(next);
                if self.s.book.save(&self.s.target).is_err() {
                    self.s.notice("Could not save the window position.");
                }
            }
        }
    }
    unsafe fn position_inputs(&mut self) {
        for (i, e) in self.edit.iter().copied().enumerate() {
            let mut visible = false;
            if let Some(r) = self.l.fields[i] {
                if !self.s.fields[i].is_empty() || self.s.focus == Some(i) {
                    let x = (r.x * self.scale).round() as i32;
                    let y = (r.y * self.scale).round() as i32;
                    let width = (r.w * self.scale).round() as i32;
                    let height = (r.h * self.scale).round() as i32;
                    let _ = SetWindowPos(
                        e,
                        None,
                        x,
                        y,
                        width,
                        height,
                        SWP_SHOWWINDOW | SWP_NOACTIVATE | SWP_NOZORDER,
                    );
                    visible = true;
                }
            }
            if !visible && IsWindowVisible(e).as_bool() {
                let _ = ShowWindow(e, SW_HIDE);
            }
            if read_text(e) != self.s.fields[i] {
                let _ = SetWindowTextW(e, PCWSTR(wide(&self.s.fields[i]).as_ptr()));
            }
        }
        if let Some(i) = self.typing.take() {
            if self.l.fields[i].is_some() {
                let _ = SetFocus(Some(self.edit[i]));
                let start = if self.select_input {
                    0
                } else {
                    self.s.fields[i].encode_utf16().count()
                };
                SendMessageW(
                    self.edit[i],
                    EM_SETSEL,
                    Some(WPARAM(start)),
                    Some(LPARAM(-1)),
                );
                self.select_input = true;
            }
        }
    }
    unsafe fn paint(&mut self, dc: HDC) {
        let mut bounds = RECT::default();
        let _ = GetClientRect(self.hwnd, &mut bounds);
        let (w, h) = (bounds.right, bounds.bottom);
        if w < 50 || h < 50 {
            return;
        }
        self.s.maxed = IsZoomed(self.hwnd).as_bool();
        if self.canvas.begin(w, h, 96. * self.scale).is_err() {
            return;
        }
        self.launcher.begin(&self.s, w, h, self.scale);
        let mut layout = render_launcher(
            &self.canvas,
            &self.s,
            w as f32 / self.scale,
            h as f32 / self.scale,
            Some(&self.launcher),
        );
        if self.s.scroll > layout.max_scroll + 0.1 {
            self.s.scroll = layout.max_scroll;
            let _ = self.canvas.finish();
            if self.canvas.begin(w, h, 96. * self.scale).is_err() {
                return;
            }
            self.launcher.begin(&self.s, w, h, self.scale);
            layout = render_launcher(
                &self.canvas,
                &self.s,
                w as f32 / self.scale,
                h as f32 / self.scale,
                Some(&self.launcher),
            );
        }
        if self.canvas.finish().is_err() {
            if let Ok(c) = Canvas::new() {
                self.canvas = c;
            }
            redraw(self.hwnd);
            return;
        }
        self.s.side = self.s.side.min(layout.max_side);
        self.l = layout;
        self.canvas.blit(dc);
        self.position_inputs();
    }
    fn hit(&self, x: i32, y: i32) -> Option<Hit> {
        self.l.hit(x as f32 / self.scale, y as f32 / self.scale)
    }
    fn scroll(&mut self, xy: POINT, n: f32) {
        if self.s.panel != Panel::None {
            return;
        }
        if xy.x as f32 / self.scale < 205. {
            self.s.side =
                (self.s.side as i32 - n.signum() as i32).clamp(0, self.l.max_side as i32) as usize;
        } else {
            self.s.scroll = (self.s.scroll - n * 82.).clamp(0., self.l.max_scroll);
        }
        self.s.hover = None;
        redraw(self.hwnd);
    }
    fn move_mouse(&mut self, xy: POINT) {
        let here = (xy.x as f32 / self.scale, xy.y as f32 / self.scale);
        self.s.pointer = here;
        let hit = self.hit(xy.x, xy.y);
        if let Some(Hit::Open(k)) = self.s.down {
            if (self.drag_start.0 - here.0).abs() + (self.drag_start.1 - here.1).abs() > 8. {
                self.s.dragging = Some(k);
            }
        }
        if self.s.hover != hit || self.s.dragging.is_some() {
            self.s.hover = hit;
            redraw(self.hwnd);
        }
    }
    fn release(&mut self, xy: POINT) -> Option<Hit> {
        let pressed = self.s.down.take();
        let hit = self.hit(xy.x, xy.y);
        if let Some(key) = self.s.dragging.take() {
            if let Some(g) = self
                .l
                .drop_at(xy.x as f32 / self.scale, xy.y as f32 / self.scale)
            {
                self.s.change_group(key, g);
                self.desktop.invalidate();
            }
            return None;
        }
        if hit == pressed {
            hit
        } else {
            None
        }
    }
    fn focus(&mut self, i: usize) {
        self.s.focus = Some(i);
        self.typing = Some(i);
        self.select_input = true;
        redraw(self.hwnd);
    }
    fn choose_result(&mut self, delta: i32) {
        if self.l.results.is_empty() {
            return;
        }
        self.s.active =
            (self.s.active as i32 + delta).clamp(0, self.l.results.len() as i32 - 1) as usize;
        let y = self.l.rows[self.s.active];
        if y < self.s.scroll {
            self.s.scroll = y
        } else if y + 65. > self.s.scroll + self.l.content.h {
            self.s.scroll = y + 65. - self.l.content.h;
        }
        redraw(self.hwnd);
    }
}

unsafe fn send(hwnd: HWND, action: Hit) {
    let request = access(|w| {
        let old = w.s.panel;
        let result = w.s.action(action);
        if old != w.s.panel || matches!(action, Hit::Go(_) | Hit::Save | Hit::Dismiss | Hit::Undo) {
            w.s.focus = None;
            w.typing = None;
        }
        if matches!(
            action,
            Hit::Glass(_) | Hit::ColorStyle(_) | Hit::Material(_)
        ) {
            shell::theme(hwnd, &mut w.s);
        }
        if action == Hit::Go(Page::Appearance) {
            w.s.startup = crate::startup::enabled();
        }
        if matches!(
            action,
            Hit::Pin
                | Hit::LockWidgets
                | Hit::ResetWidgets
                | Hit::SelectWidget(_)
                | Hit::SetWidget(_, _)
                | Hit::AppRows(_)
                | Hit::AppOrder(_)
                | Hit::TrackUsage
                | Hit::ToggleSource(_)
                | Hit::ToggleText
                | Hit::DisconnectWindows
                | Hit::UsageTime(_)
                | Hit::UsagePeriod(_)
                | Hit::ClearVisits
                | Hit::Save
                | Hit::Move(..)
                | Hit::GroupMove(..)
                | Hit::Glass(_)
                | Hit::ColorStyle(_)
                | Hit::Material(_)
                | Hit::Star(_)
                | Hit::Undo
        ) {
            w.sync_desktop();
            if matches!(
                action,
                Hit::Pin
                    | Hit::SelectWidget(crate::widgets::Widget::Capture)
                    | Hit::SetWidget(crate::widgets::Widget::Capture, _)
            ) {
                if !w.s.book.pinned || w.s.book.extra.capture.hidden {
                    w.s.preview = None;
                } else {
                    let _ = shell::capture(crate::capture_link::Command::Sync, 0);
                }
            }
        }
        if matches!(
            action,
            Hit::Glass(_) | Hit::ColorStyle(_) | Hit::Material(_) | Hit::AppRows(_)
        ) {
            let _ = crate::suite::tell_host(hwnd, crate::suite::encode(&w.s.book));
        }
        if !matches!(action, Hit::SetWidget(_, _))
            && w.s.focus.is_none()
            && IsWindowVisible(hwnd).as_bool()
        {
            let _ = SetFocus(Some(hwnd));
        }
        w.s.hover = None;
        result
    })
    .unwrap_or(Request::None);
    redraw(hwnd);
    match request {
        Request::Quit => {
            if action == Hit::Exit {
                if crate::suite::host().is_none()
                    || crate::suite::tell_host(hwnd, crate::suite::EXIT)
                {
                    let _ = DestroyWindow(hwnd);
                } else {
                    access(|w| w.s.notice("The toolbar is busy. Try Exit again."));
                }
            } else {
                let _ = PostMessageW(Some(hwnd), WM_CLOSE, WPARAM(0), LPARAM(0));
            }
        }
        Request::Minimize => {
            let _ = ShowWindow(hwnd, SW_MINIMIZE);
        }
        Request::Maximize => {
            let _ = ShowWindow(
                hwnd,
                if IsZoomed(hwnd).as_bool() {
                    SW_RESTORE
                } else {
                    SW_MAXIMIZE
                },
            );
        }
        Request::Input(i) => {
            access(|q| q.focus(i));
        }
        Request::QuickOpen(name) => {
            if !crate::app_feed::quick_open(hwnd, name) {
                access(|q| {
                    q.s.notice("Open Windual to use app search and quick launch.")
                });
                if !IsWindowVisible(hwnd).as_bool() {
                    let _ = PostMessageW(Some(hwnd), WM_WAKE, WPARAM(2), LPARAM(0));
                }
                redraw(hwnd);
            }
        }
        Request::Launch(link) => {
            if let Err(err) = shell::launch(hwnd, &link) {
                access(|q| q.s.error(err));
                if !IsWindowVisible(hwnd).as_bool() {
                    let _ = PostMessageW(Some(hwnd), WM_WAKE, WPARAM(0), LPARAM(0));
                }
                redraw(hwnd);
            }
        }
        Request::OpenTool(id) => {
            use crate::widgets::Widget;
            let result = match id {
                Widget::Capture => shell::capture(crate::capture_link::Command::Video, 0),
                Widget::Music => shell::open_bar("--music"),
                Widget::Clipboard => shell::open_bar("--clipboard"),
                _ => return,
            };
            if let Err(message) = result {
                access(|w| w.s.notice(&message));
                redraw(hwnd);
            }
        }
        Request::Colors => {
            if let Err(err) = shell::open_bar("--colors") {
                access(|w| w.s.notice(&err));
                redraw(hwnd);
            }
        }
        Request::Toolbar => {
            if let Err(err) = shell::open_toolbar() {
                access(|w| w.s.error(err));
                redraw(hwnd);
            }
        }
        Request::Settings(page) => {
            if let Err(err) = shell::settings(hwnd, page) {
                access(|q| q.s.error(err));
                redraw(hwnd);
            }
        }
        Request::Browse(kind) => {
            if let Ok(path) = shell::choose(hwnd, kind) {
                access(|q| {
                    if let Request::Input(n) = q.s.selected_path(path) {
                        q.focus(n)
                    }
                });
            }
            redraw(hwnd);
        }
        Request::None => {}
    }
}
unsafe fn key(hwnd: HWND, vk: u16, ctrl: bool, shift: bool) -> bool {
    let Some((page, mode, focus, has_query, selected)) = access(|q| {
        (
            q.s.page,
            q.s.panel,
            q.s.focus,
            !q.s.query().is_empty(),
            q.l.results.get(q.s.active).copied(),
        )
    }) else {
        return false;
    };
    let plain = mode == Panel::None;
    let action = match vk {
        0x4b | 0x46 if ctrl && plain => Hit::Search,
        0x4e if ctrl && plain => Hit::NewGroup,
        0x5a if ctrl && plain && focus.is_none() => Hit::Undo,
        0x1b if !plain => Hit::Dismiss,
        0x1b if has_query => Hit::Clear,
        0x1b => {
            access(|q| {
                q.s.focus = None;
                q.typing = None;
            });
            let _ = SetFocus(Some(hwnd));
            redraw(hwnd);
            return true;
        }
        0x0d if plain => {
            if let Some(h) = selected {
                h
            } else {
                return false;
            }
        }
        0x0d if mode != Panel::Add => Hit::Save,
        0x09 if plain => Hit::Search,
        0x09 if matches!(mode, Panel::Link(_, crate::library::Kind::Site)) => {
            Hit::Focus(if focus == Some(1) { 2 } else { 1 })
        }
        0x09 if matches!(mode, Panel::Group(_) | Panel::Link(..)) => Hit::Focus(1),
        0x26 | 0x28 if plain && (focus.is_none() || has_query) => {
            access(|q| q.choose_result(if vk == 0x26 { -1 } else { 1 }));
            return true;
        }
        0x2e if plain && focus.is_none() => {
            if let Some(Hit::Open(k)) = selected {
                send(hwnd, Hit::Edit(k));
                Hit::Delete
            } else {
                return false;
            }
        }
        0x71 if plain && focus.is_none() => {
            if let Some(Hit::Open(k)) = selected {
                Hit::Edit(k)
            } else if let Page::Group(g) = page {
                Hit::EditGroup(g)
            } else {
                return false;
            }
        }
        0x21 | 0x22 if plain => {
            access(|q| q.scroll(POINT { x: 4096, y: 300 }, if vk == 0x21 { 4. } else { -4. }));
            return true;
        }
        _ => {
            let _ = shift;
            return false;
        }
    };
    send(hwnd, action);
    true
}

unsafe fn read_drop(handle: HDROP) -> (POINT, Vec<PathBuf>) {
    let mut p = POINT::default();
    let _ = DragQueryPoint(handle, &mut p);
    let n = DragQueryFileW(handle, u32::MAX, None);
    let mut paths = Vec::new();
    for i in 0..n.min(200) {
        let len = DragQueryFileW(handle, i, None);
        let mut bytes = vec![0u16; len as usize + 1];
        let size = DragQueryFileW(handle, i, Some(&mut bytes));
        if size > 0 {
            paths.push(PathBuf::from(String::from_utf16_lossy(
                &bytes[..size as usize],
            )));
        }
    }
    DragFinish(handle);
    (p, paths)
}
unsafe fn drop_on(hwnd: HWND, handle: HDROP) {
    let (p, paths) = read_drop(handle);
    access(|w| {
        let g =
            w.l.drop_at(p.x as f32 / w.scale, p.y as f32 / w.scale)
                .unwrap_or(w.s.current());
        w.s.drop_files(g, paths);
        w.sync_desktop();
    });
    redraw(hwnd);
}
unsafe fn is_uncovered(hwnd: HWND) -> bool {
    if GetForegroundWindow() == hwnd {
        return true;
    }
    let mut bounds = RECT::default();
    if GetWindowRect(hwnd, &mut bounds).is_err() {
        return false;
    }
    for x in [0.5, 0.12, 0.86] {
        for y in [0.52, 0.07, 0.92] {
            let sample = POINT {
                x: bounds.left + ((bounds.right - bounds.left) as f32 * x) as i32,
                y: bounds.top + ((bounds.bottom - bounds.top) as f32 * y) as i32,
            };
            if GetAncestor(WindowFromPoint(sample), GA_ROOT) == hwnd {
                return true;
            }
        }
    }
    false
}
unsafe fn hit_test(hwnd: HWND, location: LPARAM) -> LRESULT {
    let pt = local(hwnd, location);
    let mut r = RECT::default();
    let _ = GetClientRect(hwnd, &mut r);
    let dpi = GetDpiForWindow(hwnd) as f32 / 96.;
    let edge = (6. * dpi).round() as i32;
    let dir = if !IsZoomed(hwnd).as_bool() {
        match (
            pt.x < edge,
            pt.x >= r.right - edge,
            pt.y < edge,
            pt.y >= r.bottom - edge,
        ) {
            (true, _, true, _) => HTTOPLEFT,
            (_, true, true, _) => HTTOPRIGHT,
            (true, _, _, true) => HTBOTTOMLEFT,
            (_, true, _, true) => HTBOTTOMRIGHT,
            (true, _, _, _) => HTLEFT,
            (_, true, _, _) => HTRIGHT,
            (_, _, true, _) => HTTOP,
            (_, _, _, true) => HTBOTTOM,
            _ => HTCLIENT,
        }
    } else {
        HTCLIENT
    };
    if dir != HTCLIENT {
        return LRESULT(dir as isize);
    }
    if (pt.y as f32) < 76. * dpi
        && access(|w| w.s.panel == Panel::None && w.hit(pt.x, pt.y).is_none()) == Some(true)
    {
        LRESULT(HTCAPTION as isize)
    } else {
        LRESULT(HTCLIENT as isize)
    }
}
unsafe extern "system" fn proc(hwnd: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let zero = LRESULT(0);
    match msg {
        WM_NCCALCSIZE => {
            if wp.0 != 0 && IsZoomed(hwnd).as_bool() {
                let param = &mut *(lp.0 as *mut NCCALCSIZE_PARAMS);
                let mon = MonitorFromRect(&param.rgrc[0], MONITOR_DEFAULTTONEAREST);
                param.rgrc[0] = work(mon).0;
            }
            return zero;
        }
        WM_NCHITTEST => return hit_test(hwnd, lp),
        WM_GETMINMAXINFO => {
            let info = &mut *(lp.0 as *mut MINMAXINFO);
            let scale = GetDpiForWindow(hwnd).max(96) as f32 / 96.;
            let (area, _) = work(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST));
            info.ptMinTrackSize = POINT {
                x: ((923. * scale) as i32).min(area.right - area.left),
                y: ((630. * scale) as i32).min(area.bottom - area.top),
            };
            return zero;
        }
        WM_ERASEBKGND => return LRESULT(1),
        WM_PAINT => {
            let mut ps = PAINTSTRUCT::default();
            let dc = BeginPaint(hwnd, &mut ps);
            access(|w| w.paint(dc));
            let _ = EndPaint(hwnd, &ps);
            return zero;
        }
        WM_PRINTCLIENT => {
            access(|w| w.paint(HDC(wp.0 as _)));
            return zero;
        }
        crate::suite::TO_DESKTOP => {
            use crate::{suite, widgets::Widget};
            let command = lp.0;
            if wp.0 == 0 || !suite::peer(HWND(wp.0 as _)) {
                return zero;
            }
            if command == crate::app_feed::READ_CLICK {
                if access(|w| !w.s.session_locked) != Some(true) {
                    crate::app_feed::clear_pending();
                    return zero;
                }
                return LRESULT(crate::app_feed::reply_click(hwnd, HWND(wp.0 as _)) as isize);
            }
            if command == crate::app_feed::SUGGEST {
                let names = access(|w| {
                    if w.s.book.extra.tracking && !w.s.session_locked {
                        w.s.frequency.suggestions()
                    } else {
                        Vec::new()
                    }
                })
                .unwrap_or_default();
                if let Some(mask) = crate::app_feed::send_suggestions(hwnd, HWND(wp.0 as _), &names)
                {
                    access(|w| w.s.frequency.set_available(&names, mask));
                }
                return LRESULT(1);
            }
            if matches!(command, crate::app_feed::START | crate::app_feed::STOP) {
                let subscriber = crate::app_feed::Subscriber::subscribe(hwnd, HWND(wp.0 as _));
                if let Some(client) = subscriber {
                    access(|w| {
                        w.s.live.toolbar = (command == crate::app_feed::START).then_some(client)
                    });
                    return LRESULT(1);
                }
                return zero;
            }
            if command == suite::QUERY {
                return LRESULT(access(|w| suite::visible(&w.s.book)).unwrap_or(0));
            }
            if command == suite::EXIT {
                if access(|w| w.s.panel == Panel::None) != Some(true) {
                    return LRESULT(2);
                }
                return LRESULT(DestroyWindow(hwnd).is_ok() as isize);
            }
            if let Some((glass, rows, style, material)) = suite::decode(command) {
                let accepted = access(|w| {
                    let optics_changed = w.desktop.pipeline.reload();
                    let old = (
                        w.s.book.glass,
                        w.s.book.extra.rows,
                        w.s.book.color_style,
                        w.s.book.material,
                    );
                    if old == (glass, rows, style, material) {
                        if optics_changed {
                            w.sync_desktop();
                        }
                        return true;
                    }
                    w.s.book.glass = glass;
                    w.s.book.color_style = style;
                    w.s.book.material = material;
                    w.s.book.extra.rows = rows;
                    if w.s.book.save(&w.s.target).is_err() {
                        (
                            w.s.book.glass,
                            w.s.book.extra.rows,
                            w.s.book.color_style,
                            w.s.book.material,
                        ) = old;
                        w.s.notice("Could not save shared appearance and app settings.");
                        return false;
                    }
                    if old.0 != glass || old.2 != style || old.3 != material || optics_changed {
                        shell::theme(hwnd, &mut w.s);
                        w.sync_desktop();
                    } else {
                        w.desktop.redraw_one(Widget::TopApps, &mut w.canvas, &w.s);
                    }
                    true
                })
                .unwrap_or(false);
                redraw(hwnd);
                return LRESULT(accepted as isize);
            }
            if let Some((id, show)) = suite::widget_command(command) {
                send(hwnd, Hit::SetWidget(id, show));
                return LRESULT(
                    access(|w| {
                        let set = w.s.book.widget(id).is_some_and(|p| p.hidden != show);
                        (set && (!show || w.s.book.pinned)) as isize
                    })
                    .unwrap_or(0),
                );
            }
            return zero;
        }
        WM_COPYDATA => {
            use crate::{capture_link as link, widgets::Widget};
            use windows::Win32::System::DataExchange::COPYDATASTRUCT;
            if lp.0 == 0 {
                return zero;
            }
            let info = &*(lp.0 as *const COPYDATASTRUCT);
            if info.dwData == crate::clips::TAG {
                if info.lpData.is_null() || info.cbData as usize > crate::clips::MAX_LEN {
                    return zero;
                }
                let bytes =
                    std::slice::from_raw_parts(info.lpData.cast::<u8>(), info.cbData as usize);
                return LRESULT(
                    access(|w| {
                        if !crate::clips::Board::wanted(&w.s)
                            || !w.s.clips.receive(HWND(wp.0 as _), bytes)
                        {
                            return 0;
                        }
                        w.desktop.redraw_one(Widget::Clipboard, &mut w.canvas, &w.s);
                        1
                    })
                    .unwrap_or(0),
                );
            }
            if link::peer(link::APP, link::CAPTURE) != Some(HWND(wp.0 as _))
                || info.dwData != link::TAG
                || info.lpData.is_null()
                || info.cbData as usize > link::MAX_LEN
            {
                return zero;
            }
            let bytes = std::slice::from_raw_parts(info.lpData.cast::<u8>(), info.cbData as usize);
            let Some(pic) = link::Preview::parse(bytes) else {
                return zero;
            };
            return LRESULT(
                access(|w| {
                    let cfg = &w.s.book.extra;
                    let can_show = w.s.desktop_ok
                        && w.s.book.pinned
                        && !cfg.capture.hidden
                        && !cfg.capture.collapsed;
                    let accepted = if pic.status == link::CLEAR {
                        if w.s.preview.as_ref().is_some_and(|old| old.id == pic.id) {
                            w.s.preview = None;
                        }
                        true
                    } else {
                        let note = match pic.status {
                            link::READY if pic.kind == link::Kind::CachedMovie => {
                                Some("Video ready. Choose Save as to keep it.")
                            }
                            link::READY if pic.kind == link::Kind::Movie => Some("Video saved"),
                            link::READY if pic.kind == link::Kind::Sticker => {
                                Some("WhatsApp sticker ready")
                            }
                            link::READY if pic.duration > 0 => Some("GIF recording ready"),
                            link::READY => Some("Screenshot ready"),
                            link::COPIED => Some("Copied to clipboard"),
                            link::SAVED => Some("Saved to file"),
                            _ => None,
                        };
                        if let Some(detail) = note {
                            w.s.notices
                                .push(&cfg.sources, crate::notices::CAPTURE, detail);
                            w.desktop
                                .redraw_one(Widget::Notifications, &mut w.canvas, &w.s);
                        }
                        if !cfg.capture.hidden && w.s.book.pinned {
                            w.s.preview = Some(pic);
                        }
                        can_show
                    };
                    w.desktop.redraw_one(Widget::Capture, &mut w.canvas, &w.s);
                    accepted as isize
                })
                .unwrap_or(0),
            );
        }
        crate::surface::READY => {
            access(|w| {
                w.desktop.accept_tiles(&w.s, &mut w.canvas);
                if w.launcher.accept(&w.canvas) {
                    redraw(hwnd);
                }
            });
            return zero;
        }
        n if n == WM_APP + 84 && wp.0 == 1 => {
            access(|w| {
                w.s.notices.push(
                    &w.s.book.extra.sources,
                    crate::notices::TIMER,
                    "Countdown finished",
                );
                w.desktop
                    .redraw_one(crate::widgets::Widget::Notifications, &mut w.canvas, &w.s);
            });
            return zero;
        }
        WM_WTSSESSION_CHANGE => {
            let event = wp.0 as u32;
            if matches!(
                event,
                WTS_SESSION_LOCK
                    | WTS_CONSOLE_DISCONNECT
                    | WTS_REMOTE_DISCONNECT
                    | WTS_SESSION_LOGOFF
                    | WTS_SESSION_UNLOCK
                    | WTS_CONSOLE_CONNECT
                    | WTS_REMOTE_CONNECT
            ) {
                access(|w| {
                    w.s.session_locked = matches!(
                        event,
                        WTS_SESSION_LOCK
                            | WTS_CONSOLE_DISCONNECT
                            | WTS_REMOTE_DISCONNECT
                            | WTS_SESSION_LOGOFF
                    );
                    if w.s.session_locked {
                        w.s.frequency.pause();
                    }
                    // Drop the preview immediately, even if the bar is busy.
                    // Unlock creates a fresh subscription with a new challenge.
                    w.s.clips = Default::default();
                    w.desktop
                        .redraw_one(crate::widgets::Widget::Clipboard, &mut w.canvas, &w.s);
                });
            }
            return zero;
        }
        WM_TIMER if wp.0 == TICK => {
            let visible =
                !IsIconic(hwnd).as_bool() && IsWindowVisible(hwnd).as_bool() && is_uncovered(hwnd);
            access(|w| {
                if w.s.reset_until.is_some_and(|t| t <= Instant::now()) {
                    w.s.reset_until = None;
                    if visible {
                        redraw(hwnd);
                    }
                }
                if w.s.book.extra.tracking && !w.s.session_locked {
                    w.s.frequency.poll();
                }
                if w.desktop.shown(&w.s, crate::widgets::Widget::Music) {
                    w.s.music.refresh(0);
                } else if w.s.music.connected {
                    w.s.music = Default::default();
                }
                let prior = w.s.desktop_ok;
                if visible && w.launcher.accept(&w.canvas) {
                    redraw(hwnd);
                }
                // A nested window notification can arrive while handling input.
                w.desktop.accept_tiles(&w.s, &mut w.canvas);
                w.desktop.check(&mut w.s, &mut w.canvas, false);
                if w.s.preview.is_some()
                    && (w.s.book.extra.capture.hidden
                        || crate::capture_link::peer(
                            crate::capture_link::APP,
                            crate::capture_link::CAPTURE,
                        )
                        .is_none())
                {
                    w.s.preview = None;
                    w.desktop
                        .redraw_one(crate::widgets::Widget::Capture, &mut w.canvas, &w.s);
                }
                let wanted = crate::clips::Board::wanted(&w.s);
                if w.s.clips.tick(hwnd, wanted) {
                    w.desktop
                        .redraw_one(crate::widgets::Widget::Clipboard, &mut w.canvas, &w.s);
                }
                let notices = crate::widgets::Widget::Notifications;
                let on_screen = w.desktop.shown(&w.s, notices);
                let updated = w.s.notices.tick(&w.s.book.extra.sources, on_screen);
                if updated
                    || (on_screen
                        && !w.s.notices.local.is_empty()
                        && windows::Win32::System::SystemInformation::GetLocalTime().wSecond % 15
                            == 0)
                {
                    w.desktop.redraw_one(notices, &mut w.canvas, &w.s);
                }
                let meters = w.desktop.visible_meter(&w.s);
                let graphs = visible
                    && w.s.panel == Panel::None
                    && matches!(
                        w.s.page,
                        Page::Home | Page::Monitor | Page::TopApps | Page::Frequent
                    )
                    && w.s.query().is_empty();
                if meters || graphs || w.s.live.toolbar.is_some_and(|client| client.current()) {
                    let demand = (graphs && w.s.page == Page::TopApps)
                        || w.desktop.shown(&w.s, crate::widgets::Widget::TopApps);
                    w.s.live.poll(demand);
                } else {
                    w.s.live.apps = None;
                }
                if meters {
                    w.desktop.refresh(&w.s, &mut w.canvas);
                }
                let stale =
                    w.s.toast
                        .as_ref()
                        .is_some_and(|(_, t)| *t <= Instant::now());
                if stale {
                    w.s.toast = None;
                }
                if visible
                    && (graphs
                        || stale
                        || (updated && w.s.page == Page::Notifications)
                        || prior != w.s.desktop_ok)
                {
                    redraw(hwnd);
                }
            });
            return zero;
        }
        WM_TIMER if wp.0 == RELOCATE => {
            access(|w| w.sync_desktop());
            let _ = KillTimer(Some(hwnd), RELOCATE);
            if !IsZoomed(hwnd).as_bool() && !IsIconic(hwnd).as_bool() {
                if let Some(r) = access(|w| desk(&w.s.book)) {
                    let mut current = RECT::default();
                    if GetWindowRect(hwnd, &mut current).is_ok() && r != current {
                        let _ = SetWindowPos(
                            hwnd,
                            None,
                            r.left,
                            r.top,
                            r.right - r.left,
                            r.bottom - r.top,
                            SWP_NOACTIVATE | SWP_NOZORDER,
                        );
                    }
                }
            }
            return zero;
        }
        WM_DISPLAYCHANGE => {
            access(|w| w.desktop.pipeline.reset());
            SetTimer(Some(hwnd), RELOCATE, 850, None);
        }
        WM_SETTINGCHANGE if wp.0 == SPI_SETWORKAREA.0 as usize => {
            SetTimer(Some(hwnd), RELOCATE, 450, None);
        }
        WM_EXITSIZEMOVE => {
            access(|w| w.persist_rect());
        }
        WM_DPICHANGED => {
            let r = &*(lp.0 as *const RECT);
            let _ = SetWindowPos(
                hwnd,
                None,
                r.left,
                r.top,
                r.right - r.left,
                r.bottom - r.top,
                SWP_NOACTIVATE | SWP_NOZORDER,
            );
            access(|w| w.dpi());
            redraw(hwnd);
            return zero;
        }
        WM_DWMCOLORIZATIONCOLORCHANGED | WM_THEMECHANGED | WM_SETTINGCHANGE => {
            access(|w| {
                shell::theme(hwnd, &mut w.s);
                if !w.s.glass()
                    || (msg == WM_SETTINGCHANGE && wp.0 == SPI_SETDESKWALLPAPER.0 as usize)
                {
                    w.desktop.pipeline.reset();
                }
                w.sync_desktop();
            });
            redraw(hwnd);
        }
        WM_SIZE => {
            redraw(hwnd);
        }
        WM_ACTIVATE if wp.0 & 0xffff != 0 => {
            access(|w| {
                if w.s.page == Page::Appearance {
                    w.s.startup = crate::startup::enabled();
                    redraw(hwnd);
                }
            });
        }
        WM_CLOSE => {
            if IsWindowVisible(hwnd).as_bool()
                && (access(|w| w.desktop.active() && w.s.desktop_ok) == Some(true)
                    || crate::suite::host().is_some())
            {
                access(|w| {
                    w.s.dismiss();
                    w.launcher.clear();
                    w.s.clear_search();
                    w.s.page = Page::Home;
                    w.s.group = 0;
                    w.s.toast = None;
                    w.s.down = None;
                    w.s.dragging = None;
                    w.typing = None;
                });
                let _ = ShowWindow(hwnd, SW_HIDE);
            } else {
                let _ = DestroyWindow(hwnd);
            }
            return zero;
        }
        WM_DESTROY => {
            let _ = WTSUnRegisterSessionNotification(hwnd);
            access(|w| w.s.frequency.save());
            access(|w| w.desktop.close());
            let _ = KillTimer(Some(hwnd), TICK);
            PostQuitMessage(0);
            return zero;
        }

        WM_COMMAND => {
            let id = wp.0 & 65535;
            let code = (wp.0 >> 16) as u32;
            if (200..=202).contains(&id) {
                let i = id - 200;
                access(|w| {
                    if code == EN_CHANGE {
                        w.s.fields[i] = read_text(w.edit[i]);
                        if i == 0 {
                            w.s.scroll = 0.;
                            w.s.active = 0;
                        }
                        w.s.error.clear();
                    } else if code == EN_SETFOCUS {
                        w.s.focus = Some(i);
                    } else if code == EN_KILLFOCUS && w.s.focus == Some(i) {
                        w.s.focus = None;
                    }
                    redraw(hwnd);
                });
                return zero;
            }
        }
        WM_CTLCOLOREDIT => {
            let dc = HDC(wp.0 as _);
            let i = usize::from(GetDlgCtrlID(HWND(lp.0 as _)) != 200);
            SetTextColor(dc, colorref(0xfffcfaff));
            // EDIT can ask for its background while position_inputs already
            // borrows App. Returning the stock brush directly also fills the
            // strip below the text on a reentrant paint or focus change.
            let bg = colorref(edit_color(i));
            SetBkColor(dc, bg);
            SetDCBrushColor(dc, bg);
            return LRESULT(GetStockObject(DC_BRUSH).0 as isize);
        }
        WM_LBUTTONDOWN | WM_LBUTTONDBLCLK => {
            let p = point(lp);
            SetCapture(hwnd);
            access(|w| {
                w.s.down = w.hit(p.x, p.y);
                w.drag_start = (p.x as f32 / w.scale, p.y as f32 / w.scale);
                if !matches!(w.s.down, Some(Hit::Search | Hit::Focus(_))) {
                    w.s.focus = None;
                    let _ = SetFocus(Some(hwnd));
                }
            });
            redraw(hwnd);
            return zero;
        }
        WM_LBUTTONUP => {
            let result = access(|w| w.release(point(lp))).flatten();
            let _ = ReleaseCapture();
            if let Some(action) = result {
                send(hwnd, action);
            } else {
                redraw(hwnd);
            }
            return zero;
        }
        WM_RBUTTONUP => {
            let p = point(lp);
            let h = access(|w| w.hit(p.x, p.y)).flatten();
            match h {
                Some(Hit::Open(k) | Hit::Star(k) | Hit::Edit(k)) => send(hwnd, Hit::Edit(k)),
                Some(Hit::Go(Page::Group(i))) => send(hwnd, Hit::EditGroup(i)),
                _ => {}
            }
            return zero;
        }
        WM_CAPTURECHANGED => {
            access(|w| {
                w.s.down = None;
                w.s.dragging = None;
            });
            redraw(hwnd);
        }
        WM_MOUSEMOVE => {
            let _ = TrackMouseEvent(&mut TRACKMOUSEEVENT {
                cbSize: size_of::<TRACKMOUSEEVENT>() as u32,
                dwFlags: TME_LEAVE,
                hwndTrack: hwnd,
                ..Default::default()
            });
            access(|w| w.move_mouse(point(lp)));
            return zero;
        }
        WM_MOUSELEAVE => {
            access(|w| {
                w.s.hover = None;
            });
            redraw(hwnd);
            return zero;
        }
        WM_MOUSEWHEEL => {
            access(|w| w.scroll(local(hwnd, lp), (wp.0 >> 16) as i16 as f32 / 120.));
            return zero;
        }
        WM_DROPFILES => {
            drop_on(hwnd, HDROP(wp.0 as _));
            return zero;
        }
        WM_SETCURSOR if (lp.0 & 65535) == HTCLIENT as isize => {
            let hand = access(|w| w.s.hover.is_some_and(|h| h != Hit::Empty)).unwrap_or(false);
            let _ = SetCursor(LoadCursorW(None, if hand { IDC_HAND } else { IDC_ARROW }).ok());
            return LRESULT(1);
        }
        WM_CHAR => {
            if let Some(c) = char::from_u32(wp.0 as u32).filter(|c| !c.is_control()) {
                access(|q| {
                    if q.s.panel == Panel::None && q.s.focus.is_none() {
                        q.s.fields[0].clear();
                        q.s.fields[0].push(c);
                        q.focus(0);
                        q.select_input = false;
                    }
                });
            }
            return zero;
        }
        WM_WAKE => {
            if matches!(wp.0, 1 | 2) && access(|w| w.s.panel == Panel::None) == Some(true) {
                send(
                    hwnd,
                    Hit::Go(if wp.0 == 2 {
                        Page::Frequent
                    } else {
                        Page::Desktop
                    }),
                );
            }
            let _ = ShowWindow(
                hwnd,
                if IsIconic(hwnd).as_bool() {
                    SW_RESTORE
                } else {
                    SW_SHOW
                },
            );
            let _ = SetWindowPos(
                hwnd,
                Some(HWND_TOP),
                0,
                0,
                0,
                0,
                SWP_NOSENDCHANGING | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW,
            );
            let _ = SetForegroundWindow(hwnd);
            redraw(hwnd);
            return zero;
        }
        _ => {}
    }
    DefWindowProcW(hwnd, msg, wp, lp)
}
// Serialize discovery and window creation. Two sign-in launches can otherwise
// both pass FindWindow while the installed-app catalog is still being loaded.
struct LaunchGuard(HANDLE);
impl LaunchGuard {
    fn lock() -> std::result::Result<Self, Box<dyn std::error::Error>> {
        use windows::Win32::System::Threading::{CreateMutexW, WaitForSingleObject};
        unsafe {
            let name = if cfg!(debug_assertions) {
                w!("Local\\Windual_Desktop_Load_Debug")
            } else {
                w!("Local\\Windual_Desktop_Load")
            };
            let handle = CreateMutexW(None, false, name)?;
            if matches!(
                WaitForSingleObject(handle, 10000),
                WAIT_OBJECT_0 | WAIT_ABANDONED
            ) {
                Ok(Self(handle))
            } else {
                let _ = CloseHandle(handle);
                Err("The desktop is still opening. Try again in a moment.".into())
            }
        }
    }
}
impl Drop for LaunchGuard {
    fn drop(&mut self) {
        unsafe {
            let _ = windows::Win32::System::Threading::ReleaseMutex(self.0);
            let _ = CloseHandle(self.0);
        }
    }
}

pub fn run() -> std::result::Result<(), Box<dyn std::error::Error>> {
    unsafe {
        let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        let launching = LaunchGuard::lock()?;
        let intent = std::env::args().nth(1);
        // Directly opening an old launcher shortcut restores the suite too.
        if !cfg!(debug_assertions)
            && matches!(intent.as_deref(), None | Some("--startup") | Some("--show"))
            && crate::suite::host().is_none()
        {
            let _ = shell::open_bar("--host-only");
        }
        if let Ok(existing) = FindWindowW(CLASS, PCWSTR::null()) {
            if !matches!(intent.as_deref(), Some("--startup") | Some("--desktop")) {
                let mut pid = 0;
                GetWindowThreadProcessId(existing, Some(&mut pid));
                if pid != 0 {
                    let _ = AllowSetForegroundWindow(pid);
                }
                let _ = PostMessageW(
                    Some(existing),
                    WM_WAKE,
                    WPARAM(match intent.as_deref() {
                        Some("--widgets") => 1,
                        Some("--frequent") => 2,
                        _ => 0,
                    }),
                    LPARAM(0),
                );
            }
            return Ok(());
        }
        let path = library::folder().join("library.json");
        #[cfg(debug_assertions)]
        let path = std::env::var_os("LUMA_TEST_FOLDER")
            .map(|p| PathBuf::from(p).join("test-library.json"))
            .unwrap_or(path);
        let catalog = library::installed();
        let book = Library::read(&path, &catalog)?;
        if !path.exists() {
            book.save(&path)?;
        }
        let r = desk(&book);
        let s = State::new(book, catalog, path);
        let instance = HINSTANCE(GetModuleHandleW(None)?.0);
        let icon = LoadIconW(Some(instance), PCWSTR(1 as _))
            .unwrap_or_else(|_| LoadIconW(None, IDI_APPLICATION).unwrap_or_default());
        let class = WNDCLASSEXW {
            cbSize: size_of::<WNDCLASSEXW>() as u32,
            style: CS_HREDRAW | CS_VREDRAW | CS_DBLCLKS,
            lpfnWndProc: Some(proc),
            hInstance: instance,
            hCursor: LoadCursorW(None, IDC_ARROW)?,
            hIcon: icon,
            hIconSm: icon,
            lpszClassName: CLASS,
            ..Default::default()
        };
        RegisterClassExW(&class);
        let hwnd = CreateWindowExW(
            WS_EX_APPWINDOW,
            CLASS,
            w!("Windual"),
            WS_POPUP
                | WS_THICKFRAME
                | WS_MINIMIZEBOX
                | WS_MAXIMIZEBOX
                | WS_SYSMENU
                | WS_CLIPCHILDREN,
            r.left,
            r.top,
            r.right - r.left,
            r.bottom - r.top,
            None,
            None,
            Some(instance),
            None,
        )?;
        let mut window = App::new(hwnd, s)?;
        if window.s.book.position.is_none() {
            window.persist_rect();
        }
        WINDOW.with(|slot| *slot.borrow_mut() = Some(window));
        drop(launching);
        let _ = WTSRegisterSessionNotification(hwnd, NOTIFY_FOR_THIS_SESSION);
        DragAcceptFiles(hwnd, true);
        let mounted = access(|w| {
            w.sync_desktop();
            w.desktop.active() && w.s.desktop_ok
        })
        .unwrap_or(false);
        SetTimer(Some(hwnd), TICK, 1000, None);
        if mounted
            && access(|w| !w.s.book.extra.capture.hidden && !w.s.book.extra.capture.collapsed)
                == Some(true)
        {
            // Reconnect to an existing in-memory capture after Luma restarts.
            let _ = shell::capture(crate::capture_link::Command::Sync, 0);
        }
        let quiet = matches!(intent.as_deref(), Some("--startup") | Some("--desktop"));
        if intent.as_deref() == Some("--frequent") {
            send(hwnd, Hit::Go(Page::Frequent));
        }
        if intent.as_deref() == Some("--widgets") {
            send(hwnd, Hit::Go(Page::Desktop));
        }
        if !quiet || (!mounted && crate::suite::host_path().is_none()) {
            let _ = ShowWindow(hwnd, SW_SHOW);
            let _ = SetWindowPos(
                hwnd,
                Some(HWND_TOP),
                0,
                0,
                0,
                0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW,
            );
            redraw(hwnd);
        }
        let mut msg = MSG::default();
        while GetMessageW(&mut msg, None, 0, 0).0 > 0 {
            if msg.message == WM_KEYDOWN
                && (msg.hwnd == hwnd || access(|w| w.edit.contains(&msg.hwnd)) == Some(true))
            {
                let ctrl = GetKeyState(VK_CONTROL.0 as i32) < 0;
                let shift = GetKeyState(VK_SHIFT.0 as i32) < 0;
                if key(hwnd, msg.wParam.0 as u16, ctrl, shift) {
                    continue;
                }
            }
            let _ = TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        WINDOW.with(|s| s.borrow_mut().take());
    }
    Ok(())
}
