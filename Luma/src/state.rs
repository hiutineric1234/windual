use crate::{library::*, paint::*, usage::Live};
use std::{
    path::PathBuf,
    time::{Duration, Instant},
};

#[derive(Debug, Copy, Clone, PartialEq, Eq)]
pub enum Page {
    Home,
    Starred,
    Group(usize),
    Monitor,
    TopApps,
    Frequent,
    Notifications,
    Appearance,
    Desktop,
}
#[derive(Debug, Copy, Clone, PartialEq, Eq)]
pub enum Panel {
    None,
    Add,
    Group(Option<usize>),
    Link(Option<Key>, Kind),
    RemoveGroup(usize),
    RemoveLink(Key),
    Run(Key),
}
#[derive(Debug, Copy, Clone, PartialEq, Eq)]
pub enum Hit {
    Pin,
    WidgetTab(crate::widgets::Section),
    OpenTool(crate::widgets::Widget),
    SelectWidget(crate::widgets::Widget),
    SetWidget(crate::widgets::Widget, bool),
    AppOrder(usize),
    AppRows(usize),
    TrackUsage,
    ToggleSource(usize),
    ToggleText,
    SelectedOnly,
    ConnectWindows,
    DisconnectWindows,
    ClearVisits,
    UsagePeriod(bool),
    UsageTime(bool),
    SwitchApp(u64),
    LockWidgets,
    ResetWidgets,
    Exit,
    Toolbar,
    Colors,
    Close,
    Min,
    Max,
    Search,
    Clear,
    NewGroup,
    Go(Page),
    EditGroup(usize),
    Add(usize),
    Layout(bool),
    Open(Key),
    Edit(Key),
    Star(Key),
    GoApp(usize),
    PinApp(usize),
    AddWeb,
    Browse(Kind),
    GroupStep(i32),
    Save,
    Dismiss,
    Hue(usize),
    Delete,
    Glass(bool),
    ColorStyle(usize),
    Material(usize),
    Startup,
    System(&'static str),
    Undo,
    PrevGroups,
    NextGroups,
    Move(Key, i32),
    GroupMove(usize, i32),
    Empty,
    Focus(usize),
}
#[derive(Debug, Clone)]
pub enum Request {
    None,
    Launch(Link),
    QuickOpen(String),
    Browse(Kind),
    Quit,
    Minimize,
    Maximize,
    Input(usize),
    Settings(&'static str),
    Toolbar,
    Colors,
    OpenTool(crate::widgets::Widget),
}
pub struct State {
    pub book: Library,
    pub catalog: Vec<Link>,
    pub live: Live,
    pub frequency: crate::frequent::History,
    pub music: crate::player::Track,
    pub preview: Option<crate::capture_link::Preview>,
    pub notices: crate::notices::Center,
    pub clips: crate::clips::Board,
    pub page: Page,
    pub widget_tab: crate::widgets::Section,
    pub reset_until: Option<Instant>,
    pub panel: Panel,
    pub group: usize,
    pub hue: usize,
    pub fields: [String; 3],
    pub error: String,
    pub toast: Option<(String, Instant)>,
    pub undo: Option<Library>,
    pub scroll: f32,
    pub side: usize,
    pub hover: Option<Hit>,
    pub down: Option<Hit>,
    pub active: usize,
    pub accent: Color,
    pub transparency: bool,
    pub maxed: bool,
    pub glass_ok: bool,
    pub startup: bool,
    pub desktop_ok: bool,
    pub session_locked: bool,
    pub target: PathBuf,
    pub focus: Option<usize>,
    pub dragging: Option<Key>,
    pub pointer: (f32, f32),
}
impl State {
    pub fn new(book: Library, catalog: Vec<Link>, path: PathBuf) -> Self {
        Self {
            book,
            catalog,
            live: Live::new(),
            frequency: crate::frequent::History::open(&path),
            music: Default::default(),
            preview: None,
            notices: Default::default(),
            clips: Default::default(),
            page: Page::Home,
            widget_tab: Default::default(),
            reset_until: None,
            panel: Panel::None,
            group: 0,
            hue: 0,
            fields: Default::default(),
            error: String::new(),
            toast: None,
            undo: None,
            scroll: 0.,
            side: 0,
            hover: None,
            down: None,
            active: 0,
            accent: 0xff680081,
            transparency: true,
            maxed: false,
            glass_ok: true,
            startup: false,
            desktop_ok: true,
            session_locked: false,
            target: path,
            focus: None,
            dragging: None,
            pointer: (0., 0.),
        }
    }
    pub fn query(&self) -> &str {
        self.fields[0].trim()
    }
    pub fn current(&self) -> usize {
        match self.page {
            Page::Group(n) => n,
            _ => 0,
        }
    }
    pub fn glass(&self) -> bool {
        self.book.glass && self.transparency && self.glass_ok
    }
    pub fn notice(&mut self, s: &str) {
        self.toast = Some((s.to_owned(), Instant::now() + Duration::from_secs(3)))
    }
    pub fn error(&mut self, text: String) {
        if self.panel == Panel::None {
            self.notice(&text)
        } else {
            self.error = text
        }
    }
    fn write(&mut self, before: Library, msg: &str) -> bool {
        if self.book.save(&self.target).is_err() {
            self.book = before;
            self.error("Couldn't save your library. Check the folder permissions.".into());
            return false;
        }
        self.notice(msg);
        self.undo = Some(before);
        true
    }
    pub fn clear_search(&mut self) {
        self.fields[0].clear();
        self.active = 0;
        self.scroll = 0.;
    }
    pub fn dismiss(&mut self) {
        self.panel = Panel::None;
        self.fields[1].clear();
        self.fields[2].clear();
        self.error.clear();
        self.hover = None;
        self.focus = None;
    }
    fn link_form(&mut self, k: Option<Key>, l: Link) -> Request {
        self.fields[1] = l.name;
        self.fields[2] = l.target;
        self.panel = Panel::Link(k, l.kind);
        self.error.clear();
        Request::Input(1)
    }
    pub fn selected_path(&mut self, p: PathBuf) -> Request {
        match Link::from_path(&p) {
            Ok(l) => self.link_form(None, l),
            Err(e) => {
                self.error(e);
                Request::None
            }
        }
    }
    pub fn change_group(&mut self, k: Key, g: usize) {
        let Some(l) = self.book.get(k).cloned() else {
            return;
        };
        if k.0 == g {
            return;
        }
        let old = self.book.clone();
        if let Err(e) = self.book.edit(k, g, l) {
            self.error(e);
            return;
        }
        let message = format!("Moved to {}", self.book.groups[g].name);
        self.write(old, &message);
    }
    pub fn reorder(&mut self, k: Key, index: usize) {
        if k.1 == index || self.book.get(k).is_none() || index >= self.book.groups[k.0].links.len()
        {
            return;
        }
        let prior = self.book.clone();
        let items = &mut self.book.groups[k.0].links;
        let item = items.remove(k.1);
        items.insert(index, item);
        self.write(prior, "Shortcut moved");
    }
    pub fn drop_files(&mut self, g: usize, paths: Vec<PathBuf>) {
        if self.panel != Panel::None {
            return;
        }
        let old = self.book.clone();
        let mut n = 0;
        let total = paths.len();
        for p in paths {
            if let Ok(l) = Link::from_path(&p) {
                if self.book.add(g, l).is_ok() {
                    n += 1
                }
            }
        }
        if n == 0 {
            self.notice("No new shortcuts to add.");
            return;
        }
        let msg = format!(
            "{n} added to {}{}",
            self.book.groups[g].name,
            if n < total {
                format!("  ·  {} skipped", total - n)
            } else {
                "".into()
            }
        );
        if self.write(old, &msg) {
            self.clear_search();
            self.page = Page::Group(g);
        }
    }
    fn commit(&mut self) -> Result<Request, String> {
        let before = self.book.clone();
        let mut page = None;
        let msg = match self.panel {
            Panel::Group(i) => {
                let number = self.book.name_group(i, &self.fields[1], self.hue)?;
                if i.is_none() {
                    page = Some(Page::Group(number));
                    self.side = number.saturating_sub(4);
                }
                if i.is_some() {
                    "Group updated"
                } else {
                    "Group created"
                }
            }
            Panel::Link(k, kind) => {
                let mut l = if kind == Kind::Site {
                    Link::site(&self.fields[1], &self.fields[2])?
                } else {
                    let name = self.fields[1].trim();
                    if name.is_empty() || name.chars().count() > 64 {
                        return Err("Enter a name of 1 to 64 characters.".into());
                    }
                    Link {
                        name: name.to_owned(),
                        target: self.fields[2].clone(),
                        kind,
                        star: false,
                    }
                };
                if let Some(key) = k {
                    l.star = self.book.get(key).is_some_and(|x| x.star);
                    self.book.edit(key, self.group, l)?;
                    if self.group != key.0 {
                        page = Some(Page::Group(self.group))
                    }
                    "Shortcut updated"
                } else {
                    self.book.add(self.group, l)?;
                    page = Some(Page::Group(self.group));
                    "Shortcut added"
                }
            }
            Panel::RemoveLink(k) => {
                self.book.groups[k.0].links.remove(k.1);
                "Shortcut removed"
            }
            Panel::RemoveGroup(g) => {
                if self.book.groups.len() == 1 {
                    return Err("Keep at least one group.".into());
                }
                self.book.groups.remove(g);
                page = Some(Page::Home);
                self.side = 0;
                "Group removed"
            }
            Panel::Run(k) => {
                let l = self.book.get(k).cloned().ok_or("Script unavailable.")?;
                self.dismiss();
                return Ok(Request::Launch(l));
            }
            _ => return Ok(Request::None),
        };
        if self.write(before, msg) {
            self.dismiss();
            if let Some(v) = page {
                self.page = v;
                self.clear_search();
            }
            self.group = self.current();
            self.active = 0;
        }
        Ok(Request::None)
    }
    pub fn action(&mut self, hit: Hit) -> Request {
        self.error.clear();
        match hit {
            Hit::UsagePeriod(today) => self.frequency.today = today,
            Hit::UsageTime(time) => self.frequency.by_time = time,
            Hit::SwitchApp(key) => {
                if self.session_locked {
                    return Request::None;
                }
                let Some((name, _)) = self
                    .frequency
                    .ranking()
                    .into_iter()
                    .find(|(n, _)| crate::frequent::identity(n) == key)
                else {
                    return Request::None;
                };
                if let Some(h) = self.frequency.active_window(&name) {
                    unsafe {
                        use windows::Win32::UI::WindowsAndMessaging::*;
                        if IsIconic(h).as_bool() {
                            let _ = ShowWindowAsync(h, SW_RESTORE);
                        }
                        if SetForegroundWindow(h).as_bool() {
                            return Request::None;
                        }
                    }
                }
                return Request::QuickOpen(name);
            }
            Hit::ClearVisits => {
                if self
                    .frequency
                    .confirm_until
                    .is_some_and(|t| t > Instant::now())
                {
                    self.frequency.clear();
                    self.notice(if self.frequency.error {
                        "Could not clear the local file."
                    } else {
                        "Usage history cleared"
                    });
                } else {
                    self.frequency.confirm_until = Some(Instant::now() + Duration::from_secs(5));
                }
            }
            Hit::WidgetTab(tab) => {
                self.widget_tab = tab;
                self.scroll = 0.;
                self.reset_until = None;
            }
            Hit::OpenTool(widget) => return Request::OpenTool(widget),
            Hit::AppOrder(_)
            | Hit::AppRows(_)
            | Hit::TrackUsage
            | Hit::Pin
            | Hit::SelectWidget(_)
            | Hit::SetWidget(_, _)
            | Hit::LockWidgets
            | Hit::ResetWidgets => {
                let before = self.book.clone();
                match hit {
                    Hit::AppOrder(n) => self.book.extra.order = n.min(2),
                    Hit::AppRows(n) => self.book.extra.rows = n,
                    Hit::TrackUsage => self.book.extra.tracking = !self.book.extra.tracking,
                    Hit::Pin => self.book.pinned = !self.book.pinned,
                    Hit::LockWidgets => self.book.layout_locked = !self.book.layout_locked,
                    Hit::ResetWidgets => {
                        if self.reset_until.is_none_or(|until| until <= Instant::now()) {
                            self.reset_until = Some(Instant::now() + Duration::from_secs(5));
                            return Request::None;
                        }
                        self.reset_until = None;
                        self.book.reset_widgets();
                    }
                    Hit::SelectWidget(id) => {
                        if let Some(place) = self.book.widget(id) {
                            self.book.set_visible(id, place.hidden);
                        }
                    }
                    Hit::SetWidget(id, visible) => self.book.set_visible(id, visible),
                    _ => {}
                }
                if self.book.save(&self.target).is_err() {
                    self.book = before;
                    self.notice("Could not save the widget settings.");
                } else if hit == Hit::TrackUsage {
                    if !self.book.extra.tracking {
                        self.frequency.pause();
                    }
                    self.notice(if self.book.extra.tracking {
                        "Counting visits on this PC"
                    } else {
                        "Usage counting paused"
                    });
                } else if hit == Hit::ResetWidgets {
                    self.notice("Desktop layout restored");
                }
            }
            Hit::Close | Hit::Exit => return Request::Quit,
            Hit::Min => return Request::Minimize,
            Hit::Max => return Request::Maximize,
            Hit::Search => return Request::Input(0),
            Hit::Focus(i) => return Request::Input(i),
            Hit::Clear => {
                self.clear_search();
                return Request::Input(0);
            }
            Hit::Go(p) => {
                self.dismiss();
                self.clear_search();
                self.page = p;
                self.reset_until = None;
                self.group = self.current();
                if p == Page::Notifications {
                    self.notices.open(&self.book.extra.sources);
                }
            }
            Hit::SelectedOnly => {
                self.scroll = 0.;
                self.notices.selected_only = !self.notices.selected_only;
            }
            Hit::ConnectWindows => self.notices.connect(),
            Hit::ToggleSource(_) | Hit::ToggleText | Hit::DisconnectWindows => {
                let old = self.book.extra.sources.clone();
                let cfg = &mut self.book.extra.sources;
                match hit {
                    Hit::ToggleSource(i) => {
                        if let Some(item) = self.notices.sources.get(i) {
                            if !item.id.starts_with("windual:")
                                && !self.notices.windows
                                && !cfg.allows(&item.id)
                            {
                                self.notice("Allow notification access first.");
                                return Request::None;
                            }
                            cfg.toggle(item.clone());
                        }
                    }
                    Hit::ToggleText => cfg.text = !cfg.text,
                    Hit::DisconnectWindows => {
                        cfg.selected.clear();
                        cfg.text = false;
                    }
                    _ => {}
                }
                if self.book.save(&self.target).is_err() {
                    self.book.extra.sources = old;
                    self.notice("Couldn't save notification settings.");
                } else {
                    self.undo = None;
                    self.notices.changed(&self.book.extra.sources);
                }
            }
            Hit::Layout(list) => {
                let prior = self.book.list;
                self.book.list = list;
                self.scroll = 0.;
                if self.book.save(&self.target).is_err() {
                    self.book.list = prior;
                    self.notice("Could not save the layout.")
                }
            }
            Hit::NewGroup => {
                self.hue = self.book.groups.len() % 6;
                self.fields[1].clear();
                self.panel = Panel::Group(None);
                return Request::Input(1);
            }
            Hit::EditGroup(i) => {
                self.hue = self.book.groups[i].hue;
                self.fields[1] = self.book.groups[i].name.clone();
                self.panel = Panel::Group(Some(i));
                return Request::Input(1);
            }
            Hit::Add(g) => {
                self.group = g;
                self.panel = Panel::Add;
            }
            Hit::Browse(kind) => return Request::Browse(kind),
            Hit::AddWeb => {
                return self.link_form(
                    None,
                    Link {
                        name: String::new(),
                        target: String::new(),
                        kind: Kind::Site,
                        star: false,
                    },
                )
            }
            Hit::Open(k) => {
                if let Some(l) = self.book.get(k) {
                    if l.kind == Kind::Script
                        || (l.kind != Kind::Site
                            && classify(std::path::Path::new(&l.target)) == Kind::Script)
                    {
                        self.panel = Panel::Run(k);
                    } else {
                        return Request::Launch(l.clone());
                    }
                }
            }
            Hit::GoApp(i) => {
                if let Some(l) = self.catalog.get(i) {
                    return Request::Launch(l.clone());
                }
            }
            Hit::PinApp(i) => {
                self.group = self.current();
                if let Some(l) = self.catalog.get(i).cloned() {
                    return self.link_form(None, l);
                }
            }
            Hit::Edit(k) => {
                if let Some(l) = self.book.get(k).cloned() {
                    self.group = k.0;
                    return self.link_form(Some(k), l);
                }
            }
            Hit::GroupStep(delta) => {
                let n = self.book.groups.len() as i32;
                self.group = (self.group as i32 + delta).rem_euclid(n) as usize;
            }
            Hit::Star(k) => {
                if self.book.get(k).is_some() {
                    let before = self.book.clone();
                    let l = &mut self.book.groups[k.0].links[k.1];
                    l.star = !l.star;
                    let text = if l.star {
                        "Added to Starred"
                    } else {
                        "Removed from Starred"
                    };
                    self.write(before, text);
                }
            }
            Hit::GroupMove(i, d) => {
                let j = (i as i32 + d) as usize;
                if i < self.book.groups.len() && j < self.book.groups.len() {
                    let old = self.book.clone();
                    self.book.groups.swap(i, j);
                    if self.write(old, "Group moved") {
                        self.page = Page::Home;
                        self.dismiss();
                        self.clear_search();
                    }
                }
            }
            Hit::Move(k, d) => {
                let j = (k.1 as i32 + d) as usize;
                if j < self.book.groups[k.0].links.len() {
                    let old = self.book.clone();
                    self.book.groups[k.0].links.swap(k.1, j);
                    if self.write(old, "Shortcut moved") {
                        self.dismiss();
                    }
                }
            }
            Hit::Hue(i) => self.hue = i,
            Hit::Delete => match self.panel {
                Panel::Group(Some(i)) => self.panel = Panel::RemoveGroup(i),
                Panel::Link(Some(k), _) => self.panel = Panel::RemoveLink(k),
                _ => {}
            },
            Hit::Save => match self.commit() {
                Ok(r) => return r,
                Err(e) => self.error(e),
            },
            Hit::Dismiss => self.dismiss(),
            Hit::System(uri) => return Request::Settings(uri),
            Hit::Toolbar => return Request::Toolbar,
            Hit::Colors => return Request::Colors,
            Hit::Startup => match crate::startup::set(!self.startup) {
                Ok(on) => {
                    self.startup = on;
                    self.notice(if on {
                        "Windual will restore the toolbar and widgets at sign-in."
                    } else {
                        "Start with Windows is off."
                    })
                }
                Err(_) => self.notice("Could not update the Startup shortcut."),
            },
            Hit::Glass(_) | Hit::ColorStyle(_) | Hit::Material(_) => {
                let prior = (self.book.glass, self.book.color_style, self.book.material);
                match hit {
                    Hit::Glass(value) => self.book.glass = value,
                    Hit::ColorStyle(i) if i < windual_glass::STYLE_COUNT => {
                        self.book.color_style = i;
                    }
                    Hit::Material(i) if i < windual_glass::MATERIALS.len() => {
                        self.book.glass = true;
                        self.book.material = i;
                    }
                    _ => return Request::None,
                }
                if self.book.save(&self.target).is_err() {
                    (self.book.glass, self.book.color_style, self.book.material) = prior;
                    self.notice("Appearance could not be saved.")
                }
            }
            Hit::Undo => {
                if let Some(mut old) = self.undo.take() {
                    old.position = self.book.position;
                    old.pinned = self.book.pinned;
                    old.layout_locked = self.book.layout_locked;
                    old.devices = self.book.devices;
                    for g in &mut old.groups {
                        if let Some(live) = self.book.groups.iter().find(|a| a.name == g.name) {
                            g.widget = live.widget;
                        }
                    }
                    old.extra = self.book.extra.clone();
                    old.glass = self.book.glass;
                    old.color_style = self.book.color_style;
                    old.material = self.book.material;
                    old.list = self.book.list;
                    if old.save(&self.target).is_ok() {
                        self.book = old;
                        self.dismiss();
                        self.clear_search();
                        self.page = Page::Home;
                        self.side = 0;
                        self.notice("Change undone")
                    } else {
                        self.undo = Some(old);
                        self.error("Could not save your library.".to_owned())
                    }
                }
            }
            Hit::PrevGroups => self.side = self.side.saturating_sub(1),
            Hit::NextGroups => self.side += 1,
            Hit::Empty => {}
        }
        Request::None
    }
}
