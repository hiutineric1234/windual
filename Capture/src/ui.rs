use crate::{document::Tool, paint::*, screen::Area};
pub const INK: Color = 0xfff7f4ff;
pub const MUTED: Color = 0xffc2bdd5;
pub const DARK: Color = 0xff201834;
pub const PANEL: Color = 0xff302b45;
pub const RIM: Color = 0x26ffffff;
pub const ACCENT: Color = 0xffd0b1ff;
pub const BLUE: Color = 0xffabceff;
pub const RED: Color = 0xffff8e9f;
pub const MINT: Color = 0xff80e9d4;
#[derive(Debug, Copy, Clone, Eq, PartialEq)]
pub enum Action {
    Mode(bool),
    Full,
    Cancel,
    Record,
    Pointer,
    Stop,
    New(bool),
    Tool(Tool),
    Color(usize),
    Weight,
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
        let c = if action == Action::Stop { RED } else { ACCENT };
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
                mix(c, BLUE, if hot { 0.56 } else { 0.23 }),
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
    pub fn selection(
        &mut self,
        p: &Canvas,
        width: f32,
        height: f32,
        bottom: bool,
        video: bool,
        drag: Option<Area>,
        scale: f32,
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
            let c = if video { RED } else { BLUE };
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
        let x = (width - 472.) / 2.;
        let y = if bottom { height - 102. } else { 22. };
        let bar = rect(x, y, 472., 56.);
        p.fill(bar.shift(0., 3.).inset(-2.), 16., 0x42000000);
        p.gradient(bar, 15., PANEL, 0xff1c192e);
        p.stroke(bar.inset(0.5), 15., 0x61d0bfff, 1.);
        for (off, w, a, icon, label, strong) in [
            (
                9.,
                132.,
                Action::Mode(false),
                '\u{e722}',
                "Screenshot",
                !video,
            ),
            (
                147.,
                126.,
                Action::Mode(true),
                '\u{e714}',
                "Record GIF",
                video,
            ),
            (279., 132., Action::Full, '\u{e740}', "Full screen", false),
            (417., 46., Action::Cancel, '\u{e711}', "", false),
        ] {
            self.button(p, rect(x + off, y + 9., w, 38.), a, icon, label, strong);
        }
        let help = rect(bar.cx() - 213., bar.b() + 7., 426., 29.);
        p.fill(help, 9., 0xe5161426);
        p.label(
            help,
            "Drag to select   ·   Space moves controls   ·   Esc cancels",
            12.5,
            500,
            INK,
            1,
        );
    }
    pub fn recording(&mut self, p: &Canvas, size: (i32, i32), pointer: bool, phase: Phase) {
        self.hits.clear();
        p.gradient(rect(0., 0., 448., 66.), 0., PANEL, 0xff1b182b);
        p.stroke(rect(0.5, 0.5, 447., 65.), 0., 0x38ffffff, 1.);
        let (title, detail) = match phase {
            Phase::Ready => (
                format!("{} × {}  GIF", size.0, size.1),
                "10 fps   ·   Up to 15 seconds".to_owned(),
            ),
            Phase::Armed(n) => (format!("Starting in {n}…"), "Esc cancels".into()),
            Phase::Live(ms) => (
                format!("Recording   {:.1}s", ms as f32 / 1000.),
                "Silent GIF   ·   15s limit".into(),
            ),
            Phase::Finishing => ("Finishing GIF…".into(), "Preparing your preview".into()),
        };
        p.dot(
            21.,
            24.,
            5.,
            if matches!(phase, Phase::Live(_)) {
                RED
            } else {
                ACCENT
            },
        );
        p.label(rect(34., 9., 208., 27.), &title, 15., 640, INK, 0);
        p.label(rect(34., 34., 212., 20.), &detail, 12., 460, MUTED, 0);
        match phase {
            Phase::Ready => {
                self.button(
                    p,
                    rect(207., 13., 74., 40.),
                    Action::Pointer,
                    '\u{e962}',
                    if pointer { "On" } else { "Off" },
                    pointer,
                );
                self.button(
                    p,
                    rect(287., 13., 102., 40.),
                    Action::Record,
                    '\u{e7c8}',
                    "Record",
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
                    rect(0., 62., 448. * (ms as f32 / 15000.).min(1.), 4.),
                    0.,
                    RED,
                );
            }
            _ => {}
        }
        if !matches!(phase, Phase::Finishing) {
            self.button(
                p,
                rect(395., 13., 40., 40.),
                Action::Cancel,
                '\u{e711}',
                "",
                false,
            );
        }
    }
}
#[derive(Copy, Clone, Debug)]
pub enum Phase {
    Ready,
    Armed(u8),
    Live(u64),
    Finishing,
}
