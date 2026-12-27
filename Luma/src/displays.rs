//! A widget keeps its native signed-pixel rectangle and the display on which
//! the user placed it. Reflow for a missing monitor is transient. Only a user
//! drag, resize or reset replaces that saved preference.
use crate::widgets::Bounds;
use serde::{Deserialize, Serialize};
use windows::{
    core::{BOOL, PCWSTR},
    Win32::{
        Foundation::{LPARAM, RECT},
        Graphics::Gdi::*,
        UI::HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI},
    },
};

#[derive(Clone, Copy, Debug, PartialEq, Eq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct Frame {
    pub key: u64,
    pub origin: [i32; 2],
    pub dpi: u32,
}
#[derive(Clone, Copy)]
pub struct Display {
    pub handle: HMONITOR,
    pub frame: Frame,
    pub work: Bounds,
}
impl Frame {
    pub fn scale(self) -> f32 {
        self.dpi.clamp(96, 768) as f32 / 96.
    }
    pub fn project(self, b: Bounds, to: Frame) -> Bounds {
        if self.dpi == 0 {
            return b;
        }
        let factor = f64::from(to.scale()) / f64::from(self.scale());
        let x = (f64::from(b[0]) - f64::from(self.origin[0])) * factor;
        let y = (f64::from(b[1]) - f64::from(self.origin[1])) * factor;
        [
            (f64::from(to.origin[0]) + x.round()) as i32,
            (f64::from(to.origin[1]) + y.round()) as i32,
            (f64::from(b[2]) * factor).round() as i32,
            (f64::from(b[3]) * factor).round() as i32,
        ]
    }
}
impl Display {
    pub unsafe fn read(handle: HMONITOR) -> Option<Self> {
        let mut info = MONITORINFOEXW::default();
        info.monitorInfo.cbSize = std::mem::size_of::<MONITORINFOEXW>() as u32;
        if !GetMonitorInfoW(handle, &mut info.monitorInfo).as_bool() {
            return None;
        }
        let mut device = DISPLAY_DEVICEW {
            cb: std::mem::size_of::<DISPLAY_DEVICEW>() as u32,
            ..Default::default()
        };
        // EDD_GET_DEVICE_INTERFACE_NAME. Retain a compact local identifier,
        // never a raw hardware path or monitor serial in a layout file.
        let key = if EnumDisplayDevicesW(PCWSTR(info.szDevice.as_ptr()), 0, &mut device, 1)
            .as_bool()
            && device.DeviceID[0] != 0
        {
            device
                .DeviceID
                .iter()
                .take_while(|&&c| c != 0)
                .fold(14695981039346656037u64, |key, &unit| {
                    (key ^ u64::from(unit)).wrapping_mul(1099511628211)
                })
        } else {
            0
        };
        let (mut dpi, mut y) = (96, 96);
        let _ = GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, &mut dpi, &mut y);
        let all = info.monitorInfo.rcMonitor;
        let area = info.monitorInfo.rcWork;
        Some(Self {
            handle,
            frame: Frame {
                key,
                origin: [all.left, all.top],
                dpi: dpi.clamp(96, 768),
            },
            work: [
                area.left,
                area.top,
                area.right - area.left,
                area.bottom - area.top,
            ],
        })
    }
    pub unsafe fn all() -> Vec<Self> {
        unsafe extern "system" fn collect(h: HMONITOR, _: HDC, _: *mut RECT, data: LPARAM) -> BOOL {
            if let Some(d) = Display::read(h) {
                (*(data.0 as *mut Vec<Display>)).push(d);
            }
            BOOL(1)
        }
        let mut displays = Vec::new();
        let _ = EnumDisplayMonitors(
            None,
            None,
            Some(collect),
            LPARAM(std::ptr::from_mut(&mut displays) as isize),
        );
        displays
    }
}
pub fn choose(
    displays: &[Display],
    saved: Option<Frame>,
    at: HMONITOR,
    fallback: Display,
) -> Display {
    let key = saved.map_or(0, |s| s.key);
    if key != 0 {
        if let Some(m) = displays.iter().find(|d| d.frame.key == key) {
            return *m;
        }
    }
    displays
        .iter()
        .find(|d| d.handle == at)
        .copied()
        .unwrap_or(fallback)
}
pub fn drag(initial: Bounds, start: [i32; 2], now: [i32; 2], from: f32, to: f32) -> Bounds {
    let ratio = to / from.max(0.25);
    let scale = |n: i32| (n as f32 * ratio).round() as i32;
    [
        now[0] - scale(start[0] - initial[0]),
        now[1] - scale(start[1] - initial[1]),
        scale(initial[2]),
        scale(initial[3]),
    ]
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::widgets::{free_slot, Widget};
    fn screen(n: usize, area: Bounds, dpi: u32) -> Display {
        Display {
            handle: HMONITOR(n as _),
            frame: Frame {
                key: n as u64,
                origin: [area[0], area[1]],
                dpi,
            },
            work: area,
        }
    }
    #[test]
    fn compact_drag_preserves_pointer_offset() {
        assert_eq!(
            drag([30, 40, 192, 120], [45, 60], [50, 80], 0.8, 0.8),
            [35, 60, 192, 120]
        );
        assert_eq!(
            drag([30, 40, 192, 120], [45, 60], [150, 200], 0.8, 1.6),
            [120, 160, 384, 240]
        );
    }
    #[test]
    fn disconnected_stacked_display_scales_temporarily_and_returns() {
        let top = screen(1, [-640, -1440, 2560, 1440], 96);
        let lower = screen(2, [0, 0, 3700, 2100], 144);
        let moved = screen(1, [1200, -2160, 3840, 2160], 144);
        assert_eq!(
            choose(&[lower], Some(top.frame), HMONITOR::default(), lower).handle,
            lower.handle
        );
        assert_eq!(
            choose(&[lower, moved], Some(top.frame), lower.handle, lower).handle,
            moved.handle
        );
        let mut occupied = Vec::new();
        for (id, original) in [
            (Widget::Group(0), [-626, -1410, 128, 472]),
            (Widget::Group(1), [-484, -1410, 474, 148]),
            (Widget::Performance, [4, -1410, 584, 148]),
            (Widget::Graphics, [4, -1248, 584, 148]),
            (Widget::Music, [-626, -924, 616, 166]),
            (Widget::Capture, [-626, -744, 616, 90]),
            (Widget::TopApps, [4, -924, 584, 270]),
            (Widget::Frequent, [4, -640, 584, 270]),
            (Widget::Clipboard, [602, -924, 440, 542]),
            (Widget::Notifications, [-626, -375, 616, 270]),
        ] {
            let temp = top.frame.project(original, lower.frame);
            assert_eq!(id.constrain(temp, lower.work, 1.5), temp);
            assert_eq!(free_slot(temp, lower.work, &occupied), temp);
            occupied.push(temp);
            assert_eq!(top.frame.project(original, top.frame), original);
            assert_eq!(lower.frame.project(temp, top.frame), original);
        }
        assert_eq!(occupied[8], [1863, 774, 660, 813]);
    }
    #[test]
    fn move_keeps_pointer_and_logical_size_across_dpi() {
        let start = [-500, -750, 440, 320];
        let at = drag(start, [-310, -736], [400, 600], 1., 1.5);
        assert_eq!(at, [115, 579, 660, 480]);
        assert_eq!(drag(at, [400, 600], [-310, -736], 1.5, 1.), start);
    }
    #[test]
    fn current_monitors_have_valid_work_areas() {
        let screens = unsafe { Display::all() };
        assert!(
            !screens.is_empty()
                && screens
                    .iter()
                    .all(|s| s.work[2] > 0 && s.work[3] > 0 && s.frame.dpi >= 96)
        );
    }
}
