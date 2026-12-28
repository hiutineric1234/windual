//! Read a static local picture through the Windows wallpaper API. No screen DC,
//! capture session, window contents or desktop icons are ever part of a scene.
use crate::widgets::Bounds;
use std::{os::windows::ffi::OsStrExt, os::windows::fs::MetadataExt, path::PathBuf};
use windows::{
    core::{PCWSTR, PWSTR},
    Win32::{
        Foundation::{GENERIC_READ, POINT},
        Graphics::{Gdi::*, Imaging::*},
        Storage::FileSystem::{
            GetDriveTypeW, FILE_ATTRIBUTE_OFFLINE, FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS,
        },
        System::Com::*,
        UI::{Shell::*, WindowsAndMessaging::*},
    },
};
use windual_glass::liquid::Source;
use windual_optics::Backdrop;

pub fn monitor_at([x, y, w, h]: Bounds) -> Option<Bounds> {
    unsafe {
        let center = POINT {
            x: x.checked_add(w / 2)?,
            y: y.checked_add(h / 2)?,
        };
        let monitor = MonitorFromPoint(center, MONITOR_DEFAULTTONULL);
        let mut info = MONITORINFO {
            cbSize: std::mem::size_of::<MONITORINFO>() as u32,
            ..Default::default()
        };
        GetMonitorInfoW(monitor, &mut info).ok().ok()?;
        let r = info.rcMonitor;
        Some([r.left, r.top, r.right - r.left, r.bottom - r.top])
    }
}

pub fn relative(panel: Bounds, monitor: Bounds) -> Option<[usize; 2]> {
    let [x, y, w, h] = panel;
    let [left, top, mw, mh] = monitor;
    let (u, v) = (x.checked_sub(left)?, y.checked_sub(top)?);
    if u < 0 || v < 0 || w < 1 || h < 1 || u.checked_add(w)? > mw || v.checked_add(h)? > mh {
        return None;
    }
    Some([u as usize, v as usize])
}

struct ComString(PWSTR);
impl Drop for ComString {
    fn drop(&mut self) {
        unsafe {
            CoTaskMemFree(Some(self.0 .0.cast()));
        }
    }
}

pub struct Picture {
    pub path: PathBuf,
    pub position: DESKTOP_WALLPAPER_POSITION,
    pub color: u32, // Windows COLORREF
}

fn desktop_picture(monitor: Bounds) -> Option<Picture> {
    unsafe {
        let desktop: IDesktopWallpaper =
            CoCreateInstance(&DesktopWallpaper, None, CLSCTX_ALL).ok()?;
        for i in 0..desktop.GetMonitorDevicePathCount().ok()?.min(64) {
            let Ok(id) = desktop.GetMonitorDevicePathAt(i) else {
                continue;
            };
            let id = ComString(id);
            if id.0.is_null() {
                continue;
            }
            let name = PCWSTR(id.0 .0);
            let Ok(r) = desktop.GetMonitorRECT(name) else {
                continue;
            };
            if monitor != [r.left, r.top, r.right - r.left, r.bottom - r.top] {
                continue;
            }
            let path = ComString(desktop.GetWallpaper(name).ok()?);
            if path.0.is_null() {
                return None;
            }
            let path = path.0.to_string().ok()?;
            if path.is_empty() {
                return None;
            }
            return Some(Picture {
                path: PathBuf::from(path),
                position: desktop.GetPosition().ok()?,
                color: desktop.GetBackgroundColor().ok()?.0,
            });
        }
        None
    }
}

fn placement(
    [tw, th]: [i32; 2],
    [iw, ih]: [i32; 2],
    mode: DESKTOP_WALLPAPER_POSITION,
) -> Option<Bounds> {
    if [tw, th, iw, ih].iter().any(|x| !(1..=65536).contains(x)) {
        return None;
    }
    let (w, h) = match mode {
        DWPOS_STRETCH => (tw, th),
        DWPOS_TILE | DWPOS_CENTER => (iw, ih),
        DWPOS_FILL | DWPOS_SPAN | DWPOS_FIT => {
            let (sx, sy) = (tw as f64 / iw as f64, th as f64 / ih as f64);
            let s = if mode == DWPOS_FIT {
                sx.min(sy)
            } else {
                sx.max(sy)
            };
            (
                (iw as f64 * s).round() as i32,
                (ih as f64 * s).round() as i32,
            )
        }
        _ => return None,
    };
    if !(1..=65536).contains(&w) || !(1..=65536).contains(&h) {
        return None;
    }
    Some([(tw - w) / 2, (th - h) / 2, w, h])
}

fn image_buffer(w: i32, h: i32) -> Option<Vec<u8>> {
    if w <= 0 || h <= 0 {
        return None;
    }
    let len = (w as usize).checked_mul(h as usize)?.checked_mul(4)?;
    if len > 9_000_000 * 4 {
        return None;
    }
    let mut pixels = Vec::new();
    pixels.try_reserve_exact(len).ok()?;
    pixels.resize(len, 0);
    Some(pixels)
}

impl Picture {
    fn open(&self) -> Option<(IWICImagingFactory, IWICBitmapFrameDecode)> {
        let path: Vec<u16> = self.path.as_os_str().encode_wide().chain([0]).collect();
        // Reject UNC, mapped network drives and cloud placeholders. A cosmetic
        // refresh should never trigger a download.
        if path.len() < 5 || path[1] != b':' as u16 || path[2] != b'\\' as u16 {
            return None;
        }
        let drive = [path[0], path[1], path[2], 0];
        if unsafe { GetDriveTypeW(PCWSTR(drive.as_ptr())) } != 3 {
            return None;
        } // DRIVE_FIXED
        let info = self.path.metadata().ok()?;
        if !info.is_file()
            || info.len() > 64 * 1024 * 1024
            || info.file_attributes()
                & (FILE_ATTRIBUTE_OFFLINE.0 | FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.0)
                != 0
        {
            return None;
        }
        unsafe {
            let wic: IWICImagingFactory =
                CoCreateInstance(&CLSID_WICImagingFactory, None, CLSCTX_INPROC_SERVER).ok()?;
            let decoder = wic
                .CreateDecoderFromFilename(
                    PCWSTR(path.as_ptr()),
                    None,
                    GENERIC_READ,
                    WICDecodeMetadataCacheOnDemand,
                )
                .ok()?;
            Some((wic, decoder.GetFrame(0).ok()?))
        }
    }

    /// Decode only the visible rectangle, including letterboxing and signed
    /// offsets. Span is aligned to the complete virtual desktop.
    pub fn raster(&self, monitor: Bounds) -> Option<Vec<u8>> {
        let [mx, my, mw, mh] = monitor;
        let (wic, frame) = self.open()?;
        let mut out = image_buffer(mw, mh)?;
        let (mut iw, mut ih) = (0, 0);
        unsafe {
            frame.GetSize(&mut iw, &mut ih).ok()?;
        }
        if u64::from(iw) * u64::from(ih) > 64_000_000 {
            return None;
        }
        let target = if self.position == DWPOS_SPAN {
            unsafe {
                [
                    GetSystemMetrics(SM_XVIRTUALSCREEN),
                    GetSystemMetrics(SM_YVIRTUALSCREEN),
                    GetSystemMetrics(SM_CXVIRTUALSCREEN),
                    GetSystemMetrics(SM_CYVIRTUALSCREEN),
                ]
            }
        } else {
            monitor
        };
        let [left, top, w, h] = placement(
            [target[2], target[3]],
            [iw as i32, ih as i32],
            self.position,
        )?;
        let src = unsafe {
            if (w, h) == (iw as i32, ih as i32) {
                WICConvertBitmapSource(&GUID_WICPixelFormat32bppBGRA, &frame).ok()?
            } else {
                let scaler = wic.CreateBitmapScaler().ok()?;
                scaler
                    .Initialize(&frame, w as u32, h as u32, WICBitmapInterpolationModeFant)
                    .ok()?;
                WICConvertBitmapSource(&GUID_WICPixelFormat32bppBGRA, &scaler).ok()?
            }
        };
        if self.position == DWPOS_TILE {
            let mut tile = image_buffer(w, h)?;
            unsafe {
                src.CopyPixels(std::ptr::null(), w as u32 * 4, &mut tile)
                    .ok()?;
            }
            for (i, p) in out.chunks_exact_mut(4).enumerate() {
                let x = (mx + i as i32 % mw).rem_euclid(w);
                let y = (my + i as i32 / mw).rem_euclid(h);
                let j = (y * w + x) as usize * 4;
                p.copy_from_slice(&tile[j..j + 4]);
            }
            return Some(out);
        }
        let x = left + target[0] - mx;
        let y = top + target[1] - my;
        let (dx, dy) = (x.max(0), y.max(0));
        let (cw, ch) = ((x + w).min(mw) - dx, (y + h).min(mh) - dy);
        if cw < mw || ch < mh {
            let [r, g, b, _] = self.color.to_le_bytes();
            for p in out.chunks_exact_mut(4) {
                p.copy_from_slice(&[b, g, r, 255]);
            }
        }
        if cw > 0 && ch > 0 {
            let crop = WICRect {
                X: dx - x,
                Y: dy - y,
                Width: cw,
                Height: ch,
            };
            let start = (dy * mw + dx) as usize * 4;
            unsafe {
                src.CopyPixels(&crop, mw as u32 * 4, &mut out[start..])
                    .ok()?;
            }
        }
        Some(out)
    }
}

pub fn prepare(monitor: Bounds, scale: f32, source: Source) -> Option<Backdrop> {
    let picture = if source == Source::Artwork {
        None
    } else {
        desktop_picture(monitor)
    };
    let picture = match picture {
        Some(p) => p,
        None if source != Source::Wallpaper => Picture {
            #[cfg(not(test))]
            path: crate::capture_link::sibling("Wallpapers/Afterglow.png")?,
            #[cfg(test)]
            path: PathBuf::from(env!("CARGO_MANIFEST_DIR"))
                .parent()?
                .join("Wallpapers")
                .join("Afterglow.png"),
            position: DWPOS_FILL,
            color: 0,
        },
        None => return None,
    };
    let pixels = picture.raster(monitor)?;
    let (w, h) = (monitor[2] as usize, monitor[3] as usize);
    Backdrop::new(w, h, w * 4, &pixels, scale).ok()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn signed_stacked_displays_and_spanning_fallback() {
        let upper = [-780, -1440, 2560, 1440];
        assert_eq!(relative([-136, -1407, 584, 148], upper), Some([644, 33]));
        assert_eq!(relative([-780, -1440, 2560, 1440], upper), Some([0, 0]));
        assert_eq!(relative([0, -5, 200, 80], upper), None);
        assert_eq!(relative([-781, -600, 200, 80], upper), None);
        assert_eq!(relative([i32::MAX, -100, 200, 80], upper), None);
        assert_eq!(relative([-136, -1407, 584, 148], [0, 0, 2560, 1440]), None);
    }

    #[test]
    fn wallpaper_position_preserves_crops_and_letterboxing() {
        assert_eq!(
            placement([1600, 900], [1000, 1000], DWPOS_FILL),
            Some([0, -350, 1600, 1600])
        );
        assert_eq!(
            placement([1600, 900], [1000, 1000], DWPOS_FIT),
            Some([350, 0, 900, 900])
        );
        assert_eq!(
            placement([1600, 900], [1000, 1000], DWPOS_CENTER),
            Some([300, -50, 1000, 1000])
        );
        assert_eq!(
            placement([1600, 900], [1000, 1000], DWPOS_STRETCH),
            Some([0, 0, 1600, 900])
        );
        assert_eq!(placement([1080, 1920], [0, 1], DWPOS_FILL), None);
    }
}
