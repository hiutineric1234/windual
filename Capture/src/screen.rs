//! Native, physical-pixel capture. Screen coordinates may be negative.
use crate::paint::{rect, Rect};
use std::mem::size_of;
use windows::Win32::{
    Foundation::{LPARAM, POINT, RECT},
    Graphics::Gdi::*,
    UI::{
        HiDpi::{GetDpiForMonitor, MDT_EFFECTIVE_DPI},
        WindowsAndMessaging::*,
    },
};

#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
pub struct Area {
    pub x: i32,
    pub y: i32,
    pub w: i32,
    pub h: i32,
}
impl Area {
    pub fn new(x: i32, y: i32, w: i32, h: i32) -> Self {
        Self { x, y, w, h }
    }
    pub fn from(r: RECT) -> Self {
        Self::new(r.left, r.top, r.right - r.left, r.bottom - r.top)
    }
    pub fn right(self) -> i32 {
        self.x + self.w
    }
    pub fn bottom(self) -> i32 {
        self.y + self.h
    }
    pub fn local(self) -> Self {
        Self::new(0, 0, self.w, self.h)
    }
    pub fn rect(self) -> Rect {
        rect(self.x as f32, self.y as f32, self.w as f32, self.h as f32)
    }
    pub fn drag(self, a: (i32, i32), b: (i32, i32)) -> Self {
        let x = a.0.min(b.0).clamp(self.x, self.right());
        let y = a.1.min(b.1).clamp(self.y, self.bottom());
        let r = a.0.max(b.0).clamp(self.x, self.right());
        let d = a.1.max(b.1).clamp(self.y, self.bottom());
        Self::new(x, y, r - x, d - y)
    }
    pub fn move_by(self, x: i32, y: i32) -> Self {
        Self::new(self.x + x, self.y + y, self.w, self.h)
    }
    pub fn fit(self, width: i32, height: i32) -> Self {
        Self::new(
            self.x + ((self.w - width) / 2).max(0),
            self.y + ((self.h - height) / 2).max(0),
            self.w.min(width),
            self.h.min(height),
        )
    }
    pub fn gif_size(self) -> (i32, i32) {
        let s = (1280. / self.w.max(self.h) as f64)
            .min((921600. / (self.w as f64 * self.h as f64)).sqrt())
            .min(1.);
        (
            (self.w as f64 * s).floor().max(1.) as i32,
            (self.h as f64 * s).floor().max(1.) as i32,
        )
    }
    pub fn controls(self, work: Self, width: i32, height: i32) -> Self {
        let mid = self.x + (self.w - width) / 2;
        let x = mid.clamp(work.x, (work.right() - width).max(work.x));
        let y = if self.bottom() + height + 12 <= work.bottom() {
            self.bottom() + 12
        } else if self.y - height - 12 >= work.y {
            self.y - height - 12
        } else {
            work.bottom() - height - 14
        };
        Self::new(x, y.max(work.y), width, height)
    }
}
#[derive(Clone, Copy, Debug)]
pub struct Screen {
    pub bounds: Area,
    pub work: Area,
    pub scale: f32,
}
impl Screen {
    fn get(handle: HMONITOR) -> Option<Self> {
        let mut m = MONITORINFO {
            cbSize: size_of::<MONITORINFO>() as u32,
            ..Default::default()
        };
        let (mut dx, mut dy) = (96, 96);
        unsafe {
            if !GetMonitorInfoW(handle, &mut m).as_bool() {
                return None;
            }
            let _ = GetDpiForMonitor(handle, MDT_EFFECTIVE_DPI, &mut dx, &mut dy);
        }
        Some(Self {
            bounds: Area::from(m.rcMonitor),
            work: Area::from(m.rcWork),
            scale: (dx as f32 / 96.).clamp(0.75, 5.),
        })
    }
    pub fn all() -> Vec<Self> {
        unsafe extern "system" fn collect(
            m: HMONITOR,
            _: HDC,
            _: *mut RECT,
            data: LPARAM,
        ) -> windows::core::BOOL {
            if let Some(item) = Screen::get(m) {
                let list = &mut *(data.0 as *mut Vec<Screen>);
                if !list.iter().any(|s| s.bounds == item.bounds) {
                    list.push(item);
                }
            }
            true.into()
        }
        let mut list = Vec::new();
        unsafe {
            let _ =
                EnumDisplayMonitors(None, None, Some(collect), LPARAM(&mut list as *mut _ as _));
        }
        list
    }
    pub fn cursor() -> Self {
        unsafe {
            let mut xy = POINT::default();
            let _ = GetCursorPos(&mut xy);
            Self::get(MonitorFromPoint(xy, MONITOR_DEFAULTTONEAREST)).unwrap_or_else(|| {
                let bounds = Area::new(
                    0,
                    0,
                    GetSystemMetrics(SM_CXSCREEN),
                    GetSystemMetrics(SM_CYSCREEN),
                );
                Self {
                    bounds,
                    work: bounds,
                    scale: 1.,
                }
            })
        }
    }
}

#[derive(Clone, Default)]
pub struct Image {
    pub w: u32,
    pub h: u32,
    pub pixels: Vec<u8>,
}
impl Image {
    pub fn bounds(&self) -> Area {
        Area::new(0, 0, self.w as i32, self.h as i32)
    }
    pub fn crop(&self, r: Area) -> Self {
        let r = self.bounds().drag((r.x, r.y), (r.right(), r.bottom()));
        let mut out = Vec::with_capacity(r.w as usize * r.h as usize * 4);
        for y in r.y..r.bottom() {
            let start = (y as usize * self.w as usize + r.x as usize) * 4;
            out.extend_from_slice(&self.pixels[start..start + r.w as usize * 4]);
        }
        Self {
            w: r.w as u32,
            h: r.h as u32,
            pixels: out,
        }
    }
    pub fn capture(r: Area, cursor: bool, video: bool) -> Result<Self, String> {
        let size = if video { r.gif_size() } else { (r.w, r.h) };
        let mut source = Grabber::new(r, size, cursor)?;
        source.image()
    }
}

/// The recording thread owns one top-down DIB and one compatible DC. In
/// particular a full-screen MP4 does not allocate a 4K bitmap on every tick.
pub struct Grabber {
    area: Area,
    w: i32,
    h: i32,
    cursor: bool,
    dc: HDC,
    bitmap: HBITMAP,
    old: HGDIOBJ,
    bits: *mut u8,
}
impl Drop for Grabber {
    fn drop(&mut self) {
        unsafe {
            SelectObject(self.dc, self.old);
            let _ = DeleteObject(self.bitmap.into());
            let _ = DeleteDC(self.dc);
        }
    }
}
impl Grabber {
    pub fn new(r: Area, (w, h): (i32, i32), cursor: bool) -> Result<Self, String> {
        if w < 1 || h < 1 || w > 32768 || h > 32768 || i64::from(w) * i64::from(h) > 90_000_000 {
            return Err("Unsupported capture size.".into());
        }
        let info = BITMAPINFO {
            bmiHeader: BITMAPINFOHEADER {
                biSize: size_of::<BITMAPINFOHEADER>() as u32,
                biWidth: w,
                biHeight: -h,
                biPlanes: 1,
                biBitCount: 32,
                ..Default::default()
            },
            ..Default::default()
        };
        unsafe {
            let mut bits = std::ptr::null_mut();
            let bitmap = CreateDIBSection(None, &info, DIB_RGB_COLORS, &mut bits, None, 0)
                .map_err(|e| e.to_string())?;
            let dc = CreateCompatibleDC(None);
            if dc.is_invalid() || bits.is_null() {
                let _ = DeleteObject(bitmap.into());
                let _ = DeleteDC(dc);
                return Err("Windows could not allocate a screen buffer.".into());
            }
            let old = SelectObject(dc, bitmap.into());
            let this = Self {
                area: r,
                w,
                h,
                cursor,
                dc,
                bitmap,
                old,
                bits: bits.cast(),
            };
            if old.is_invalid() {
                return Err("Windows could not select the screen buffer.".into());
            }
            SetStretchBltMode(dc, HALFTONE);
            let _ = SetBrushOrgEx(dc, 0, 0, None);
            Ok(this)
        }
    }
    pub fn grab(&mut self) -> Result<&[u8], String> {
        let (r, w, h, dc) = (self.area, self.w, self.h, self.dc);
        unsafe {
            let src = GetDC(None);
            if src.is_invalid() {
                return Err("The display is not available.".into());
            }
            let ok = if (w, h) == (r.w, r.h) {
                BitBlt(dc, 0, 0, w, h, Some(src), r.x, r.y, SRCCOPY | CAPTUREBLT).is_ok()
            } else {
                StretchBlt(
                    dc,
                    0,
                    0,
                    w,
                    h,
                    Some(src),
                    r.x,
                    r.y,
                    r.w,
                    r.h,
                    SRCCOPY | CAPTUREBLT,
                )
                .as_bool()
            };
            ReleaseDC(None, src);
            if !ok {
                return Err("Windows could not read this area.".into());
            }
            if self.cursor {
                pointer(dc, r, w, h);
            }
            let _ = GdiFlush();
            Ok(std::slice::from_raw_parts(
                self.bits,
                self.w as usize * self.h as usize * 4,
            ))
        }
    }
    pub fn image(&mut self) -> Result<Image, String> {
        let mut pixels = self.grab()?.to_vec();
        for a in pixels.iter_mut().skip(3).step_by(4) {
            *a = 255;
        }
        Ok(Image {
            w: self.w as u32,
            h: self.h as u32,
            pixels,
        })
    }
}
unsafe fn pointer(dc: HDC, r: Area, w: i32, h: i32) {
    let mut cursor = CURSORINFO {
        cbSize: size_of::<CURSORINFO>() as u32,
        ..Default::default()
    };
    if GetCursorInfo(&mut cursor).is_err() || cursor.flags != CURSOR_SHOWING {
        return;
    }
    let mut icon = ICONINFO::default();
    let handle = HICON(cursor.hCursor.0);
    if GetIconInfo(handle, &mut icon).is_err() {
        return;
    }
    let at = cursor.ptScreenPos;
    let mut bm = BITMAP::default();
    let mask = icon.hbmColor.is_invalid();
    let bitmap = if mask { icon.hbmMask } else { icon.hbmColor };
    if GetObjectW(
        bitmap.into(),
        size_of::<BITMAP>() as _,
        Some((&mut bm as *mut BITMAP).cast()),
    ) > 0
    {
        let x = (at.x - r.x - icon.xHotspot as i32) * w / r.w;
        let y = (at.y - r.y - icon.yHotspot as i32) * h / r.h;
        let ch = if mask { bm.bmHeight / 2 } else { bm.bmHeight };
        let _ = DrawIconEx(
            dc,
            x,
            y,
            handle,
            (bm.bmWidth * w / r.w).max(1),
            (ch * h / r.h).max(1),
            0,
            None,
            DI_NORMAL,
        );
    }
    let _ = DeleteObject(icon.hbmMask.into());
    if !mask {
        let _ = DeleteObject(icon.hbmColor.into());
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn negative_monitors_reverse_drag_and_recorder() {
        let upper = Area::new(-780, -1440, 2560, 1440);
        assert_eq!(
            upper.drag((136, 400), (-800, -52)),
            Area::new(-780, -52, 916, 52)
        );
        let card = Area::new(-660, -478, 750, 440).controls(upper, 420, 60);
        assert!(card.bottom() <= -478 && card.x >= -780);
        assert_eq!(upper.gif_size(), (1280, 720));
        assert_eq!(Area::new(0, 0, 400, 720).gif_size(), (400, 720));
    }
    #[test]
    fn region_has_only_selected_pixels() {
        let image = Image {
            w: 3,
            h: 2,
            pixels: (0..24).collect(),
        };
        assert_eq!(
            image.crop(Area::new(1, 0, 1, 2)).pixels,
            vec![4, 5, 6, 7, 16, 17, 18, 19]
        );
    }
}
