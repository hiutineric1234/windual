use crate::widgets::{Widget, DEVICES};
use crate::{
    library::*,
    paint::*,
    state::*,
    usage::{bytes, formatted, LABELS},
};
use std::time::Instant;
#[path = "apps_view.rs"]
mod apps_view;
#[path = "notices_view.rs"]
mod notices_view;
#[path = "widget_view.rs"]
mod widget_view;
pub use widget_view::draw_widget;

const INK: Color = 0xfffaf8ff;
const TEXT: Color = 0xffdcd8ec;
const DIM: Color = 0xffafa9c6;
const MINT: Color = 0xff72e4c6;
const SALMON: Color = 0xffffa8b3;
const GROUP: [Color; 6] = [
    0xffc89cff, 0xff75dfce, 0xff88bdff, 0xffffc283, 0xffff90bb, 0xffb4df82,
];
const LINES: [Color; 6] = [
    0xffbc9aff, 0xff6fdbcf, 0xff83bcff, 0xffffb584, 0xfffca2cc, 0xffafda76,
];
const SIDE: f32 = 205.;
const TOP: f32 = 76.;
const FIELD: Color = 0xff302a40;
const EDIT: Color = 0xff262235;
pub fn edit_color(index: usize) -> Color {
    if index == 0 {
        FIELD
    } else {
        EDIT
    }
}
#[derive(Default)]
pub struct Layout {
    pub boxes: Vec<(Rect, Hit)>,
    pub fields: [Option<Rect>; 3],
    pub max_scroll: f32,
    pub max_side: usize,
    pub content: Rect,
    pub results: Vec<Hit>,
    pub rows: Vec<f32>,
    pub drops: Vec<(Rect, usize)>,
}
impl Layout {
    pub fn hit(&self, x: f32, y: f32) -> Option<Hit> {
        self.boxes
            .iter()
            .rev()
            .find(|(r, _)| r.contains(x, y))
            .map(|r| r.1)
    }
    pub fn drop_at(&self, x: f32, y: f32) -> Option<usize> {
        self.drops
            .iter()
            .rev()
            .find(|(r, _)| r.contains(x, y))
            .map(|r| r.1)
    }
}
struct View<'a> {
    p: &'a Canvas,
    s: &'a State,
    l: Layout,
    w: f32,
    h: f32,
    accent: Color,
    clip: Option<Rect>,
}
pub fn render(p: &Canvas, s: &State, w: f32, h: f32) -> Layout {
    let base = mix(s.accent, 0xfff7e8ff, 0.69);
    let accent = mix(base, 0xffccacff, 0.42);
    let mut v = View {
        p,
        s,
        w,
        h,
        l: Layout::default(),
        accent,
        clip: None,
    };
    v.background();
    v.top();
    v.sidebar();
    v.body();
    if s.panel != Panel::None {
        v.modal();
    } else if let Some((msg, until)) = &s.toast {
        if *until > Instant::now() {
            v.toast(msg);
        }
    }
    if let Some(k) = s.dragging {
        if let Some(item) = s.book.get(k) {
            let r = rect(s.pointer.0 + 10., s.pointer.1 + 14., 150., 39.);
            p.fill(r, 13., 0xf4352a4b);
            p.stroke(r, 13., v.accent, 1.);
            p.label(r.inset(6.), &item.name, 13., 600, INK, 1);
        }
    }
    v.l
}
fn intersection(a: Rect, b: Rect) -> Rect {
    let x = a.x.max(b.x);
    let y = a.y.max(b.y);
    rect(x, y, a.r().min(b.r()) - x, a.b().min(b.b()) - y)
}
pub fn mark(p: &Canvas, x: f32, y: f32, d: f32) {
    let u = d / 40.;
    for (i, color) in [0xff7668e1, 0xff9f86ff, 0xffe3caff].into_iter().enumerate() {
        let y = y + (2 - i) as f32 * 7. * u;
        let points = [
            (20., 1.),
            (38., 10.),
            (38., 13.),
            (20., 23.),
            (2., 13.),
            (2., 10.),
        ]
        .map(|(xx, yy)| (x + xx * u, y + yy * u));
        p.polygon(&points, color);
        p.polygon(
            &[
                (x + 2. * u, y + 10. * u),
                (x + 20. * u, y + 18.8 * u),
                (x + 38. * u, y + 10. * u),
                (x + 20. * u, y + 22. * u),
            ],
            0x404233a9,
        );
    }
}
fn folder(p: &Canvas, r: Rect, c: Color) {
    let u = r.w / 32.;
    let a = |x, y, w, h| rect(r.x + x * u, r.y + y * u, w * u, h * u);
    p.fill(a(1., 5., 15., 11.), 3.3 * u, mix(c, 0xff26174d, 0.23));
    p.fill(a(1., 8., 30., 19.), 4. * u, mix(c, 0xff352553, 0.25));
    p.fill(a(4., 10., 24., 13.), 2. * u, rgba(INK, 185));
    p.gradient(
        a(0., 12., 32., 16.),
        3.8 * u,
        mix(c, INK, 0.19),
        mix(c, 0xff463b7c, 0.18),
    );
    p.stroke(a(0., 12., 32., 16.), 3.8 * u, 0x70ffffff, 0.7);
}
impl View<'_> {
    fn background(&self) {
        let p = self.p;
        let full = rect(0., 0., self.w, self.h);
        let glass = self.s.glass();
        let base = mix(self.s.accent, 0xff161523, 0.91);
        p.fill(full, 0., rgba(base, if glass { 158 } else { 255 }));
        if glass {
            p.glow(
                self.w * 0.15,
                -30.,
                self.w * 0.68,
                self.h * 0.85,
                rgba(mix(self.s.accent, 0xff695adc, 0.66), 128),
            );
            p.glow(
                self.w * 0.89,
                self.h * 0.82,
                self.w * 0.51,
                self.h * 0.79,
                0x4943649d,
            );
            p.glow(
                self.w * 0.88,
                self.h * 0.02,
                self.w * 0.43,
                self.h * 0.51,
                rgba(mix(self.s.accent, 0xffdc6fa6, 0.55), 96),
            );
            p.glow(
                self.w * 0.13,
                self.h * 0.8,
                self.w * 0.34,
                self.h * 0.55,
                0x373455a4,
            );
            p.gradient(full, 0., 0x14ffffff, 0x06060812);
        }
        p.fill(
            rect(0., 0., SIDE, self.h),
            0.,
            if glass { 0x35080518 } else { 0xff211c31 },
        );
        p.line(SIDE, 0., SIDE, self.h, 0x19ffffff, 1.);
        p.line(1., 0.5, self.w - 1., 0.5, 0x29ffffff, 1.);
    }
    fn add(&mut self, r: Rect, h: Hit) -> bool {
        let r = self.clip.map(|v| intersection(r, v)).unwrap_or(r);
        if r.h > 0. && r.w > 0. {
            self.l.boxes.push((r, h));
        }
        self.s.hover == Some(h) && r.contains(self.s.pointer.0, self.s.pointer.1)
    }
    fn small(&mut self, r: Rect, h: Hit, c: char, size: f32, color: Color) {
        let hot = self.add(r, h);
        if hot {
            self.p.fill(
                r,
                8.,
                if h == Hit::Close {
                    0xffc54357
                } else {
                    0x23ffffff
                },
            );
        }
        self.p.glyph(r, c, size, if hot { INK } else { color });
    }
    fn button(&mut self, r: Rect, h: Hit, text: &str, symbol: Option<char>, strong: bool) {
        let hot = self.add(r, h);
        let c = if strong {
            if hot {
                mix(self.accent, INK, 0.25)
            } else {
                self.accent
            }
        } else if hot {
            0x2cffffff
        } else {
            0x16ffffff
        };
        self.p.fill(r, 11., c);
        self.p.stroke(r, 11., 0x22ffffff, 1.);
        let ink = if strong { 0xff261936 } else { INK };
        if let Some(ic) = symbol {
            self.p.glyph(rect(r.x + 10., r.y, 22., r.h), ic, 14., ink);
            self.p.label(
                rect(r.x + 34., r.y, r.w - 41., r.h),
                text,
                13.5,
                600,
                ink,
                0,
            );
        } else {
            self.p.label(r, text, 13.5, 600, ink, 1);
        }
    }
    fn top(&mut self) {
        let p = self.p;
        mark(p, 23., 20., 38.);
        p.label(rect(72., 14., 125., 46.), "Luma", 26., 650, INK, 0);
        let r = rect(SIDE + 27., 18., self.w - SIDE - 414., 42.);
        let focused = self.s.focus == Some(0);
        p.fill(r, 13., FIELD);
        p.stroke(
            r,
            13.,
            if focused {
                rgba(self.accent, 164)
            } else {
                0x31ffffff
            },
            if focused { 1.25 } else { 1. },
        );
        p.glyph(
            rect(r.x + 10., r.y, 28., 42.),
            '\u{e721}',
            16.,
            if focused { self.accent } else { TEXT },
        );
        self.add(r, Hit::Search);
        let field = rect(r.x + 43., r.y + 10., r.w - 120., 23.);
        self.l.fields[0] = Some(field);
        if self.s.query().is_empty() {
            if !focused {
                p.label(
                    field,
                    if self.s.page == Page::Notifications {
                        "Filter notification apps"
                    } else {
                        "Search apps, links and scripts"
                    },
                    14.5,
                    400,
                    DIM,
                    0,
                );
            }
            let key = rect(r.r() - 63., r.y + 9., 51., 24.);
            p.fill(key, 6., 0x12ffffff);
            p.stroke(key, 6., 0x21ffffff, 1.);
            p.label(key, "Ctrl  K", 11.5, 500, TEXT, 1);
        } else {
            self.small(
                rect(r.r() - 36., r.y + 5., 31., 31.),
                Hit::Clear,
                '\u{e894}',
                14.,
                TEXT,
            );
        }
        self.button(
            rect(r.r() + 12., 18., 90., 42.),
            Hit::Add(self.s.current()),
            "Add",
            Some('\u{e710}'),
            true,
        );
        let x = self.w - 143.;

        self.button(
            rect(x - 126., 18., 118., 42.),
            Hit::Go(Page::Desktop),
            "Widgets",
            Some('\u{eca5}'),
            self.s.page == Page::Desktop,
        );
        self.small(rect(x, 18., 42., 40.), Hit::Min, '\u{e921}', 12., TEXT);
        self.small(
            rect(x + 44., 18., 42., 40.),
            Hit::Max,
            if self.s.maxed { '\u{e923}' } else { '\u{e922}' },
            12.,
            TEXT,
        );
        self.small(
            rect(x + 88., 18., 42., 40.),
            Hit::Close,
            '\u{e8bb}',
            12.,
            TEXT,
        );
    }
    fn side_row(&mut self, y: f32, page: Page, icon: char, name: &str, n: Option<usize>, c: Color) {
        let r = rect(13., y, SIDE - 26., 42.);
        let selected = (self.s.page == page
            || (page == Page::Monitor && matches!(self.s.page, Page::TopApps | Page::Frequent)))
            && self.s.query().is_empty();
        let hot = self.add(r, Hit::Go(page));
        let p = self.p;
        if selected || hot {
            p.fill(
                r,
                11.,
                if selected {
                    rgba(self.accent, 43)
                } else {
                    0x14ffffff
                },
            );
            if selected {
                p.stroke(r, 11., rgba(self.accent, 54), 1.);
            }
        }
        if let Page::Group(i) = page {
            self.l.drops.push((r, i));
            folder(p, rect(r.x + 13., y + 10., 21., 21.), c);
        } else {
            p.glyph(
                rect(r.x + 9., y, 28., 42.),
                icon,
                17.,
                if selected { self.accent } else { TEXT },
            );
        }
        p.label(
            rect(r.x + 46., y, r.w - if n.is_some() { 86. } else { 53. }, r.h),
            name,
            14.,
            if selected { 600 } else { 480 },
            if selected { INK } else { TEXT },
            0,
        );
        if let Some(n) = n {
            p.label(
                rect(r.r() - 39., y, 26., 42.),
                &n.to_string(),
                12.,
                500,
                DIM,
                2,
            );
        }
    }
    fn sidebar(&mut self) {
        let book = &self.s.book;
        self.side_row(
            TOP + 12.,
            Page::Home,
            '\u{e80f}',
            "Home",
            Some(book.count()),
            self.accent,
        );
        self.side_row(
            TOP + 58.,
            Page::Starred,
            '\u{e734}',
            "Starred",
            Some(book.keys().filter(|k| book.get(*k).unwrap().star).count()),
            self.accent,
        );
        self.side_row(
            TOP + 104.,
            Page::Monitor,
            '\u{e9d9}',
            "Device",
            None,
            self.accent,
        );
        let y = TOP + 171.;
        self.p.line(24., y - 7., SIDE - 24., y - 7., 0x20ffffff, 1.);
        self.p
            .label(rect(27., y + 3., 88., 40.), "GROUPS", 11., 650, DIM, 0);
        self.small(
            rect(SIDE - 48., y + 7., 32., 32.),
            Hit::NewGroup,
            '\u{e710}',
            14.,
            TEXT,
        );
        let max_rows = ((self.h - y - 152.) / 44.).floor().max(1.) as usize;
        self.l.max_side = book.groups.len().saturating_sub(max_rows);
        let start = self.s.side.min(self.l.max_side);
        for (i, g) in book.groups.iter().enumerate().skip(start).take(max_rows) {
            self.side_row(
                y + 49. + (i - start) as f32 * 44.,
                Page::Group(i),
                ' ',
                &g.name,
                Some(g.links.len()),
                GROUP[g.hue % 6],
            );
        }
        if self.l.max_side > 0 {
            if start > 0 {
                self.small(
                    rect(34., self.h - 98., 58., 28.),
                    Hit::PrevGroups,
                    '\u{e70e}',
                    13.,
                    TEXT,
                );
            }
            if start < self.l.max_side {
                self.small(
                    rect(101., self.h - 98., 58., 28.),
                    Hit::NextGroups,
                    '\u{e70d}',
                    13.,
                    TEXT,
                );
            }
        }
        self.p
            .line(24., self.h - 70., SIDE - 24., self.h - 70., 0x20ffffff, 1.);
        self.side_row(
            self.h - 56.,
            Page::Appearance,
            '\u{e790}',
            "Appearance",
            None,
            self.accent,
        );
    }

    fn glass(&self, r: Rect, c: Color) {
        let p = self.p;
        p.fill(r.shift(0., 4.), 21., 0x12090716);
        p.gradient(r, 21., rgba(mix(c, INK, 0.53), 40), 0x0cffffff);
        p.stroke(r.inset(0.5), 21., rgba(mix(c, INK, 0.75), 51), 1.);
        p.line(r.x + 22., r.y + 0.5, r.r() - 22., r.y + 0.5, 0x24ffffff, 1.);
    }
    fn website(&self, r: Rect, l: &Link) {
        let p = self.p;
        let x = r.cx();
        let y = r.cy();
        let u = r.w / 40.;
        let domain = l
            .target
            .split('/')
            .nth(2)
            .unwrap_or("")
            .trim_start_matches("www.");
        match domain {
            "youtube.com" => {
                p.fill(rect(r.x, y - 14. * u, r.w, 28. * u), 7. * u, 0xffff203e);
                p.polygon(
                    &[
                        (x - 4. * u, y - 6. * u),
                        (x + 7. * u, y),
                        (x - 4. * u, y + 6. * u),
                    ],
                    INK,
                );
            }
            "google.com" => {
                let colors = [0xff4285f4, 0xff34a853, 0xfffbbc05, 0xffea4335];
                for i in 0..310 {
                    let a = i as f32 * std::f32::consts::PI / 180.;
                    let b = a + 0.031;
                    let c = colors[if i < 49 {
                        0
                    } else if i < 153 {
                        1
                    } else if i < 206 {
                        2
                    } else {
                        3
                    }];
                    p.line(
                        x + a.cos() * 15. * u,
                        y + a.sin() * 15. * u,
                        x + b.cos() * 15. * u,
                        y + b.sin() * 15. * u,
                        c,
                        7.5 * u,
                    );
                }
                p.fill(rect(x, y - 3.7 * u, 18.77 * u, 7.65 * u), 0., colors[0]);
            }
            "github.com" => {
                p.dot(x, y, 19. * u, INK);
                p.polygon(
                    &[
                        (x - 11. * u, y - 13. * u),
                        (x - 2. * u, y - 9. * u),
                        (x + 2. * u, y - 9. * u),
                        (x + 11. * u, y - 13. * u),
                        (x + 11. * u, y - 3. * u),
                        (x - 11. * u, y - 3. * u),
                    ],
                    0xff201a30,
                );
                p.fill(
                    rect(x - 12.5 * u, y - 8. * u, 25. * u, 17. * u),
                    7. * u,
                    0xff201a30,
                );
                p.fill(
                    rect(x - 5. * u, y + 7. * u, 10. * u, 12.5 * u),
                    3. * u,
                    0xff201a30,
                );
                p.line(
                    x - 4. * u,
                    y + 13. * u,
                    x - 11. * u,
                    y + 12. * u,
                    0xff201a30,
                    2.7 * u,
                );
                p.line(
                    x - 11. * u,
                    y + 12. * u,
                    x - 14. * u,
                    y + 8. * u,
                    0xff201a30,
                    2.6 * u,
                );
            }
            "twitch.tv" => {
                p.fill(r, 10. * u, 0xff9351fc);
                p.polygon(
                    &[
                        (x - 12. * u, y - 12. * u),
                        (x + 13. * u, y - 12. * u),
                        (x + 13. * u, y + 3. * u),
                        (x + 6. * u, y + 10. * u),
                        (x - 1. * u, y + 10. * u),
                        (x - 7. * u, y + 15. * u),
                        (x - 7. * u, y + 10. * u),
                        (x - 12. * u, y + 10. * u),
                    ],
                    INK,
                );
                for off in [-4., 4.] {
                    p.fill(
                        rect(x + off * u, y - 6. * u, 2.5 * u, 9. * u),
                        0.,
                        0xff8146e2,
                    );
                }
            }
            _ => {
                let c = GROUP[domain.bytes().fold(0usize, |a, b| a + b as usize) % 6];
                p.gradient(r, 10., c, mix(c, 0xff523c9f, 0.45));
                p.label(
                    r,
                    &l.name
                        .chars()
                        .next()
                        .unwrap_or('W')
                        .to_uppercase()
                        .to_string(),
                    r.w * 0.53,
                    700,
                    0xff21172c,
                    1,
                );
            }
        }
    }
    fn icon(&self, r: Rect, l: &Link) {
        let p = self.p;
        match l.kind {
            Kind::Site => self.website(r, l),
            Kind::Script => {
                p.gradient(r, 8., 0xff263b61, 0xff141729);
                p.stroke(r, 8., 0x66b3d8ff, 1.);
                p.glyph(r, '\u{e756}', r.w * 0.6, 0xff98eaf5);
            }
            Kind::Folder => folder(p, r, 0xffffca76),
            Kind::App
                if l.target
                    .to_ascii_lowercase()
                    .ends_with(r"\system32\calc.exe") =>
            {
                let u = r.w / 40.;
                let a = |x, y, w, h| rect(r.x + x * u, r.y + y * u, w * u, h * u);
                p.gradient(a(4., 0., 32., 40.), 6. * u, 0xffd0ddf8, 0xff7184af);
                p.fill(a(7., 4., 26., 10.), 2. * u, 0xff22365b);
                for row in 0..3 {
                    for col in 0..3 {
                        p.fill(
                            a(7. + 9.2 * col as f32, 17. + 7. * row as f32, 7.6, 5.4),
                            1.7 * u,
                            if col == 2 { 0xff2e52ad } else { 0xffedf3ff },
                        );
                    }
                }
            }
            _ => {
                if !p.file_icon(r, &l.target) {
                    p.glyph(r, '\u{e8a5}', r.w * 0.7, DIM);
                }
            }
        }
    }
    fn tile(&mut self, r: Rect, k: Key) {
        let p = self.p;
        let l = self.s.book.get(k).unwrap();
        let hot = self.add(r, Hit::Open(k))
            || self.s.hover == Some(Hit::Star(k))
            || self.s.hover == Some(Hit::Edit(k));
        if hot {
            p.fill(r, 13., 0x17ffffff);
            p.stroke(r, 13., 0x22ffffff, 1.);
        }
        let y = if hot { r.y - 1.5 } else { r.y };
        let size = if self.s.down == Some(Hit::Open(k)) {
            36.
        } else {
            40.
        };
        let icon = rect(r.cx() - size / 2., y + 12., size, size);
        self.icon(icon, l);
        p.label(
            rect(r.x + 2., y + 60., r.w - 4., 24.),
            &l.name,
            13.,
            500,
            if hot { INK } else { TEXT },
            1,
        );
        if l.star || hot {
            let b = rect(r.r() - 24., r.y + 1., 23., 23.);
            self.small(
                b,
                Hit::Star(k),
                if l.star { '\u{e735}' } else { '\u{e734}' },
                12.,
                if l.star { 0xffffd38d } else { DIM },
            );
        }
    }
    fn group_card(&mut self, r: Rect, i: usize, cols: usize) {
        let g = &self.s.book.groups[i];
        let p = self.p;
        let color = GROUP[g.hue % 6];
        self.glass(r, color);
        let title = rect(r.x + 9., r.y + 7., r.w - 103., 47.);
        let go = Hit::Go(Page::Group(i));
        let hot = self.add(title, go);
        self.l.drops.push((intersection(r, self.l.content), i));
        if self.s.dragging.is_some() && r.contains(self.s.pointer.0, self.s.pointer.1) {
            p.stroke(r, 21., color, 2.)
        }
        folder(p, rect(r.x + 21., r.y + 15., 30., 30.), color);
        p.label(
            rect(r.x + 62., r.y + 9., r.w - 156., 42.),
            &g.name,
            17.5,
            600,
            if hot { color } else { INK },
            0,
        );
        self.small(
            rect(r.r() - 83., r.y + 14., 30., 30.),
            Hit::Add(i),
            '\u{e710}',
            14.,
            TEXT,
        );
        self.small(
            rect(r.r() - 47., r.y + 14., 30., 30.),
            Hit::EditGroup(i),
            '\u{e712}',
            16.,
            TEXT,
        );
        p.line(r.x + 18., r.y + 58., r.r() - 18., r.y + 58., 0x1bffffff, 1.);
        if g.links.is_empty() {
            self.button(
                rect(r.cx() - 81., r.y + 90., 162., 39.),
                Hit::Add(i),
                "Add a shortcut",
                Some('\u{e710}'),
                false,
            );
        }
        let width = (r.w - 24.) / cols as f32;
        for j in 0..g.links.len() {
            let tile = rect(
                r.x + 12. + (j % cols) as f32 * width,
                r.y + 68. + (j / cols) as f32 * 95.,
                width - 1.,
                88.,
            );
            if tile.b() > self.l.content.y && tile.y < self.l.content.b() {
                self.tile(tile, Key(i, j));
            }
        }
    }
    fn title(&mut self, area: Rect, title: &str, subtitle: &str, can_switch: bool) {
        let p = self.p;
        p.label(
            rect(area.x, area.y, area.w - 150., 38.),
            title,
            28.,
            630,
            INK,
            0,
        );
        if !subtitle.is_empty() {
            p.label(
                rect(area.x + 1., area.y + 37., area.w - 104., 22.),
                subtitle,
                13.,
                400,
                DIM,
                0,
            );
        }
        if can_switch {
            let switch = rect(area.r() - 87., area.y + 8., 87., 37.);
            p.fill(switch, 12., 0x2b0b071c);
            p.stroke(switch, 12., 0x20ffffff, 1.);
            for i in 0..2 {
                let r = rect(switch.x + 4. + 40. * i as f32, switch.y + 4., 39., 29.);
                let selected = self.s.book.list == (i == 1);
                if selected {
                    p.fill(r, 9., 0x32ffffff);
                }
                self.small(
                    r,
                    Hit::Layout(i == 1),
                    if i == 0 { '\u{eca5}' } else { '\u{ea37}' },
                    15.,
                    if selected { INK } else { DIM },
                );
            }
        }
    }
    fn body(&mut self) {
        let p = self.p;
        let s = self.s;
        let area = rect(
            SIDE + 28.,
            TOP + 5.,
            self.w - SIDE - 56.,
            self.h - TOP - 26.,
        );
        let query = s.query();
        if s.page == Page::Notifications {
            self.notification_options(area);
            return;
        }
        if query.is_empty() {
            if matches!(s.page, Page::TopApps | Page::Frequent) {
                self.apps_page(area);
                return;
            }
            if s.page == Page::Monitor {
                self.device(area);
                return;
            }
            if s.page == Page::Desktop {
                self.widget_settings(area);
                return;
            }
            if s.page == Page::Appearance {
                self.appearance(area);
                return;
            }
        }
        let searching = !query.is_empty();
        let home = !searching && s.page == Page::Home;
        let list = searching || s.book.list || !home;
        if searching {
            self.title(
                area,
                "Search results",
                "Your groups and installed apps",
                false,
            )
        } else {
            match s.page {
                Page::Home => self.title(
                    area,
                    "My library",
                    &format!(
                        "{} groups    ·    {} shortcuts",
                        s.book.groups.len(),
                        s.book.count()
                    ),
                    true,
                ),
                Page::Group(g) => {
                    let group = &s.book.groups[g];
                    self.title(
                        area,
                        &group.name,
                        &format!("{} shortcuts", group.links.len()),
                        false,
                    );
                    self.button(
                        rect(area.r() - 108., area.y + 9., 108., 37.),
                        Hit::EditGroup(g),
                        "Edit group",
                        None,
                        false,
                    );
                }
                _ => self.title(area, "Starred", "Your favorite shortcuts", false),
            }
        }
        let top = area.y + 74.;
        let footer = if home { 160. } else { 0. };
        let body = rect(area.x, top, area.w, area.b() - top - footer);
        self.l.content = body;
        p.clip(body);
        self.clip = Some(body);
        let y = body.y - s.scroll;
        let end = if !list {
            let columns = if body.w < 650. { 1 } else { 2 };
            let width = (body.w - (columns - 1) as f32 * 17.) / columns as f32;
            let cells = (((width - 20.) / 92.).floor() as usize).clamp(4, 8);
            let mut top = y;
            for row in s.book.groups.chunks(columns).enumerate() {
                let mut height = 0f32;
                for (column, g) in row.1.iter().enumerate() {
                    let h = 79. + 95. * g.links.len().max(1).div_ceil(cells) as f32;
                    let r = rect(body.x + column as f32 * (width + 17.), top, width, h);
                    if r.b() > body.y && r.y < body.b() {
                        self.group_card(r, row.0 * columns + column, cells);
                    }
                    height = height.max(h);
                }
                top += height + 16.;
            }
            top - 16.
        } else {
            self.results(body, y, query)
        };
        p.unclip();
        self.clip = None;
        self.l.max_scroll = ((end - y) - body.h).max(0.);
        if self.l.max_scroll > 0. {
            let height = (body.h * body.h / (body.h + self.l.max_scroll)).max(33.);
            let pos = (body.h - height) * s.scroll / self.l.max_scroll;
            p.fill(
                rect(body.r() + 10., body.y + pos, 4., height),
                2.,
                0x59e3d9fc,
            );
        }
        if home {
            self.strip(rect(body.x, area.b() - 154., area.w, 154.));
        }
    }
    fn results(&mut self, r: Rect, top: f32, q: &str) -> f32 {
        let s = self.s;
        let p = self.p;
        let mut keys: Vec<_> = s
            .book
            .keys()
            .filter(|k| {
                let item = s.book.get(*k).unwrap();
                let group = &s.book.groups[k.0];
                if !q.is_empty() {
                    item.matches(q) || group.name.to_lowercase().contains(&q.to_lowercase())
                } else {
                    match s.page {
                        Page::Group(i) => k.0 == i,
                        Page::Starred => item.star,
                        _ => true,
                    }
                }
            })
            .map(Hit::Open)
            .collect();
        if !q.is_empty() {
            for (i, app) in s.catalog.iter().enumerate() {
                if app.matches(q) && !s.book.keys().any(|k| app.same(s.book.get(k).unwrap())) {
                    keys.push(Hit::GoApp(i));
                }
            }
            keys.sort_by_key(|h| {
                let l = match h {
                    Hit::GoApp(i) => &s.catalog[*i],
                    Hit::Open(k) => s.book.get(*k).unwrap(),
                    _ => unreachable!(),
                };
                !l.name.to_lowercase().starts_with(&q.to_lowercase())
            });
        }
        if keys.is_empty() {
            let center = r.y + r.h * 0.36;
            let text = if !q.is_empty() {
                "No matching apps or shortcuts"
            } else if s.page == Page::Starred {
                "Hover a shortcut and select its star"
            } else {
                "Drop files here or add a shortcut"
            };
            p.glyph(
                rect(r.x, center - 44., r.w, 40.),
                if q.is_empty() { '\u{e8b7}' } else { '\u{e721}' },
                28.,
                self.accent,
            );
            p.label(rect(r.x, center, r.w, 40.), text, 17., 550, TEXT, 1);
            if q.is_empty() && s.page != Page::Starred {
                self.button(
                    rect(r.cx() - 76., center + 54., 152., 39.),
                    Hit::Add(s.current()),
                    "Add shortcut",
                    Some('\u{e710}'),
                    true,
                );
            }
        }
        let mut y = top;
        for (idx, action) in keys.iter().copied().enumerate() {
            self.l.results.push(action);
            self.l.rows.push(y - top);
            let row = rect(r.x, y, r.w, 62.);
            y += 68.;
            if row.b() < r.y || row.y > r.b() {
                continue;
            }
            let (link, group) = match action {
                Hit::Open(k) => (s.book.get(k).unwrap(), s.book.groups[k.0].name.as_str()),
                Hit::GoApp(i) => (&s.catalog[i], "Start menu"),
                _ => continue,
            };
            let hot = self.add(row, action);
            let focused = !q.is_empty() && s.active == idx;
            p.fill(
                row,
                13.,
                if hot || focused {
                    rgba(self.accent, 46)
                } else {
                    0x10ffffff
                },
            );
            p.stroke(
                row.inset(0.5),
                13.,
                if focused {
                    rgba(self.accent, 156)
                } else {
                    0x16ffffff
                },
                1.,
            );
            self.icon(rect(row.x + 16., row.y + 14., 34., 34.), link);
            p.label(
                rect(row.x + 65., row.y + 6., row.w - 252., 25.),
                &link.name,
                15.,
                590,
                INK,
                0,
            );
            p.label(
                rect(row.x + 65., row.y + 30., row.w - 252., 23.),
                &format!("{}   ·   {}", group, link.kind.name()),
                12.5,
                400,
                DIM,
                0,
            );
            match action {
                Hit::Open(k) => {
                    self.small(
                        rect(row.r() - 89., row.y + 13., 36., 36.),
                        Hit::Star(k),
                        if link.star { '\u{e735}' } else { '\u{e734}' },
                        16.,
                        if link.star { 0xffffcf73 } else { DIM },
                    );
                    self.small(
                        rect(row.r() - 47., row.y + 13., 36., 36.),
                        Hit::Edit(k),
                        '\u{e712}',
                        17.,
                        TEXT,
                    );
                }
                Hit::GoApp(i) => {
                    self.button(
                        rect(row.r() - 93., row.y + 14., 80., 34.),
                        Hit::PinApp(i),
                        "Pin",
                        Some('\u{e718}'),
                        false,
                    );
                }
                _ => {}
            }
        }
        y - 6.
    }

    fn chart(&self, i: usize, r: Rect) {
        let values: Vec<f64> = self
            .s
            .live
            .samples
            .iter()
            .filter_map(|sample| sample.values()[i])
            .collect();
        if values.is_empty() {
            return;
        }
        let p = self.p;
        let maximum = if i < 3 {
            100.
        } else {
            values.iter().copied().fold(1024., f64::max) * 1.06
        };
        let mut points = vec![];
        let n = values.len();
        let offset = 60 - n.min(60);
        for (j, v) in values.iter().enumerate() {
            let x = r.x + (offset + j) as f32 / 59. * r.w;
            let y = r.b() - (*v / maximum).clamp(0., 1.) as f32 * r.h;
            points.push((x, y));
        }
        let color = LINES[i];
        if points.len() > 1 {
            let mut below = points.clone();
            below.push((r.r(), r.b()));
            below.push((points[0].0, r.b()));
            p.polygon(&below, rgba(color, 25));
            for pair in points.windows(2) {
                let (a, b) = pair[0];
                let (c, d) = pair[1];
                p.line(a, b, c, d, color, 1.8);
                p.dot(a, b, 0.82, color);
            }
        }
        if let Some(&(x, y)) = points.last() {
            p.dot(x, y, 5., rgba(color, 50));
            p.dot(x, y, 2.6, color);
        }
    }
    fn metric(&mut self, r: Rect, i: usize, big: bool) {
        let p = self.p;
        let s = self.s;
        let now = s.live.latest();
        let c = LINES[i];
        self.glass(r, c);
        if !big {
            self.add(r, Hit::Go(Page::Monitor));
        }
        let icon = [
            '\u{e950}', '\u{e964}', '\u{e7f4}', '\u{e896}', '\u{e898}', '\u{eda2}',
        ][i];
        p.glyph(rect(r.x + 13., r.y + 12., 23., 20.), icon, 14., c);
        p.label(
            rect(r.x + 41., r.y + 10., r.w - 52., 24.),
            LABELS[i],
            13.5,
            560,
            TEXT,
            0,
        );
        let value = formatted(i, now.values()[i]);
        p.label(
            rect(r.x + 17., r.y + 33., r.w - 29., 34.),
            &value,
            if value.len() >= 10 { 19. } else { 23.5 },
            620,
            INK,
            0,
        );
        if big {
            let detail = match i {
                0 => format!(
                    "{} logical processors",
                    std::thread::available_parallelism()
                        .map(usize::from)
                        .unwrap_or(1)
                ),
                1 => {
                    if now.total > 0. {
                        format!(
                            "{} of {}",
                            bytes(now.total * now.ram.unwrap_or_default() / 100.),
                            bytes(now.total)
                        )
                    } else {
                        "Physical memory".into()
                    }
                }
                2 => "Busiest GPU engine".into(),
                3 => "Received across adapters".into(),
                4 => "Sent across adapters".into(),
                _ => format!(
                    "Read {}    Write {}",
                    formatted(5, now.read),
                    formatted(5, now.write)
                ),
            };
            p.label(
                rect(r.x + 17., r.y + 68., r.w - 31., 24.),
                &detail,
                12.5,
                420,
                DIM,
                0,
            );
            for k in 0..3 {
                let y = r.y + 104. + k as f32 * (r.h - 125.) * 0.5;
                p.line(r.x + 17., y, r.r() - 17., y, 0x18ffffff, 1.);
            }
        }
        let ht = if big { r.h - 125. } else { 27. };
        self.chart(i, rect(r.x + 17., r.b() - ht - 15., r.w - 34., ht));
    }
    fn strip(&mut self, r: Rect) {
        let p = self.p;
        p.label(
            rect(r.x + 1., r.y, 195., 31.),
            "Device activity",
            17.,
            600,
            INK,
            0,
        );
        let info = rect(r.r() - 96., r.y, 96., 31.);
        self.add(info, Hit::Go(Page::Monitor));
        p.dot(info.x + 22., info.cy(), 3.4, MINT);
        p.label(
            rect(info.x + 32., info.y, 42., 31.),
            "Live",
            13.,
            520,
            TEXT,
            0,
        );
        p.glyph(rect(r.r() - 20., r.y, 18., 31.), '\u{e76c}', 12., DIM);
        let width = (r.w - 39.) / 4.;
        for i in 0..4 {
            self.metric(
                rect(r.x + (width + 13.) * i as f32, r.y + 41., width, r.h - 41.),
                i,
                false,
            );
        }
    }
    fn device(&mut self, area: Rect) {
        self.title(
            area,
            "Device activity",
            "Last 60 seconds    ·    Updates once a second",
            false,
        );
        self.activity_tabs(area);
        let w = (area.w - 30.) / 3.;
        let h = (area.h - 100.) / 2.;
        for i in 0..6 {
            self.metric(
                rect(
                    area.x + (i % 3) as f32 * (w + 15.),
                    area.y + 78. + (i / 3) as f32 * (h + 15.),
                    w,
                    h,
                ),
                i,
                true,
            );
        }
    }
    fn widget_settings(&mut self, area: Rect) {
        let s = self.s;
        let p = self.p;
        self.title(area,"Desktop widgets",
            if !s.desktop_ok{"Waiting for Windows Explorer to restore the desktop."}
            else if s.book.layout_locked{"Unlock the layout to move or resize a widget."}
            else{"Drag a title to move it. Double-click to fold it. Drag the lower-right corner to resize."},false);
        self.button(
            rect(area.r() - 92., area.y + 1., 92., 38.),
            Hit::Close,
            "Done",
            None,
            true,
        );
        let entries = [
            (
                Hit::Pin,
                if s.book.pinned {
                    "Hide widgets"
                } else {
                    "Show widgets"
                },
                '\u{e7f4}',
            ),
            (
                Hit::LockWidgets,
                if s.book.layout_locked {
                    "Unlock layout"
                } else {
                    "Lock layout"
                },
                if s.book.layout_locked {
                    '\u{e785}'
                } else {
                    '\u{e72e}'
                },
            ),
            (Hit::ResetWidgets, "Reset positions", '\u{e777}'),
            (Hit::NewGroup, "New group", '\u{e710}'),
        ];
        let x = area.x;
        let width = (area.w - 24.) / 4.;
        for (i, (hit, text, ic)) in entries.iter().enumerate() {
            self.button(
                rect(x + i as f32 * (width + 8.), area.y + 73., width, 38.),
                *hit,
                text,
                Some(*ic),
                false,
            );
        }
        let body = rect(x, area.y + 126., area.w, area.h - 176.);
        self.l.content = body;
        p.clip(body);
        self.clip = Some(body);
        let mut y = body.y - s.scroll;
        let choices = vec![
            ("Device activity", DEVICES.to_vec()),
            (
                "Tools",
                vec![
                    Widget::Music,
                    Widget::Frequent,
                    Widget::Capture,
                    Widget::Notifications,
                ],
            ),
            (
                "Shortcut groups",
                (0..s.book.groups.len()).map(Widget::Group).collect(),
            ),
        ];
        let cols = 2;
        let card_width = (area.w - 12.) / 2.;
        for (title, items) in choices {
            p.label(rect(x, y, area.w, 30.), title, 15.5, 600, INK, 0);
            y += 37.;
            for row in items.chunks(cols) {
                for (i, id) in row.iter().copied().enumerate() {
                    let r = rect(x + i as f32 * (card_width + 12.), y, card_width, 65.);
                    if r.y > body.b() || r.b() < body.y {
                        continue;
                    }
                    let selected = s.book.widget(id).is_some_and(|v| !v.hidden);
                    let color = widget_view::hue(&s.book, id);
                    p.fill(
                        r,
                        13.,
                        if selected {
                            rgba(color, 24)
                        } else {
                            0x0cffffff
                        },
                    );
                    p.stroke(
                        r.inset(0.5),
                        13.,
                        if selected {
                            rgba(color, 54)
                        } else {
                            0x19ffffff
                        },
                        1.,
                    );
                    if let Widget::Group(_) = id {
                        folder(p, rect(r.x + 14., r.y + 19., 26., 26.), color)
                    } else {
                        let ic = match id {
                            Widget::Music => '\u{e8d6}',
                            Widget::Capture => '\u{e722}',
                            Widget::Notifications => '\u{ea8f}',
                            Widget::Frequent => '\u{e823}',
                            Widget::TopApps => '\u{e9d9}',
                            Widget::Performance => '\u{e9d9}',
                            Widget::Graphics => '\u{e7f4}',
                            Widget::Network => '\u{e774}',
                            Widget::Disk | Widget::Drives => '\u{eda2}',
                            _ => '\u{e950}',
                        };
                        p.glyph(rect(r.x + 8., r.y, 38., 65.), ic, 19., color);
                    }
                    let inner = r.w
                        - if id == Widget::Notifications && r.w >= 380. {
                            self.button(
                                rect(r.r() - 149., r.y + 15., 63., 35.),
                                Hit::Go(Page::Notifications),
                                "Apps",
                                None,
                                false,
                            );
                            201.
                        } else {
                            137.
                        };
                    p.label(
                        rect(r.x + 49., r.y + 8., inner, 24.),
                        id.title(&s.book),
                        14.5,
                        600,
                        INK,
                        0,
                    );
                    p.label(
                        rect(r.x + 49., r.y + 31., inner, 24.),
                        &id.description(&s.book),
                        12.,
                        430,
                        TEXT,
                        0,
                    );
                    self.button(
                        rect(r.r() - 80., r.y + 15., 70., 35.),
                        Hit::SelectWidget(id),
                        if selected { "Remove" } else { "+ Add" },
                        None,
                        !selected,
                    );
                }
                y += 74.;
            }
            y += 8.;
        }
        p.unclip();
        self.clip = None;
        self.l.max_scroll = (y - body.y + s.scroll - body.h).max(0.);
        if self.l.max_scroll > 0. {
            let thumb = (body.h * body.h / (body.h + self.l.max_scroll)).max(24.);
            p.fill(
                rect(
                    body.r() + 10.,
                    body.y + (body.h - thumb) * s.scroll / self.l.max_scroll,
                    4.,
                    thumb,
                ),
                2.,
                0x59e3d9fc,
            );
        }
        let message = if area.w < 740. {
            "Shortcuts stay in your library."
        } else if !s.book.pinned {
            "Widgets are hidden. Your layout is saved."
        } else {
            "Removing a widget keeps its shortcuts in your library."
        };
        p.label(
            rect(x, area.b() - 39., area.w - 296., 34.),
            message,
            13.,
            440,
            TEXT,
            0,
        );
        self.button(
            rect(area.r() - 275., area.b() - 40., 146., 37.),
            Hit::Toolbar,
            "Hardware Bar",
            Some('\u{e713}'),
            false,
        );
        self.button(
            rect(area.r() - 119., area.b() - 40., 119., 37.),
            Hit::Exit,
            "Exit Luma",
            Some('\u{e7e8}'),
            false,
        );
    }
    fn appearance(&mut self, area: Rect) {
        self.title(
            area,
            "Appearance",
            if area.h < 548. {
                ""
            } else {
                "Luma follows the accent color on this PC."
            },
            false,
        );
        let card = rect(
            area.x,
            area.y + (area.h - 475.).clamp(42., 81.),
            area.w,
            147.,
        );
        self.glass(card, self.accent);
        let p = self.p;
        let x = card.x + 23.;
        p.label(
            rect(x, card.y + 14., 320., 32.),
            "Window material",
            17.,
            600,
            INK,
            0,
        );
        let text = if !self.s.book.glass {
            "Solid uses an opaque background."
        } else if !self.s.transparency {
            "Transparency is off in Windows."
        } else if !self.s.glass_ok {
            "A solid background is active on this display."
        } else {
            "Glass uses the Windows backdrop."
        };
        p.label(
            rect(x, card.y + 46., card.w - 50., 26.),
            text,
            14.,
            430,
            TEXT,
            0,
        );
        for (i, label) in ["Glass", "Solid"].iter().enumerate() {
            self.button(
                rect(x + i as f32 * 125., card.y + 87., 113., 39.),
                Hit::Glass(i == 0),
                label,
                None,
                self.s.book.glass == (i == 0),
            );
        }
        for (n, c) in [self.s.accent, self.accent, 0xffe7d9fa]
            .into_iter()
            .enumerate()
        {
            p.dot(card.r() - 104. + n as f32 * 27., card.y + 106., 17., c);
            p.ring(
                card.r() - 104. + n as f32 * 27.,
                card.y + 106.,
                17.,
                0x62ffffff,
                1.,
            );
        }
        let startup = rect(area.x, card.b() + 14., area.w, 66.);
        p.fill(startup, 15., 0x12ffffff);
        p.glyph(
            rect(startup.x + 12., startup.y, 42., startup.h),
            '\u{e7e8}',
            19.,
            self.accent,
        );
        p.label(
            rect(startup.x + 63., startup.y + 6., startup.w - 180., 26.),
            "Start with Windows",
            15.,
            600,
            INK,
            0,
        );
        p.label(
            rect(startup.x + 63., startup.y + 30., startup.w - 180., 23.),
            "Restore Luma in its saved position at sign-in.",
            13.,
            420,
            DIM,
            0,
        );
        self.button(
            rect(startup.r() - 96., startup.y + 14., 78., 38.),
            Hit::Startup,
            if self.s.startup { "On" } else { "Off" },
            None,
            self.s.startup,
        );
        p.label(
            rect(area.x, card.b() + 90., area.w, 30.),
            "Windows personalization",
            16.,
            600,
            INK,
            0,
        );
        for (i, (title, info, ic, uri)) in [
            (
                "Colors",
                "Accent color, dark mode and transparency",
                '\u{e790}',
                "ms-settings:colors",
            ),
            (
                "Themes",
                "Choose a Windows theme",
                '\u{e771}',
                "ms-settings:themes",
            ),
            (
                "Visual effects",
                "Animation and transparency options",
                '\u{e7f4}',
                "ms-settings:easeofaccess-visualeffects",
            ),
        ]
        .iter()
        .enumerate()
        {
            let row = rect(area.x, card.b() + 130. + i as f32 * 70., area.w, 62.);
            let hot = self.add(row, Hit::System(uri));
            p.fill(row, 15., if hot { 0x23ffffff } else { 0x10ffffff });
            p.glyph(rect(row.x + 12., row.y, 42., row.h), *ic, 19., self.accent);
            p.label(
                rect(row.x + 63., row.y + 8., row.w - 115., 26.),
                title,
                15.,
                600,
                INK,
                0,
            );
            p.label(
                rect(row.x + 63., row.y + 33., row.w - 115., 23.),
                info,
                13.,
                420,
                DIM,
                0,
            );
            p.glyph(rect(row.r() - 47., row.y, 33., row.h), '\u{e8a7}', 15., DIM);
        }
    }
    fn toast(&mut self, s: &str) {
        let undo = self.s.undo.is_some();
        let width = if undo { 405. } else { 344. };
        let r = rect((self.w - width) / 2., self.h - 76., width, 50.);
        self.p.fill(r, 16., 0xff30273f);
        self.p.stroke(r, 16., rgba(self.accent, 105), 1.);
        self.p
            .label(rect(r.x + 18., r.y, 308., 50.), s, 13.5, 550, INK, 0);
        if undo {
            self.button(
                rect(r.r() - 74., r.y + 9., 63., 32.),
                Hit::Undo,
                "Undo",
                None,
                false,
            );
        }
    }

    fn entry(&mut self, r: Rect, n: usize, name: &str, hint: &str) {
        let p = self.p;
        p.label(rect(r.x, r.y - 27., r.w, 24.), name, 13., 550, TEXT, 0);
        p.fill(r, 11., EDIT);
        let hot = self.s.focus == Some(n);
        p.stroke(r, 11., if hot { self.accent } else { 0x32ffffff }, 1.);
        let field = rect(r.x + 13., r.y + 10., r.w - 26., 23.);
        self.l.fields[n] = Some(field);
        if !hot && self.s.fields[n].is_empty() {
            p.label(field, hint, 14., 420, DIM, 0);
        }
        self.add(r, Hit::Focus(n));
    }
    fn modal(&mut self) {
        let p = self.p;
        let s = self.s;
        self.l.boxes.clear();
        self.l.fields = [None; 3];
        self.l.drops.clear();
        self.l.results.clear();
        let background = rect(0., 0., self.w, self.h);
        p.fill(background, 0., 0x99080616);
        self.add(background, Hit::Empty);
        let (title, height, primary) = match s.panel {
            Panel::None => return,
            Panel::Add => ("Add a shortcut", 391., ""),
            Panel::Group(i) => (
                if i.is_some() {
                    "Edit group"
                } else {
                    "New group"
                },
                338.,
                if i.is_some() { "Save" } else { "Create group" },
            ),
            Panel::Link(k, kind) => (
                if k.is_some() {
                    "Edit shortcut"
                } else if kind == Kind::Site {
                    "New website"
                } else {
                    "Add shortcut"
                },
                433.,
                if k.is_some() { "Save" } else { "Add shortcut" },
            ),
            Panel::RemoveGroup(_) => ("Remove this group?", 254., "Remove"),
            Panel::RemoveLink(_) => ("Remove this shortcut?", 254., "Remove"),
            Panel::Run(_) => ("Run this script?", 305., "Run script"),
        };
        let r = rect((self.w - 450.) / 2., (self.h - height) / 2., 450., height);
        self.add(r, Hit::Empty);
        p.fill(r.shift(0., 8.), 22., 0x39020009);
        p.gradient(r, 22., 0xff3d3254, 0xff211d32);
        p.stroke(r, 22., 0x51ffffff, 1.);
        let x = r.x + 26.;
        let y = r.y;
        let width = r.w - 52.;
        p.label(rect(x, y + 18., r.w - 91., 35.), title, 21., 610, INK, 0);
        self.small(
            rect(r.r() - 56., y + 19., 32., 32.),
            Hit::Dismiss,
            '\u{e8bb}',
            14.,
            TEXT,
        );
        if !matches!(s.panel, Panel::Add) {
            let b = r.b() - 64.;
            self.button(
                rect(r.r() - 254., b, 86., 39.),
                Hit::Dismiss,
                "Cancel",
                None,
                false,
            );
            self.button(
                rect(r.r() - 158., b, 132., 39.),
                Hit::Save,
                primary,
                None,
                true,
            );
        }
        let group_name = &s.book.groups[s.group.min(s.book.groups.len() - 1)].name;
        let bottom = r.b() - 64.;
        match s.panel {
            Panel::Add => {
                for (i, (text, detail, ic, hit)) in [
                    (
                        "App or file",
                        "Choose a program, document or shortcut",
                        '\u{e8a5}',
                        Hit::Browse(Kind::App),
                    ),
                    (
                        "Website",
                        "Open a web address in your default browser",
                        '\u{e774}',
                        Hit::AddWeb,
                    ),
                    (
                        "Folder",
                        "Pin a folder from your PC",
                        '\u{e8b7}',
                        Hit::Browse(Kind::Folder),
                    ),
                    (
                        "Script",
                        "PowerShell, Python or a batch file",
                        '\u{e756}',
                        Hit::Browse(Kind::Script),
                    ),
                ]
                .iter()
                .enumerate()
                {
                    let row = rect(x, y + 68. + i as f32 * 71., width, 63.);
                    let hot = self.add(row, *hit);
                    p.fill(row, 12., if hot { 0x22ffffff } else { 0x10ffffff });
                    p.glyph(rect(x + 9., row.y, 44., row.h), *ic, 20., GROUP[i]);
                    p.label(
                        rect(x + 58., row.y + 7., width - 103., 24.),
                        text,
                        14.5,
                        600,
                        INK,
                        0,
                    );
                    p.label(
                        rect(x + 58., row.y + 31., width - 84., 23.),
                        detail,
                        12.,
                        440,
                        DIM,
                        0,
                    );
                    p.glyph(
                        rect(row.r() - 36., row.y, 30., row.h),
                        '\u{e76c}',
                        11.,
                        TEXT,
                    );
                }
                if s.error.is_empty() {
                    p.label(
                        rect(x, r.b() - 40., width, 26.),
                        "Or drop shortcuts directly onto a group",
                        12.5,
                        400,
                        DIM,
                        1,
                    );
                }
            }
            Panel::Group(i) => {
                self.entry(
                    rect(x, y + 98., width, 43.),
                    1,
                    "Group name",
                    "e.g. Creative tools",
                );
                p.label(
                    rect(x, y + 154., width, 25.),
                    "Folder color",
                    13.,
                    550,
                    TEXT,
                    0,
                );
                for (i, color) in GROUP.iter().enumerate() {
                    let a = rect(x + i as f32 * 47., y + 184., 39., 39.);
                    let hot = self.add(a, Hit::Hue(i));
                    p.dot(a.cx(), a.cy(), if hot { 15. } else { 13. }, *color);
                    if s.hue == i {
                        p.ring(a.cx(), a.cy(), 17., INK, 1.4);
                        p.glyph(a, '\u{e73e}', 13., 0xff36203a);
                    }
                }
                if let Some(g) = i {
                    self.small(
                        rect(x, bottom, 38., 39.),
                        Hit::Delete,
                        '\u{e74d}',
                        16.,
                        SALMON,
                    );
                    if g > 0 {
                        self.small(
                            rect(x + 43., bottom, 38., 39.),
                            Hit::GroupMove(g, -1),
                            '\u{e70e}',
                            15.,
                            TEXT,
                        );
                    }
                    if g + 1 < s.book.groups.len() {
                        self.small(
                            rect(x + 86., bottom, 38., 39.),
                            Hit::GroupMove(g, 1),
                            '\u{e70d}',
                            15.,
                            TEXT,
                        );
                    }
                }
            }
            Panel::Link(k, kind) => {
                self.entry(
                    rect(x, y + 94., width, 43.),
                    1,
                    "Name",
                    if kind == Kind::Site {
                        "Optional, defaults to the website name"
                    } else {
                        "Shortcut name"
                    },
                );
                if kind == Kind::Site {
                    self.entry(
                        rect(x, y + 181., width, 43.),
                        2,
                        "Website address",
                        "https://example.com",
                    );
                } else {
                    p.label(
                        rect(x, y + 151., width, 27.),
                        kind.name(),
                        13.,
                        550,
                        TEXT,
                        0,
                    );
                    p.label(
                        rect(x, y + 181., width, 35.),
                        &s.fields[2],
                        12.5,
                        450,
                        DIM,
                        0,
                    );
                }
                p.label(rect(x, y + 238., width, 25.), "Group", 13., 550, TEXT, 0);
                let g = rect(x, y + 266., width, 45.);
                p.fill(g, 11., 0x12ffffff);
                self.small(
                    rect(x + 4., g.y + 4., 37., 37.),
                    Hit::GroupStep(-1),
                    '\u{e76b}',
                    14.,
                    TEXT,
                );
                self.small(
                    rect(g.r() - 41., g.y + 4., 37., 37.),
                    Hit::GroupStep(1),
                    '\u{e76c}',
                    14.,
                    TEXT,
                );
                p.label(
                    rect(g.x + 48., g.y, width - 96., g.h),
                    group_name,
                    14.5,
                    550,
                    INK,
                    1,
                );
                if let Some(key) = k {
                    self.small(
                        rect(x, bottom, 38., 39.),
                        Hit::Delete,
                        '\u{e74d}',
                        16.,
                        SALMON,
                    );
                    if key.1 > 0 {
                        self.small(
                            rect(x + 43., bottom, 38., 39.),
                            Hit::Move(key, -1),
                            '\u{e76b}',
                            15.,
                            TEXT,
                        );
                    }
                    if key.1 + 1 < s.book.groups[key.0].links.len() {
                        self.small(
                            rect(x + 86., bottom, 38., 39.),
                            Hit::Move(key, 1),
                            '\u{e76c}',
                            15.,
                            TEXT,
                        );
                    }
                }
            }
            Panel::Run(k) => {
                let link = s.book.get(k).unwrap();
                p.label(
                    rect(x, y + 67., width, 24.),
                    "Only run scripts you trust.",
                    14.,
                    550,
                    SALMON,
                    0,
                );
                p.label(rect(x, y + 99., width, 26.), &link.name, 15., 620, INK, 0);
                for (i, line) in link
                    .target
                    .chars()
                    .collect::<Vec<_>>()
                    .chunks(48)
                    .take(4)
                    .enumerate()
                {
                    p.label(
                        rect(x, y + 128. + i as f32 * 20., width, 21.),
                        &line.iter().collect::<String>(),
                        12.,
                        400,
                        TEXT,
                        0,
                    );
                }
            }
            Panel::RemoveLink(_) | Panel::RemoveGroup(_) => {
                let description = if let Panel::RemoveGroup(g) = s.panel {
                    format!(
                        "{}    ·    {} shortcuts",
                        s.book.groups[g].name,
                        s.book.groups[g].links.len()
                    )
                } else if let Panel::RemoveLink(k) = s.panel {
                    s.book.get(k).unwrap().name.clone()
                } else {
                    String::new()
                };
                p.label(rect(x, y + 68., width, 31.), &description, 17., 570, INK, 0);
                p.label(
                    rect(x, y + 105., width, 27.),
                    "The original apps and files stay on your PC.",
                    14.,
                    420,
                    TEXT,
                    0,
                );
            }
            _ => {}
        }
        if !s.error.is_empty() {
            let yy = if s.panel == Panel::Add {
                r.b() - 37.
            } else {
                bottom - 44.
            };
            p.label(rect(x, yy, width, 28.), &s.error, 12.5, 510, SALMON, 0);
        }
    }
}
