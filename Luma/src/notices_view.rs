use super::*;
use crate::notices::{CAPTURE, TIMER};
use crate::widgets::{Interaction, Part, Targets};
impl View<'_> {
    pub(super) fn notification_options(&mut self, area: Rect) {
        let (s, p) = (self.s, self.p);
        let center = &s.notices;
        let cfg = &s.book.extra.sources;
        let count = cfg.selected.len();
        self.title(
            area,
            "Notification apps",
            "Choose what appears on your desktop.",
            false,
        );
        self.button(
            rect(area.r() - 151., area.y + 7., 151., 36.),
            Hit::SelectedOnly,
            if center.selected_only {
                "Show all apps"
            } else {
                "Selected only"
            },
            Some('\u{e71c}'),
            center.selected_only,
        );
        let band = rect(area.x, area.y + 69., area.w, 86.);
        self.glass(band, LINES[0]);
        let small = band.w < 805.;
        let button = rect(band.r() - 156., band.y + 12., 143., 29.);
        let headline = if center.pending() {
            "Waiting for Windows".into()
        } else if center.denied {
            "Allow notification access in Windows Settings".into()
        } else if !center.windows {
            "Windows access is off".into()
        } else if count == 0 {
            "Windows apps are off".into()
        } else if center.failed {
            "Windows notifications unavailable".into()
        } else {
            format!(
                "{count} Windows app{} selected",
                if count == 1 { "" } else { "s" }
            )
        };
        let message = if center.windows {
            "Only selected senders appear. Clear affects this widget only."
        } else {
            "Windows grants access to all apps. Windual filters locally."
        };
        p.label(
            rect(band.x + 16., band.y + 11., band.w - 184., 27.),
            &headline,
            15.5,
            610,
            INK,
            0,
        );
        p.label(
            rect(band.x + 16., band.y + 40., band.w - 184., 27.),
            message,
            if small { 12. } else { 13. },
            410,
            TEXT,
            0,
        );
        if center.windows {
            self.button(
                button,
                Hit::ToggleText,
                if cfg.text {
                    "Text previews on"
                } else {
                    "Text previews off"
                },
                None,
                cfg.text,
            );
            if count > 0 {
                self.button(
                    button.shift(0., 34.),
                    Hit::DisconnectWindows,
                    if count == 1 {
                        "Deselect app"
                    } else {
                        "Deselect apps"
                    },
                    None,
                    false,
                );
            } else {
                p.label(button.shift(0., 32.), "Choose apps below", 12., 460, DIM, 1);
            }
        } else if !center.pending() {
            self.button(
                button.shift(0., if count > 0 { 0. } else { 12. }),
                Hit::ConnectWindows,
                "Allow access",
                None,
                true,
            );
            if count > 0 {
                self.button(
                    button.shift(0., 34.),
                    Hit::DisconnectWindows,
                    "Clear selection",
                    None,
                    false,
                );
            }
        }
        let body = rect(area.x, band.b() + 14., area.w, area.b() - band.b() - 21.);
        self.l.content = body;
        self.clip = Some(body);
        p.clip(body);
        let q = s.query().to_lowercase();
        let mut y = body.y - s.scroll;
        let mut any = false;
        for local in [true, false] {
            let matches: Vec<_> = center
                .sources
                .iter()
                .enumerate()
                .filter(|(_, app)| {
                    (!center.selected_only || cfg.allows(&app.id))
                        && (app.id == CAPTURE || app.id == TIMER) == local
                        && (q.is_empty()
                            || app.name.to_lowercase().contains(&q)
                            || app.id.to_lowercase().contains(&q))
                })
                .collect();
            if matches.is_empty() {
                continue;
            }
            let group = if local { "Windual" } else { "Windows apps" };
            p.label(rect(body.x, y, body.w, 30.), group, 14., 610, INK, 0);
            y += 35.;
            any = true;
            let width = (body.w - 12.) / 2.;
            for row in matches.chunks(2) {
                if y < body.b() && y + 56. > body.y {
                    for (col, (index, app)) in row.iter().enumerate() {
                        let r = rect(body.x + (width + 12.) * col as f32, y, width, 54.);
                        let active = cfg.allows(&app.id);
                        let enabled = local || center.windows || active;
                        let hot = enabled && self.add(r, Hit::ToggleSource(*index));
                        let color = if local { LINES[3] } else { self.accent };
                        p.fill(
                            r,
                            11.,
                            if hot {
                                0x24ffffff
                            } else if active {
                                rgba(color, 28)
                            } else {
                                0x0fffffff
                            },
                        );
                        p.stroke(
                            r.inset(0.5),
                            11.,
                            if active { rgba(color, 86) } else { 0x18ffffff },
                            1.,
                        );
                        p.label(
                            rect(r.x + 15., y, r.w - 84., r.h),
                            &app.name,
                            14.,
                            535,
                            if !enabled { DIM } else { INK },
                            0,
                        );
                        let switch = rect(r.r() - 57., r.cy() - 10.5, 42., 21.);
                        p.fill(switch, 10.5, if active { color } else { 0x26ffffff });
                        p.dot(
                            switch.x + if active { 31.5 } else { 10.5 },
                            switch.cy(),
                            7.2,
                            if active { FIELD } else { TEXT },
                        );
                    }
                }
                y += 63.;
            }
            y += 8.;
        }
        if !any {
            p.label(
                body,
                if center.loading() {
                    "Finding apps…"
                } else {
                    if center.selected_only && q.is_empty() {
                        "No apps selected. Choose Show all apps."
                    } else {
                        "No apps match that name"
                    }
                },
                15.,
                500,
                TEXT,
                1,
            );
        }
        p.unclip();
        self.clip = None;
        self.l.max_scroll = (y - body.b() + s.scroll).max(0.);
        if self.l.max_scroll > 0. {
            let h = (body.h * body.h / (body.h + self.l.max_scroll)).max(25.);
            p.fill(
                rect(
                    body.r() + 9.,
                    body.y + (body.h - h) * s.scroll / self.l.max_scroll,
                    4.,
                    h,
                ),
                2.,
                0x62ffffff,
            );
        }
    }
    pub(super) fn notifications_view(&self, r: Rect, ui: Interaction, targets: &mut Targets) {
        let (s, p) = (self.s, self.p);
        let list = s.notices.list();
        let gold = widget_view::hue(&s.book, Widget::Notifications);
        let left = r.x + 13.;
        let apps = rect(r.r() - 91., r.y + 9., 78., 29.);
        let clear = rect(apps.x - 68., apps.y, 62., apps.h);
        let n = list.len();
        p.label(
            rect(left, r.y + 7., r.w - 181., 33.),
            &format!("{}  ·  {n}", if n == 0 { "Inbox" } else { "Recent" }),
            13.,
            600,
            TEXT,
            0,
        );
        for (part, b, label) in [
            (Part::ClearNotices, clear, "Clear"),
            (Part::NoticeApps, apps, "Apps"),
        ] {
            if part == Part::ClearNotices && list.is_empty() {
                continue;
            }
            let hot = ui.hover == Some(part);
            let key = part == Part::NoticeApps;
            p.fill(
                b,
                8.,
                if hot {
                    rgba(gold, 65)
                } else if key {
                    rgba(gold, 34)
                } else {
                    0x14ffffff
                },
            );
            if key {
                p.glyph(rect(b.x + 7., b.y, 20., b.h), '\u{e713}', 13., gold);
            }
            p.label(
                if key {
                    rect(b.x + 25., b.y, b.w - 31., b.h)
                } else {
                    b
                },
                label,
                12.5,
                600,
                if key { gold } else { TEXT },
                1,
            );
            targets.add(b, part);
        }
        let body = rect(left, r.y + 47., r.w - 26., r.h - 56.);
        if n == 0 {
            let note = if s.notices.failed {
                "Check Windows access in Apps"
            } else if s.book.extra.sources.selected.is_empty() {
                "Choose apps to see their notifications here"
            } else {
                "New notifications will appear here"
            };
            p.glyph(
                rect(body.x, body.cy() - 49., body.w, 37.),
                '\u{ea8f}',
                26.,
                gold,
            );
            p.label(
                rect(body.x, body.cy() - 7., body.w, 25.),
                "All caught up",
                16.,
                610,
                INK,
                1,
            );
            p.label(
                rect(body.x, body.cy() + 20., body.w, 22.),
                note,
                12.5,
                420,
                DIM,
                1,
            );
            targets.add(body, Part::NoticeApps);
            return;
        }
        let rows = (body.h / 53.).floor().max(1.) as usize;
        targets.max_row = n.saturating_sub(rows);
        let skip = ui.row.min(targets.max_row);
        for (i, notice) in list.iter().skip(skip).take(rows).enumerate() {
            let y = body.y + 53. * i as f32;
            p.line(left, y, body.r(), y, 0x1cffffff, 1.);
            let (ic, c) = match notice.source.id.as_str() {
                TIMER => ('\u{e916}', gold),
                CAPTURE => ('\u{e722}', LINES[2]),
                _ => ('\u{ea8f}', self.accent),
            };
            let tile = rect(left, y + 10., 33., 33.);
            p.fill(tile, 10., rgba(c, 29));
            p.glyph(tile, ic, 16., c);
            let text = if notice.detail.is_empty() {
                "Notification"
            } else {
                &notice.detail
            };
            p.label(
                rect(left + 43., y + 5., body.w - 104., 22.),
                &notice.source.name,
                13.,
                600,
                INK,
                0,
            );
            p.label(
                rect(left + 43., y + 26., body.w - 52., 20.),
                text,
                12.,
                425,
                TEXT,
                0,
            );
            p.label(
                rect(body.r() - 56., y + 5., 51., 22.),
                &notice.age(),
                11.5,
                460,
                DIM,
                2,
            );
        }
        if targets.max_row > 0 {
            let h = (body.h * rows as f32 / n as f32).max(16.);
            let y = body.y + (body.h - h) * skip as f32 / targets.max_row as f32;
            p.fill(rect(r.r() - 5., y, 2.5, h), 1., rgba(gold, 130));
        }
    }
}
