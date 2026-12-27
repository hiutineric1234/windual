use crate::library::wide;
use std::{cell::RefCell, collections::HashMap, ffi::c_void, mem::size_of};
use windows::{
    core::{w, Result, PCWSTR},
    Win32::{
        Foundation::RECT,
        Graphics::{
            Direct2D::{Common::*, *},
            DirectWrite::*,
            Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM,
            Gdi::*,
            Imaging::*,
        },
        Storage::FileSystem::FILE_FLAGS_AND_ATTRIBUTES,
        System::Com::{CoCreateInstance, CLSCTX_INPROC_SERVER},
        UI::{
            Controls::{IImageList, ILD_TRANSPARENT},
            Shell::*,
            WindowsAndMessaging::DestroyIcon,
        },
    },
};
use windows_numerics::Vector2;

/// Reproduce the native edit's background request while the host is borrowed.
/// A hidden edit does not paint itself, so apply the returned brush to an
/// offscreen bitmap and inspect its bottom edge at several scaled heights.
#[cfg(test)]
pub fn check_edit_padding(
    handler: unsafe extern "system" fn(
        windows::Win32::Foundation::HWND,
        u32,
        windows::Win32::Foundation::WPARAM,
        windows::Win32::Foundation::LPARAM,
    ) -> windows::Win32::Foundation::LRESULT,
    id: usize,
    expected: windows::Win32::Foundation::COLORREF,
) {
    use windows::Win32::{
        Foundation::*,
        UI::{Controls::SetWindowTheme, WindowsAndMessaging::*},
    };
    unsafe {
        let width = 180;
        let height = 48;
        let host = CreateWindowExW(
            WINDOW_EX_STYLE::default(),
            w!("STATIC"),
            w!(""),
            WS_POPUP,
            0,
            0,
            width,
            height,
            None,
            None,
            None,
            None,
        )
        .unwrap();
        let edit = CreateWindowExW(
            WINDOW_EX_STYLE::default(),
            w!("EDIT"),
            w!("fs"),
            WS_CHILD | WS_VISIBLE | WINDOW_STYLE(ES_AUTOHSCROLL as u32),
            0,
            0,
            width,
            height,
            Some(host),
            Some(HMENU(id as _)),
            None,
            None,
        )
        .unwrap();
        let _ = SetWindowTheme(edit, w!(""), w!(""));
        let device = GetDC(Some(host));
        let dc = CreateCompatibleDC(Some(device));
        let pixels = CreateCompatibleBitmap(device, width, height);
        let old = SelectObject(dc, pixels.into());
        let mut correct = true;
        for h in [23, 29, 35, 46] {
            let _ = MoveWindow(edit, 0, 0, width, h, false);
            let rect = RECT {
                left: 0,
                top: 0,
                right: width,
                bottom: h,
            };
            FillRect(dc, &rect, HBRUSH(GetStockObject(WHITE_BRUSH).0));
            SetBkColor(dc, COLORREF(0xffffff));
            SetDCBrushColor(dc, COLORREF(0xffffff));
            let brush = handler(
                host,
                WM_CTLCOLOREDIT,
                WPARAM(dc.0 as _),
                LPARAM(edit.0 as _),
            );
            correct &= brush.0 != 0 && GetBkColor(dc) == expected;
            correct &= FillRect(dc, &rect, HBRUSH(brush.0 as _)) != 0;
            correct &= (0..width).all(|x| GetPixel(dc, x, h - 1) == expected);
        }
        SelectObject(dc, old);
        let _ = DeleteObject(pixels.into());
        let _ = DeleteDC(dc);
        ReleaseDC(Some(host), device);
        let _ = DestroyWindow(host);
        assert!(correct, "Unexpected bottom line in edit control {id}");
    }
}

pub type Color = u32;
pub fn rgba(c: Color, a: u8) -> Color {
    c & 0xffffff | ((a as u32) << 24)
}
pub fn mix(a: Color, b: Color, amount: f32) -> Color {
    let mut c = 0u32;
    for shift in [0, 8, 16, 24] {
        let x = ((a >> shift) & 255) as f32;
        let y = ((b >> shift) & 255) as f32;
        c |= ((x + (y - x) * amount).round() as u32) << shift;
    }
    c
}
fn col(c: u32) -> D2D1_COLOR_F {
    D2D1_COLOR_F {
        a: (c >> 24) as f32 / 255.,
        r: ((c >> 16) & 255) as f32 / 255.,
        g: ((c >> 8) & 255) as f32 / 255.,
        b: (c & 255) as f32 / 255.,
    }
}
pub fn pt(x: f32, y: f32) -> Vector2 {
    Vector2 { X: x, Y: y }
}
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Rect {
    pub x: f32,
    pub y: f32,
    pub w: f32,
    pub h: f32,
}
pub const fn rect(x: f32, y: f32, w: f32, h: f32) -> Rect {
    Rect { x, y, w, h }
}
impl Rect {
    pub fn r(self) -> f32 {
        self.x + self.w
    }
    pub fn b(self) -> f32 {
        self.y + self.h
    }
    pub fn cx(self) -> f32 {
        self.x + self.w / 2.
    }
    pub fn cy(self) -> f32 {
        self.y + self.h / 2.
    }
    pub fn inset(self, d: f32) -> Self {
        rect(self.x + d, self.y + d, self.w - 2. * d, self.h - 2. * d)
    }
    pub fn shift(self, x: f32, y: f32) -> Self {
        rect(self.x + x, self.y + y, self.w, self.h)
    }
    pub fn contains(self, x: f32, y: f32) -> bool {
        x >= self.x && x < self.r() && y >= self.y && y < self.b()
    }
    pub fn raw(self) -> D2D_RECT_F {
        D2D_RECT_F {
            left: self.x,
            top: self.y,
            right: self.r(),
            bottom: self.b(),
        }
    }
    fn rounded(self, r: f32) -> D2D1_ROUNDED_RECT {
        D2D1_ROUNDED_RECT {
            rect: self.raw(),
            radiusX: r,
            radiusY: r,
        }
    }
}

struct Buffer {
    dc: HDC,
    bitmap: HBITMAP,
    old: HGDIOBJ,
    pixels: *mut c_void,
    w: i32,
    h: i32,
}
impl Buffer {
    fn new(w: i32, h: i32) -> Result<Self> {
        let mut info = BITMAPINFO::default();
        info.bmiHeader = BITMAPINFOHEADER {
            biSize: size_of::<BITMAPINFOHEADER>() as u32,
            biWidth: w,
            biHeight: -h,
            biPlanes: 1,
            biBitCount: 32,
            ..Default::default()
        };
        unsafe {
            let mut pixels = std::ptr::null_mut();
            let bitmap = CreateDIBSection(None, &info, DIB_RGB_COLORS, &mut pixels, None, 0)?;
            let dc = CreateCompatibleDC(None);
            let old = SelectObject(dc, bitmap.into());
            Ok(Self {
                dc,
                bitmap,
                old,
                pixels,
                w,
                h,
            })
        }
    }
}
impl Drop for Buffer {
    fn drop(&mut self) {
        unsafe {
            SelectObject(self.dc, self.old);
            let _ = DeleteObject(self.bitmap.into());
            let _ = DeleteDC(self.dc);
        }
    }
}

/// Owned by the picker for the lifetime of one frozen selection.
pub struct Uploaded(ID2D1Bitmap);

pub struct Canvas {
    factory: ID2D1Factory,
    rt: ID2D1DCRenderTarget,
    text: IDWriteFactory,
    ink: ID2D1SolidColorBrush,
    wic: IWICImagingFactory,
    fonts: RefCell<HashMap<(i32, i32), IDWriteTextFormat>>,
    icons: RefCell<HashMap<String, Option<ID2D1Bitmap>>>,
    scale: f32,
    lenses: RefCell<std::collections::VecDeque<(windual_glass::Lens, usize, ID2D1Bitmap)>>,
    surface: Buffer,
}
impl Canvas {
    pub fn new() -> Result<Self> {
        unsafe {
            let factory: ID2D1Factory = D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, None)?;
            let text = DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED)?;
            let wic = CoCreateInstance(&CLSID_WICImagingFactory, None, CLSCTX_INPROC_SERVER)?;
            let rt = factory.CreateDCRenderTarget(&D2D1_RENDER_TARGET_PROPERTIES {
                pixelFormat: D2D1_PIXEL_FORMAT {
                    format: DXGI_FORMAT_B8G8R8A8_UNORM,
                    alphaMode: D2D1_ALPHA_MODE_PREMULTIPLIED,
                },
                ..Default::default()
            })?;
            let ink = rt.CreateSolidColorBrush(&col(0xffffffff), None)?;
            Ok(Self {
                factory,
                rt,
                ink,
                text,
                wic,
                fonts: Default::default(),
                icons: Default::default(),
                scale: 1.,
                lenses: Default::default(),
                surface: Buffer::new(1, 1)?,
            })
        }
    }
    pub fn begin(&mut self, w: i32, h: i32, dpi: f32) -> Result<()> {
        self.scale = dpi / 96.;
        if self.surface.w != w || self.surface.h != h {
            self.surface = Buffer::new(w, h)?;
        }
        unsafe {
            self.rt.BindDC(
                self.surface.dc,
                &RECT {
                    left: 0,
                    top: 0,
                    right: w,
                    bottom: h,
                },
            )?;
            self.rt.SetDpi(dpi, dpi);
            self.rt.BeginDraw();
            self.rt
                .SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            self.rt.Clear(Some(&col(0)));
        }
        Ok(())
    }
    pub fn finish(&self) -> Result<()> {
        unsafe { self.rt.EndDraw(None, None) }
    }
    /// Per-pixel alpha keeps the wallpaper and shell hit targets intact in
    /// the space around each rounded card.
    pub fn present_widget(&self, hwnd: windows::Win32::Foundation::HWND) -> Result<()> {
        use windows::Win32::{
            Foundation::{COLORREF, POINT, SIZE},
            UI::WindowsAndMessaging::{UpdateLayeredWindow, ULW_ALPHA},
        };
        let blend = BLENDFUNCTION {
            BlendOp: AC_SRC_OVER as u8,
            BlendFlags: 0,
            SourceConstantAlpha: 255,
            AlphaFormat: AC_SRC_ALPHA as u8,
        };
        let size = SIZE {
            cx: self.surface.w,
            cy: self.surface.h,
        };
        unsafe {
            UpdateLayeredWindow(
                hwnd,
                None,
                None,
                Some(&size),
                Some(self.surface.dc),
                Some(&POINT::default()),
                COLORREF(0),
                Some(&blend),
                ULW_ALPHA,
            )
        }
    }
    pub fn blit(&self, dc: HDC) {
        unsafe {
            let _ = BitBlt(
                dc,
                0,
                0,
                self.surface.w,
                self.surface.h,
                Some(self.surface.dc),
                0,
                0,
                SRCCOPY,
            );
        }
    }
    /// Borrow the finished, top-down premultiplied BGRA surface.
    pub fn pixels(&self) -> &[u8] {
        let b = &self.surface;
        unsafe {
            std::slice::from_raw_parts(b.pixels.cast::<u8>(), b.w as usize * b.h as usize * 4)
        }
    }
    pub fn dump(&self, path: &std::path::Path) -> std::io::Result<()> {
        let b = &self.surface;
        let size = (b.w * b.h * 4) as usize;
        let mut bytes = Vec::with_capacity(size + 54);
        bytes.extend_from_slice(b"BM");
        for value in [
            54 + size as i32,
            0,
            54,
            40,
            b.w,
            -b.h,
            0x200001,
            0,
            size as i32,
            0,
            0,
            0,
            0,
        ] {
            bytes.extend(value.to_le_bytes());
        }
        let pixels = self.pixels();
        for p in pixels.chunks_exact(4) {
            for i in 0..3 {
                bytes
                    .push(p[i].saturating_add(((255 - p[3]) as f32 * [0.17, 0.08, 0.13][i]) as u8));
            }
            bytes.push(255);
        }
        std::fs::write(path, bytes)
    }
    pub fn clip(&self, r: Rect) {
        unsafe {
            self.rt
                .PushAxisAlignedClip(&r.raw(), D2D1_ANTIALIAS_MODE_ALIASED);
        }
    }
    pub fn unclip(&self) {
        unsafe { self.rt.PopAxisAlignedClip() }
    }
    fn pen(&self, c: Color) -> &ID2D1SolidColorBrush {
        unsafe {
            self.ink.SetColor(&col(c));
        }
        &self.ink
    }
    pub fn fill(&self, r: Rect, radius: f32, c: Color) {
        unsafe {
            if radius <= 0. {
                self.rt.FillRectangle(&r.raw(), self.pen(c));
            } else {
                self.rt
                    .FillRoundedRectangle(&r.rounded(radius), self.pen(c));
            }
        }
    }
    pub fn stroke(&self, r: Rect, radius: f32, c: Color, w: f32) {
        unsafe {
            self.rt
                .DrawRoundedRectangle(&r.rounded(radius), self.pen(c), w, None);
        }
    }
    pub fn line(&self, x: f32, y: f32, x1: f32, y1: f32, c: Color, w: f32) {
        unsafe {
            self.rt.DrawLine(pt(x, y), pt(x1, y1), self.pen(c), w, None);
        }
    }
    pub fn dot(&self, x: f32, y: f32, r: f32, c: Color) {
        unsafe {
            self.rt.FillEllipse(
                &D2D1_ELLIPSE {
                    point: pt(x, y),
                    radiusX: r,
                    radiusY: r,
                },
                self.pen(c),
            );
        }
    }
    pub fn ring(&self, x: f32, y: f32, r: f32, c: Color, w: f32) {
        unsafe {
            self.rt.DrawEllipse(
                &D2D1_ELLIPSE {
                    point: pt(x, y),
                    radiusX: r,
                    radiusY: r,
                },
                self.pen(c),
                w,
                None,
            );
        }
    }
    pub fn polygon(&self, points: &[(f32, f32)], color: Color) {
        if points.len() < 3 {
            return;
        }
        unsafe {
            let Ok(path) = self.factory.CreatePathGeometry() else {
                return;
            };
            let Ok(sink) = path.Open() else { return };
            sink.BeginFigure(pt(points[0].0, points[0].1), D2D1_FIGURE_BEGIN_FILLED);
            for &(x, y) in &points[1..] {
                sink.AddLine(pt(x, y));
            }
            sink.EndFigure(D2D1_FIGURE_END_CLOSED);
            if sink.Close().is_ok() {
                self.rt.FillGeometry(&path, self.pen(color), None)
            }
        }
    }
    fn stops(&self, from: Color, to: Color) -> Result<ID2D1GradientStopCollection> {
        unsafe {
            self.rt.CreateGradientStopCollection(
                &[
                    D2D1_GRADIENT_STOP {
                        position: 0.,
                        color: col(from),
                    },
                    D2D1_GRADIENT_STOP {
                        position: 1.,
                        color: col(to),
                    },
                ],
                D2D1_GAMMA_2_2,
                D2D1_EXTEND_MODE_CLAMP,
            )
        }
    }
    pub fn gradient(&self, r: Rect, corner: f32, from: Color, to: Color) {
        unsafe {
            if let Ok(s) = self.stops(from, to) {
                let props = D2D1_LINEAR_GRADIENT_BRUSH_PROPERTIES {
                    startPoint: pt(r.x, r.y),
                    endPoint: pt(r.x + r.w * 0.46, r.b()),
                };
                if let Ok(brush) = self.rt.CreateLinearGradientBrush(&props, None, &s) {
                    self.rt.FillRoundedRectangle(&r.rounded(corner), &brush);
                }
            }
        }
    }
    pub fn glow(&self, x: f32, y: f32, w: f32, h: f32, color: Color) {
        unsafe {
            if let Ok(s) = self.stops(color, rgba(color, 0)) {
                let props = D2D1_RADIAL_GRADIENT_BRUSH_PROPERTIES {
                    center: pt(x, y),
                    radiusX: w,
                    radiusY: h,
                    ..Default::default()
                };
                if let Ok(brush) = self.rt.CreateRadialGradientBrush(&props, None, &s) {
                    self.rt
                        .FillRectangle(&rect(x - w, y - h, w * 2., h * 2.).raw(), &brush);
                }
            }
        }
    }
    pub fn label(&self, r: Rect, s: &str, size: f32, weight: i32, c: Color, align: i32) {
        if r.w <= 0. || s.is_empty() {
            return;
        }
        let glyph = weight == 0;
        let key = ((size * 10.) as i32, weight);
        unsafe {
            let mut cache = self.fonts.borrow_mut();
            if let std::collections::hash_map::Entry::Vacant(entry) = cache.entry(key) {
                let face = if glyph {
                    w!("Segoe Fluent Icons")
                } else {
                    w!("Segoe UI Variable Text")
                };
                let Ok(f) = self.text.CreateTextFormat(
                    face,
                    None,
                    DWRITE_FONT_WEIGHT(if glyph { 400 } else { weight }),
                    DWRITE_FONT_STYLE_NORMAL,
                    DWRITE_FONT_STRETCH_NORMAL,
                    size,
                    w!("en-us"),
                ) else {
                    return;
                };
                let _ = f.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
                let _ = f.SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
                if let Ok(sign) = self.text.CreateEllipsisTrimmingSign(&f) {
                    let _ = f.SetTrimming(
                        &DWRITE_TRIMMING {
                            granularity: DWRITE_TRIMMING_GRANULARITY_CHARACTER,
                            ..Default::default()
                        },
                        &sign,
                    );
                }
                entry.insert(f);
            }
            let f = &cache[&key];
            let _ = f.SetTextAlignment(if align == 0 {
                DWRITE_TEXT_ALIGNMENT_LEADING
            } else if align == 1 {
                DWRITE_TEXT_ALIGNMENT_CENTER
            } else {
                DWRITE_TEXT_ALIGNMENT_TRAILING
            });
            self.rt.DrawText(
                &s.encode_utf16().collect::<Vec<_>>(),
                f,
                &r.raw(),
                self.pen(c),
                D2D1_DRAW_TEXT_OPTIONS_CLIP | D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT,
                DWRITE_MEASURING_MODE_NATURAL,
            );
        }
    }
    pub fn glyph(&self, r: Rect, c: char, size: f32, color: Color) {
        self.label(r, &c.to_string(), size, 0, color, 1)
    }
    fn icon_from_file(&self, target: &str) -> Option<ID2D1Bitmap> {
        unsafe {
            let mut info = SHFILEINFOW::default();
            if SHGetFileInfoW(
                PCWSTR(wide(target).as_ptr()),
                FILE_FLAGS_AND_ATTRIBUTES(0),
                Some(&mut info),
                size_of::<SHFILEINFOW>() as u32,
                SHGFI_SYSICONINDEX,
            ) == 0
            {
                return None;
            }
            let list: IImageList = SHGetImageList(SHIL_EXTRALARGE as i32).ok()?;
            let icon = list.GetIcon(info.iIcon, ILD_TRANSPARENT.0).ok()?;
            let source = self.wic.CreateBitmapFromHICON(icon);
            let _ = DestroyIcon(icon);
            let converter = self.wic.CreateFormatConverter().ok()?;
            converter
                .Initialize(
                    &source.ok()?,
                    &GUID_WICPixelFormat32bppPBGRA,
                    WICBitmapDitherTypeNone,
                    None,
                    0.,
                    WICBitmapPaletteTypeCustom,
                )
                .ok()?;
            self.rt.CreateBitmapFromWicBitmap(&converter, None).ok()
        }
    }
    /// Cache the uploaded overlay on this render target, shared by every
    /// widget. Redrawing a live graph must not recalculate its glass edge.
    pub fn lens(&self, r: Rect, radius: f32, accent: Color, secondary: Color, material: usize) {
        let scale = self.scale;
        let key = windual_glass::Lens {
            width: (r.w * scale).round() as u32,
            height: (r.h * scale).round() as u32,
            radius: radius * scale,
            scale,
            accent,
            secondary,
            material,
        };
        const MAX: usize = 12 * 1024 * 1024;
        let Some(size) = key.size().filter(|n| *n <= MAX) else {
            return;
        };
        let mut cache = self.lenses.borrow_mut();
        let entry = if let Some(i) = cache.iter().position(|(k, _, _)| *k == key) {
            cache.remove(i).unwrap()
        } else {
            let mut used = cache.iter().map(|item| item.1).sum::<usize>();
            while used + size > MAX || cache.len() >= 32 {
                let Some((_, n, _)) = cache.pop_back() else {
                    break;
                };
                used -= n;
            }
            let mut bytes = vec![0; size];
            if !key.render(&mut bytes) {
                return;
            }
            let Some(image) = self.from_bgra(key.width, key.height, &bytes) else {
                return;
            };
            (key, size, image)
        };
        unsafe {
            self.rt.DrawBitmap(
                &entry.2,
                Some(&r.raw()),
                1.,
                D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
                None,
            );
        }
        cache.push_front(entry);
    }
    fn from_bgra(&self, width: u32, height: u32, bytes: &[u8]) -> Option<ID2D1Bitmap> {
        unsafe {
            let wic = self
                .wic
                .CreateBitmapFromMemory(
                    width,
                    height,
                    &GUID_WICPixelFormat32bppPBGRA,
                    4 * width,
                    bytes,
                )
                .ok()?;
            self.rt.CreateBitmapFromWicBitmap(&wic, None).ok()
        }
    }
    pub fn artwork(&self, r: Rect, bytes: &[u8]) -> bool {
        self.image(r, 128, 128, bytes)
    }
    pub fn upload(&self, width: u32, height: u32, bytes: &[u8]) -> Option<Uploaded> {
        if width == 0
            || height == 0
            || width > 32768
            || height > 32768
            || bytes.len() != width as usize * height as usize * 4
        {
            return None;
        }
        self.from_bgra(width, height, bytes).map(Uploaded)
    }
    pub fn draw_upload(&self, r: Rect, image: &Uploaded) {
        unsafe {
            self.rt.DrawBitmap(
                &image.0,
                Some(&r.raw()),
                1.,
                D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
                None,
            );
        }
    }
    pub fn image(&self, r: Rect, width: u32, height: u32, bytes: &[u8]) -> bool {
        let Some(image) = self.upload(width, height, bytes) else {
            return false;
        };
        self.draw_upload(r, &image);
        true
    }
    pub fn file_icon(&self, r: Rect, target: &str) -> bool {
        let mut map = self.icons.borrow_mut();
        if map.len() > 320 {
            map.clear()
        }
        let icon = map
            .entry(target.to_owned())
            .or_insert_with(|| self.icon_from_file(target));
        if let Some(image) = icon {
            unsafe {
                self.rt.DrawBitmap(
                    &*image,
                    Some(&r.raw()),
                    1.,
                    D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
                    None,
                );
            }
            true
        } else {
            false
        }
    }
}
