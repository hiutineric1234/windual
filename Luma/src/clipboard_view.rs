use super::*;
use crate::clips::{Action, Content, Tab};
use crate::widgets::{Interaction, Part, Targets};

impl View<'_> {
    pub(super) fn clipboard_view(&self, area: Rect, ui: Interaction, targets: &mut Targets) {
        let board = &self.s.clips;
        let p = self.p;
        let mint = widget_view::hue(&self.s.book, Widget::Clipboard);
        let r = area.inset(10.);
        let hot = |a| ui.hover == Some(Part::Clip(a));
        let button =
            |targets: &mut Targets, a: Action, b: Rect, text: &str, active: bool, tint: Color| {
                let pressed = ui.pressed == Some(Part::Clip(a));
                let shade = if pressed {
                    65
                } else if hot(a) {
                    48
                } else if active {
                    38
                } else {
                    16
                };
                p.fill(
                    b,
                    8.,
                    rgba(if active || hot(a) { tint } else { INK }, shade),
                );
                if active {
                    p.stroke(b.inset(0.5), 8., rgba(tint, 70), 1.);
                }
                p.label(
                    b,
                    text,
                    13.,
                    600,
                    if active {
                        tint
                    } else if hot(a) {
                        INK
                    } else {
                        TEXT
                    },
                    1,
                );
                targets.add(b, Part::Clip(a));
            };
        if !board.ready || !board.enabled {
            let cy = r.cy();
            let (icon, title, note) = if !board.ready {
                (
                    '\u{e77f}',
                    "Connect Clipboard",
                    "Start the toolbar to see recent copies.",
                )
            } else {
                (
                    '\u{e72e}',
                    "Clipboard history is off",
                    "Up to 20 new copies in memory until lock or exit.",
                )
            };
            let icon_box = rect(r.cx() - 19., cy - 76., 38., 38.);
            p.fill(icon_box, 12., rgba(mint, 29));
            p.glyph(icon_box, icon, 19., mint);
            p.label(rect(r.x, cy - 33., r.w, 26.), title, 16., 620, INK, 1);
            p.label(
                rect(r.x, cy - 6., r.w, 21.),
                board.error.unwrap_or(note),
                12.5,
                440,
                if board.error.is_some() { SALMON } else { TEXT },
                1,
            );
            if board.ready {
                p.label(
                    rect(r.x, cy + 14., r.w, 20.),
                    "Passwords can appear in previews.",
                    12.,
                    425,
                    DIM,
                    1,
                );
                button(
                    targets,
                    Action::Enable(true),
                    rect(r.cx() - 129., cy + 43., 146., 33.),
                    "Text + pictures",
                    true,
                    mint,
                );
                button(
                    targets,
                    Action::Enable(false),
                    rect(r.cx() + 24., cy + 43., 105., 33.),
                    "Text only",
                    false,
                    mint,
                );
            } else {
                button(
                    targets,
                    Action::Start,
                    rect(r.cx() - 82., cy + 32., 164., 34.),
                    "Start toolbar",
                    true,
                    mint,
                );
            }
            return;
        }
        if let Some(end) = board.pause_until {
            let left = end
                .saturating_duration_since(std::time::Instant::now())
                .as_secs_f32()
                .ceil()
                .min(600.) as u32;
            let clock = format!("{:02}:{:02}", left / 60, left % 60);
            let center = r.cy();
            let roomy = r.h >= 235.;
            let y = center - if roomy { 109. } else { 76. };
            if roomy {
                let lock = rect(r.cx() - 22., y, 44., 44.);
                p.fill(lock, 15., rgba(mint, 34));
                p.glyph(lock, '\u{e72e}', 21., mint);
            }
            let at = y + if roomy { 50. } else { 0. };
            p.label(rect(r.x, at, r.w, 22.), "History paused", 15., 610, INK, 1);
            p.label(rect(r.x, at + 20., r.w, 43.), &clock, 32., 635, mint, 1);
            let track = rect(r.cx() - 96., at + 68., 192., 3.);
            p.fill(track, 1.5, 0x16ffffff);
            if left > 0 {
                p.fill(
                    rect(track.x, track.y, track.w * left as f32 / 600., track.h),
                    1.5,
                    mint,
                );
            }
            p.label(
                rect(r.x, at + 78., r.w, 20.),
                "Previews hidden. New copies are skipped.",
                12.5,
                450,
                TEXT,
                1,
            );
            button(
                targets,
                Action::Resume,
                rect(r.cx() - 134., at + 109., 128., 35.),
                "Resume now",
                true,
                mint,
            );
            button(
                targets,
                Action::Pause,
                rect(r.cx() + 5., at + 109., 129., 35.),
                "Restart 10 min",
                false,
                mint,
            );
            return;
        }
        let gear = rect(r.r() - 33., r.y, 33., 32.);
        let settings = Action::Settings;
        p.fill(
            gear,
            8.,
            if hot(settings) || board.settings {
                rgba(mint, 39)
            } else {
                0x12ffffff
            },
        );
        p.glyph(
            gear,
            if board.settings {
                '\u{e711}'
            } else {
                '\u{e713}'
            },
            15.,
            if board.settings { mint } else { TEXT },
        );
        targets.add(gear, Part::Clip(settings));
        let body = rect(r.x, r.y + 41., r.w, r.h - 41.);
        if board.settings {
            p.label(
                rect(r.x + 3., r.y, r.w - 47., 32.),
                "Clipboard settings",
                15.,
                620,
                INK,
                0,
            );
            let height = ((body.h - 10.) / 3.).min(66.);
            let full = height >= 48.;
            for (i, (a, glyph, name, help, on)) in [
                (
                    Action::Mask,
                    '\u{e72e}',
                    "Hide text",
                    "Mask every text preview",
                    board.masked,
                ),
                (
                    Action::Pictures,
                    '\u{eb9f}',
                    "Keep pictures",
                    "Turning off clears pictures",
                    board.pictures,
                ),
                (
                    Action::Off,
                    '\u{e7e8}',
                    "Turn off history",
                    "Clear history and stop collecting",
                    false,
                ),
            ]
            .into_iter()
            .enumerate()
            {
                let b = rect(body.x, body.y + i as f32 * (height + 5.), body.w, height);
                let warn = board.confirm == Some(a);
                let off = a == Action::Off;
                let accent = if warn || off { SALMON } else { mint };
                p.fill(b, 10., if hot(a) { rgba(accent, 30) } else { 0x0effffff });
                p.glyph(rect(b.x + 5., b.y, 36., b.h), glyph, 16., accent);
                let title = if warn {
                    if off {
                        "Clear history and turn off?"
                    } else {
                        "Remove all pictures?"
                    }
                } else {
                    name
                };
                p.label(
                    rect(
                        b.x + 44.,
                        b.cy() - if full { 21. } else { 11. },
                        b.w - 121.,
                        22.,
                    ),
                    title,
                    13.5,
                    600,
                    if warn || off { SALMON } else { INK },
                    0,
                );
                if full {
                    p.label(
                        rect(b.x + 44., b.cy(), b.w - 118., 21.),
                        if warn { "Click again to confirm" } else { help },
                        12.,
                        420,
                        DIM,
                        0,
                    );
                }
                if off || warn {
                    p.label(
                        rect(b.r() - 73., b.y, 61., b.h),
                        if warn { "Confirm" } else { "Turn off" },
                        12.5,
                        600,
                        accent,
                        2,
                    );
                } else {
                    let switch = rect(b.r() - 53., b.cy() - 10., 40., 20.);
                    p.fill(switch, 10., if on { mint } else { 0x3affffff });
                    p.fill(
                        rect(
                            switch.x + if on { 23. } else { 3. },
                            switch.y + 3.,
                            14.,
                            14.,
                        ),
                        7.,
                        if on { 0xff14242a } else { INK },
                    );
                }
                targets.add(b, Part::Clip(a));
            }
            let y = body.y + 3. * (height + 5.) + 9.;
            if body.b() - y > 43. {
                p.label(
                    rect(r.x + 3., y, r.w - 6., 21.),
                    "History clears on lock or when Windual exits.",
                    12.5,
                    440,
                    TEXT,
                    0,
                );
                p.label(
                    rect(r.x + 3., y + 21., r.w - 6., 21.),
                    "Password detection can miss browser copies.",
                    12.,
                    420,
                    DIM,
                    0,
                );
            }
            return;
        }
        let compact = r.w < 386.;
        let pause = rect(gear.x - 84., gear.y, 78., gear.h);
        button(targets, Action::Pause, pause, "Pause 10m", false, mint);
        let width = if compact { 46. } else { 62. };
        let clear = rect(pause.x - width - 5., gear.y, width, gear.h);
        let confirm = board.confirm == Some(Action::Clear);
        if !board.rows.is_empty() {
            button(
                targets,
                Action::Clear,
                clear,
                if confirm {
                    "Sure?"
                } else if compact {
                    "Clear"
                } else {
                    "Clear all"
                },
                confirm,
                SALMON,
            );
        }
        let rail = if board.rows.is_empty() {
            pause.x
        } else {
            clear.x
        };
        let avail = (rail - r.x - 5.).min(251.);
        let tabs = if board.pictures { 3 } else { 2 };
        let mut x = r.x;
        for (i, (tab, name)) in [
            (
                Tab::All,
                if avail < 191. {
                    "All".to_owned()
                } else {
                    format!("All  {}", board.rows.len())
                },
            ),
            (Tab::Text, "Text".into()),
            (Tab::Pictures, "Pictures".into()),
        ]
        .into_iter()
        .take(tabs)
        .enumerate()
        {
            let w = (avail - 10.)
                * if avail < 191. {
                    [0.25, 0.29, 0.46][i]
                } else {
                    [0.32, 0.27, 0.41][i]
                };
            let b = rect(x, r.y, w, 32.);
            button(
                targets,
                Action::Filter(tab),
                b,
                &name,
                board.tab == tab,
                mint,
            );
            x += w + 5.;
        }
        let list = board
            .rows
            .iter()
            .filter(|row| row.matches(board.tab))
            .collect::<Vec<_>>();
        if list.is_empty() {
            let (title, subtitle) = match board.tab {
                Tab::Text => ("No text yet", "New text copies will appear here."),
                Tab::Pictures => (
                    "No pictures yet",
                    "Copy an image or choose Copy in Capture.",
                ),
                Tab::All => (
                    "Ready for your next copy",
                    if board.pictures {
                        "Copy text or a picture to see it here."
                    } else {
                        "Copy text to see it here."
                    },
                ),
            };
            let cy = body.cy();
            let icon = rect(body.cx() - 22., cy - 53., 44., 44.);
            p.fill(icon, 13., rgba(mint, 26));
            p.glyph(
                icon,
                if board.tab == Tab::Pictures {
                    '\u{eb9f}'
                } else {
                    '\u{e77f}'
                },
                22.,
                mint,
            );
            p.label(rect(body.x, cy - 4., body.w, 26.), title, 15.5, 610, INK, 1);
            p.label(
                rect(body.x, cy + 22., body.w, 22.),
                board.error.unwrap_or(subtitle),
                12.5,
                420,
                if board.error.is_some() { SALMON } else { DIM },
                1,
            );
            return;
        }
        let foot = if body.h >= 171. || board.error.is_some() || confirm {
            25.
        } else {
            0.
        };
        let grid = rect(body.x, body.y, body.w, body.h - foot);
        let count = ((grid.h + 5.) / 59.).floor().max(1.) as usize;
        let height = ((grid.h + 5.) / count as f32 - 5.).min(71.);
        targets.max_row = list.len().saturating_sub(count);
        let first = ui.row.min(targets.max_row);
        for (i, row) in list.iter().skip(first).take(count).enumerate() {
            let b = rect(grid.x, grid.y + i as f32 * (height + 5.), grid.w, height);
            let copy = Action::Copy(row.id);
            let del = Action::Forget(row.id);
            let copied = board.copied == row.id;
            let lit = hot(copy) || copied;
            let shade = if ui.pressed == Some(Part::Clip(copy)) {
                55
            } else if lit {
                30
            } else {
                16
            };
            p.fill(b, 10., rgba(if lit { mint } else { INK }, shade));
            p.stroke(
                b.inset(0.5),
                10.,
                if lit { rgba(mint, 80) } else { 0x0dffffff },
                1.,
            );
            let tile = rect(b.x + 8., b.cy() - 19., 58., 38.);
            let (text, label, color) = match &row.content {
                Content::Image {
                    width,
                    height,
                    tw,
                    th,
                    pixels,
                } => {
                    p.fill(tile, 7., 0x5009101a);
                    let scale = ((tile.w - 4.) / *tw as f32).min((tile.h - 4.) / *th as f32);
                    let (w, h) = ((*tw as f32 * scale).max(1.), (*th as f32 * scale).max(1.));
                    p.image(
                        rect(tile.cx() - w / 2., tile.cy() - h / 2., w, h),
                        *tw,
                        *th,
                        pixels,
                    );
                    ("Picture", format!("{width} × {height}"), mint)
                }
                Content::Text(s) => {
                    let blue = 0xffa8caff;
                    let t = rect(tile.cx() - 17., tile.cy() - 17., 34., 34.);
                    p.fill(t, 9., rgba(blue, 30));
                    p.glyph(t, '\u{e8d2}', 17., blue);
                    (s.as_str(), "Text".into(), blue)
                }
                Content::Hidden => {
                    let lavender = 0xffcfb4ff;
                    let t = rect(tile.cx() - 17., tile.cy() - 17., 34., 34.);
                    p.fill(t, 9., rgba(lavender, 28));
                    p.glyph(t, '\u{e72e}', 16., lavender);
                    ("*** ***", "Hidden text".into(), lavender)
                }
            };
            let x = b.x + 76.;
            let width = b.w - 118.;
            let time = format!("{:02}:{:02}", row.minute / 60, row.minute % 60);
            p.label(rect(x, b.cy() - 21., width, 23.), text, 14., 565, INK, 0);
            p.label(
                rect(x, b.cy() + 1., width - 50., 20.),
                if copied {
                    "Copied  ·  Ctrl + V"
                } else if hot(copy) {
                    "Click to copy"
                } else {
                    &label
                },
                12.,
                485,
                if lit { mint } else { color },
                0,
            );
            p.label(
                rect(x + width - 48., b.cy() + 1., 48., 20.),
                &time,
                12.,
                450,
                DIM,
                2,
            );
            let remove = rect(b.r() - 36., b.cy() - 15., 30., 30.);
            if hot(del) {
                p.fill(remove, 8., rgba(SALMON, 34));
            }
            p.glyph(remove, '\u{e711}', 12., if hot(del) { SALMON } else { DIM });
            targets.add(rect(b.x, b.y, b.w - 38., b.h), Part::Clip(copy));
            targets.add(remove, Part::Clip(del));
        }
        if targets.max_row > 0 {
            let len = (grid.h * count as f32 / list.len() as f32).max(14.);
            let top = grid.y + (grid.h - len) * first as f32 / targets.max_row as f32;
            p.fill(rect(grid.r() + 4., top, 2.4, len), 1.2, rgba(mint, 155));
        }
        if foot > 0. {
            let note = if let Some(error) = board.error {
                error
            } else if confirm {
                "Click again to clear text and pictures."
            } else if targets.max_row > 0 {
                "Click to copy   ·   Scroll for more"
            } else {
                "Click to copy   ·   Ctrl + V to paste"
            };
            p.label(
                rect(r.x + 4., r.b() - 20., r.w - 12., 20.),
                note,
                12.,
                440,
                if confirm || board.error.is_some() {
                    SALMON
                } else {
                    DIM
                },
                0,
            );
        }
    }
}
