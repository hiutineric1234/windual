//! Opt-in local usage counts. Only daily totals by application are persisted.
use serde::{Deserialize, Serialize};
use std::{
    collections::{BTreeMap, HashMap},
    fs, io,
    path::{Path, PathBuf},
    time::{Duration, Instant},
};
use windows::{
    core::PWSTR,
    Win32::{
        Foundation::{CloseHandle, HWND},
        System::{
            SystemInformation::{GetLocalTime, GetTickCount},
            Threading::*,
        },
        UI::{
            Input::KeyboardAndMouse::{GetLastInputInfo, LASTINPUTINFO},
            WindowsAndMessaging::*,
        },
    },
};

#[derive(Clone, Default, Serialize, Deserialize, Debug, PartialEq, Eq)]
pub struct Totals {
    pub visits: u32,
    pub seconds: u32,
}
type Days = BTreeMap<u32, BTreeMap<String, Totals>>;

pub fn duration(seconds: u32) -> String {
    if seconds >= 3600 {
        format!("{} h {:02} m", seconds / 3600, seconds / 60 % 60)
    } else if seconds >= 60 {
        format!("{} m {:02} s", seconds / 60, seconds % 60)
    } else {
        format!("{seconds} s")
    }
}
fn date(year: u32, month: u32, day: u32) -> u32 {
    let prior = year.saturating_sub(1);
    let months = [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334];
    let leap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
    prior * 365 + prior / 4 - prior / 100
        + prior / 400
        + months[(month.clamp(1, 12) - 1) as usize]
        + day
        + u32::from(month > 2 && leap)
}
fn current_day() -> u32 {
    let local = unsafe { GetLocalTime() };
    date(local.wYear.into(), local.wMonth.into(), local.wDay.into())
}

fn foreground() -> Option<(String, HWND, u32)> {
    unsafe {
        // Ignore inactivity without observing any keys or mouse coordinates.
        let mut last = LASTINPUTINFO {
            cbSize: std::mem::size_of::<LASTINPUTINFO>() as _,
            ..Default::default()
        };
        if !GetLastInputInfo(&mut last).as_bool()
            || GetTickCount().wrapping_sub(last.dwTime) > 60_000
        {
            return None;
        }
        let window = GetForegroundWindow();
        if window.is_invalid() || !IsWindowVisible(window).as_bool() || IsIconic(window).as_bool() {
            return None;
        }
        let mut pid = 0;
        GetWindowThreadProcessId(window, Some(&mut pid));
        if pid == 0 || pid == std::process::id() {
            return None;
        }
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
        let mut buffer = [0u16; 1024];
        let mut size = buffer.len() as u32;
        let result = QueryFullProcessImageNameW(
            process,
            PROCESS_NAME_FORMAT(0),
            PWSTR(buffer.as_mut_ptr()),
            &mut size,
        );
        let _ = CloseHandle(process);
        result.ok()?;
        let path = String::from_utf16_lossy(&buffer[..size as usize]);
        let name = Path::new(&path)
            .file_stem()?
            .to_string_lossy()
            .to_lowercase();
        if name.len() > 160
            || matches!(
                name.as_str(),
                "hardwarebar"
                    | "windual"
                    | "luma"
                    | "windualcapture"
                    | "lockapp"
                    | "logonui"
                    | "shellexperiencehost"
                    | "startmenuexperiencehost"
                    | "searchhost"
                    | "textinputhost"
                    | "applicationframehost"
            )
        {
            return None;
        }
        if name == "explorer" {
            let n = GetClassNameW(window, &mut buffer);
            if !matches!(
                String::from_utf16_lossy(&buffer[..n.max(0) as usize]).as_str(),
                "CabinetWClass" | "ExploreWClass"
            ) {
                return None;
            }
        }
        Some((name, window, pid))
    }
}

pub struct History {
    path: PathBuf,
    days: Days,
    windows: HashMap<String, (HWND, u32)>,
    available: Option<(Instant, Vec<String>)>,
    candidate: String,
    run: u32,
    previous: Instant,
    last_save: Instant,
    dirty: bool,
    pub confirm_until: Option<Instant>,
    pub by_time: bool,
    pub today: bool,
    pub error: bool,
}
impl History {
    #[cfg(test)]
    pub fn sample_ranking(&mut self) {
        self.days.clear();
        let day = self.days.entry(current_day()).or_default();
        for (i, name) in [
            "notepad", "explorer", "chrome", "editor", "terminal", "photos",
        ]
        .into_iter()
        .enumerate()
        {
            day.insert(
                name.into(),
                Totals {
                    visits: 27 - i as u32 * 4,
                    seconds: [3980, 1080, 6234, 723, 439, 804][i],
                },
            );
        }
        self.dirty = false;
    }
    pub fn open(library: &Path) -> Self {
        let path = library.with_extension("activity.json");
        let mut days: Days = fs::read(&path)
            .ok()
            .and_then(|b| serde_json::from_slice(&b).ok())
            .unwrap_or_default();
        let today = current_day();
        let count = days.len();
        days.retain(|day, _| *day <= today && today - *day < 7);
        Self {
            path,
            dirty: count != days.len(),
            days,
            windows: HashMap::new(),
            available: None,
            candidate: String::new(),
            run: 0,
            previous: Instant::now(),
            last_save: Instant::now(),
            confirm_until: None,
            by_time: false,
            today: false,
            error: false,
        }
    }
    pub fn clear(&mut self) {
        self.days.clear();
        self.pause();
        self.dirty = false;
        self.confirm_until = None;
        self.error = false;
        for path in [&self.path, &self.path.with_extension("json.tmp")] {
            if let Err(err) = fs::remove_file(path) {
                if err.kind() != io::ErrorKind::NotFound {
                    self.error = true;
                    self.dirty = true;
                }
            }
        }
        if self.dirty {
            self.save();
        }
    }
    pub fn pause(&mut self) {
        crate::app_feed::clear_pending();
        self.available = None;
        self.windows.clear();
        self.candidate.clear();
        self.run = 0;
        self.save();
    }
    pub fn save(&mut self) {
        self.last_save = Instant::now();
        if self.dirty {
            self.error = crate::library::save_json(&self.days, &self.path).is_err();
            self.dirty = self.error;
        }
    }
    fn observe(&mut self, day: u32, name: &str) {
        if name.is_empty() || self.candidate != name {
            self.candidate = name.to_owned();
            self.run = 0;
        }
        if name.is_empty() {
            return;
        }
        self.run = self.run.saturating_add(1);
        if self.run < 2 {
            return;
        }
        self.days.retain(|n, _| *n <= day && day - *n < 7);
        let count = self
            .days
            .entry(day)
            .or_default()
            .entry(name.to_owned())
            .or_default();
        if self.run == 2 {
            count.visits = count.visits.saturating_add(1);
        }
        count.seconds = count
            .seconds
            .saturating_add(if self.run == 2 { 2 } else { 1 });
        self.dirty = true;
    }
    pub fn poll(&mut self) {
        if self.previous.elapsed() > Duration::from_secs(3) {
            self.candidate.clear();
            self.run = 0;
        }
        self.previous = Instant::now();
        if let Some((name, window, pid)) = foreground() {
            self.windows.insert(name.clone(), (window, pid));
            self.observe(current_day(), &name);
        } else {
            self.observe(current_day(), "");
        }
        if self.last_save.elapsed() >= Duration::from_secs(30) {
            self.save();
        }
    }
    pub fn ranking(&self) -> Vec<(String, Totals)> {
        self.ranked(current_day())
    }
    pub fn set_available(&mut self, names: &[String], mask: u16) {
        self.available = Some((
            Instant::now(),
            names
                .iter()
                .take(16)
                .enumerate()
                .filter(|(i, _)| mask & (1 << i) != 0)
                .map(|(_, n)| n.clone())
                .collect(),
        ));
    }
    // Desktop rows are launchers. Keep the complete statistical ranking in
    // the manager, independently of which entries still have an installed app.
    pub fn quick_rows(&self) -> Vec<(String, Totals)> {
        let mut rows = self.ranking();
        if let Some((at, names)) = &self.available {
            if at.elapsed() < Duration::from_secs(8) {
                rows.retain(|(name, _)| names.contains(name) || self.active_window(name).is_some());
            }
        }
        rows
    }
    fn ranked(&self, today: u32) -> Vec<(String, Totals)> {
        self.scores(today, self.today, self.by_time)
    }
    // Toolbar suggestions use visits over the last week independently of
    // the current widget's time range and sort order.
    pub fn suggestions(&self) -> Vec<String> {
        self.scores(current_day(), false, false)
            .into_iter()
            .filter(|(name, t)| t.visits > 0 && crate::app_feed::valid_name(name))
            .take(16)
            .map(|(name, _)| name)
            .collect()
    }
    fn scores(&self, today: u32, one_day: bool, by_time: bool) -> Vec<(String, Totals)> {
        let mut map = BTreeMap::<String, Totals>::new();
        for (date, items) in &self.days {
            if *date > today || today - *date >= if one_day { 1 } else { 7 } {
                continue;
            }
            for (name, val) in items {
                let t = map.entry(name.to_owned()).or_default();
                t.visits = t.visits.saturating_add(val.visits);
                t.seconds = t.seconds.saturating_add(val.seconds);
            }
        }
        let mut list: Vec<_> = map.into_iter().collect();
        list.sort_by_key(|(_, t)| {
            std::cmp::Reverse(if by_time {
                (t.seconds, t.visits)
            } else {
                (t.visits, t.seconds)
            })
        });
        list
    }
    pub fn active_window(&self, name: &str) -> Option<HWND> {
        let &(h, known) = self.windows.get(name)?;
        unsafe {
            let mut pid = 0;
            GetWindowThreadProcessId(h, Some(&mut pid));
            (pid == known && IsWindowVisible(h).as_bool()).then_some(h)
        }
    }
}
impl Drop for History {
    fn drop(&mut self) {
        self.save();
    }
}

// A ranking can change between mouse-down and mouse-up. A click identifies
// the displayed app, never just the index of a row in a moving list.
pub fn identity(name: &str) -> u64 {
    use std::hash::{DefaultHasher, Hash, Hasher};
    let mut h = DefaultHasher::new();
    name.hash(&mut h);
    h.finish()
}

#[test]
fn visits_ignore_quick_switches_and_expire() {
    let folder = std::env::temp_dir().join(format!("Luma-visits-{}", std::process::id()));
    let path = folder.join("demo.json");
    let mut h = History::open(&path);
    h.clear();
    let now = current_day();
    for name in [
        "short", "editor", "editor", "editor", "browser", "browser", "editor", "editor", "",
    ] {
        h.observe(now - 1, name);
    }
    for name in [
        "browser", "browser", "browser", "browser", "browser", "browser",
    ] {
        h.observe(now, name);
    }
    h.today = true;
    h.by_time = true;
    assert_eq!(h.suggestions(), vec!["browser", "editor"]);
    h.today = false;
    h.by_time = false;
    let first = h.ranked(now);
    assert_eq!(first.len(), 2);
    assert_eq!(first[0].0, "browser");
    assert_eq!(
        first[1].1,
        Totals {
            visits: 2,
            seconds: 5
        }
    );
    h.today = true;
    assert_eq!(h.ranked(now).len(), 1);
    h.save();
    let mut next = History::open(&path);
    assert_eq!(next.ranked(now), first);
    assert!(next.ranked(now + 7).is_empty());
    next.by_time = true;
    for name in ["editor", "editor", ""] {
        next.observe(now, name);
    }
    assert_eq!(next.ranking()[0].0, "browser");
    assert_eq!(next.suggestions()[0], "editor");
    let order = next.suggestions();
    next.set_available(&order, 1);
    assert_eq!(next.quick_rows().len(), 1);
    assert_eq!(next.quick_rows()[0].0, "editor");
    assert_eq!(next.ranking()[0].0, "browser");
    assert_ne!(identity("editor"), identity("browser"));
    assert_eq!(identity("editor"), identity(&order[0]));
    next.set_available(&order, 2);
    assert_eq!(next.quick_rows()[0].0, "browser");
    next.available.as_mut().unwrap().0 -= Duration::from_secs(9);
    assert_eq!(next.quick_rows(), next.ranking());
    next.set_available(&order, 0);
    assert!(next.quick_rows().is_empty());
    next.pause();
    assert_eq!(next.quick_rows(), next.ranking());
    next.observe(now, "bad/name");
    next.observe(now, "bad/name");
    assert_eq!(next.suggestions(), order);
    next.clear();
    assert!(!next.path.exists());
    assert!(next.ranking().is_empty());
    let _ = fs::remove_dir(folder);
    assert_eq!(date(2024, 3, 1) - date(2024, 2, 28), 2);
    assert_eq!(date(2026, 1, 1) - date(2025, 12, 31), 1);
}
