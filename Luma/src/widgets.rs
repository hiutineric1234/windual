use crate::library::Library;
use serde::{Deserialize, Serialize};

/// Positions are saved as signed physical screen coordinates. The desktop
/// origin is not necessarily on the same screen as the Windows primary monitor.
pub type Bounds = [i32; 4];
pub const BAR: f32 = 32.;
pub const GAP: i32 = 14;

#[derive(Default, Copy, Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(default)]
pub struct Placement {
    pub bounds: Option<Bounds>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub screen: Option<crate::displays::Frame>,
    pub hidden: bool,
    pub collapsed: bool,
}

/// Extra placements are separate so six-slot libraries remain valid.
#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(default)]
pub struct Extras {
    pub top: Placement,
    pub frequent: Placement,
    pub music: Placement,
    pub capture: Placement,
    pub notifications: Placement,
    pub clipboard: Placement,
    pub sources: crate::notices::Settings,
    pub tracking: bool,
    pub order: usize,
    pub rows: usize,
}
impl Default for Extras {
    fn default() -> Self {
        let off = Placement {
            hidden: true,
            ..Default::default()
        };
        Self {
            top: off,
            frequent: off,
            music: Default::default(),
            capture: off,
            notifications: off,
            clipboard: off,
            sources: Default::default(),
            tracking: false,
            order: 0,
            rows: 5,
        }
    }
}
impl Extras {
    pub fn count(&self) -> usize {
        match self.rows {
            3 => 3,
            8 => 8,
            _ => 5,
        }
    }
    pub fn sort(&self) -> usize {
        self.order.min(2)
    }
}

pub fn device_defaults() -> [Placement; 6] {
    let mut slots = [Placement::default(); 6];
    slots[4].hidden = true;
    slots[5].hidden = true;
    slots
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum Widget {
    Group(usize),
    Performance,
    Graphics,
    Network,
    Disk,
    Cores,
    Drives,
    TopApps,
    Frequent,
    Music,
    Capture,
    Notifications,
    Clipboard,
}
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub enum Section {
    #[default]
    Tools,
    Hardware,
    Groups,
}
impl Section {
    pub fn widgets(self, book: &Library) -> Vec<Widget> {
        match self {
            Self::Tools => vec![
                Widget::Clipboard,
                Widget::Capture,
                Widget::Music,
                Widget::Notifications,
                Widget::Frequent,
            ],
            Self::Hardware => DEVICES.to_vec(),
            Self::Groups => (0..book.groups.len()).map(Widget::Group).collect(),
        }
    }
}
pub const DEVICES: [Widget; 7] = [
    Widget::Performance,
    Widget::Graphics,
    Widget::Network,
    Widget::Disk,
    Widget::Cores,
    Widget::Drives,
    Widget::TopApps,
];

impl Widget {
    pub fn section(self) -> Section {
        if self.group().is_some() {
            Section::Groups
        } else if DEVICES.contains(&self) {
            Section::Hardware
        } else {
            Section::Tools
        }
    }
    fn slot(self) -> Option<usize> {
        DEVICES.iter().position(|id| *id == self)
    }
    pub fn group(self) -> Option<usize> {
        if let Self::Group(i) = self {
            Some(i)
        } else {
            None
        }
    }
    pub fn title(self, book: &Library) -> &str {
        match self {
            Self::Group(i) => book.groups.get(i).map_or("Group", |g| g.name.as_str()),
            Self::Performance => "Performance",
            Self::Graphics => "Graphics card",
            Self::Network => "Network",
            Self::Disk => "Disk activity",
            Self::Cores => "CPU threads",
            Self::Drives => "Drive space",
            Self::TopApps => "Top apps",
            Self::Frequent => "Most used",
            Self::Music => "Now playing",
            Self::Capture => "Capture",
            Self::Notifications => "Notifications",
            Self::Clipboard => "Clipboard",
        }
    }
    pub fn description(self, book: &Library) -> String {
        match self {
            Self::Group(i) => {
                let count = book.groups.get(i).map_or(0, |g| g.links.len());
                format!("{count} shortcut{}", if count == 1 { "" } else { "s" })
            }
            Self::Performance => "CPU, memory and GPU usage".into(),
            Self::Graphics => "Temperature, VRAM and fan".into(),
            Self::Network => "Download and upload speeds".into(),
            Self::Disk => "Disk reads and writes".into(),
            Self::Cores => "Per-thread CPU usage".into(),
            Self::Drives => "Free space on fixed drives".into(),
            Self::TopApps => "Rank CPU, memory and GPU".into(),
            Self::Frequent => "Open apps by visits or active time".into(),
            Self::Music => "Choose a player or local music".into(),
            Self::Capture => "Screenshot, GIF or MP4 video".into(),
            Self::Notifications => "Choose which apps to show".into(),
            Self::Clipboard => "Recent text and pictures".into(),
        }
    }
    pub fn minimum(self) -> (i32, i32) {
        match self {
            Self::Group(_) => (108, 126),
            Self::Performance => (344, 126),
            Self::Graphics => (436, 126),
            Self::Network | Self::Disk => (246, 126),
            Self::Cores | Self::Drives => (320, 148),
            Self::TopApps | Self::Frequent => (370, 232),
            Self::Music => (370, 150),
            Self::Capture => (310, 86),
            Self::Notifications => (338, 203),
            Self::Clipboard => (346, 222),
        }
    }
    pub fn home(self, area: Bounds, origin: Bounds, scale: f32) -> Bounds {
        // A sidebar for the first group, three shelves and a 2-column monitor
        // block. On a narrow display the monitors wrap below the shelves.
        let px = |x: i32| (x as f32 * scale).round() as i32;
        let gap = px(GAP);
        let left = px(128);
        let row = px(148);
        let step = row + gap;
        let block = 3 * step - gap;
        let narrow = area[2] < px(1160);
        let width = if narrow {
            px(620).min(area[2] - 2 * gap)
        } else {
            px(616)
        };
        let meters = if narrow {
            width
        } else {
            px(584).min(area[2] - width - 3 * gap)
        };
        let combined = if narrow { width } else { width + gap + meters };
        let height = if narrow { block * 2 + gap } else { block };
        let x = origin[0].clamp(area[0], (area[0] + area[2] - combined).max(area[0]));
        let y = origin[1].clamp(area[1], (area[1] + area[3] - height).max(area[1]));
        let mx = if narrow { x } else { x + width + gap };
        let my = if narrow { y + block + gap } else { y };
        let pair = (meters - gap) / 2;
        match self {
            Self::Group(0) => [x, y, left, block],
            Self::Group(n @ 1..=3) => [
                x + left + gap,
                y + (n as i32 - 1) * step,
                width - left - gap,
                row,
            ],
            Self::Group(n) => [
                x,
                if narrow {
                    my + block + gap
                } else {
                    y + block + gap
                } + (n.saturating_sub(4) % 256) as i32 * step,
                width,
                row,
            ],
            Self::Performance => [mx, my, meters, row],
            Self::Graphics => [mx, my + step, meters, row],
            Self::Network => [mx, my + step * 2, pair, row],
            Self::Disk => [mx + pair + gap, my + step * 2, meters - pair - gap, row],
            Self::Music => [x, my + 3 * step, width, px(166)],
            // The player and Capture together line up with one Top apps panel.
            Self::Capture => [
                x,
                my + 3 * step + px(166) + gap,
                width,
                px(270) - px(166) - gap,
            ],
            Self::Frequent => [mx, my + 3 * step + px(270) + gap, meters, px(270)],
            Self::Notifications => [
                if narrow { x } else { mx + meters + gap },
                if narrow {
                    my + 3 * step + 3 * (px(270) + gap)
                } else {
                    my + 3 * step
                },
                px(412).min(width),
                px(270),
            ],
            Self::Clipboard => [
                if narrow { x } else { mx + meters + gap },
                my + 3 * step + (if narrow { 4 } else { 1 }) * (px(270) + gap),
                px(440).min(width),
                px(354),
            ],
            Self::TopApps => [
                mx,
                my + 3 * step + if narrow { 2 * (px(270) + gap) } else { 0 },
                meters,
                px(270),
            ],
            Self::Cores => [mx, my + 3 * step, meters, px(188)],
            Self::Drives => [mx, my + 3 * step + px(188) + gap, meters, px(165)],
        }
    }
    pub fn constrain(self, bounds: Bounds, area: Bounds, scale: f32) -> Bounds {
        let min = self.minimum();
        let w = bounds[2]
            .max((min.0 as f32 * scale).round() as i32)
            .min(area[2].max(1));
        let h = bounds[3]
            .max((min.1 as f32 * scale).round() as i32)
            .min(area[3].max(1));
        let x = bounds[0].clamp(area[0], area[0] + (area[2] - w).max(0));
        let y = bounds[1].clamp(area[1], area[1] + (area[3] - h).max(0));
        [x, y, w, h]
    }
}

impl Library {
    pub fn set_visible(&mut self, id: Widget, visible: bool) {
        if let Some(p) = self.widget_mut(id) {
            p.hidden = !visible;
            if visible {
                self.pinned = true;
            }
        }
    }
    pub fn widget(&self, id: Widget) -> Option<&Placement> {
        match id {
            Widget::Group(i) => self.groups.get(i).map(|g| &g.widget),
            Widget::TopApps => Some(&self.extra.top),
            Widget::Frequent => Some(&self.extra.frequent),
            Widget::Music => Some(&self.extra.music),
            Widget::Capture => Some(&self.extra.capture),
            Widget::Notifications => Some(&self.extra.notifications),
            Widget::Clipboard => Some(&self.extra.clipboard),
            _ => self.devices.get(id.slot()?),
        }
    }
    pub fn widget_mut(&mut self, id: Widget) -> Option<&mut Placement> {
        match id {
            Widget::Group(i) => self.groups.get_mut(i).map(|g| &mut g.widget),
            Widget::TopApps => Some(&mut self.extra.top),
            Widget::Frequent => Some(&mut self.extra.frequent),
            Widget::Music => Some(&mut self.extra.music),
            Widget::Capture => Some(&mut self.extra.capture),
            Widget::Notifications => Some(&mut self.extra.notifications),
            Widget::Clipboard => Some(&mut self.extra.clipboard),
            _ => self.devices.get_mut(id.slot()?),
        }
    }
    pub fn widgets(&self) -> impl Iterator<Item = Widget> + '_ {
        (0..self.groups.len())
            .map(Widget::Group)
            .chain(DEVICES)
            .chain([
                Widget::Frequent,
                Widget::Music,
                Widget::Capture,
                Widget::Notifications,
                Widget::Clipboard,
            ])
    }
    pub fn visible_widgets(&self) -> Vec<Widget> {
        if !self.pinned {
            return vec![];
        }
        self.widgets()
            .filter(|id| self.widget(*id).is_some_and(|p| !p.hidden))
            .collect()
    }
    pub fn reset_widgets(&mut self) {
        for g in &mut self.groups {
            g.widget.bounds = None;
            g.widget.screen = None;
            g.widget.collapsed = false;
        }
        for p in self.devices.iter_mut().chain([
            &mut self.extra.top,
            &mut self.extra.frequent,
            &mut self.extra.music,
            &mut self.extra.capture,
            &mut self.extra.notifications,
            &mut self.extra.clipboard,
        ]) {
            p.bounds = None;
            p.screen = None;
            p.collapsed = false;
        }
    }
}

use crate::{
    library::Key,
    paint::{rect, Rect},
};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Part {
    Title,
    Add,
    Manage,
    Shortcut(Key),
    Activity,
    Frequent(u64),
    Media(u8),
    Screenshot,
    RecordGif,
    RecordVideo,
    Photo(crate::capture_link::Command),
    NoticeApps,
    ClearNotices,
    Clip(crate::clips::Action),
    Resize,
    Body,
}
#[derive(Default)]
pub struct Targets {
    pub boxes: Vec<(Rect, Part)>,
    pub max_row: usize,
}
impl Targets {
    pub fn hit(&self, x: f32, y: f32) -> Part {
        self.boxes
            .iter()
            .rev()
            .find(|(r, _)| r.contains(x, y))
            .map(|(_, p)| *p)
            .unwrap_or(Part::Body)
    }
    pub fn add(&mut self, r: Rect, part: Part) {
        self.boxes.push((r, part));
    }
    pub fn header(&mut self, w: f32) {
        self.add(rect(0., 0., w, BAR), Part::Title);
    }
}

#[derive(Default, Clone, Copy, PartialEq, Eq)]
pub struct Interaction {
    pub hover: Option<Part>,
    pub pressed: Option<Part>,
    pub row: usize,
    pub receiving: bool,
}

/// Prefer the requested location and keep an added widget out of existing panels.
pub fn free_slot(request: Bounds, area: Bounds, taken: &[Bounds]) -> Bounds {
    let [x, y, w, h] = request;
    let clear = |x: i32, y: i32| {
        taken
            .iter()
            .all(|&[a, b, c, d]| x + w <= a || a + c <= x || y + h <= b || b + d <= y)
    };
    if clear(x, y) {
        return request;
    }
    let edges_x = std::iter::once(area[0] + GAP)
        .chain(
            taken
                .iter()
                .flat_map(|r| [r[0] + r[2] + GAP, r[0] - w - GAP, r[0]]),
        )
        .chain([x, area[0], area[0] + area[2] - w]);
    let edges_y = std::iter::once(area[1] + GAP)
        .chain(
            taken
                .iter()
                .flat_map(|r| [r[1] + r[3] + GAP, r[1] - h - GAP, r[1]]),
        )
        .chain([y, area[1], area[1] + area[3] - h]);
    let mut best = request;
    let mut score = i64::MAX;
    for b in edges_y {
        for a in edges_x.clone() {
            if a < area[0] || b < area[1] || a + w > area[0] + area[2] || b + h > area[1] + area[3]
            {
                continue;
            }
            let distance = (a as i64 - x as i64).abs() + (b as i64 - y as i64).abs();
            if distance < score && clear(a, b) {
                best = [a, b, w, h];
                score = distance
            }
        }
    }
    best
}
/// If the desktop loses space (for example when a monitor disconnects or a
/// vertical appbar appears), try a temporary layout on just that display.
/// The returned rectangles are for painting and input, never for saving.
pub fn fit_crowded(
    area: Bounds,
    scale: f32,
    cards: &[(Widget, Bounds)],
) -> Option<(f32, Vec<Bounds>)> {
    let intersects = |a: Bounds, b: Bounds, gap: i32| {
        a[0] < b[0] + b[2] + gap
            && b[0] < a[0] + a[2] + gap
            && a[1] < b[1] + b[3] + gap
            && b[1] < a[1] + a[3] + gap
    };
    if cards.len() < 2
        || cards.len() > 48
        || !cards
            .iter()
            .enumerate()
            .any(|(i, a)| cards[..i].iter().any(|b| intersects(a.1, b.1, 0)))
    {
        return None;
    }
    let [x, y, w, h] = area;
    // Preserve native text size first, then try progressively tighter scales.
    // Never force tiny or clipped controls just to fill every grid cell.
    for factor in [1., 0.96, 0.92, 0.88, 0.84, 0.80, 0.76] {
        let dpi = scale * factor;
        let gap = (6. * dpi).round().max(3.) as i32;
        for fraction in [1., 0.70, 0.45, 0.25, 0.12, 0.] {
            let mut size = Vec::with_capacity(cards.len());
            let mut pixels = 0i64;
            for &(id, r) in cards {
                let (mw, mh) = id.minimum();
                let side = |v: i32, min: i32| {
                    let smallest = (min as f32 * dpi).ceil() as i32;
                    smallest + ((v - smallest).max(0) as f32 * fraction).round() as i32
                };
                let (a, b) = (side(r[2], mw), side(r[3], mh));
                pixels += i64::from(a) * i64::from(b);
                size.push((a, b));
            }
            if pixels > i64::from(w) * i64::from(h) {
                continue;
            }
            for sort in 0..3 {
                let mut order: Vec<_> = (0..cards.len()).collect();
                order.sort_by_key(|&i| {
                    let (a, b) = size[i];
                    std::cmp::Reverse(match sort {
                        0 => (i64::from(b), a),
                        1 => (i64::from(a), b),
                        _ => (i64::from(a) * i64::from(b), b),
                    })
                });
                let mut placed: Vec<Bounds> = Vec::with_capacity(cards.len());
                let mut result = vec![[0; 4]; cards.len()];
                for i in order {
                    let (a, b) = size[i];
                    let mut best = None;
                    for left in std::iter::once(x).chain(placed.iter().map(|p| p[0] + p[2] + gap)) {
                        if left + a > x + w {
                            continue;
                        }
                        // At a given x, a collision can only be avoided by
                        // moving below the blocking card. Each pass advances.
                        let mut top = y;
                        while top + b <= y + h {
                            let test = [left, top, a, b];
                            let next = placed
                                .iter()
                                .filter(|p| intersects(**p, test, gap))
                                .map(|p| p[1] + p[3] + gap)
                                .max();
                            if let Some(bottom) = next {
                                top = bottom;
                                continue;
                            }
                            best = Some(best.unwrap_or((top, left)).min((top, left)));
                            break;
                        }
                    }
                    let Some((top, left)) = best else {
                        break;
                    };
                    result[i] = [left, top, a, b];
                    placed.push(result[i]);
                }
                if placed.len() == cards.len() {
                    return Some((dpi, result));
                }
            }
        }
    }
    None
}
pub fn settle(
    request: Bounds,
    original: Bounds,
    area: Bounds,
    taken: &[Bounds],
    resize: bool,
    scale: f32,
) -> Bounds {
    let gap = (GAP as f32 * scale).round() as i32;
    let distance = (9. * scale).round() as i32;
    let [mut x, mut y, mut w, mut h] = request;
    let overlaps = |r: Bounds| {
        taken
            .iter()
            .any(|&[a, b, c, d]| r[0] < a + c && a < r[0] + r[2] && r[1] < b + d && b < r[1] + r[3])
    };
    let mut best_x = distance + 1;
    let mut best_y = distance + 1;
    if !resize {
        for &[a, b, c, d] in taken {
            for n in [a, a + c - w, a + c + gap, a - w - gap] {
                if (request[0] - n).abs() < best_x && n >= area[0] && n + w <= area[0] + area[2] {
                    x = n;
                    best_x = (request[0] - n).abs();
                }
            }
            for n in [b, b + d - h, b + d + gap, b - h - gap] {
                if (request[1] - n).abs() < best_y && n >= area[1] && n + h <= area[1] + area[3] {
                    y = n;
                    best_y = (request[1] - n).abs();
                }
            }
        }
    } else {
        // Grow down and to the right. Stop at the nearest neighboring edge.
        for &[a, b, c, d] in taken {
            if a >= x + original[2] && y < b + d && y + h > b {
                w = w.min((a - x - gap).max(original[2]));
            }
            if b >= y + original[3] && x < a + c && x + w > a {
                h = h.min((b - y - gap).max(original[3]));
            }
        }
    }
    let r = [x, y, w, h];
    if !overlaps(r) {
        return r;
    }
    if resize {
        return original;
    }
    let next = free_slot(r, area, taken);
    if overlaps(next) {
        original
    } else {
        next
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn small_display_beside_appbar_is_a_temporary_layout() {
        let ids = [
            Widget::Group(0),
            Widget::Group(1),
            Widget::Group(2),
            Widget::Group(3),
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
        let sizes = [
            (130, 470),
            (470, 150),
            (470, 150),
            (470, 150),
            (580, 150),
            (580, 150),
            (285, 150),
            (285, 150),
            (580, 270),
            (580, 270),
            (620, 165),
            (620, 90),
            (620, 270),
            (600, 240),
        ];
        let cards: Vec<_> = ids
            .into_iter()
            .zip(sizes)
            .map(|(id, (w, h))| (id, [0, 0, w, h]))
            .collect();
        let original = cards.clone();
        for work in [
            [0, 0, 942, 768],
            [-1024, -768, 942, 768],
            [82, -1080, 1198, 1080],
        ] {
            let (dpi, fitted) = fit_crowded(work, 1., &cards).expect("room for all panels");
            assert!((0.76..=1.).contains(&dpi));
            assert_eq!(fitted.len(), cards.len());
            for (i, &p) in fitted.iter().enumerate() {
                assert_eq!(p, cards[i].0.constrain(p, work, dpi));
                for &q in &fitted[..i] {
                    assert!(
                        p[0] + p[2] <= q[0]
                            || q[0] + q[2] <= p[0]
                            || p[1] + p[3] <= q[1]
                            || q[1] + q[3] <= p[1]
                    );
                }
            }
            let clear: Vec<_> = ids.into_iter().zip(fitted).collect();
            assert!(fit_crowded(work, 1., &clear).is_none());
            assert_eq!(cards, original);
        }
        assert!(fit_crowded([0, 0, 100, 100], 1., &cards).is_none());
    }
    #[test]
    fn move_and_resize_keep_other_panels_accessible() {
        let area = [-780, -1440, 2478, 1440];
        let original = [-624, -1083, 474, 148];
        let rest = [[-136, -1083, 285, 148], [-592, -904, 474, 148]];
        assert_eq!(
            settle([-624, -1083, 553, 265], original, area, &rest, true, 1.),
            [-624, -1083, 474, 165]
        );
        let moved = settle([-150, -1080, 474, 148], original, area, &rest, false, 1.);
        for [x, y, w, h] in rest {
            assert!(
                moved[0] + moved[2] <= x
                    || moved[0] >= x + w
                    || moved[1] + moved[3] <= y
                    || moved[1] >= y + h
            );
        }
        assert_eq!(
            settle([-621, -1082, 474, 148], original, area, &rest, false, 1.),
            original
        );
    }
    #[test]
    fn default_widgets_fit_upper_work_area() {
        for scale in [1., 1.25, 1.5, 2.] {
            let area = [-780, -1440, 2478, 1440];
            let mut seen = Vec::<Bounds>::new();
            for id in (0..4)
                .map(Widget::Group)
                .chain(DEVICES[..4].iter().copied())
            {
                let r = id.constrain(id.home(area, [-766, -1407, 1227, 1001], scale), area, scale);
                let [x, y, w, h] = r;
                assert!(x >= -780 && y >= -1440 && x + w <= 1698 && y + h <= 0);
                for &[a, b, c, d] in &seen {
                    assert!(
                        a + c <= x || b + d <= y || x + w <= a || y + h <= b,
                        "{id:?}, {r:?} overlaps {a},{b}"
                    );
                }
                seen.push(r);
            }
        }
    }
    #[test]
    fn capture_fits_below_player_beside_rankings() {
        for scale in [1., 1.25, 1.5, 1.75, 2.] {
            let area = [-780, -2160, 3840, 2160];
            let home = |id: Widget| id.home(area, [-766, -2100, 1227, 1001], scale);
            let music = home(Widget::Music);
            let top = home(Widget::TopApps);
            let panel = home(Widget::Capture);
            assert_eq!(panel[0], music[0]);
            assert_eq!(panel[2], music[2]);
            assert!(panel[1] > music[1] + music[3]);
            assert_eq!(panel[1] + panel[3], top[1] + top[3]);
            assert_eq!(Widget::Capture.constrain(panel, area, scale), panel);
            assert_eq!(free_slot(panel, area, &[music, top]), panel);
        }
    }
    #[test]
    fn legacy_layout_and_group_identity() {
        let mut b:Library=serde_json::from_str(r#"{"version":1,"glass":true,"list":false,"pinned":true,"groups":[{"name":"Games","hue":1,"links":[]}]}"#).unwrap();
        assert_eq!(b.visible_widgets().len(), 6);
        assert!(!b.extra.tracking && b.extra.top.hidden && b.extra.frequent.hidden);
        assert!(!b.extra.music.hidden && b.extra.capture.hidden);
        b.groups[0].widget.bounds = Some([-600, -500, 300, 160]);
        b.name_group(Some(0), "遊戲", 4).unwrap();
        b.name_group(None, "Web", 2).unwrap();
        b.groups.swap(0, 1);
        assert_eq!(b.groups[1].widget.bounds, Some([-600, -500, 300, 160]));
        b.devices[0].hidden = true;
        b.reset_widgets();
        assert!(b.devices[0].hidden && b.groups[1].widget.bounds.is_none());
    }
}
