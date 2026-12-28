//! Top apps has one sampler for the desktop and toolbar. Keep the lease
//! short so closing or losing the toolbar cannot leave process sampling on.
use crate::{
    suite,
    top_apps::{ranked, AppLoad},
};
use std::time::{Duration, Instant};
use windows::Win32::{
    Foundation::{HWND, LPARAM, WPARAM},
    System::DataExchange::COPYDATASTRUCT,
    UI::WindowsAndMessaging::{SendMessageTimeoutW, SMTO_ABORTIFHUNG, SMTO_BLOCK, WM_COPYDATA},
};
pub const START: isize = 0x600;
pub const STOP: isize = 0x601;
pub const SUGGEST: isize = 0x610;
// Stay clear of custom colour preferences (0x600 and up).
pub const READ_CLICK: isize = 0x1611;
pub const CLICK_READY: isize = 0x511;
const CLICK: usize = 0x57444632; // WDF2
const FREQUENT: usize = 0x57444631; // WDF1
const DATA: usize = 0x57444131; // WDA1
const LEASE: Duration = Duration::from_secs(5);

#[derive(Clone, Copy)]
pub struct Subscriber {
    desktop: usize,
    host: usize,
    renewed: Instant,
}
impl Subscriber {
    pub fn subscribe(desktop: HWND, host: HWND) -> Option<Self> {
        if suite::host() != Some(host) {
            return None;
        }
        Some(Self {
            desktop: desktop.0 as usize,
            host: host.0 as usize,
            renewed: Instant::now(),
        })
    }
    pub fn current(&self) -> bool {
        self.renewed.elapsed() < LEASE
    }
    // Only the sampler thread waits for a reply, never the desktop UI.
    pub fn publish(self, rows: &[AppLoad]) {
        let target = HWND(self.host as _);
        if !self.current() || rows.is_empty() || suite::host() != Some(target) {
            return;
        }
        let Some(mut bytes) = packet(rows) else {
            return;
        };
        let data = COPYDATASTRUCT {
            dwData: DATA,
            cbData: bytes.len() as u32,
            lpData: bytes.as_mut_ptr().cast(),
        };
        unsafe {
            let _ = SendMessageTimeoutW(
                target,
                WM_COPYDATA,
                WPARAM(self.desktop),
                LPARAM(std::ptr::from_ref(&data) as isize),
                SMTO_BLOCK | SMTO_ABORTIFHUNG,
                150,
                None,
            );
        }
    }
}

// A request is posted by Windual. Respond only to the verified sibling.
// No paths, window captions, counters or command lines cross this boundary.
pub fn valid_name(name: &str) -> bool {
    !name.trim().is_empty()
        && name.len() <= 480
        && !name
            .chars()
            .any(|c| c.is_control() || r#"\/:*?"<>|"#.contains(c))
        && name != "."
        && name != ".."
}

fn suggestions(names: &[String]) -> Vec<u8> {
    let mut bytes = vec![0u8];
    for name in names {
        if !valid_name(name) {
            continue;
        }
        bytes.extend_from_slice(&(name.len() as u16).to_le_bytes());
        bytes.extend_from_slice(name.as_bytes());
        bytes[0] += 1;
        if bytes[0] == 16 {
            break;
        }
    }
    bytes
}

pub fn send_suggestions(desktop: HWND, host: HWND, names: &[String]) -> Option<u16> {
    let result = write_names(desktop, host, names, FREQUENT)?;
    (result >> 16 == 1).then_some(result as u16)
}

// A click stays in this UI thread until the verified toolbar requests it.
// No paths, shell verbs or arguments pass through the window messages.
thread_local! {
    static PENDING: std::cell::RefCell<Option<(Instant, String)>> = const { std::cell::RefCell::new(None) };
}

pub fn quick_open(desktop: HWND, name: String) -> bool {
    if !valid_name(&name) {
        clear_pending();
        return false;
    }
    PENDING.with(|v| v.replace(Some((Instant::now(), name))));
    if suite::tell_host(desktop, CLICK_READY) {
        true
    } else {
        clear_pending();
        false
    }
}
pub fn clear_pending() {
    PENDING.with(|v| v.replace(None));
}
fn take_click() -> Option<String> {
    let (at, name) = PENDING.with(|v| v.take())?;
    (at.elapsed() < Duration::from_secs(2)).then_some(name)
}
pub fn reply_click(desktop: HWND, host: HWND) -> bool {
    let Some(name) = take_click() else {
        return false;
    };
    write_names(desktop, host, &[name], CLICK) == Some(1)
}

fn write_names(desktop: HWND, host: HWND, names: &[String], tag: usize) -> Option<usize> {
    if suite::host() != Some(host) {
        return None;
    }
    let mut bytes = suggestions(names);
    let data = COPYDATASTRUCT {
        dwData: tag,
        cbData: bytes.len() as u32,
        lpData: bytes.as_mut_ptr().cast(),
    };
    unsafe {
        let mut result = 0;
        let sent = SendMessageTimeoutW(
            host,
            WM_COPYDATA,
            WPARAM(desktop.0 as usize),
            LPARAM(std::ptr::from_ref(&data) as isize),
            SMTO_BLOCK | SMTO_ABORTIFHUNG,
            100,
            Some(&mut result),
        );
        (sent.0 != 0).then_some(result)
    }
}

#[test]
fn toolbar_can_only_read_one_recent_click() {
    assert!(suite::decode(READ_CLICK).is_none());
    PENDING.with(|s| s.replace(Some((Instant::now(), "editor".into()))));
    assert_eq!(take_click().as_deref(), Some("editor"));
    assert!(take_click().is_none());
    PENDING.with(|s| {
        s.replace(Some((
            Instant::now() - Duration::from_secs(4),
            "stale".into(),
        )))
    });
    assert!(take_click().is_none());
    PENDING.with(|s| s.replace(Some((Instant::now(), "private".into()))));
    clear_pending();
    assert!(take_click().is_none());
}

#[test]
fn suggestions_share_only_short_names() {
    let names = vec![
        "editor".into(),
        r"C:\bad.exe".into(),
        "apps/test".into(),
        "bad\ninput".into(),
        "not:an:app".into(),
        "瀏覽器".into(),
        "a".repeat(481),
    ];
    let b = suggestions(&names);
    assert_eq!(b[0], 2);
    assert_eq!(&b[1..9], b"\x06\x00editor");
    assert_eq!(&b[11..], "瀏覽器".as_bytes());
    assert_eq!(suggestions(&[]), vec![0]);
    assert_eq!(suggestions(&vec!["item".into(); 50])[0], 16);
    if let Some(path) = std::env::var_os("WINDUAL_SUGGESTIONS_TEST_OUTPUT") {
        std::fs::write(path, &b).unwrap();
    }
}

// A bounded union of the highest eight entries for each metric. Send only
// captions, instance counts and readings. Never send PIDs, paths or titles.
fn packet(rows: &[AppLoad]) -> Option<Vec<u8>> {
    let mut chosen: Vec<&AppLoad> = Vec::new();
    for column in 0..3 {
        for row in ranked(rows, column, 8) {
            if !chosen.iter().any(|&entry| std::ptr::eq(entry, row)) {
                chosen.push(row);
            }
        }
    }
    if chosen.is_empty() {
        return None;
    }
    let mut bytes = vec![chosen.len() as u8];
    for row in chosen {
        if row.name.is_empty()
            || row.name.len() > 1024
            || row.name.chars().any(char::is_control)
            || row.count == 0
        {
            return None;
        }
        bytes.extend_from_slice(&(row.name.len() as u16).to_le_bytes());
        bytes.extend_from_slice(&u32::try_from(row.count).ok()?.to_le_bytes());
        for value in row.values {
            bytes.extend_from_slice(&value.unwrap_or(-1.).to_le_bytes());
        }
        bytes.extend_from_slice(row.name.as_bytes());
    }
    Some(bytes)
}

#[test]
fn shares_only_ranked_rows_and_expires() {
    let rows: Vec<_> = (0..50)
        .map(|n| AppLoad {
            name: format!("App {n:02}"),
            count: n + 1,
            values: [
                Some(n as f64),
                Some((100 - n) as f64),
                Some(if (16..24).contains(&n) { 80. } else { 0. }),
            ],
        })
        .collect();
    let bytes = packet(&rows).unwrap();
    assert_eq!(bytes[0], 24);
    assert_eq!(bytes.len(), 1 + 24 * (30 + 6));
    assert!(!bytes.windows(6).any(|s| s == b"App 32"));
    assert!(packet(&[]).is_none());
    let mut one = AppLoad {
        name: "範例".into(),
        count: 3,
        values: [None, Some(123456.), Some(2.5)],
    };
    let b = packet(std::slice::from_ref(&one)).unwrap();
    assert_eq!(b[0], 1);
    assert_eq!(&b[31..], "範例".as_bytes());
    assert_eq!(&b[7..15], &(-1f64).to_le_bytes());
    if let Some(path) = std::env::var_os("WINDUAL_APPS_TEST_OUTPUT") {
        std::fs::write(path, &b).unwrap();
    }
    one.name = "bad\0caption".into();
    assert!(packet(&[one]).is_none());
    let mut sub = Subscriber {
        desktop: 0,
        host: 0,
        renewed: Instant::now(),
    };
    assert!(sub.current());
    sub.renewed -= LEASE;
    assert!(!sub.current());
}
