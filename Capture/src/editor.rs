use crate::appearance::current as appearance;
use crate::{
    document::{Document, Edit, Mark, Tool, COLORS, TOOLS, XY},
    paint::*,
    screen::Image,
    ui::*,
};
use std::{
    sync::Arc,
    time::{Duration, Instant},
};

pub enum Gesture {
    Draw(Mark),
    Pan(XY, XY),
    Scrub(u8, usize, usize),
}
pub struct Editor {
    pub doc: Document,
    pub ui: Ui,
    pub tool: Tool,
    pub color: usize,
    pub weight: usize,
    pub padding: u8,
    pub frame: usize,
    pub playing: bool,
    pub saved: u32,
    pub busy: bool,
    pub view: Rect,
    pub image: Rect,
    pub timeline: Rect,
    pub gesture: Option<Gesture>,
    pub writing: Option<XY>,
    cached: (usize, Arc<Image>),
    // Zoom is measured in physical display pixels per source pixel.
    dpi_scale: f32,
    zoom: f32,
    pan: XY,
    pub note: Option<(String, Instant)>,
    next: Instant,
}
impl Editor {
    pub fn new(doc: Document) -> Result<Self, String> {
        let frame = doc.first;
        let cached = (frame, doc.frame(frame)?);
        Ok(Self {
            doc,
            ui: Ui::default(),
            tool: Tool::Arrow,
            color: 0,
            weight: 1,
            padding: 4,
            frame,
            playing: false,
            saved: 0,
            busy: false,
            view: Rect::default(),
            image: Rect::default(),
            timeline: Rect::default(),
            gesture: None,
            writing: None,
            cached,
            dpi_scale: 1.,
            zoom: 0.,
            pan: (0., 0.),
            note: None,
            next: Instant::now(),
        })
    }
    pub fn unsaved(&self) -> bool {
        self.saved != self.doc.revision && (self.doc.video() || self.doc.cursor > 0)
    }
    pub fn notify(&mut self, s: &str) {
        self.note = Some((s.into(), Instant::now() + Duration::from_millis(3200)));
    }
    pub fn play(&mut self, yes: bool) {
        self.playing = yes && self.doc.video() && self.doc.last > self.doc.first;
        self.next = Instant::now() + Duration::from_millis(self.doc.delay(self.frame) as u64);
    }
    pub fn advance(&mut self) -> bool {
        let now = Instant::now();
        let mut changed = false;
        if self.note.as_ref().is_some_and(|(_, t)| now >= *t) {
            self.note = None;
            changed = true;
        }
        if self.playing && now >= self.next {
            self.frame = if self.frame >= self.doc.last {
                self.doc.first
            } else {
                self.frame + 1
            };
            self.next = now + Duration::from_millis(self.doc.delay(self.frame) as u64);
            changed = true;
        }
        changed
    }
    pub fn tick_needed(&self) -> bool {
        self.playing || self.note.is_some()
    }
    pub fn export_guard(&self) -> Option<&'static str> {
        if matches!(&self.gesture, Some(Gesture::Draw(m)) if m.tool == Tool::Redact) {
            Some("Finish dragging the redaction before copying or saving.")
        } else if self.tool == Tool::Redact && self.doc.redactions() == 0 {
            Some("Draw a redaction or switch tools before copying or saving.")
        } else {
            None
        }
    }
    pub fn key_action(&mut self, a: Action) {
        if self.busy {
            return;
        }
        match a {
            Action::Tool(tool) => {
                self.tool = tool;
                self.note = None;
                self.play(false);
            }
            Action::Padding(px) if matches!(px, 0 | 4 | 8) => {
                self.padding = px;
                self.notify(if px == 0 {
                    "Next redaction fits the selection."
                } else if px == 4 {
                    "Next redaction adds 4 px on every side."
                } else {
                    "Next redaction adds 8 px on every side."
                });
            }
            Action::Weight => {
                self.weight = (self.weight + 1) % 3;
                self.notify(["Fine stroke", "Medium stroke", "Bold stroke"][self.weight]);
            }
            Action::Color(i) => self.color = i,
            Action::Undo | Action::Redo => {
                self.play(false);
                self.gesture = None;
                let prior = self.doc.crop;
                self.doc.undo(a == Action::Redo);
                self.frame = self.frame.clamp(self.doc.first, self.doc.last);
                if prior != self.doc.crop {
                    self.fit();
                }
            }
            Action::Fit => self.fit(),
            Action::Actual => {
                self.zoom = 1.;
                self.pan = (0., 0.);
            }
            Action::Zoom(d) => self.zoom_at(
                (self.view.cx(), self.view.cy()),
                if d > 0 { 1.3 } else { 1. / 1.3 },
            ),
            Action::Play => self.play(!self.playing),
            _ => {}
        }
    }
    fn fit(&mut self) {
        self.zoom = 0.;
        self.pan = (0., 0.);
    }
    fn scale(&self) -> f32 {
        self.image.w / (self.doc.crop.w as f32)
    }
    pub fn zoom_at(&mut self, pt: XY, factor: f32) {
        if self.image.w <= 0. {
            return;
        }
        let scale = self.scale() * self.dpi_scale;
        let zoom = (scale * factor).clamp(0.005, 12.);
        let diff = zoom / scale;
        self.pan = (
            pt.0 + (self.image.cx() - pt.0) * diff - self.view.cx(),
            pt.1 + (self.image.cy() - pt.1) * diff - self.view.cy(),
        );
        self.zoom = zoom;
    }
    fn to_pixel(&self, at: XY) -> XY {
        let c = self.doc.crop;
        let scale = self.scale();
        (
            (c.x as f32 + (at.0 - self.image.x) / scale).clamp(c.x as f32, c.right() as f32),
            (c.y as f32 + (at.1 - self.image.y) / scale).clamp(c.y as f32, c.bottom() as f32),
        )
    }
    fn stroke(&self) -> f32 {
        ([2., 4., 7.][self.weight] / self.scale().clamp(0.18, 1.5)).max(1.)
    }
    pub fn down(&mut self, pt: XY, middle: bool) {
        if self.busy {
            return;
        }
        self.ui.pressed = if middle {
            None
        } else {
            self.ui.hit(pt.0, pt.1)
        };
        if self.ui.pressed.is_some() {
            return;
        }
        if self.doc.video() && self.timeline.inset(-12.).contains(pt.0, pt.1) {
            self.play(false);
            let x = self.timeline.x;
            let step = self.timeline.w / (self.doc.count() - 1).max(1) as f32;
            let l = (pt.0 - x - self.doc.first as f32 * step).abs();
            let r = (pt.0 - x - self.doc.last as f32 * step).abs();
            let which = if l.min(r) > 11. {
                0
            } else if l < r {
                1
            } else {
                2
            };
            self.gesture = Some(Gesture::Scrub(which, self.doc.first, self.doc.last));
            self.moving(pt);
        } else if self.view.contains(pt.0, pt.1) {
            if middle {
                self.gesture = Some(Gesture::Pan(pt, self.pan));
                return;
            }
            if !self.image.contains(pt.0, pt.1) {
                return;
            }
            self.play(false);
            let xy = self.to_pixel(pt);
            if self.tool == Tool::Text {
                self.writing = Some(xy);
            } else {
                let mut mark = Mark::new(self.tool, xy, COLORS[self.color], self.stroke());
                if self.tool == Tool::Redact {
                    mark.padding = self.padding;
                    self.note = None;
                }
                self.gesture = Some(Gesture::Draw(mark));
            }
        }
    }
    pub fn moving(&mut self, pt: XY) -> bool {
        let prior = self.ui.hot;
        self.ui.hot = self.ui.hit(pt.0, pt.1);
        let xy = if self.image.w > 0. {
            self.to_pixel(pt)
        } else {
            (0., 0.)
        };
        match &mut self.gesture {
            Some(Gesture::Draw(m)) => m.extend(xy),
            Some(Gesture::Pan(start, p)) => {
                self.pan = (p.0 + pt.0 - start.0, p.1 + pt.1 - start.1);
            }
            Some(Gesture::Scrub(mode, a, b)) => {
                let idx = (((pt.0 - self.timeline.x) / self.timeline.w).clamp(0., 1.)
                    * (self.doc.count() - 1) as f32)
                    .round() as usize;
                if *mode == 1 {
                    *a = idx.min(*b);
                    self.frame = *a;
                } else if *mode == 2 {
                    *b = idx.max(*a);
                    self.frame = *b;
                } else {
                    self.frame = idx.clamp(*a, *b);
                }
            }
            None => return prior != self.ui.hot,
        }
        true
    }
    pub fn up(&mut self, pt: XY) -> Option<Action> {
        if self.busy {
            return None;
        }
        self.moving(pt);
        match self.gesture.take() {
            Some(Gesture::Draw(mark)) => {
                if mark.tool == Tool::Crop {
                    self.fit();
                }
                let redact = mark.tool == Tool::Redact;
                let previous = self.doc.revision;
                self.doc.apply(Edit::Mark(mark));
                if redact && self.doc.revision == previous {
                    self.notify("Drag a rectangle over the area to hide.");
                }
            }
            Some(Gesture::Scrub(1 | 2, a, b)) => self.doc.apply(Edit::Trim(a, b)),
            _ => {}
        }
        self.ui.pressed.take().filter(|a| self.ui.hot == Some(*a))
    }
    pub fn commit_text(&mut self, text: String) {
        if let Some(pt) = self.writing.take() {
            if text.trim().is_empty() {
                return;
            }
            let mut mark = Mark::new(Tool::Text, pt, COLORS[self.color], self.stroke());
            mark.text = text;
            self.doc.apply(Edit::Mark(mark));
        }
    }
    fn arrange(&mut self, w: f32, h: f32) {
        let footer = if self.doc.video() { 98. } else { 45. };
        self.view = rect(14., 119., w - 28., (h - 119. - footer).max(30.));
        let v = self.view;
        let c = self.doc.crop;
        let fit = ((v.w - 28.) / c.w as f32)
            .min((v.h - 28.) / c.h as f32)
            .clamp(0.001, 1. / self.dpi_scale);
        let z = if self.zoom == 0. {
            fit
        } else {
            self.zoom / self.dpi_scale
        };
        let (iw, ih) = (z * c.w as f32, z * c.h as f32);
        let dx = ((iw - v.w + 28.) / 2.).max(0.);
        let dy = ((ih - v.h + 28.) / 2.).max(0.);
        self.pan = (self.pan.0.clamp(-dx, dx), self.pan.1.clamp(-dy, dy));
        // Align the top-left to a real pixel so 100% doesn't blur text
        // when the viewport and image have different even/odd dimensions.
        let physical = |v: f32| (v * self.dpi_scale).round() / self.dpi_scale;
        self.image = rect(
            physical(v.cx() - iw / 2. + self.pan.0),
            physical(v.cy() - ih / 2. + self.pan.1),
            iw,
            ih,
        );
    }
    pub fn set_display_scale(&mut self, scale: f32) {
        if self.dpi_scale != scale {
            let ratio = self.dpi_scale / scale;
            self.pan = (self.pan.0 * ratio, self.pan.1 * ratio);
            self.dpi_scale = scale;
        }
    }
    pub fn draw_movie(
        &mut self,
        p: &Canvas,
        w: f32,
        h: f32,
        clip: &crate::video::Clip,
    ) -> Result<(), String> {
        self.ui.hits.clear();
        self.view = rect(0., 0., 0., 0.);
        self.image = self.view;
        appearance().editor(p, w, h);
        let cached = clip.cached();
        p.dot(
            27.,
            31.,
            5.,
            if cached { appearance().accent } else { MINT },
        );
        p.label(
            rect(44., 12., w - 374., 38.),
            if self.busy {
                "Working…"
            } else if cached {
                "Video preview"
            } else {
                "Video saved"
            },
            18.,
            640,
            INK,
            0,
        );
        if !cached {
            self.ui.button(
                p,
                rect(w - 320., 12., 136., 38.),
                Action::Folder,
                '\u{e8b7}',
                "Open folder",
                false,
            );
        }
        self.ui.button(
            p,
            rect(w - 176., 12., 158., 38.),
            Action::New(Mode::Video),
            '\u{e714}',
            "Record video",
            false,
        );
        let area = rect(16., 64., w - 32., h - 145.);
        p.fill(area, 14., 0xff0b0b16);
        let img = &self.cached.1;
        let fit = ((area.w - 16.) / img.w as f32).min((area.h - 16.) / img.h as f32);
        let (iw, ih) = (fit * img.w as f32, fit * img.h as f32);
        if !p.image(
            rect(area.cx() - iw / 2., area.cy() - ih / 2., iw, ih),
            img.w,
            img.h,
            &img.pixels,
        ) {
            return Err("Could not display the video preview.".into());
        }
        let hot = self.ui.hot == Some(Action::Play);
        p.dot(
            area.cx(),
            area.cy(),
            34.,
            if hot { appearance().accent } else { 0xee1d172e },
        );
        p.glyph(
            rect(area.cx() - 27., area.cy() - 29., 58., 58.),
            '\u{e768}',
            25.,
            if hot { DARK } else { INK },
        );
        p.stroke(area.inset(0.5), 14., RIM, 1.);
        self.ui.hits.push((area, Action::Play));
        let stamp = crate::video::clock(clip.ms as u64);
        let label = format!(
            "MP4  ·  {} × {}  ·  {}  ·  {}",
            clip.fmt.width,
            clip.fmt.height,
            stamp,
            clip.fmt.sound.label()
        );
        p.label(rect(23., h - 73., w - 344., 31.), &label, 14., 600, INK, 0);
        let sub = if cached {
            "Temporary video. Save as to keep it.".to_string()
        } else {
            clip.path().display().to_string()
        };
        p.label(
            rect(23., h - 43., w - 344., 25.),
            self.note.as_ref().map_or(sub.as_str(), |n| n.0.as_str()),
            13.,
            470,
            if self.note.is_some() { MINT } else { MUTED },
            0,
        );
        self.ui.button(
            p,
            rect(w - 287., h - 61., 135., 41.),
            Action::Copy,
            '\u{e8c8}',
            "Copy file",
            false,
        );
        self.ui.button(
            p,
            rect(w - 144., h - 61., 126., 41.),
            Action::Save,
            '\u{e74e}',
            "Save as",
            true,
        );
        Ok(())
    }
    pub fn draw(&mut self, p: &Canvas, w: f32, h: f32) -> Result<(), String> {
        self.ui.hits.clear();
        self.arrange(w, h);
        appearance().editor(p, w, h);
        p.line(16., 57., w - 16., 57., RIM, 1.);
        let video = self.doc.video();
        self.ui.button(
            p,
            rect(16., 10., 110., 37.),
            Action::New(Mode::Screenshot),
            '\u{e722}',
            "New shot",
            false,
        );
        self.ui.button(
            p,
            rect(132., 10., 74., 37.),
            Action::New(Mode::Gif),
            '\u{e8b9}',
            "GIF",
            false,
        );
        self.ui.button(
            p,
            rect(212., 10., 87., 37.),
            Action::New(Mode::Video),
            '\u{e714}',
            "Video",
            false,
        );
        if video {
            self.ui.button(
                p,
                rect(311., 10., 164., 37.),
                Action::Sticker,
                '\u{e8b9}',
                "WhatsApp sticker",
                self.doc.sticker,
            );
        }
        let left = if video { 488. } else { 315. };
        let format = if self.doc.sticker {
            "WebP  ·  512 × 512".into()
        } else {
            format!(
                "{}   ·   {} × {}",
                if video { "GIF" } else { "PNG" },
                self.doc.crop.w,
                self.doc.crop.h
            )
        };
        let masks = self.doc.redactions();
        let format = if masks == 0 {
            format
        } else {
            format!(
                "{}   ·   {} redaction{}",
                if video {
                    if self.doc.sticker {
                        "WebP"
                    } else {
                        "GIF"
                    }
                } else {
                    "PNG"
                },
                masks,
                if masks == 1 { "" } else { "s" }
            )
        };
        let free = w - left - if video { 364. } else { 240. };
        if free > 130. {
            p.label(rect(left, 10., free, 37.), &format, 13.5, 560, MUTED, 0);
        }
        if video {
            self.ui.button(
                p,
                rect(w - 352., 10., 116., 37.),
                Action::CopyFrame,
                '\u{e91b}',
                "Copy frame",
                false,
            );
        }
        self.ui.button(
            p,
            rect(w - 230., 10., 98., 37.),
            Action::Save,
            '\u{e74e}',
            "Save as",
            false,
        );
        self.ui.button(
            p,
            rect(w - 126., 10., 110., 37.),
            Action::Copy,
            '\u{e8c8}',
            if self.doc.sticker {
                "Copy WebP"
            } else if video {
                "Copy GIF"
            } else {
                "Copy"
            },
            true,
        );
        let tool_w = ((w - 360.) / 6.).min(93.);
        for (i, (tool, icon, label)) in TOOLS.iter().enumerate() {
            let r = rect(16. + i as f32 * tool_w, 68., tool_w - 5., 36.);
            self.ui
                .button(p, r, Action::Tool(*tool), *icon, label, *tool == self.tool);
        }
        let x = 16. + 6. * tool_w + 9.;
        if self.tool == Tool::Redact {
            // A fixed opaque fill is deliberate. Apply the margin in source
            // pixels regardless of display DPI or canvas zoom.
            let space = (w - x - 112.).min(274.);
            let step = (space - 60.) / 3.;
            p.label(rect(x, 68., 56., 36.), "Margin", 13., 520, MUTED, 1);
            for (i, (px, name)) in [(0, "Exact"), (4, "+4 px"), (8, "+8 px")]
                .into_iter()
                .enumerate()
            {
                self.ui.button(
                    p,
                    rect(x + 60. + i as f32 * step, 68., step - 4., 36.),
                    Action::Padding(px),
                    ' ',
                    name,
                    self.padding == px,
                );
            }
        } else {
            for (i, color) in COLORS.iter().enumerate() {
                let r = rect(x + i as f32 * 28., 69., 28., 34.);
                let action = Action::Color(i);
                self.ui.hits.push((r, action));
                if self.ui.hot == Some(action) || self.color == i {
                    p.dot(
                        r.cx(),
                        r.cy(),
                        12.,
                        if self.color == i { INK } else { MUTED },
                    );
                }
                p.dot(r.cx(), r.cy(), 10.5, DARK);
                p.dot(r.cx(), r.cy(), 8.7, *color);
            }
            let weight = rect(x + 175., 68., 41., 36.);
            self.ui.button(p, weight, Action::Weight, ' ', " ", false);
            p.dot(weight.cx(), weight.cy(), [2., 3.8, 6.5][self.weight], INK);
        }
        for (i, a) in [Action::Undo, Action::Redo].into_iter().enumerate() {
            let r = rect(w - 100. + i as f32 * 44., 68., 40., 36.);
            let icon = if i == 0 { '\u{e7a7}' } else { '\u{e7a6}' };
            if (i == 0 && self.doc.cursor > 0)
                || (i == 1 && self.doc.cursor < self.doc.history.len())
            {
                self.ui.button(p, r, a, icon, "", false);
            } else {
                p.glyph(r, icon, 15., 0x58ffffff);
            }
        }
        let v = self.view;
        p.fill(v, 13., 0xff100f1d);
        p.stroke(v, 13., 0x21ffffff, 1.);
        p.clip(v.inset(3.));
        if self.frame != self.cached.0 {
            self.cached = (self.frame, self.doc.frame(self.frame)?);
        }
        self.doc.draw(p, &self.cached.1, self.image)?;
        if let Some(Gesture::Draw(mark)) = &self.gesture {
            let z = self.scale();
            p.clip(self.image);
            mark.paint(
                p,
                (
                    self.image.x - self.doc.crop.x as f32 * z,
                    self.image.y - self.doc.crop.y as f32 * z,
                ),
                z,
            );
            p.unclip();
        }
        p.unclip();
        if video {
            self.draw_timeline(p, w, h);
        }
        let y = h - 37.;
        let msg = if self.busy {
            "Preparing file…"
        } else if let Some((s, _)) = &self.note {
            s
        } else {
            match self.tool {
                Tool::Crop => "Drag to crop. Undo restores the previous bounds.",
                Tool::Pen => "Draw on the image. Ctrl + Z undoes a stroke.",
                Tool::Arrow => "Drag to point. Scroll to zoom. Middle-drag to pan.",
                Tool::Box => "Drag to outline an area.",
                Tool::Text => "Click to type. Press Enter to apply.",
                Tool::Redact if video => {
                    "Drag to hide an area on every frame. Ctrl + Z undoes a redaction."
                }
                Tool::Redact if masks > 0 => {
                    "Copy and Save as replace covered pixels. Ctrl + Z undoes a redaction."
                }
                Tool::Redact => {
                    "Drag over sensitive details. Margin adds space around each new box."
                }
            }
        };
        p.label(
            rect(19., y, w - 334., 29.),
            msg,
            12.5,
            500,
            if self.note.is_some() { MINT } else { MUTED },
            0,
        );
        let x = w - 289.;
        self.ui.button(
            p,
            rect(x, y, 50., 29.),
            Action::Fit,
            ' ',
            "Fit",
            self.zoom == 0.,
        );
        self.ui.button(
            p,
            rect(x + 55., y, 50., 29.),
            Action::Actual,
            ' ',
            "1:1",
            self.zoom == 1.,
        );
        self.ui.button(
            p,
            rect(x + 113., y, 37., 29.),
            Action::Zoom(-1),
            '\u{e738}',
            "",
            false,
        );
        p.label(
            rect(x + 151., y, 79., 29.),
            &format!("{:.0}%", self.scale() * self.dpi_scale * 100.),
            13.,
            560,
            INK,
            1,
        );
        self.ui.button(
            p,
            rect(x + 234., y, 37., 29.),
            Action::Zoom(1),
            '\u{e710}',
            "",
            false,
        );
        Ok(())
    }
    fn draw_timeline(&mut self, p: &Canvas, w: f32, h: f32) {
        let y = h - 72.;
        self.ui.button(
            p,
            rect(16., y - 17., 38., 34.),
            Action::Play,
            if self.playing { '\u{e769}' } else { '\u{e768}' },
            "",
            false,
        );
        let line = rect(76., y - 3., w - 226., 6.);
        self.timeline = line;
        let (first, last) = match self.gesture {
            Some(Gesture::Scrub(_, a, b)) => (a, b),
            _ => (self.doc.first, self.doc.last),
        };
        let x = |i: usize| line.x + i as f32 * line.w / (self.doc.count() - 1).max(1) as f32;
        p.fill(line, 3., 0x30ffffff);
        p.fill(
            rect(x(first), line.y, (x(last) - x(first)).max(1.), 6.),
            3.,
            appearance().accent,
        );
        for n in [first, last] {
            p.fill(
                rect(x(n) - 4., y - 12., 8., 24.),
                3.,
                appearance().secondary,
            );
        }
        p.dot(x(self.frame), y, 6., INK);
        let elapsed: u32 = (first..=last).map(|i| self.doc.delay(i)).sum();
        p.label(
            rect(line.r() + 13., y - 14., 119., 28.),
            &format!("Trim   ·   {:.1} s", elapsed as f32 / 1000.),
            13.,
            550,
            MUTED,
            1,
        );
    }
}
