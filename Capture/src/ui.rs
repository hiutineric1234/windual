use crate::appearance::current as appearance;
use crate::{
    document::{GifPreset, Tool},
    paint::*,
    screen::Area,
    video::{Options, Quality, Sound},
};
pub const INK: Color = 0xfff7f4ff;
pub const MUTED: Color = 0xffc2bdd5;
pub const DARK: Color = 0xff201834;
pub const RIM: Color = 0x26ffffff;
pub const RED: Color = 0xffff8e9f;
pub const MINT: Color = 0xff80e9d4;
#[derive(Debug, Copy, Clone, Eq, PartialEq, Default)]
pub enum Mode {
    #[default]
    Video,
    Screenshot,
    Gif,
}
impl Mode {
    pub fn next(self) -> Self {
        match self {
            Self::Video => Self::Screenshot,
            Self::Screenshot => Self::Gif,
            Self::Gif => Self::Video,
        }
    }
}
#[derive(Debug, Copy, Clone, Eq, PartialEq)]
pub struct Setup {
    pub mode: Mode,
    pub gif: GifPreset,
    pub video: Options,
    pub pointer: bool,
}
impl Setup {
    pub fn new(mode: Mode) -> Self {
        Self {
            mode,
            gif: GifPreset::High,
            video: Options::default(),
            pointer: true,
        }
    }
    pub fn adjust(&mut self, a: Action) -> bool {
        match a {
            Action::Mode(mode) => self.mode = mode,
            Action::GifQuality(value) => self.gif = value,
            Action::Size(value) => self.video.quality = value,
            Action::Sound(value) => self.video.sound = value,
            Action::Fps(value) => self.video.fps = value,
            Action::Pointer => self.pointer = !self.pointer,
            _ => return false,
        }
        true
    }
    pub fn dimensions(self, area: Area) -> (i32, i32) {
        match self.mode {
            Mode::Video => self.video.format(area).size(),
            Mode::Gif if self.gif == GifPreset::Sticker => (512, 512),
            Mode::Gif => self.gif.size(area),
            Mode::Screenshot => (area.w, area.h),
        }
    }
    pub fn size(self, phase: Phase) -> (i32, i32) {
        if matches!(phase, Phase::Ready) {
            (620, if self.mode == Mode::Video { 160 } else { 116 })
        } else {
            (448, 66)
        }
    }
}
#[derive(Debug, Copy, Clone, Eq, PartialEq)]
pub enum Action {
    Mode(Mode),
    GifQuality(GifPreset),
    Size(Quality),
    Sound(Sound),
    Fps(u32),
    Pause,
    Sticker,
    Folder,
    Full,
    Cancel,
    Record,
    Pointer,
    Stop,
    New(Mode),
    Tool(Tool),
    Color(usize),
    Weight,
    Padding(u8),
    Undo,
    Redo,
    Save,
    Copy,
    CopyFrame,
    Fit,
    Actual,
    Zoom(i8),
    Play,
}
#[derive(Default)]
pub struct Ui {
    pub hot: Option<Action>,
    pub pressed: Option<Action>,
    pub hits: Vec<(Rect, Action)>,
    // One Ui per frozen picker. This cache is dropped on Stop, Esc or selection.
    glass: Option<(windual_glass::liquid::Surface, (i32, i32), Uploaded, bool)>,
}
impl Ui {
    pub fn hit(&self, x: f32, y: f32) -> Option<Action> {
        self.hits
            .iter()
            .rev()
            .find_map(|(r, a)| r.contains(x, y).then_some(*a))
    }
    pub fn button(
        &mut self,
        p: &Canvas,
        r: Rect,
        action: Action,
        icon: char,
        label: &str,
        strong: bool,
    ) {
        self.hits.push((r, action));
        let hot = self.hot == Some(action);
        let down = hot && self.pressed == Some(action);
        let r = if down { r.inset(1.5) } else { r };
        let c = if action == Action::Stop {
            RED
        } else {
            appearance().accent
        };
        let fg = if strong {
            DARK
        } else if action == Action::Cancel && hot {
            RED
        } else {
            INK
        };
        if strong {
            p.gradient(
                r,
                9.,
                mix(c, INK, if hot { 0.38 } else { 0.12 }),
                mix(c, appearance().secondary, if hot { 0.56 } else { 0.23 }),
            );
        } else {
            p.fill(r, 9., if hot { 0x2dffffff } else { 0x12ffffff });
            p.stroke(
                r.inset(0.5),
                9.,
                if hot { 0x55ffffff } else { 0x0fffffff },
                1.,
            );
        }
        if label.is_empty() {
            p.glyph(r, icon, 15., fg);
        } else if icon == ' ' {
            p.label(r, label, 13., 600, fg, 1);
        } else {
            p.glyph(rect(r.x + 6., r.y, 24., r.h), icon, 14.5, fg);
            p.label(rect(r.x + 30., r.y, r.w - 32., r.h), label, 13., 600, fg, 0);
        }
    }
    fn backdrop(
        &mut self,
        p: &Canvas,
        bar: Rect,
        scale: f32,
        image: &crate::screen::Image,
    ) -> bool {
        let style = appearance();
        let Some(material) = style.finish else {
            self.glass = None;
            return false;
        };
        let origin = (
            (bar.x * scale).round() as i32,
            (bar.y * scale).round() as i32,
        );
        let lens = windual_glass::Lens {
            width: (bar.w * scale).round() as u32,
            height: (bar.h * scale).round() as u32,
            radius: 15. * scale,
            scale,
            material,
            accent: style.accent,
            secondary: style.secondary,
        };
        let surface = windual_glass::liquid::Surface {
            shape: lens,
            header: 0.,
            finish: style.optics,
        };
        if !self
            .glass
            .as_ref()
            .is_some_and(|(k, pos, _, _)| *k == surface && *pos == origin)
        {
            // Ui belongs to this frozen selection only. Never read another
            // window or modify the image used for the actual export.
            self.glass = surface
                .byte_len()
                .and_then(|n| {
                    let mut tile = vec![0; n];
                    surface.composite(
                        &image.pixels,
                        [image.w as usize, image.h as usize],
                        image.w as usize * 4,
                        [origin.0, origin.1],
                        &mut tile,
                        255,
                    )?;
                    p.upload(lens.width, lens.height, &tile)
                        .map(|bitmap| (surface, origin, bitmap, true))
                })
                .or_else(|| {
                    if surface.finish.enabled {
                        return None;
                    }
                    let b = lens.refract(&image.pixels, image.w, origin)?;
                    p.upload(lens.width, lens.height, &b)
                        .map(|bitmap| (surface, origin, bitmap, false))
                });
        }
        if let Some((_, _, bitmap, complete)) = &self.glass {
            p.draw_upload(bar, bitmap);
            return *complete;
        }
        false
    }
    pub fn selection(
        &mut self,
        p: &Canvas,
        width: f32,
        height: f32,
        bottom: bool,
        setup: Setup,
        drag: Option<Area>,
        scale: f32,
        image: &crate::screen::Image,
    ) {
        self.hits.clear();
        let dim = 0x70111221;
        if let Some(region) = drag {
            let r = rect(
                region.x as f32 / scale,
                region.y as f32 / scale,
                region.w as f32 / scale,
                region.h as f32 / scale,
            );
            for patch in [
                rect(0., 0., width, r.y),
                rect(0., r.b(), width, height - r.b()),
                rect(0., r.y, r.x, r.h),
                rect(r.r(), r.y, width - r.r(), r.h),
            ] {
                if patch.w > 0. && patch.h > 0. {
                    p.fill(patch, 0., dim);
                }
            }
            let c = if setup.mode != Mode::Screenshot {
                RED
            } else {
                appearance().secondary
            };
            p.stroke(r, 0., 0x97101524, 3.);
            p.stroke(r, 0., c, 1.5);
            for x in [r.x, r.r()] {
                for y in [r.y, r.b()] {
                    p.dot(x, y, 3.5, INK);
                }
            }
            let tag = rect(
                (r.r() - 142.).clamp(0., (width - 144.).max(0.)),
                if r.y > 38. {
                    r.y - 34.
                } else {
                    (r.b() + 6.).min(height - 30.)
                },
                142.,
                28.,
            );
            p.fill(tag, 7., 0xee18152a);
            p.label(
                tag,
                &format!("{}  ×  {} px", region.w, region.h),
                13.,
                610,
                c,
                1,
            );
            return;
        }
        p.fill(rect(0., 0., width, height), 0., 0x35110d21);
        let x = (width - 620.) / 2.;
        let panel = if setup.mode == Mode::Screenshot {
            56.
        } else {
            100.
        };
        let y = if bottom { height - panel - 49. } else { 22. };
        let bar = rect(x, y, 620., panel);
        p.fill(bar.shift(0., 3.).inset(-2.), 16., 0x42000000);
        if !self.backdrop(p, bar, scale, image) {
            appearance().panel(p, bar, 15.);
        }
        for (off, w, a, icon, label) in [
            (
                9.,
                142.,
                Action::Mode(Mode::Video),
                '\u{e714}',
                "Record video",
            ),
            (
                157.,
                132.,
                Action::Mode(Mode::Screenshot),
                '\u{e722}',
                "Screenshot",
            ),
            (
                295.,
                126.,
                Action::Mode(Mode::Gif),
                '\u{e8b9}',
                "Record GIF",
            ),
            (427., 130., Action::Full, '\u{e740}', "Full screen"),
            (563., 48., Action::Cancel, '\u{e711}', ""),
        ] {
            self.button(
                p,
                rect(x + off, y + 9., w, 38.),
                a,
                icon,
                label,
                a == Action::Mode(setup.mode),
            );
        }
        if setup.mode != Mode::Screenshot {
            self.quality(p, x, y + 56., setup);
        }
        let help = rect(bar.cx() - 213., bar.b() + 7., 426., 29.);
        p.fill(help, 9., rgba(appearance().background, 232));
        p.label(
            help,
            "Drag to select   ·   Space moves controls   ·   Esc cancels",
            12.5,
            500,
            INK,
            1,
        );
    }
    fn quality(&mut self, p: &Canvas, x: f32, y: f32, setup: Setup) {
        let video = setup.mode == Mode::Video;
        p.label(
            rect(x + 17., y, 57., 32.),
            if video { "MP4" } else { "Output" },
            12.5,
            650,
            appearance().accent,
            0,
        );
        if video {
            for (i, q) in [Quality::Original, Quality::Full, Quality::Hd]
                .into_iter()
                .enumerate()
            {
                self.button(
                    p,
                    rect(x + 74. + i as f32 * 92., y, 86., 33.),
                    Action::Size(q),
                    ' ',
                    q.label(),
                    setup.video.quality == q,
                );
            }
            p.line(x + 359., y + 5., x + 359., y + 28., RIM, 1.);
            for (i, n) in [15, 30, 60].into_iter().enumerate() {
                self.button(
                    p,
                    rect(x + 371. + i as f32 * 82., y, 76., 33.),
                    Action::Fps(n),
                    ' ',
                    &format!("{n} fps"),
                    n == setup.video.fps,
                );
            }
        } else {
            for (off, w, preset, title) in [
                (74., 122., GifPreset::High, "High · 1080p"),
                (202., 94., GifPreset::Hd, "720p"),
                (302., 94., GifPreset::Small, "480p"),
                (402., 209., GifPreset::Sticker, "WhatsApp sticker"),
            ] {
                self.button(
                    p,
                    rect(x + off, y, w, 33.),
                    Action::GifQuality(preset),
                    ' ',
                    title,
                    setup.gif == preset,
                );
            }
        }
    }
    pub fn recording(&mut self, p: &Canvas, area: Area, setup: Setup, phase: Phase) {
        self.hits.clear();
        let (w, h) = setup.size(phase);
        let r = rect(0., 0., w as f32, h as f32);
        appearance().panel(p, r, 0.);
        let video = setup.mode == Mode::Video;
        let sticker = !video && setup.gif == GifPreset::Sticker;
        let (sw, sh) = setup.dimensions(area);
        if matches!(phase, Phase::Ready) {
            for (off, kind, title) in [(10., Mode::Video, "MP4"), (80., Mode::Gif, "GIF")] {
                self.button(
                    p,
                    rect(off, 13., 64., 37.),
                    Action::Mode(kind),
                    ' ',
                    title,
                    kind == setup.mode,
                );
            }
            let sub = if video {
                "Temporary until Save as"
            } else if sticker {
                "WebP · 10s · 500 KB max"
            } else {
                "GIF · 10 fps · 15s max"
            };
            p.label(
                rect(159., 9., 188., 24.),
                &format!("{sw} × {sh}"),
                15.,
                650,
                INK,
                0,
            );
            p.label(rect(159., 32., 190., 21.), sub, 12.25, 460, MUTED, 0);
            self.button(
                p,
                rect(347., 13., 100., 37.),
                Action::Pointer,
                '\u{e962}',
                "Pointer",
                setup.pointer,
            );
            self.button(
                p,
                rect(453., 13., 106., 37.),
                Action::Record,
                '\u{e7c8}',
                "Record",
                true,
            );
            self.button(
                p,
                rect(565., 13., 45., 37.),
                Action::Cancel,
                '\u{e711}',
                "",
                false,
            );
            p.line(12., 61., 608., 61., RIM, 1.);
            self.quality(p, 0., 72., setup);
            if video {
                p.label(
                    rect(17., 116., 57., 32.),
                    "Sound",
                    12.5,
                    650,
                    appearance().accent,
                    0,
                );
                for (off, w, sound) in [
                    (74., 103., Sound::Silent),
                    (183., 145., Sound::System),
                    (334., 149., Sound::Mic),
                    (489., 122., Sound::Both),
                ] {
                    self.button(
                        p,
                        rect(off, 116., w, 33.),
                        Action::Sound(sound),
                        ' ',
                        sound.label(),
                        sound == setup.video.sound,
                    );
                }
            }
            return;
        }
        let kind = if video {
            "MP4"
        } else if sticker {
            "Sticker"
        } else {
            "GIF"
        };
        let (title, detail) = match phase {
            Phase::Armed(n) => (format!("Starting in {n}…"), "Esc cancels".into()),
            Phase::Starting => (
                "Starting video…".to_owned(),
                "Opening the MP4 encoder".into(),
            ),
            Phase::Live(ms) | Phase::Paused(ms) => {
                let title = if video {
                    let action = if matches!(phase, Phase::Paused(_)) {
                        "Paused"
                    } else {
                        "Recording"
                    };
                    format!("{action}   {}", crate::video::clock(ms))
                } else {
                    format!("Recording   {:.1}s", ms as f32 / 1000.)
                };
                let detail = if video {
                    let sound = match setup.video.sound {
                        Sound::Both => "System + mic",
                        value => value.label(),
                    };
                    format!("MP4  ·  {sound}")
                } else {
                    format!("{kind}   ·   {}s limit", setup.gif.limit() / 1000)
                };
                (title, detail)
            }
            Phase::Finishing => (
                format!("Finishing {kind}…"),
                "Preparing your preview".into(),
            ),
            Phase::Ready => unreachable!(),
        };
        p.dot(
            20.,
            24.,
            5.,
            if matches!(phase, Phase::Live(_)) {
                RED
            } else {
                appearance().accent
            },
        );
        p.label(rect(33., 8., 204., 28.), &title, 15., 640, INK, 0);
        p.label(rect(33., 34., 214., 22.), &detail, 12., 460, MUTED, 0);
        match phase {
            Phase::Live(_) | Phase::Paused(_) if video => {
                let paused = matches!(phase, Phase::Paused(_));
                self.button(
                    p,
                    rect(228., 13., 104., 40.),
                    Action::Pause,
                    if paused { '\u{e768}' } else { '\u{e769}' },
                    if paused { "Resume" } else { "Pause" },
                    false,
                );
                self.button(
                    p,
                    rect(338., 13., 98., 40.),
                    Action::Stop,
                    '\u{e71a}',
                    "Stop",
                    true,
                );
            }
            Phase::Starting => {
                self.button(
                    p,
                    rect(338., 13., 98., 40.),
                    Action::Stop,
                    '\u{e71a}',
                    "Stop",
                    true,
                );
            }
            Phase::Live(ms) => {
                self.button(
                    p,
                    rect(260., 13., 129., 40.),
                    Action::Stop,
                    '\u{e71a}',
                    "Stop",
                    true,
                );
                p.fill(
                    rect(
                        0.,
                        62.,
                        448. * (ms as f32 / setup.gif.limit() as f32).min(1.),
                        4.,
                    ),
                    0.,
                    RED,
                );
                self.button(
                    p,
                    rect(395., 13., 40., 40.),
                    Action::Cancel,
                    '\u{e711}',
                    "",
                    false,
                );
            }
            Phase::Armed(_) => self.button(
                p,
                rect(395., 13., 40., 40.),
                Action::Cancel,
                '\u{e711}',
                "",
                false,
            ),
            _ => {}
        }
    }
}
#[derive(Copy, Clone, Debug)]
pub enum Phase {
    Ready,
    Armed(u8),
    Starting,
    Live(u64),
    Paused(u64),
    Finishing,
}
