//! Opt-in, local notification mirror. Selecting or hiding a sender only
//! changes Luma. Never clear, activate or dismiss the original Windows toast.
use serde::{Deserialize, Serialize};
use std::{
    collections::VecDeque,
    sync::mpsc::{channel, Receiver},
    time::{Duration, Instant, SystemTime, UNIX_EPOCH},
};
use windows::{
    core::{w, Result, HSTRING, PWSTR},
    Win32::{
        Foundation::ERROR_SUCCESS,
        System::{Com::*, Registry::*},
        UI::Shell::*,
    },
    UI::Notifications::{
        Management::{
            UserNotificationListener as Listener, UserNotificationListenerAccessStatus as Access,
        },
        NotificationKinds,
    },
};

pub const TIMER: &str = "windual:timer";
pub const CAPTURE: &str = "windual:capture";
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
pub struct Source {
    pub id: String,
    pub name: String,
}
impl Source {
    fn new(id: &str, name: &str) -> Self {
        Self {
            id: id.to_owned(),
            name: name.to_owned(),
        }
    }
}
#[derive(Default, Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct Settings {
    pub selected: Vec<Source>,
    pub text: bool,
    pub mute_timer: bool,
    pub mute_capture: bool,
}
impl Settings {
    pub fn allows(&self, id: &str) -> bool {
        match id {
            TIMER => !self.mute_timer,
            CAPTURE => !self.mute_capture,
            _ => self.selected.iter().any(|s| s.id.eq_ignore_ascii_case(id)),
        }
    }
    pub fn toggle(&mut self, item: Source) {
        match item.id.as_str() {
            TIMER => self.mute_timer = !self.mute_timer,
            CAPTURE => self.mute_capture = !self.mute_capture,
            _ if self.allows(&item.id) => self
                .selected
                .retain(|s| !s.id.eq_ignore_ascii_case(&item.id)),
            _ => self.selected.push(item),
        }
    }
}
#[derive(Debug, Clone)]
pub struct Notice {
    pub source: Source,
    pub detail: String,
    pub at: u64,
    // Pairs a notification ID with its original timestamp so ID reuse is safe.
    key: (u32, i64),
}
impl Notice {
    pub fn age(&self) -> String {
        let elapsed = now().saturating_sub(self.at);
        if elapsed < 60 {
            "Now".into()
        } else if elapsed < 3600 {
            format!("{}m", elapsed / 60)
        } else if elapsed < 86400 {
            format!("{}h", elapsed / 3600)
        } else {
            format!("{}d", elapsed / 86400)
        }
    }
}
fn now() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_secs()
}
fn clean(s: &str) -> String {
    s.split_whitespace()
        .collect::<Vec<_>>()
        .join(" ")
        .chars()
        .take(220)
        .collect()
}
fn label(id: &str) -> String {
    match id {
        "Windows.Defender.SecurityCenter" => "Windows Security".into(),
        "Windows.SystemToast.Bthprops" => "Bluetooth".into(),
        "Windows.SystemToast.WindowsUpdate.MoNotification2" => "Windows Update".into(),
        "Windows.SystemToast.StartupApp" => "Startup apps".into(),
        s if s.contains("!chrome-extension://") => "Edge extension".into(),
        _ => id
            .trim_start_matches("Windows.SystemToast.")
            .split('!')
            .next()
            .unwrap_or(id)
            .split('_')
            .next()
            .unwrap_or(id)
            .trim_start_matches("Microsoft.")
            .to_owned(),
    }
}
fn add(sources: &mut Vec<Source>, s: Source) {
    if !s.id.is_empty()
        && s.id.len() < 768
        && !s.name.is_empty()
        && !s.id.contains('\\')
        && !s.id.starts_with("::{")
        && !sources.iter().any(|v| v.id.eq_ignore_ascii_case(&s.id))
    {
        sources.push(s);
    }
}
unsafe fn shell_name(item: &IShellItem, how: SIGDN) -> Option<String> {
    let s = item.GetDisplayName(how).ok()?;
    let text = s.to_string().ok();
    CoTaskMemFree(Some(s.0.cast()));
    text
}
// Only enumerate app identities. This discovery step never reads notifications.
fn installed() -> Vec<Source> {
    let mut list = Vec::new();
    unsafe {
        if let Ok(folder) =
            SHGetKnownFolderItem::<IShellItem>(&FOLDERID_AppsFolder, KF_FLAG_DEFAULT, None)
        {
            if let Ok(items) = folder.BindToHandler::<_, IEnumShellItems>(None, &BHID_EnumItems) {
                for _ in 0..4096 {
                    let mut batch = [None];
                    if items.Next(&mut batch, None).is_err() {
                        break;
                    }
                    let Some(item) = batch[0].take() else { break };
                    if let (Some(id), Some(name)) = (
                        shell_name(&item, SIGDN_PARENTRELATIVEPARSING),
                        shell_name(&item, SIGDN_NORMALDISPLAY),
                    ) {
                        add(&mut list, Source::new(&id, &name));
                    }
                }
            }
        }
        for (h, path) in [
            (
                HKEY_CURRENT_USER,
                w!(r"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings"),
            ),
            (HKEY_CURRENT_USER, w!(r"Software\Classes\AppUserModelId")),
            (HKEY_LOCAL_MACHINE, w!(r"Software\Classes\AppUserModelId")),
        ] {
            let mut key = HKEY::default();
            if RegOpenKeyExW(h, path, None, KEY_ENUMERATE_SUB_KEYS, &mut key) != ERROR_SUCCESS {
                continue;
            }
            for i in 0..4096 {
                let mut buf = [0u16; 512];
                let mut n = buf.len() as u32;
                if RegEnumKeyExW(
                    key,
                    i,
                    Some(PWSTR(buf.as_mut_ptr())),
                    &mut n,
                    None,
                    None,
                    None,
                    None,
                ) != ERROR_SUCCESS
                {
                    break;
                }
                let id = String::from_utf16_lossy(&buf[..n as usize]);
                if !id.starts_with('{') {
                    add(&mut list, Source::new(&id, &label(&id)));
                }
            }
            let _ = RegCloseKey(key);
        }
    }
    list.sort_by_cached_key(|s| s.name.to_lowercase());
    list
}
fn access() -> Result<Access> {
    Listener::Current()?.GetAccessStatus()
}
fn fetch(settings: Settings) -> Result<Vec<Notice>> {
    let mut items = vec![];
    if settings.selected.is_empty() {
        return Ok(items);
    }
    let listener = Listener::Current()?;
    if listener.GetAccessStatus()? != Access::Allowed {
        return Err(windows::core::Error::from(
            windows::Win32::Foundation::E_ACCESSDENIED,
        ));
    }
    let data = listener
        .GetNotificationsAsync(NotificationKinds::Toast)?
        .join()?;
    for notification in data {
        let Ok(app) = notification.AppInfo() else {
            continue;
        };
        let Ok(id) = app.AppUserModelId() else {
            continue;
        };
        let id = id.to_string_lossy();
        let Some(source) = settings
            .selected
            .iter()
            .find(|s| s.id.eq_ignore_ascii_case(&id))
        else {
            continue;
        };
        let (Ok(n), Ok(stamp)) = (notification.Id(), notification.CreationTime()) else {
            continue;
        };
        let detail = if settings.text {
            notification
                .Notification()
                .and_then(|n| n.Visual())
                .and_then(|v| v.GetBinding(&HSTRING::from("ToastGeneric")))
                .and_then(|b| b.GetTextElements())
                .map(|els| {
                    els.into_iter()
                        .take(2)
                        .filter_map(|el| el.Text().ok())
                        .map(|s| clean(&s.to_string_lossy()))
                        .filter(|s| !s.is_empty())
                        .collect::<Vec<_>>()
                        .join("  ·  ")
                })
                .unwrap_or_default()
        } else {
            String::new()
        };
        items.push(Notice {
            source: source.clone(),
            at: (stamp.UniversalTime / 10_000_000 - 11_644_473_600).max(0) as u64,
            key: (n, stamp.UniversalTime),
            detail,
        });
    }
    items.sort_by_key(|m| std::cmp::Reverse(m.at));
    items.truncate(60);
    Ok(items)
}

fn worker<T: Send + 'static>(run: impl FnOnce() -> T + Send + 'static) -> Receiver<T> {
    let (tx, rx) = channel();
    std::thread::spawn(move || unsafe {
        let init = CoInitializeEx(None, COINIT_MULTITHREADED).is_ok();
        let out = run();
        if init {
            CoUninitialize();
        }
        let _ = tx.send(out);
    });
    rx
}
#[derive(Default)]
pub struct Center {
    pub selected_only: bool,
    pub sources: Vec<Source>,
    pub windows: bool,
    pub denied: bool,
    pub failed: bool,
    pub local: VecDeque<Notice>,
    external: Vec<Notice>,
    hidden: Vec<(u32, i64)>,
    getting: Option<Receiver<Result<Vec<Notice>>>>,
    discovery: Option<Receiver<Vec<Source>>>,
    consent: Option<Receiver<bool>>,
    due: Option<Instant>,
}
impl Center {
    pub fn open(&mut self, settings: &Settings) {
        if self.sources.is_empty() {
            self.sources = vec![
                Source::new(CAPTURE, "Windual Capture"),
                Source::new(TIMER, "Hardware Bar timer"),
            ];
            for s in settings.selected.clone() {
                add(&mut self.sources, s)
            }
        }
        if self.discovery.is_none() {
            self.discovery = Some(worker(installed));
        }
        self.windows = access() == Ok(Access::Allowed);
        if self.windows {
            self.denied = false;
        }
    }
    pub fn pending(&self) -> bool {
        self.consent.is_some()
    }
    pub fn loading(&self) -> bool {
        self.discovery.is_some()
    }
    pub fn connect(&mut self) {
        if self.consent.is_some() {
            return;
        }
        let (tx, rx) = channel();
        let request = Listener::Current()
            .and_then(|l| l.RequestAccessAsync())
            .and_then(|op| {
                op.when(move |result| {
                    let _ = tx.send(result == Ok(Access::Allowed));
                })
            });
        if request.is_ok() {
            self.consent = Some(rx)
        } else {
            self.denied = true;
        }
    }
    pub fn push(&mut self, settings: &Settings, id: &str, detail: &str) {
        if !settings.allows(id) {
            return;
        }
        let name = if id == TIMER { "Timer" } else { "Capture" };
        self.local.push_front(Notice {
            source: Source::new(id, name),
            at: now(),
            detail: detail.to_owned(),
            key: (0, 0),
        });
        self.local.truncate(32);
    }
    pub fn clear(&mut self) {
        self.local.clear();
        self.hidden = self
            .external
            .iter()
            .map(|n| n.key)
            .chain(self.hidden.iter().copied())
            .take(120)
            .collect();
        self.external.clear();
    }
    pub fn list(&self) -> Vec<&Notice> {
        let mut list: Vec<_> = self.local.iter().chain(self.external.iter()).collect();
        list.sort_by_key(|n| std::cmp::Reverse(n.at));
        list
    }
    pub fn changed(&mut self, cfg: &Settings) {
        self.failed = false;
        self.local.retain(|n| cfg.allows(&n.source.id));
        self.external.clear();
        self.getting = None;
        self.due = None;
    }
    pub fn tick(&mut self, cfg: &Settings, visible: bool) -> bool {
        let mut changed = false;
        if let Some(list) = self.discovery.as_ref().and_then(|rx| rx.try_recv().ok()) {
            self.discovery = None;
            for s in list {
                add(&mut self.sources, s)
            }
            changed = true;
        }
        if let Some(allowed) = self.consent.as_ref().and_then(|rx| rx.try_recv().ok()) {
            self.consent = None;
            self.windows = allowed;
            self.denied = !allowed;
            self.due = None;
            changed = true;
        }
        if !visible || cfg.selected.is_empty() {
            self.getting = None;
            self.due = None;
            if !self.external.is_empty() {
                self.external.clear();
                changed = true;
            }
            return changed;
        }
        if let Some(result) = self.getting.as_ref().and_then(|rx| rx.try_recv().ok()) {
            self.getting = None;
            self.failed = result.is_err();
            self.windows = !self.failed || access() == Ok(Access::Allowed);
            self.external = result
                .unwrap_or_default()
                .into_iter()
                .filter(|n| !self.hidden.contains(&n.key))
                .collect();
            changed = true;
        }
        if self.getting.is_none() && self.due.is_none_or(|t| Instant::now() >= t) {
            let copy = cfg.clone();
            self.getting = Some(worker(move || fetch(copy)));
            self.due = Some(Instant::now() + Duration::from_secs(if self.failed { 20 } else { 5 }));
        }
        changed
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn private_defaults_and_local_filters() {
        let mut cfg = Settings::default();
        assert!(cfg.selected.is_empty() && !cfg.text);
        let mut center = Center::default();
        center.push(&cfg, TIMER, "Finished");
        center.push(&cfg, CAPTURE, "Screenshot ready");
        assert_eq!(center.list().len(), 2);
        cfg.toggle(Source::new(TIMER, "Timer"));
        center.changed(&cfg);
        assert_eq!(center.list().len(), 1);
        center.clear();
        assert!(center.list().is_empty());
        cfg.toggle(Source::new("Example.Desktop", "Example"));
        assert!(cfg.allows("EXAMPLE.DESKTOP") && !cfg.allows("Example.Desktop.Other"));
        let back: Settings = serde_json::from_str(&serde_json::to_string(&cfg).unwrap()).unwrap();
        assert_eq!(back, cfg);
    }
    #[test]
    fn enumerate_sources_without_reading_any_messages() {
        unsafe {
            CoInitializeEx(None, COINIT_MULTITHREADED).ok().unwrap();
        }
        let entries = installed();
        println!(
            "Available sender identities: {}. Listener already permitted: {}",
            entries.len(),
            access() == Ok(Access::Allowed)
        );
        assert!(entries
            .iter()
            .all(|s| !s.id.is_empty() && !s.name.is_empty()));
        unsafe {
            CoUninitialize();
        }
    }
}
