use super::*;
use crate::{
    frequent::duration,
    top_apps::{caption, ranked},
};

impl View<'_> {
    pub(super) fn activity_tabs(&mut self, area: Rect) {
        let w = if area.w < 690. { 94. } else { 108. };
        let x = area.r() - w * 3. - 12.;
        for (i, (page, label)) in [
            (Page::Monitor, "Overview"),
            (Page::TopApps, "Top apps"),
            (Page::Frequent, "Most used"),
        ]
        .into_iter()
        .enumerate()
        {
            self.button(
                rect(x + (w + 6.) * i as f32, area.y + 1., w, 35.),
                Hit::Go(page),
                label,
                None,
                self.s.page == page,
            );
        }
    }
    pub(super) fn apps_page(&mut self, area: Rect) {
        let s = self.s;
        let cfg = &s.book.extra;
        let history = s.page == Page::Frequent;
        self.title(
            area,
            if history { "Most used" } else { "Top apps" },
            if !history {
                "Live usage across processes with the same app name"
            } else if s.frequency.error {
                "Could not save local usage history."
            } else if cfg.tracking {
                "Select an app to open it or return to its window"
            } else {
                "Visit counting is off"
            },
            false,
        );
        self.activity_tabs(area);
        let width = if area.w < 705. { 70. } else { 85. };
        let top = area.y + 73.;
        let id = if history {
            Widget::Frequent
        } else {
            Widget::TopApps
        };
        let shown = s.book.widget(id).is_some_and(|v| !v.hidden);
        self.button(
            rect(area.r() - 141., top, 141., 35.),
            Hit::SelectWidget(id),
            if shown {
                "Remove widget"
            } else {
                "Add to desktop"
            },
            None,
            false,
        );
        if history {
            for (i, label) in ["Today", "7 days"].iter().enumerate() {
                self.button(
                    rect(area.x + (width + 6.) * i as f32, top, width, 35.),
                    Hit::UsagePeriod(i == 0),
                    label,
                    None,
                    s.frequency.today == (i == 0),
                );
            }
            for (i, label) in ["Visits", "Time"].iter().enumerate() {
                self.button(
                    rect(
                        area.x + 2. * (width + 6.) + 12. + (width + 6.) * i as f32,
                        top,
                        width,
                        35.,
                    ),
                    Hit::UsageTime(i == 1),
                    label,
                    None,
                    s.frequency.by_time == (i == 1),
                );
            }
        } else {
            for (i, label) in ["CPU", "Memory", "GPU"].iter().enumerate() {
                self.button(
                    rect(area.x + (width + 6.) * i as f32, top, width, 35.),
                    Hit::AppOrder(i),
                    label,
                    None,
                    cfg.sort() == i,
                );
            }
            let nwidth = if area.w < 705. { 48. } else { 59. };
            for (i, n) in [3usize, 5, 8].into_iter().enumerate() {
                self.button(
                    rect(
                        area.x + 3. * (width + 6.) + 10. + (nwidth + 5.) * i as f32,
                        top,
                        nwidth,
                        35.,
                    ),
                    Hit::AppRows(n),
                    &format!("Top {n}"),
                    None,
                    cfg.count() == n,
                );
            }
        }
        let body = rect(area.x, top + 50., area.w, area.h - 181.);
        self.glass(body, if history { LINES[1] } else { LINES[0] });
        let foot = area.b() - 43.;
        if history {
            self.history_table(body.inset(14.), None);
            self.button(
                rect(area.x, foot, 136., 36.),
                Hit::TrackUsage,
                if cfg.tracking {
                    "Pause counting"
                } else {
                    "Start counting"
                },
                None,
                !cfg.tracking,
            );
            let sure = s
                .frequency
                .confirm_until
                .is_some_and(|t| t > Instant::now());
            self.button(
                rect(area.r() - 130., foot, 130., 36.),
                Hit::ClearVisits,
                if sure {
                    "Confirm clear"
                } else {
                    "Clear history"
                },
                None,
                sure,
            );
            self.p.label(
                rect(area.x + 145., foot, (area.w - 285.).max(1.), 36.),
                "Local only   ·   Pauses after 1 min idle",
                12.5,
                450,
                DIM,
                1,
            );
        } else {
            self.usage_table(body.inset(14.), false);
            self.p.label(
                rect(area.x, foot, area.w, 36.),
                "CPU share   ·   Private memory   ·   Busiest GPU engine",
                13.,
                450,
                TEXT,
                0,
            );
        }
    }
    pub(super) fn usage_table(&self, body: Rect, compact: bool) {
        let p = self.p;
        let cfg = &self.s.book.extra;
        let col = cfg.sort();
        let color = LINES[col];
        let count = cfg.count();
        let header = if compact { 23. } else { 33. };
        let col_w = (body.w * 0.175).clamp(64., 122.);
        let num_left = body.r() - 3. * col_w;
        let size = if compact { 12. } else { 14. };
        let pad = if compact { 6. } else { 14. };
        p.label(
            rect(body.x + pad, body.y, num_left - body.x - pad, header),
            "Application",
            size,
            530,
            DIM,
            0,
        );
        for (i, name) in ["CPU", "Memory", "GPU"].iter().enumerate() {
            let mut text = name.to_string();
            if col == i {
                text.push_str(" ↓");
            }
            p.label(
                rect(num_left + i as f32 * col_w, body.y, col_w, header),
                &text,
                size,
                600,
                if col == i { color } else { DIM },
                1,
            );
        }
        let rows = self.s.live.apps.as_deref().unwrap_or_default();
        let list = ranked(rows, col, count);
        if list.is_empty() {
            let message = if rows.is_empty() {
                "Reading app usage…"
            } else if col == 2 {
                "No GPU engine data available"
            } else {
                "Measuring CPU usage…"
            };
            p.label(body, message, 14., 500, TEXT, 1);
            return;
        }
        let h = (body.h - header) / count as f32;
        let peak = list[0].values[col].unwrap_or(0.).max(1.);
        for (i, item) in list.into_iter().enumerate() {
            let y = body.y + header + i as f32 * h;
            let band = rect(body.x, y + 1., body.w, h - 2.);
            let amount = (item.values[col].unwrap_or(0.) / peak).clamp(0., 1.) as f32;
            p.fill(band, 7., if i == 0 { rgba(color, 26) } else { 0x08ffffff });
            let name = if item.count == 1 {
                item.name.clone()
            } else {
                format!("{}  ({})", item.name, item.count)
            };
            p.label(
                rect(body.x + pad, y, num_left - body.x - pad - 3., h - 2.),
                &name,
                size,
                560,
                INK,
                0,
            );
            if amount > 0. {
                p.fill(
                    rect(
                        body.x + pad,
                        y + h - 4.,
                        (num_left - body.x - pad - 5.) * amount,
                        2.,
                    ),
                    1.,
                    rgba(color, 184),
                );
            }
            for j in 0..3 {
                p.label(
                    rect(num_left + j as f32 * col_w, y, col_w, h),
                    &item.display(j),
                    size,
                    if col == j { 620 } else { 470 },
                    if col == j { color } else { TEXT },
                    1,
                );
            }
        }
    }
    pub(super) fn history_table(
        &mut self,
        body: Rect,
        mut desktop: Option<(&mut crate::widgets::Targets, crate::widgets::Interaction)>,
    ) {
        use crate::widgets::Part;
        let s = self.s;
        let p = self.p;
        let compact = desktop.is_some();
        let list = if compact {
            s.frequency.quick_rows()
        } else {
            s.frequency.ranking()
        };
        if list.is_empty() {
            let active = s.book.extra.tracking;
            let no_apps = compact && !s.frequency.ranking().is_empty();
            let title = if no_apps {
                "No available apps"
            } else if active {
                "No visits yet"
            } else {
                "Counting is off"
            };
            p.label(
                rect(body.x, body.cy() - 44., body.w, 32.),
                title,
                17.,
                600,
                INK,
                1,
            );
            p.label(
                rect(body.x, body.cy() - 7., body.w, 25.),
                if no_apps {
                    "Click to view all usage history."
                } else if active {
                    "Use an app for at least two seconds."
                } else if compact {
                    "Click here to set up Most used."
                } else {
                    "Start counting to see the apps you return to most."
                },
                13.,
                440,
                TEXT,
                1,
            );
            if !compact {
                p.label(
                    rect(body.x, body.cy() + 21., body.w, 25.),
                    "Only app names and daily totals are stored for 7 days.",
                    13.,
                    440,
                    DIM,
                    1,
                );
            }
            return;
        }
        let size = if compact { 12.5 } else { 14. };
        let header = if compact { 25. } else { 33. };
        let col = (body.w * 0.195).clamp(78., 142.);
        let action = if compact { 27. } else { 36. };
        let x = body.r() - 2. * col - action;
        let by_time = s.frequency.by_time;
        p.label(
            rect(body.x + 9., body.y, x - body.x - 10., header),
            if s.frequency.today {
                "Today"
            } else {
                "Last 7 days"
            },
            size,
            550,
            DIM,
            0,
        );
        for (i, text) in ["Visits", "Active time"].iter().enumerate() {
            let chosen = by_time == (i == 1);
            let title = if chosen {
                format!("{text} ↓")
            } else {
                text.to_string()
            };
            p.label(
                rect(x + col * i as f32, body.y, col, header),
                &title,
                size,
                570,
                if chosen { MINT } else { DIM },
                1,
            );
        }
        let max = if compact { 5 } else { 8 };
        let h = ((body.h - header) / max as f32).min(60.);
        for (i, (name, item)) in list.iter().take(max).enumerate() {
            let y = body.y + header + i as f32 * h;
            let r = rect(body.x, y + 1., body.w, h - 2.);
            let key = crate::frequent::identity(name);
            let live = s.frequency.active_window(name).is_some();
            let (hot, pressed) = if let Some((targets, ui)) = &mut desktop {
                let part = Part::Frequent(key);
                targets.add(r, part);
                (ui.hover == Some(part), ui.pressed == Some(part))
            } else {
                (self.add(r, Hit::SwitchApp(key)), false)
            };
            p.fill(
                r,
                8.,
                if pressed {
                    rgba(MINT, 62)
                } else if hot {
                    rgba(MINT, 45)
                } else if i == 0 {
                    rgba(MINT, 24)
                } else {
                    0x09ffffff
                },
            );
            let label = caption(name);
            let d = (h - 9.).clamp(18., 31.);
            let icon = rect(body.x + 8., r.cy() - d * 0.5, d, d);
            let link = s
                .catalog
                .iter()
                .find(|l| l.name.eq_ignore_ascii_case(&label) || l.name.eq_ignore_ascii_case(name));
            if let Some(link) = link {
                self.icon(icon, link);
            } else {
                let c = LINES[(key % LINES.len() as u64) as usize];
                p.fill(icon, d * 0.29, rgba(c, 42));
                let initial = label
                    .chars()
                    .next()
                    .unwrap_or('?')
                    .to_uppercase()
                    .to_string();
                p.label(icon, &initial, d * 0.54, 650, c, 1);
            }
            if live {
                p.fill(rect(icon.r() - 5., icon.b() - 5., 7., 7.), 3.5, MINT);
            }
            let left = icon.r() + 9.;
            p.label(
                rect(left, y, (x - left - 4.).max(1.), h),
                &label,
                size,
                550,
                INK,
                0,
            );
            p.glyph(
                rect(body.r() - action, y, action, h),
                if live { '\u{e8a7}' } else { '\u{e76c}' },
                if compact { 12. } else { 14. },
                if hot {
                    INK
                } else if live {
                    MINT
                } else {
                    DIM
                },
            );
            p.label(
                rect(x, y, col, h),
                &item.visits.to_string(),
                size,
                560,
                if by_time { TEXT } else { MINT },
                1,
            );
            p.label(
                rect(x + col, y, col, h),
                &duration(item.seconds),
                size,
                560,
                if by_time { MINT } else { TEXT },
                1,
            );
        }
    }
}
