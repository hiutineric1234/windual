//! The desktop uses one Windows host for startup, toolbar settings and exits.
//! Only the enumerated actions below may change the desktop from another process.
use crate::{library::Library, widgets::Widget};
use std::path::PathBuf;
use windows::{
    core::{w, PCWSTR, PWSTR},
    Win32::{
        Foundation::{CloseHandle, HWND, LPARAM, WPARAM},
        System::Threading::*,
        UI::WindowsAndMessaging::*,
    },
};
pub const TO_DESKTOP: u32 = WM_APP + 85;
const TO_HOST: u32 = WM_APP + 86;
pub const QUERY: isize = 0x100;
const SHOW: isize = 0x200;
const HIDE: isize = 0x300;
pub const PREFERENCES: isize = 0x400;
pub const EXIT: isize = 0x500;
const CONNECTED: isize = 1 << 20;
const PANELS: [Widget; 10] = [
    Widget::Performance,
    Widget::Graphics,
    Widget::Network,
    Widget::Disk,
    Widget::TopApps,
    Widget::Frequent,
    Widget::Music,
    Widget::Capture,
    Widget::Notifications,
    Widget::Clipboard,
];

pub fn host_path() -> Option<PathBuf> {
    let host = crate::capture_link::sibling("Windual.exe")?;
    if host.is_file() {
        return Some(host);
    }
    crate::capture_link::sibling("HardwareBar/HardwareBar.exe").filter(|p| p.is_file())
}

// A window title alone is not a trusted destination. Resolve the process
// owning the message-only window and compare it with the installed sibling.
pub fn peer(window: HWND) -> bool {
    fn actual(window: HWND) -> Option<PathBuf> {
        unsafe {
            let mut pid = 0;
            if GetWindowThreadProcessId(window, Some(&mut pid)) == 0 || pid == 0 {
                return None;
            }
            let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
            let mut path = vec![0u16; 32768];
            let mut count = path.len() as u32;
            let result = QueryFullProcessImageNameW(
                process,
                PROCESS_NAME_WIN32,
                PWSTR(path.as_mut_ptr()),
                &mut count,
            );
            let _ = CloseHandle(process);
            result.ok()?;
            PathBuf::from(String::from_utf16(&path[..count as usize]).ok()?)
                .canonicalize()
                .ok()
        }
    }
    let Some(expected) = host_path().and_then(|p| p.canonicalize().ok()) else {
        return false;
    };
    actual(window).is_some_and(|p| expected.as_os_str().eq_ignore_ascii_case(p.as_os_str()))
}

pub fn host() -> Option<HWND> {
    let mut after = None;
    for _ in 0..16 {
        let window = unsafe {
            FindWindowExW(
                Some(HWND_MESSAGE),
                after,
                PCWSTR::null(),
                w!("Windual Desktop Link 1"),
            )
            .ok()?
        };
        after = Some(window);
        if peer(window) {
            return Some(window);
        }
    }
    None
}
pub fn tell_host(sender: HWND, command: isize) -> bool {
    let Some(target) = host() else {
        return false;
    };
    let mut result = 0;
    unsafe {
        // Only a direct Most used click may pass foreground activation
        // to the verified toolbar. Polling and settings never take focus.
        if command == crate::app_feed::CLICK_READY {
            let mut pid = 0;
            GetWindowThreadProcessId(target, Some(&mut pid));
            if pid != 0 {
                let _ = AllowSetForegroundWindow(pid);
            }
        }
        SendMessageTimeoutW(
            target,
            TO_HOST,
            WPARAM(sender.0 as usize),
            LPARAM(command),
            SMTO_BLOCK | SMTO_ABORTIFHUNG,
            350,
            Some(&mut result),
        )
        .0 != 0
            && result == 1
    }
}
pub fn widget_command(raw: isize) -> Option<(Widget, bool)> {
    let show = match raw & !0xff {
        SHOW => true,
        HIDE => false,
        _ => return None,
    };
    PANELS
        .get((raw & 0xff) as usize)
        .copied()
        .map(|id| (id, show))
}
pub fn visible(book: &Library) -> isize {
    PANELS.iter().enumerate().fold(CONNECTED, |mask, (i, &id)| {
        if book.pinned && book.widget(id).is_some_and(|p| !p.hidden) {
            mask | (1 << i)
        } else {
            mask
        }
    })
}
const STYLE_COUNT: isize = windual_glass::STYLE_COUNT as isize;
const PREFERENCE_COUNT: isize = 6 * STYLE_COUNT * windual_glass::MATERIALS.len() as isize;
const CUSTOM: isize = 0x600;
const CUSTOM_STYLES: isize = (windual_glass::SWATCHES * windual_glass::SWATCHES) as isize;
const CUSTOM_COUNT: isize = 6 * CUSTOM_STYLES * windual_glass::MATERIALS.len() as isize;
pub fn encode(book: &Library) -> isize {
    let rows = match book.extra.count() {
        3 => 0,
        8 => 2,
        _ => 1,
    };
    let style = book.color_style as isize;
    let (base, offset, count) = if style >= STYLE_COUNT {
        (CUSTOM, style - STYLE_COUNT, CUSTOM_STYLES)
    } else {
        (PREFERENCES, style, STYLE_COUNT)
    };
    base + rows * 2 + book.glass as isize + 6 * (offset + count * book.material as isize)
}
pub fn decode(raw: isize) -> Option<(bool, usize, usize, usize)> {
    let (n, first, count) = if (PREFERENCES..PREFERENCES + PREFERENCE_COUNT).contains(&raw) {
        ((raw - PREFERENCES) as usize, 0, windual_glass::STYLE_COUNT)
    } else if (CUSTOM..CUSTOM + CUSTOM_COUNT).contains(&raw) {
        (
            (raw - CUSTOM) as usize,
            windual_glass::STYLE_COUNT,
            CUSTOM_STYLES as usize,
        )
    } else {
        return None;
    };
    Some((
        n & 1 == 1,
        [3, 5, 8][(n / 2) % 3],
        first + (n / 6) % count,
        n / (6 * count),
    ))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn shared_desktop_command_ids_and_preferences() {
        let mut book = Library::new(&[]);
        assert!(book.extra.clipboard.hidden);
        for (i, id) in PANELS.into_iter().enumerate() {
            assert_eq!(widget_command(SHOW + i as isize), Some((id, true)));
            assert_eq!(widget_command(HIDE + i as isize), Some((id, false)));
            book.set_visible(id, true);
            assert_ne!(visible(&book) & (1 << i), 0);
            book.set_visible(id, false);
            assert_eq!(visible(&book) & (1 << i), 0);
        }
        assert_eq!(widget_command(0x209), Some((Widget::Clipboard, true)));
        assert_eq!(widget_command(0x306), Some((Widget::Music, false)));
        for bad in [
            0,
            QUERY,
            0x20a,
            0x310,
            0x46c,
            EXIT,
            0x5ff,
            0x7c2,
            isize::MAX,
            isize::MIN,
        ] {
            assert!(widget_command(bad).is_none() && decode(bad).is_none());
        }
        assert_eq!(PREFERENCE_COUNT, 108);
        assert_eq!(CUSTOM_COUNT, 450);
        for command in (0x400..0x46c).chain(0x600..0x7c2) {
            let (glass, rows, style, material) = decode(command).unwrap();
            book.glass = glass;
            book.color_style = style;
            book.material = material;
            book.extra.rows = rows;
            assert_eq!(encode(&book), command);
        }
    }
}
