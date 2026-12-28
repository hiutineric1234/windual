//! Each widget belongs to Luma and is created as a real child of the desktop
//! folder view. The library window is separate and can be completely hidden.
//! No wallpaper changes, Explorer restarts, global input hooks or key presses.
use super::*;
use crate::{
    displays::{self, Display},
    library::Key,
    view::draw_widget_surface,
    widgets::{Bounds, Interaction, Part, Targets, Widget, BAR},
};
use windows::Win32::System::Threading::GetCurrentProcessId;

const CLASS_WIDGET: PCWSTR = w!("Luma.Desktop.Widget.2");

/// Look up only the desktop folder view belonging to the live shell.
/// Do not force a WorkerW into existence or alter any Explorer window styles.
unsafe fn desktop_view() -> Option<HWND> {
    let shell = GetShellWindow();
    if shell.is_invalid() {
        return None;
    }
    let mut pid = 0;
    GetWindowThreadProcessId(shell, Some(&mut pid));
    let find = |parent: HWND| {
        let mut owner = 0;
        GetWindowThreadProcessId(parent, Some(&mut owner));
        if owner != pid {
            return None;
        }
        let h = FindWindowExW(Some(parent), None, w!("SHELLDLL_DefView"), PCWSTR::null()).ok()?;
        GetWindowThreadProcessId(h, Some(&mut owner));
        (owner == pid && IsWindowVisible(h).as_bool()).then_some(h)
    };
    if let Some(h) = find(shell) {
        return Some(h);
    }
    let mut next = None;
    for _ in 0..128 {
        let worker = FindWindowExW(None, next, w!("WorkerW"), PCWSTR::null()).ok()?;
        if let Some(h) = find(worker) {
            return Some(h);
        }
        next = Some(worker);
    }
    None
}
fn bounds(r: RECT) -> Bounds {
    [r.left, r.top, r.right - r.left, r.bottom - r.top]
}
fn center(r: Bounds) -> POINT {
    POINT {
        x: r[0].saturating_add(r[2] / 2),
        y: r[1].saturating_add(r[3] / 2),
    }
}
fn same_window(h: HWND) -> bool {
    unsafe {
        if !IsWindow(Some(h)).as_bool() {
            return false;
        }
        let mut pid = 0;
        GetWindowThreadProcessId(h, Some(&mut pid));
        let mut cls = [0u16; 96];
        let len = GetClassNameW(h, &mut cls);
        pid == GetCurrentProcessId() && len > 0 && &cls[..len as usize] == CLASS_WIDGET.as_wide()
    }
}
unsafe fn anchor(host: HWND, r: Bounds) -> POINT {
    let mut p = POINT { x: r[0], y: r[1] };
    let _ = ScreenToClient(host, &mut p);
    p
}

struct Node {
    hwnd: HWND,
    id: Widget,
    rect: Bounds,
    dpi: f32,
    preview_room: i32,
    layout: Targets,
    ui: Interaction,
    tile: crate::surface::Tile,
}
impl Drop for Node {
    fn drop(&mut self) {
        unsafe {
            if same_window(self.hwnd) {
                let _ = DestroyWindow(self.hwnd);
            }
        }
    }
}
impl Node {
    unsafe fn new(
        host: HWND,
        id: Widget,
        r: Bounds,
        dpi: f32,
        tile: crate::surface::Tile,
    ) -> Result<Self> {
        let xy = anchor(host, r);
        let hwnd = CreateWindowExW(
            WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_NOPARENTNOTIFY | WS_EX_TOOLWINDOW,
            CLASS_WIDGET,
            w!("Windual widget"),
            WS_CHILD | WS_CLIPSIBLINGS,
            xy.x,
            xy.y,
            r[2],
            r[3],
            Some(host),
            None,
            Some(HINSTANCE(GetModuleHandleW(None)?.0)),
            None,
        )?;
        if id.group().is_some() {
            DragAcceptFiles(hwnd, true);
        }
        Ok(Self {
            hwnd,
            id,
            rect: r,
            dpi,
            preview_room: r[3],
            layout: Targets::default(),
            ui: Interaction::default(),
            tile,
        })
    }
    fn height(&self, s: &State) -> i32 {
        if s.book.widget(self.id).is_some_and(|p| p.collapsed) {
            (BAR * self.dpi).round() as i32
        } else if self.id == Widget::Capture && s.preview.is_some() {
            self.rect[3].max(self.preview_room.min((self.dpi * 344.).round() as i32))
        } else {
            self.rect[3]
        }
    }
    fn request_tile(&mut self, s: &State) {
        let mut r = self.rect;
        r[3] = self.height(s);
        self.tile.request(s, r, self.dpi);
    }
    fn paint(&mut self, c: &mut Canvas, s: &State) -> Result<()> {
        let w = self.rect[2];
        let h = self.height(s);
        self.request_tile(s);
        c.begin(w, h, self.dpi * 96.)?;
        self.layout = draw_widget_surface(
            c,
            s,
            self.id,
            w as f32 / self.dpi,
            h as f32 / self.dpi,
            self.ui,
            self.tile.image(),
        );
        self.ui.row = self.ui.row.min(self.layout.max_row);
        c.finish()?;
        c.present_widget(self.hwnd)
    }
    unsafe fn position(&self, host: HWND, raise: bool) -> Result<()> {
        let pt = anchor(host, self.rect);
        let flags = SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOSENDCHANGING | SWP_SHOWWINDOW;
        SetWindowPos(
            self.hwnd,
            Some(HWND_TOP),
            pt.x,
            pt.y,
            0,
            0,
            if raise { flags } else { flags | SWP_NOZORDER },
        )
    }
    fn hit(&self, pt: POINT) -> Part {
        self.layout
            .hit(pt.x as f32 / self.dpi, pt.y as f32 / self.dpi)
    }
    unsafe fn uncovered(&self) -> bool {
        if !IsWindowVisible(self.hwnd).as_bool() {
            return false;
        }
        for (u, v) in [
            (0.5, 0.48),
            (0.12, 0.35),
            (0.87, 0.33),
            (0.5, 0.13),
            (0.27, 0.88),
            (0.78, 0.84),
        ] {
            let p = POINT {
                x: self.rect[0] + (self.rect[2] as f32 * u) as i32,
                y: self.rect[1] + (self.rect[3] as f32 * v) as i32,
            };
            if WindowFromPoint(p) == self.hwnd {
                return true;
            }
        }
        false
    }
}

#[derive(Clone, Copy)]
struct Gesture {
    source: HWND,
    part: Part,
    start: POINT,
    initial: Bounds,
    dpi: f32,
    moved: bool,
}
pub(super) struct Desktop {
    pub(super) pipeline: std::rc::Rc<crate::surface::Pipeline>,
    host: HWND,
    nodes: Vec<Node>,
    gesture: Option<Gesture>,
    dirty: bool,
    restore: bool,
}
impl Desktop {
    pub(super) unsafe fn new(main: HWND) -> Result<Self> {
        let class = WNDCLASSEXW {
            cbSize: size_of::<WNDCLASSEXW>() as u32,
            style: CS_DBLCLKS,
            lpfnWndProc: Some(widget_proc),
            hInstance: HINSTANCE(GetModuleHandleW(None)?.0),
            hCursor: LoadCursorW(None, IDC_ARROW)?,
            lpszClassName: CLASS_WIDGET,
            ..Default::default()
        };
        if RegisterClassExW(&class) == 0 {
            return Err(windows::core::Error::from_thread());
        }
        Ok(Self {
            pipeline: crate::surface::Pipeline::new(main),
            host: HWND::default(),
            nodes: vec![],
            gesture: None,
            dirty: true,
            restore: false,
        })
    }
    pub(super) fn active(&self) -> bool {
        !self.nodes.is_empty()
    }
    pub(super) fn invalidate(&mut self) {
        self.dirty = true;
    }
    pub(super) fn close(&mut self) {
        if !self.nodes.is_empty() {
            self.pipeline.reset();
        }
        self.gesture = None;
        self.nodes.clear();
        self.host = HWND::default();
    }
    pub(super) fn accept_tiles(&mut self, s: &State, c: &mut Canvas) {
        for n in &mut self.nodes {
            if n.tile.accept(c) && n.paint(c, s).is_err() {
                self.dirty = true;
            }
        }
    }
    pub(super) unsafe fn check(&mut self, s: &mut State, c: &mut Canvas, force: bool) {
        let mut ids = s.book.visible_widgets();
        if ids.is_empty() {
            self.close();
            s.desktop_ok = true;
            return;
        }
        let Some(host) = desktop_view() else {
            self.close();
            self.restore = true;
            s.desktop_ok = false;
            return;
        };
        let switched = self.host != host;
        if switched {
            self.close();
            self.host = host;
        }
        let lost = self
            .nodes
            .iter()
            .any(|n| !same_window(n.hwnd) || GetParent(n.hwnd).ok() != Some(host));
        if lost {
            self.close();
            self.host = host;
        }
        if !force
            && !self.dirty
            && !switched
            && !lost
            && !self.restore
            && self.nodes.len() == ids.len()
        {
            return;
        }
        if self.gesture.is_some() {
            self.dirty = true;
            return;
        }
        self.dirty = false;
        self.restore = false;
        let origin = bounds(desk(&s.book));
        let screens = Display::all();
        let home = MonitorFromPoint(center(origin), MONITOR_DEFAULTTONEAREST);
        let Some(main) = screens
            .iter()
            .find(|d| d.handle == home)
            .copied()
            .or_else(|| screens.first().copied())
        else {
            self.restore = true;
            s.desktop_ok = false;
            return;
        };
        // Reserve existing rectangles first. Newly added panels use free space.
        ids.sort_by_key(|&id| s.book.widget(id).is_none_or(|p| p.bounds.is_none()));
        let mut save = false;
        self.nodes.retain(|n| ids.contains(&n.id));
        let mut allocated = Vec::new();
        let mut plans = Vec::new();
        for id in ids.iter().copied() {
            let Some(place) = s.book.widget(id).copied() else {
                continue;
            };
            let at = place
                .bounds
                .map(|b| MonitorFromPoint(center(b), MONITOR_DEFAULTTONULL))
                .unwrap_or_default();
            let screen = displays::choose(&screens, place.screen, at, main);
            let area = screen.work;
            let scale = screen.frame.scale();
            let mut r = match (place.bounds, place.screen) {
                (Some(saved), Some(frame)) => frame.project(saved, screen.frame),
                (Some(saved), None) if !at.is_invalid() => saved,
                _ => id.home(area, origin, scale),
            };
            r = id.constrain(r, area, scale);
            r = crate::widgets::free_slot(r, area, &allocated);
            allocated.push(r);
            plans.push((id, place, at, screen, r, scale));
        }
        for screen in &screens {
            let indexes: Vec<_> = plans
                .iter()
                .enumerate()
                .filter_map(|(i, p)| (p.3.handle == screen.handle).then_some(i))
                .collect();
            let requested: Vec<_> = indexes.iter().map(|&i| (plans[i].0, plans[i].4)).collect();
            if let Some((dpi, rectangles)) =
                crate::widgets::fit_crowded(screen.work, screen.frame.scale(), &requested)
            {
                for (i, rect) in indexes.into_iter().zip(rectangles) {
                    plans[i].4 = rect;
                    plans[i].5 = dpi;
                }
            }
        }
        for ((id, place, at, screen, r, scale), preferred) in plans.into_iter().zip(allocated) {
            let node = match self.nodes.iter_mut().find(|n| n.id == id) {
                Some(n) => n,
                None => {
                    let Ok(new) = Node::new(host, id, r, scale, self.pipeline.tile()) else {
                        self.restore = true;
                        continue;
                    };
                    self.nodes.push(new);
                    self.nodes.last_mut().unwrap()
                }
            };
            node.rect = r;
            node.dpi = scale;
            let _ = SetWindowTextW(
                node.hwnd,
                PCWSTR(wide(&format!("Windual · {}", id.title(&s.book))).as_ptr()),
            );
            if node.paint(c, s).is_err() || node.position(host, true).is_err() {
                self.restore = true;
                continue;
            }
            let legacy = place.screen.is_none() && !at.is_invalid();
            let identified = place.screen.is_some_and(|f| {
                f.key == 0 && f.origin == screen.frame.origin && screen.frame.key != 0
            });
            if place.bounds.is_none() || legacy || identified {
                if let Some(v) = s.book.widget_mut(id) {
                    if place.bounds.is_none() {
                        v.bounds = Some(preferred);
                    }
                    v.screen = if identified {
                        place.screen.map(|old| displays::Frame {
                            key: screen.frame.key,
                            ..old
                        })
                    } else {
                        Some(screen.frame)
                    };
                    save = true;
                }
            }
        }
        if save && s.book.save(&s.target).is_err() {
            s.notice("Could not save the desktop layout.")
        }
        s.desktop_ok = self.nodes.len() == ids.len() && !self.restore;
        if s.preview.is_some() {
            self.redraw_one(Widget::Capture, c, s);
        }
    }
    pub(super) unsafe fn shown(&self, s: &State, id: Widget) -> bool {
        self.nodes
            .iter()
            .any(|n| n.id == id && s.book.widget(id).is_some_and(|v| !v.collapsed) && n.uncovered())
    }
    pub(super) unsafe fn visible_meter(&self, s: &State) -> bool {
        self.nodes.iter().any(|n| {
            !matches!(
                n.id,
                Widget::Group(_) | Widget::Capture | Widget::Notifications | Widget::Clipboard
            ) && s.book.widget(n.id).is_some_and(|v| !v.collapsed)
                && n.uncovered()
        })
    }
    pub(super) unsafe fn refresh(&mut self, s: &State, c: &mut Canvas) {
        for n in &mut self.nodes {
            if !matches!(
                n.id,
                Widget::Group(_) | Widget::Capture | Widget::Notifications | Widget::Clipboard
            ) && s.book.widget(n.id).is_some_and(|p| !p.collapsed)
                && n.uncovered()
            {
                if n.paint(c, s).is_err() {
                    self.dirty = true;
                }
            }
        }
    }
    pub(super) fn redraw_one(&mut self, id: Widget, c: &mut Canvas, s: &State) {
        if let Some(i) = self.nodes.iter().position(|n| n.id == id) {
            if id == Widget::Capture {
                let [x, y, w, _] = self.nodes[i].rect;
                let bottom = unsafe {
                    work(MonitorFromWindow(
                        self.nodes[i].hwnd,
                        MONITOR_DEFAULTTONEAREST,
                    ))
                    .0
                    .bottom
                };
                let gap = (self.nodes[i].dpi * 14.).round() as i32;
                let edge = self
                    .nodes
                    .iter()
                    .filter(|n| {
                        n.id != id
                            && n.rect[1] > y
                            && n.rect[0] < x + w
                            && n.rect[0] + n.rect[2] > x
                    })
                    .map(|n| n.rect[1] - gap)
                    .min()
                    .unwrap_or(bottom)
                    .min(bottom);
                self.nodes[i].preview_room = edge - y;
            }
            self.repaint(i, c, s);
        }
    }
    fn index(&self, h: HWND) -> Option<usize> {
        self.nodes.iter().position(|n| n.hwnd == h)
    }
    fn repaint(&mut self, i: usize, c: &mut Canvas, s: &State) {
        if self.nodes[i].paint(c, s).is_err() {
            self.dirty = true;
        }
    }
    unsafe fn cursor(&self, hwnd: HWND, s: &State) -> PCWSTR {
        let Some(i) = self.index(hwnd) else {
            return IDC_ARROW;
        };
        match self.nodes[i].ui.hover {
            Some(Part::Title) if !s.book.layout_locked => IDC_SIZEALL,
            Some(Part::Resize) => IDC_SIZENWSE,
            Some(
                Part::Shortcut(_)
                | Part::Manage
                | Part::Activity
                | Part::Frequent(_)
                | Part::Add
                | Part::Media(_)
                | Part::Screenshot
                | Part::RecordGif
                | Part::RecordVideo
                | Part::Photo(_)
                | Part::NoticeApps
                | Part::Clip(_)
                | Part::ClearNotices,
            ) => IDC_HAND,
            _ => IDC_ARROW,
        }
    }

    unsafe fn input(
        &mut self,
        hwnd: HWND,
        msg: u32,
        wp: WPARAM,
        lp: LPARAM,
        c: &mut Canvas,
        s: &mut State,
    ) -> Option<Hit> {
        let i = self.index(hwnd)?;
        let id = self.nodes[i].id;
        let local = point(lp);
        let mut screen = local;
        let _ = ClientToScreen(hwnd, &mut screen);
        let part = self.nodes[i].hit(local);
        match msg {
            WM_MOUSEMOVE => {
                let _ = TrackMouseEvent(&mut TRACKMOUSEEVENT {
                    cbSize: size_of::<TRACKMOUSEEVENT>() as u32,
                    dwFlags: TME_LEAVE,
                    hwndTrack: hwnd,
                    ..Default::default()
                });
                if let Some(mut g) = self.gesture.filter(|g| g.source == hwnd) {
                    let dx = screen.x - g.start.x;
                    let dy = screen.y - g.start.y;
                    g.moved |= dx.abs() + dy.abs() > 5;
                    self.gesture = Some(g);
                    if !g.moved {
                        return None;
                    }
                    if matches!(g.part, Part::Title | Part::Resize) && !s.book.layout_locked {
                        let mut r = g.initial;
                        let resize = g.part == Part::Resize;
                        if resize {
                            r[2] += dx;
                            r[3] += dy;
                        }
                        let monitor = MonitorFromPoint(
                            if resize { center(g.initial) } else { screen },
                            MONITOR_DEFAULTTONEAREST,
                        );
                        let (workarea, native) = work(monitor);
                        // Stay at the compact scale while dragging on the same
                        // display. Crossing a display boundary restores native DPI.
                        let scale = if monitor
                            == MonitorFromPoint(center(g.initial), MONITOR_DEFAULTTONEAREST)
                        {
                            g.dpi
                        } else {
                            native
                        };
                        if !resize {
                            r = displays::drag(
                                g.initial,
                                [g.start.x, g.start.y],
                                [screen.x, screen.y],
                                g.dpi,
                                scale,
                            );
                        } else {
                            r[2] = r[2].min(workarea.right - r[0]);
                            r[3] = r[3].min(workarea.bottom - r[1]);
                        }
                        let mut rect = id.constrain(r, bounds(workarea), scale);
                        if resize {
                            let others: Vec<_> = self
                                .nodes
                                .iter()
                                .filter(|n| n.hwnd != hwnd)
                                .map(|n| n.rect)
                                .collect();
                            rect = crate::widgets::settle(
                                rect,
                                g.initial,
                                bounds(workarea),
                                &others,
                                true,
                                scale,
                            );
                        }
                        let node = &mut self.nodes[i];
                        node.rect = rect;
                        if resize || node.dpi != scale {
                            node.dpi = scale;
                            if node.paint(c, s).is_err() {
                                self.dirty = true;
                            }
                        } else {
                            node.request_tile(s);
                        }
                        let _ = node.position(self.host, true);
                    } else if let Part::Shortcut(_) = g.part {
                        let dest = WindowFromPoint(screen);
                        for node in &mut self.nodes {
                            let receiving = node.hwnd == dest && node.id.group().is_some();
                            if node.ui.receiving != receiving {
                                node.ui.receiving = receiving;
                                let _ = node.paint(c, s);
                            }
                        }
                    }
                } else if self.nodes[i].ui.hover != Some(part) {
                    self.nodes[i].ui.hover = Some(part);
                    self.repaint(i, c, s);
                    let hit = self.nodes[i].hit(local);
                    if part != hit {
                        self.nodes[i].ui.hover = Some(hit);
                        self.repaint(i, c, s);
                    }
                    let _ = SetCursor(LoadCursorW(None, self.cursor(hwnd, s)).ok());
                }
            }
            WM_MOUSELEAVE => {
                self.nodes[i].ui.hover = None;
                self.repaint(i, c, s);
            }
            WM_LBUTTONDOWN => {
                let _ = self.nodes[i].position(self.host, true);
                self.gesture = Some(Gesture {
                    source: hwnd,
                    part,
                    start: screen,
                    initial: self.nodes[i].rect,
                    dpi: self.nodes[i].dpi,
                    moved: false,
                });
                self.nodes[i].ui.pressed = Some(part);
                self.repaint(i, c, s);
                SetCapture(hwnd);
            }
            WM_LBUTTONDBLCLK if part == Part::Title => {
                if let Some(cfg) = s.book.widget_mut(id) {
                    cfg.collapsed = !cfg.collapsed;
                }
                if s.book.save(&s.target).is_err() {
                    if let Some(cfg) = s.book.widget_mut(id) {
                        cfg.collapsed = !cfg.collapsed;
                    }
                    s.notice("Could not save widget size.");
                }
                self.repaint(i, c, s);
                let _ = self.nodes[i].position(self.host, true);
            }
            WM_LBUTTONUP => {
                let g = self.gesture.take().filter(|g| g.source == hwnd)?;
                let _ = ReleaseCapture();
                self.nodes[i].ui.pressed = None;
                for node in &mut self.nodes {
                    if node.ui.receiving {
                        node.ui.receiving = false;
                        let _ = node.paint(c, s);
                    }
                }
                if g.moved {
                    match g.part {
                        Part::Title | Part::Resize if !s.book.layout_locked => {
                            let request = self.nodes[i].rect;
                            let neighbors: Vec<_> = self
                                .nodes
                                .iter()
                                .filter(|n| n.hwnd != hwnd)
                                .map(|n| n.rect)
                                .collect();
                            let (area, _) =
                                work(MonitorFromPoint(center(request), MONITOR_DEFAULTTONEAREST));
                            let scale = self.nodes[i].dpi;
                            let r = crate::widgets::settle(
                                request,
                                g.initial,
                                bounds(area),
                                &neighbors,
                                g.part == Part::Resize,
                                scale,
                            );
                            let original = s.book.widget(id).copied();
                            let display = Display::read(MonitorFromPoint(
                                center(r),
                                MONITOR_DEFAULTTONEAREST,
                            ));
                            self.nodes[i].rect = r;
                            if r == g.initial {
                                // A rejected drag must never overwrite an absent monitor's placement.
                                self.nodes[i].dpi = g.dpi;
                                let _ = self.nodes[i].paint(c, s);
                                let _ = self.nodes[i].position(self.host, true);
                                return None;
                            }
                            let _ = self.nodes[i].position(self.host, true);
                            if let Some(cfg) = s.book.widget_mut(id) {
                                cfg.bounds = Some(r);
                                cfg.screen = display.map(|d| d.frame);
                            }
                            if s.book.save(&s.target).is_err() {
                                if let (Some(cfg), Some(old)) = (s.book.widget_mut(id), original) {
                                    *cfg = old;
                                }
                                self.nodes[i].rect = g.initial;
                                self.nodes[i].dpi = g.dpi;
                                let _ = self.nodes[i].position(self.host, true);
                                s.notice("Could not save widget position.");
                            }
                        }
                        Part::Shortcut(k) if s.panel == Panel::None => {
                            if let Some(to) = self.index(WindowFromPoint(screen)) {
                                if let Some(group) = self.nodes[to].id.group() {
                                    if group != k.0 {
                                        s.change_group(k, group);
                                    } else if let Part::Shortcut(target) = part {
                                        s.reorder(k, target.1);
                                    }
                                    self.invalidate();
                                }
                            }
                        }
                        _ => {}
                    }
                }
                if g.moved && matches!(g.part, Part::Resize | Part::Title) && s.preview.is_some() {
                    // The extra preview space isn't a saved part of the widget.
                    // Reclamp it against the new monitor and neighbouring panels.
                    self.redraw_one(Widget::Capture, c, s);
                }
                self.repaint(i, c, s);
                if !g.moved && part == g.part {
                    return match part {
                        Part::Add => id.group().map(Hit::Add),
                        Part::Shortcut(k) => Some(Hit::Open(k)),
                        Part::Manage => {
                            s.widget_tab = id.section();
                            Some(Hit::Go(Page::Desktop))
                        }
                        Part::NoticeApps => Some(Hit::Go(Page::Notifications)),
                        Part::Clip(action) => {
                            if s.clips.act(action) {
                                self.nodes[i].ui.row = 0;
                            }
                            self.repaint(i, c, s);
                            None
                        }
                        Part::ClearNotices => {
                            s.notices.clear();
                            self.nodes[i].ui.row = 0;
                            self.repaint(i, c, s);
                            None
                        }
                        Part::Screenshot | Part::RecordGif | Part::RecordVideo | Part::Photo(_) => {
                            use crate::capture_link::Command;
                            let (action, key) = match part {
                                Part::Photo(action) => {
                                    (action, s.preview.as_ref().map_or(0, |p| p.id))
                                }
                                Part::RecordGif => (Command::Gif, 0),
                                Part::RecordVideo => (Command::Video, 0),
                                _ => (Command::Screenshot, 0),
                            };
                            if let Err(error) = crate::shell::capture(action, key) {
                                if key != 0 {
                                    s.preview = None;
                                    self.repaint(i, c, s);
                                }
                                s.notice(&error);
                                return Some(Hit::Go(Page::Desktop));
                            }
                            None
                        }
                        Part::Media(command) => {
                            if !s.music.refresh(command)
                                && crate::shell::open_bar("--music").is_err()
                            {
                                s.notice("Could not open the Windual music controls.");
                                return Some(Hit::Go(Page::Desktop));
                            }
                            self.repaint(i, c, s);
                            None
                        }
                        Part::Frequent(key) => Some(Hit::SwitchApp(key)),
                        Part::Activity => Some(Hit::Go(match id {
                            Widget::TopApps => Page::TopApps,
                            Widget::Frequent => Page::Frequent,
                            _ => Page::Monitor,
                        })),
                        _ => None,
                    };
                }
            }
            WM_CAPTURECHANGED => {
                if let Some(g) = self.gesture.take() {
                    if let Some(src) = self.index(g.source) {
                        self.nodes[src].rect = g.initial;
                        self.nodes[src].dpi = g.dpi;
                    }
                    for n in &mut self.nodes {
                        n.ui.pressed = None;
                        n.ui.receiving = false;
                    }
                    self.invalidate();
                }
            }
            WM_RBUTTONUP => {
                return match part {
                    Part::Shortcut(k) => Some(Hit::Edit(k)),
                    Part::Title if id.group().is_some() => id.group().map(Hit::EditGroup),
                    _ => {
                        s.widget_tab = id.section();
                        Some(Hit::Go(Page::Desktop))
                    }
                }
            }
            WM_MOUSEWHEEL => {
                let node = &mut self.nodes[i];
                let dir = ((wp.0 >> 16) as i16).signum() as i32;
                node.ui.row =
                    (node.ui.row as i32 - dir).clamp(0, node.layout.max_row as i32) as usize;
                node.ui.hover = None;
                self.repaint(i, c, s);
            }
            _ => {}
        }
        None
    }
}

unsafe fn widget_action(main: HWND, hit: Hit) {
    let editor_busy = access(|w| w.s.panel != Panel::None).unwrap_or(true);
    if editor_busy {
        let _ = PostMessageW(Some(main), WM_WAKE, WPARAM(0), LPARAM(0));
        return;
    }
    let script_or_editor = access(|w| {
        if matches!(hit, Hit::SwitchApp(_)) {
            false
        } else if let Hit::Open(k) = hit {
            w.s.book
                .get(k)
                .is_some_and(|v| v.kind == library::Kind::Script)
        } else {
            true
        }
    })
    .unwrap_or(true);
    if script_or_editor {
        SendMessageW(main, WM_WAKE, None, None);
    }
    if let Hit::Add(group) | Hit::EditGroup(group) | Hit::Edit(Key(group, _)) = hit {
        send(main, Hit::Go(Page::Group(group)));
    }
    send(main, hit);
    if !script_or_editor && access(|w| w.s.panel != Panel::None) == Some(true) {
        SendMessageW(main, WM_WAKE, None, None);
    }
}

unsafe extern "system" fn widget_proc(hwnd: HWND, msg: u32, wp: WPARAM, lp: LPARAM) -> LRESULT {
    let zero = LRESULT(0);
    match msg {
        WM_ERASEBKGND => return LRESULT(1),
        WM_NCHITTEST => return LRESULT(HTCLIENT as isize),
        WM_MOUSEACTIVATE => return LRESULT(MA_NOACTIVATE as isize),
        WM_SETCURSOR => {
            let cursor = access(|w| w.desktop.cursor(hwnd, &w.s)).unwrap_or(IDC_ARROW);
            let _ = SetCursor(LoadCursorW(None, cursor).ok());
            return LRESULT(1);
        }
        WM_CONTEXTMENU => return zero,
        WM_DROPFILES => {
            let (_, paths) = read_drop(HDROP(wp.0 as _));
            access(|w| {
                if let Some(g) = w
                    .desktop
                    .index(hwnd)
                    .and_then(|i| w.desktop.nodes[i].id.group())
                {
                    w.s.drop_files(g, paths);
                    w.sync_desktop();
                    if IsWindowVisible(w.hwnd).as_bool() {
                        redraw(w.hwnd);
                    }
                }
            });
            return zero;
        }
        WM_MOUSEMOVE | WM_MOUSELEAVE | WM_LBUTTONDOWN | WM_LBUTTONUP | WM_RBUTTONUP
        | WM_LBUTTONDBLCLK | WM_MOUSEWHEEL | WM_CAPTURECHANGED => {
            let (main, action) = access(|w| {
                let hit = w.desktop.input(hwnd, msg, wp, lp, &mut w.canvas, &mut w.s);
                if w.desktop.dirty && w.desktop.gesture.is_none() {
                    w.sync_desktop();
                    if IsWindowVisible(w.hwnd).as_bool() {
                        redraw(w.hwnd);
                    }
                }
                (w.hwnd, hit)
            })
            .unwrap_or_default();
            if let Some(act) = action {
                widget_action(main, act);
            }
            return zero;
        }
        _ => {}
    }
    DefWindowProcW(hwnd, msg, wp, lp)
}
