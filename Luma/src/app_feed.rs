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
