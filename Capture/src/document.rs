//! An editable document keeps the original pixels and a short list of marks.
//! GIF frames are kept LZW-compressed. Only the displayed frame is decoded.
use crate::{
    link,
    paint::{rect, Canvas, Color, Rect},
    screen::{Area, Image},
};
use gif::{streaming_decoder::FrameDecoder, ColorOutput, DecodeOptions, Encoder, Frame, Repeat};
use std::{
    sync::Arc,
    time::{Duration, Instant},
};

#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum Tool {
    Crop,
    Pen,
    Arrow,
    Box,
    Text,
    Redact,
}
pub const TOOLS: [(Tool, char, &str); 6] = [
    (Tool::Crop, '\u{e7a8}', "Crop"),
    (Tool::Pen, '\u{edfb}', "Pen"),
    (Tool::Arrow, '\u{e74a}', "Arrow"),
    (Tool::Box, '\u{e739}', "Box"),
    (Tool::Text, '\u{e8d2}', "Text"),
    (Tool::Redact, '\u{e72e}', "Redact"),
];
pub const COLORS: [Color; 6] = [
    0xffff587c, 0xffffc95c, 0xff65f6be, 0xff71b5ff, 0xffffffff, 0xff0b0b10,
];
pub type XY = (f32, f32);
const REDACTION: Color = 0xff12121a;
#[derive(Clone)]
pub struct Mark {
    pub tool: Tool,
    pub points: Vec<XY>,
    pub color: Color,
    pub weight: f32,
    pub padding: u8,
    pub text: String,
}
impl Mark {
    pub fn new(tool: Tool, at: XY, color: Color, weight: f32) -> Self {
        Self {
            tool,
            points: vec![at],
            color,
            weight,
            padding: 0,
            text: String::new(),
        }
    }
    pub fn extend(&mut self, at: XY) {
        if self.tool == Tool::Pen {
            let (x, y) = *self.points.last().unwrap();
            if self.points.len() < 20000 && (at.0 - x).hypot(at.1 - y) > 0.5 {
                self.points.push(at);
            }
        } else {
            self.points.truncate(1);
            self.points.push(at);
        }
    }
    pub fn bounds(&self) -> Area {
        let (x, y) = self.points[0];
        let (a, b) = *self.points.last().unwrap();
        let l = x.min(a).floor() as i32;
        let t = y.min(b).floor() as i32;
        Area::new(l, t, x.max(a).ceil() as i32 - l, y.max(b).ceil() as i32 - t)
    }
    fn redaction(&self) -> Area {
        let b = self.bounds();
        let margin = i32::from(self.padding.min(8));
        Area::new(
            b.x - margin,
            b.y - margin,
            b.w + 2 * margin,
            b.h + 2 * margin,
        )
    }
    pub fn paint(&self, p: &Canvas, offset: XY, scale: f32) {
        let (ox, oy) = offset;
        let at = |(x, y): XY| (x * scale + ox, y * scale + oy);
        let (x, y) = at(self.points[0]);
        let (a, b) = at(*self.points.last().unwrap());
        let r = rect(x.min(a), y.min(b), (x - a).abs(), (y - b).abs());
        let c = self.color;
        let w = (self.weight * scale).max(0.6);
        match self.tool {
            Tool::Pen => {
                for pair in self.points.windows(2) {
                    let (x, y) = at(pair[0]);
                    let (a, b) = at(pair[1]);
                    p.line(x, y, a, b, c, w);
                }
                for xy in &self.points {
                    let (x, y) = at(*xy);
                    p.dot(x, y, w / 2., c);
                }
            }
            Tool::Arrow => {
                let len = (a - x).hypot(b - y).max(1.);
                let size = (w * 4.6).min(len * 0.52);
                let (u, v) = ((a - x) * size / len, (b - y) * size / len);
                p.line(x, y, a, b, c, w);
                p.dot(a, b, w / 2., c);
                for side in [-0.57, 0.57] {
                    p.line(a, b, a - u + side * v, b - v - side * u, c, w);
                }
            }
            Tool::Box => p.stroke(r, 1., c, w),
            Tool::Redact => {
                let q = self.redaction();
                p.fill(
                    rect(
                        ox + q.x as f32 * scale,
                        oy + q.y as f32 * scale,
                        q.w as f32 * scale,
                        q.h as f32 * scale,
                    ),
                    0.,
                    REDACTION,
                );
            }
            Tool::Crop => {
                p.fill(r, 0., 0x25aee6ff);
                p.stroke(r, 0., 0xffa7eaff, 1.8);
            }
            Tool::Text => {
                let size = (w * 6.).clamp(3., 220.);
                let line = rect(
                    x,
                    y,
                    self.text.chars().count() as f32 * size * 1.05 + 8.,
                    size * 1.55,
                );
                p.label(
                    line.shift(w * 0.38, w * 0.38),
                    &self.text,
                    size,
                    650,
                    0xd014121b,
                    0,
                );
                p.label(line, &self.text, size, 650, c, 0);
            }
        }
    }
}

#[derive(Clone)]
pub enum Edit {
    Mark(Mark),
    Trim(usize, usize),
}
#[derive(Clone)]
pub struct Document {
    pub id: u32,
    pub w: u32,
    pub h: u32,
    original: Option<Arc<Image>>,
    frames: Arc<Vec<Frame<'static>>>,
    pub crop: Area,
    pub first: usize,
    pub last: usize,
    pub revision: u32,
    pub sticker: bool,
    pub history: Vec<Edit>,
    pub cursor: usize,
}
impl Document {
    pub fn still(id: u32, image: Image) -> Self {
        let (w, h) = (image.w, image.h);
        let crop = image.bounds();
        Self {
            id,
            w,
            h,
            original: Some(Arc::new(image)),
            frames: Default::default(),
            crop,
            first: 0,
            last: 0,
            revision: 1,
            sticker: false,
            history: Vec::new(),
            cursor: 0,
        }
    }
    pub fn clip(id: u32, frames: Vec<Frame<'static>>) -> Result<Self, String> {
        let f = frames.first().ok_or("No frames were recorded.")?;
        let (w, h) = (f.width as u32, f.height as u32);
        if frames
            .iter()
            .any(|f| f.width as u32 != w || f.height as u32 != h)
        {
            return Err("The display size changed.".into());
        }
        Ok(Self {
            id,
            w,
            h,
            original: None,
            first: 0,
            last: frames.len() - 1,
            frames: Arc::new(frames),
            crop: Area::new(0, 0, w as i32, h as i32),
            revision: 1,
            sticker: false,
            history: Vec::new(),
            cursor: 0,
        })
    }
    pub fn video(&self) -> bool {
        self.original.is_none()
    }
    pub fn count(&self) -> usize {
        self.frames.len().max(1)
    }
    pub fn delay(&self, n: usize) -> u32 {
        self.frames
            .get(n)
            .map_or(0, |f| (f.delay as u32 * 10).max(20))
    }
    pub fn duration(&self) -> u32 {
        (self.first..=self.last).map(|n| self.delay(n)).sum()
    }
    fn recalc(&mut self) {
        self.crop = Area::new(0, 0, self.w as i32, self.h as i32);
        self.first = 0;
        self.last = self.count() - 1;
        for item in &self.history[..self.cursor] {
            match item {
                Edit::Trim(a, b) => {
                    self.first = *a;
                    self.last = *b;
                }
                Edit::Mark(m) if m.tool == Tool::Crop => {
                    let b = m.bounds();
                    self.crop = self.crop.drag((b.x, b.y), (b.right(), b.bottom()));
                }
                _ => {}
            }
        }
        self.revision = self.revision.wrapping_add(1);
    }
    pub fn apply(&mut self, item: Edit) {
        match &item {
            Edit::Trim(a, b)
                if a > b || *b >= self.count() || (*a, *b) == (self.first, self.last) =>
            {
                return
            }
            Edit::Mark(m) => {
                let b = m.bounds();
                if m.tool == Tool::Text && m.text.trim().is_empty() {
                    return;
                }
                if m.tool == Tool::Crop {
                    let c = self.crop.drag((b.x, b.y), (b.right(), b.bottom()));
                    if c.w < 2 || c.h < 2 || c == self.crop {
                        return;
                    }
                }
                if m.tool == Tool::Redact
                    && (b.w == 0 || b.h == 0 || m.points.first() == m.points.last())
                {
                    return;
                }
                if !matches!(m.tool, Tool::Pen | Tool::Text) && b.w + b.h < 2 {
                    return;
                }
            }
            _ => {}
        }
        self.history.truncate(self.cursor);
        self.history.push(item);
        self.cursor += 1;
        self.recalc();
    }
    pub fn undo(&mut self, redo: bool) {
        if redo && self.cursor < self.history.len() {
            self.cursor += 1;
        } else if !redo && self.cursor > 0 {
            self.cursor -= 1;
        } else {
            return;
        }
        self.recalc();
    }
    pub fn frame(&self, n: usize) -> Result<Arc<Image>, String> {
        if let Some(image) = &self.original {
            return Ok(image.clone());
        }
        let f = self.frames.get(n).ok_or("Frame outside recording.")?;
        let mut options = DecodeOptions::new();
        options.set_color_output(ColorOutput::RGBA);
        let mut decoder = FrameDecoder::new(options);
        let mut pixels = vec![0; self.w as usize * self.h as usize * 4];
        decoder
            .decode_lzw_encoded_frame_into_buffer(f, &mut pixels)
            .map_err(|e| e.to_string())?;
        for pixel in pixels.chunks_exact_mut(4) {
            pixel.swap(0, 2);
        }
        Ok(Arc::new(Image {
            w: self.w,
            h: self.h,
            pixels,
        }))
    }
    pub fn draw(&self, p: &Canvas, image: &Image, r: Rect) -> Result<(), String> {
        let scale = r.w / self.crop.w as f32;
        let offset = (
            r.x - self.crop.x as f32 * scale,
            r.y - self.crop.y as f32 * scale,
        );
        p.clip(r);
        let ok = p.image(
            rect(
                offset.0,
                offset.1,
                self.w as f32 * scale,
                self.h as f32 * scale,
            ),
            image.w,
            image.h,
            &image.pixels,
        );
        // Redactions always cover the other annotations, even ones added later.
        for mask in [false, true] {
            for item in &self.history[..self.cursor] {
                if let Edit::Mark(m) = item {
                    if m.tool != Tool::Crop && (m.tool == Tool::Redact) == mask {
                        m.paint(p, offset, scale);
                    }
                }
            }
        }
        p.unclip();
        if !ok {
            return Err("The image is too large for this display adapter.".into());
        }
        Ok(())
    }
    fn masks(&self) -> impl Iterator<Item = Area> + '_ {
        self.history[..self.cursor].iter().filter_map(|edit| {
            let Edit::Mark(mark) = edit else {
                return None;
            };
            if mark.tool != Tool::Redact {
                return None;
            }
            let b = mark.redaction();
            let clipped = self.crop.drag((b.x, b.y), (b.right(), b.bottom()));
            (clipped.w > 0 && clipped.h > 0).then(|| clipped.move_by(-self.crop.x, -self.crop.y))
        })
    }
    pub fn redactions(&self) -> usize {
        self.masks().count()
    }
    // Write every covered BGRA pixel directly, including its alpha byte.
    // Round outward for previews so small masks survive downsampling.
    fn flatten_masks(&self, image: &mut Image) {
        let w = image.w as usize;
        let h = image.h as usize;
        let cw = self.crop.w as usize;
        let ch = self.crop.h as usize;
        for b in self.masks() {
            let x0 = b.x as usize * w / cw;
            let y0 = b.y as usize * h / ch;
            let x1 = (b.right() as usize * w).div_ceil(cw);
            let y1 = (b.bottom() as usize * h).div_ceil(ch);
            for y in y0..y1 {
                let row = &mut image.pixels[(y * w + x0) * 4..(y * w + x1) * 4];
                row.as_chunks_mut::<4>().0.fill(REDACTION.to_le_bytes());
            }
        }
    }
    pub fn rendered(&self, n: usize) -> Result<Image, String> {
        let src = self.frame(n)?;
        let mut image = if self.history[..self.cursor]
            .iter()
            .any(|e| matches!(e,Edit::Mark(m) if !matches!(m.tool,Tool::Crop|Tool::Redact)))
        {
            let mut p = Canvas::new().map_err(|e| e.to_string())?;
            p.begin(self.crop.w, self.crop.h, 96.)
                .map_err(|e| e.to_string())?;
            self.draw(&p, &src, self.crop.local().rect())?;
            p.finish().map_err(|e| e.to_string())?;
            Image {
                w: self.crop.w as u32,
                h: self.crop.h as u32,
                pixels: p.pixels().to_vec(),
            }
        } else {
            src.crop(self.crop)
        };
        self.flatten_masks(&mut image);
        Ok(image)
    }
    pub fn preview(&self, status: u32) -> Result<link::Preview, String> {
        if self.sticker {
            let tile = crate::sticker::square(&self.rendered(self.first)?)?;
            return Ok(link::Preview {
                kind: link::Kind::Sticker,
                id: self.id,
                width: 512,
                height: 512,
                tw: tile.w,
                th: tile.h,
                duration: self.duration(),
                status,
                pixels: tile.pixels,
            });
        }
        let (w, h) = (self.crop.w as u32, self.crop.h as u32);
        let scale = (link::MAX_W as f32 / w as f32)
            .min(link::MAX_H as f32 / h as f32)
            .min(1.);
        let (tw, th) = (
            (w as f32 * scale).round().max(1.) as u32,
            (h as f32 * scale).round().max(1.) as u32,
        );
        let mut p = Canvas::new().map_err(|e| e.to_string())?;
        p.begin(tw as i32, th as i32, 96.)
            .map_err(|e| e.to_string())?;
        let bounds = rect(0., 0., tw as f32, th as f32);
        if self.redactions() > 0 {
            // Resample the flattened image. Scaling the original first can
            // blend a sensitive edge into an adjacent preview pixel.
            let flat = self.rendered(self.first)?;
            if !p.image(bounds, flat.w, flat.h, &flat.pixels) {
                return Err("Could not render the edited preview.".into());
            }
        } else {
            let src = self.frame(self.first)?;
            self.draw(&p, &src, bounds)?;
        }
        p.finish().map_err(|e| e.to_string())?;
        let mut preview = Image {
            w: tw,
            h: th,
            pixels: p.pixels().to_vec(),
        };
        self.flatten_masks(&mut preview);
        Ok(link::Preview {
            kind: link::Kind::Picture,
            id: self.id,
            width: w,
            height: h,
            tw,
            th,
            status,
            duration: self.duration(),
            pixels: preview.pixels,
        })
    }
    pub fn encode_gif(&self) -> Result<Vec<u8>, String> {
        if !self.video() {
            return Err("This is a still image.".into());
        }
        let redraw = self.history[..self.cursor]
            .iter()
            .any(|e| matches!(e, Edit::Mark(_)));
        let mut enc = Encoder::new(Vec::new(), self.crop.w as u16, self.crop.h as u16, &[])
            .map_err(|e| e.to_string())?;
        enc.set_repeat(Repeat::Infinite)
            .map_err(|e| e.to_string())?;
        for i in self.first..=self.last {
            let original = &self.frames[i];
            if redraw {
                let mut changed = encode_frame(&self.rendered(i)?);
                changed.delay = original.delay;
                enc.write_lzw_pre_encoded_frame(&changed)
                    .map_err(|e| e.to_string())?;
            } else {
                enc.write_lzw_pre_encoded_frame(original)
                    .map_err(|e| e.to_string())?;
            }
        }
        enc.into_inner().map_err(|e| e.to_string())
    }
}
pub fn encode_frame(image: &Image) -> Frame<'static> {
    let mut bytes = image.pixels.clone();
    for pixel in bytes.chunks_exact_mut(4) {
        pixel.swap(0, 2);
    }
    let mut frame = Frame::from_rgba_speed(image.w as u16, image.h as u16, &mut bytes, 17);
    frame.delay = 10;
    frame.make_lzw_pre_encoded();
    frame
}

pub enum Signal {
    Finish,
    Cancel,
    Pause,
    Resume,
}
pub const LIMIT: u64 = 15_000;

#[derive(Debug, Default, Clone, Copy, PartialEq, Eq)]
pub enum GifPreset {
    #[default]
    High,
    Hd,
    Small,
    Sticker,
}
impl GifPreset {
    pub fn limit(self) -> u64 {
        if self == Self::Sticker {
            crate::sticker::LIMIT as u64
        } else {
            LIMIT
        }
    }
    pub fn size(self, area: Area) -> (i32, i32) {
        let (long, short) = match self {
            Self::High => (1920, 1080),
            Self::Hd => (1280, 720),
            Self::Small => (854, 480),
            Self::Sticker => (480, 480),
        };
        let scale = (long as f64 / area.w.max(area.h).max(1) as f64)
            .min(short as f64 / area.w.min(area.h).max(1) as f64)
            .min(1.);
        (
            (area.w as f64 * scale).round().max(1.) as i32,
            (area.h as f64 * scale).round().max(1.) as i32,
        )
    }
}
// The worker is never started by a screenshot request or just selecting an area.
pub fn record(
    area: Area,
    pointer: bool,
    preset: GifPreset,
    rx: std::sync::mpsc::Receiver<Signal>,
) -> Result<Vec<Frame<'static>>, String> {
    let mut grabber = crate::screen::Grabber::new(area, preset.size(area), pointer)?;
    record_from(preset.limit(), rx, || grabber.image())
}
fn record_from(
    limit: u64,
    rx: std::sync::mpsc::Receiver<Signal>,
    mut capture: impl FnMut() -> Result<Image, String>,
) -> Result<Vec<Frame<'static>>, String> {
    let start = Instant::now();
    let mut prior: Option<Image> = None;
    let mut frames = Vec::new();
    let mut bytes = 0;
    let mut stamps = vec![];
    loop {
        let elapsed = start.elapsed().as_millis() as u64;
        // A GIF frame is shown for at least 20 ms. A late final capture
        // must not push a ten-second sticker over its export limit.
        if limit.saturating_sub(elapsed) < 20 {
            break;
        }
        let src = capture()?;
        if prior.as_ref().is_none_or(|v| v.pixels != src.pixels) {
            let frame = encode_frame(&src);
            bytes += frame.buffer.len() + frame.palette.as_ref().map_or(0, |p| p.len());
            if bytes > 64 * 1024 * 1024 {
                break;
            }
            frames.push(frame);
            stamps.push(elapsed);
            prior = Some(src);
        }
        let next = Duration::from_millis((elapsed + 100).min(limit));
        match rx.recv_timeout(next.saturating_sub(start.elapsed())) {
            Ok(Signal::Finish) => break,
            Ok(Signal::Cancel) | Err(std::sync::mpsc::RecvTimeoutError::Disconnected) => {
                return Err("Cancelled".into())
            }
            Ok(Signal::Pause | Signal::Resume)
            | Err(std::sync::mpsc::RecvTimeoutError::Timeout) => {}
        }
    }
    stamps.push((start.elapsed().as_millis() as u64).min(limit));
    for (i, frame) in frames.iter_mut().enumerate() {
        frame.delay = ((stamps[i + 1] + 5) / 10 - (stamps[i] + 5) / 10).clamp(2, 1500) as u16;
    }
    Ok(frames)
}
#[cfg(test)]
pub fn fixture(w: u32, h: u32, t: u32) -> Image {
    let mut pixels = Vec::new();
    for y in 0..h {
        for x in 0..w {
            pixels.extend_from_slice(if x < w / 2 + t && y < h / 2 {
                &[192, 90, 41, 255]
            } else if x > y + 40 {
                &[82, 210, 232, 255]
            } else {
                &[102, 53, 82, 255]
            });
        }
    }
    Image { w, h, pixels }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn timed_recorder_merges_pauses_and_respects_cancel() {
        let (tx, rx) = std::sync::mpsc::channel();
        let mut n = 0;
        let frames = record_from(LIMIT, rx, || {
            n += 1;
            if n == 4 {
                tx.send(Signal::Finish).unwrap();
            }
            Ok(fixture(80, 44, if n < 3 { 0 } else { 8 }))
        })
        .unwrap();
        assert_eq!(frames.len(), 2);
        assert!(frames[0].delay >= 19);
        let (t, r) = std::sync::mpsc::channel();
        assert_eq!(
            record_from(LIMIT, r, || {
                t.send(Signal::Cancel).unwrap();
                Ok(fixture(80, 44, 0))
            })
            .unwrap_err(),
            "Cancelled"
        );
    }
    #[test]
    fn redactions_apply_to_every_exported_gif_frame() {
        use windows::Win32::System::Com::*;
        unsafe {
            CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
        }
        let mut doc = Document::clip(
            31,
            (0..3)
                .map(|i| encode_frame(&fixture(170, 96, i * 6)))
                .collect(),
        )
        .unwrap();
        for (tool, x, y) in [(Tool::Crop, 116., 92.), (Tool::Redact, 24., 16.)] {
            let mut m = Mark::new(tool, (6., 5.), 0, 3.);
            m.extend((x, y));
            doc.apply(Edit::Mark(m));
        }
        let bytes = doc.encode_gif().unwrap();
        let mut options = DecodeOptions::new();
        options.set_color_output(ColorOutput::RGBA);
        let mut gif = options.read_info(&bytes[..]).unwrap();
        assert_eq!((gif.width(), gif.height()), (110, 87));
        for _ in 0..3 {
            let frame = gif.read_next_frame().unwrap().unwrap();
            assert_eq!(&frame.buffer[..4], &[18, 18, 26, 255]);
            assert_eq!(frame.delay, 10);
        }
        unsafe {
            CoUninitialize();
        }
    }
    #[test]
    fn recording_keeps_frames_timing_and_trim() {
        let mut doc = Document::clip(
            7,
            (0..4)
                .map(|i| encode_frame(&fixture(96, 54, i * 4)))
                .collect(),
        )
        .unwrap();
        assert_eq!(doc.frame(1).unwrap().pixels, fixture(96, 54, 4).pixels);
        doc.apply(Edit::Trim(1, 3));
        assert_eq!(doc.duration(), 300);
        let bytes = doc.encode_gif().unwrap();
        assert!(bytes.windows(11).any(|b| b == b"NETSCAPE2.0"));
        let mut decoder = DecodeOptions::new().read_info(&bytes[..]).unwrap();
        for _ in 0..3 {
            assert_eq!(decoder.read_next_frame().unwrap().unwrap().delay, 10);
        }
        assert!(decoder.read_next_frame().unwrap().is_none());
        doc.undo(false);
        assert_eq!(doc.first, 0);
    }
    #[test]
    fn native_pixels_crops_and_covers() {
        use windows::Win32::System::Com::*;
        unsafe {
            CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
        }
        let src = fixture(240, 115, 0);
        let mut doc = Document::still(11, src.clone());
        let mut crop = Mark::new(Tool::Crop, (88., 90.), 0, 3.);
        crop.extend((8., 5.));
        doc.apply(Edit::Mark(crop));
        assert_eq!(doc.crop, Area::new(8, 5, 80, 85));
        let mut cover = Mark::new(Tool::Redact, (8., 5.), 0, 2.);
        cover.extend((14., 10.));
        doc.apply(Edit::Mark(cover));
        assert_eq!(&doc.rendered(0).unwrap().pixels[..4], &[26, 18, 18, 255]);
        let thumb = doc.preview(link::READY).unwrap();
        assert_eq!((thumb.tw, thumb.th), (80, 85));
        assert_eq!(&thumb.pixels[..4], &[26, 18, 18, 255]);
        doc.undo(false);
        doc.undo(false);
        assert_eq!(doc.rendered(0).unwrap().pixels, src.pixels);
        doc.undo(true);
        assert_eq!(doc.crop.w, 80);
        unsafe {
            CoUninitialize();
        }
    }
}
