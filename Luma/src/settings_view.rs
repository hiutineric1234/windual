use super::*;
use crate::widgets::Section;

fn open(id: Widget) -> Hit {
    match id {
        Widget::Music | Widget::Capture | Widget::Clipboard => Hit::OpenTool(id),
        Widget::Notifications => Hit::Go(Page::Notifications),
        Widget::Frequent => Hit::Go(Page::Frequent),
        Widget::TopApps => Hit::Go(Page::TopApps),
        Widget::Group(n) => Hit::Go(Page::Group(n)),
        _ => Hit::Go(Page::Monitor),
    }
}

impl View<'_> {
    pub(super) fn widget_settings(&mut self, area: Rect) {
        use Section::*;
        let (s, p) = (self.s, self.p);
        let tab = s.widget_tab;
        let items = tab.widgets(&s.book);
        let note = if !s.desktop_ok {
            "Waiting for Windows Explorer to restore your desktop."
        } else if !s.book.pinned {
            "Widgets are hidden. Your layout is saved."
        } else if s.reset_until.is_some() {
            "Reset moves every widget back to its original position."
        } else if tab == Groups {
            "Open a group to edit it. Removing a widget keeps its shortcuts."
        } else if tab == Hardware {
            "Select a reading for details, or add its live panel to the desktop."
        } else {
            "Select a tool to open it. Use Add to keep it on your desktop."
        };
        self.title(area, "Desktop widgets", note, false);
        self.button(
            rect(area.r() - 90., area.y + 1., 90., 38.),
            Hit::Close,
            "Done",
            None,
            true,
        );
        let mut x = area.x;
        for (section, name, icon, width) in [
            (Tools, "Tools", '\u{eca5}', 98.),
            (Hardware, "Hardware", '\u{e9d9}', 128.),
            (Groups, "Groups", '\u{e8b7}', 112.),
        ] {
            self.button(
                rect(x, area.y + 72., width, 36.),
                Hit::WidgetTab(section),
                name,
                Some(icon),
                tab == section,
            );
            x += width + 8.;
        }
        if tab == Groups {
            self.button(
                rect(area.r() - 132., area.y + 72., 132., 36.),
                Hit::NewGroup,
                "New group",
                Some('\u{e710}'),
                false,
            );
        } else {
            let n = items
                .iter()
                .filter(|id| s.book.widget(**id).is_some_and(|v| !v.hidden))
                .count();
            let label = format!("{n} of {} selected", items.len());
            p.label(
                rect(x + 5., area.y + 72., area.r() - x - 8., 36.),
                &label,
                13.,
                470,
                DIM,
                2,
            );
        }
        let body = rect(area.x, area.y + 124., area.w, area.h - 190.);
        self.l.content = body;
        p.clip(body);
        self.clip = Some(body);
        let card = (area.w - 12.) / 2.;
        let step = (body.h / 4.).clamp(73., 89.);
        let height = step - 9.;
        for (i, id) in items.iter().copied().enumerate() {
            let r = rect(
                body.x + (i % 2) as f32 * (card + 12.),
                body.y + (i / 2) as f32 * step - s.scroll,
                card,
                height,
            );
            if r.y > body.b() || r.b() < body.y {
                continue;
            }
            let selected = s.book.widget(id).is_some_and(|v| !v.hidden);
            let color = widget_view::hue(&s.book, id);
            let open_box = rect(r.x, r.y, r.w - 88., r.h);
            let hot = self.add(open_box, open(id));
            p.fill(
                r,
                14.,
                if hot {
                    rgba(color, 43)
                } else if selected {
                    rgba(color, 25)
                } else {
                    0x0cffffff
                },
            );
            p.stroke(
                r.inset(0.5),
                14.,
                if hot {
                    rgba(color, 116)
                } else if selected {
                    rgba(color, 62)
                } else {
                    0x1cffffff
                },
                1.,
            );
            if let Widget::Group(_) = id {
                folder(p, rect(r.x + 13., r.cy() - 13., 26., 26.), color);
            } else {
                let icon = match id {
                    Widget::Music => '\u{e8d6}',
                    Widget::Capture => '\u{e722}',
                    Widget::Notifications => '\u{ea8f}',
                    Widget::Clipboard => '\u{e77f}',
                    Widget::Frequent => '\u{e823}',
                    Widget::TopApps => '\u{e8fd}',
                    Widget::Performance => '\u{e9d9}',
                    Widget::Graphics => '\u{e7f4}',
                    Widget::Network => '\u{e774}',
                    Widget::Disk | Widget::Drives => '\u{eda2}',
                    _ => '\u{e950}',
                };
                p.glyph(rect(r.x + 7., r.y, 38., r.h), icon, 19., color);
            }
            let inner = r.w - 139.;
            p.label(
                rect(r.x + 49., r.cy() - 24., inner, 25.),
                id.title(&s.book),
                14.5,
                620,
                INK,
                0,
            );
            let subtitle = if hot {
                match id {
                    Widget::Notifications => "Choose apps →",
                    Widget::Music => "Open the music player →",
                    Widget::Clipboard => "Open clipboard history →",
                    Widget::Capture => "Open the capture bar →",
                    Widget::Group(_) => "Open group →",
                    _ => "View details →",
                }
                .into()
            } else {
                id.description(&s.book)
            };
            p.label(
                rect(r.x + 49., r.cy() + 1., inner, 23.),
                &subtitle,
                12.5,
                435,
                if hot { color } else { TEXT },
                0,
            );
            self.button(
                rect(r.r() - 82., r.cy() - 18., 72., 36.),
                Hit::SelectWidget(id),
                if selected { "Remove" } else { "+ Add" },
                None,
                !selected,
            );
        }
        p.unclip();
        self.clip = None;
        let used = items.len().div_ceil(2) as f32 * step;
        self.l.max_scroll = (used - body.h).max(0.);
        if self.l.max_scroll > 0. {
            let thumb = (body.h * body.h / used).max(24.);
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
        p.line(
            area.x,
            area.b() - 55.,
            area.r(),
            area.b() - 55.,
            0x24ffffff,
            1.,
        );
        let row = area.b() - 40.;
        let toggle = if s.book.pinned {
            "Hide widgets"
        } else {
            "Show widgets"
        };
        let lock = if s.book.layout_locked {
            "Unlock layout"
        } else {
            "Lock layout"
        };
        self.button(
            rect(area.x, row, 157., 38.),
            Hit::Pin,
            toggle,
            Some('\u{e7f4}'),
            false,
        );
        self.button(
            rect(area.x + 168., row, 157., 38.),
            Hit::LockWidgets,
            lock,
            Some(if s.book.layout_locked {
                '\u{e785}'
            } else {
                '\u{e72e}'
            }),
            false,
        );
        let confirming = s.reset_until.is_some();
        self.button(
            rect(area.r() - 167., row, 167., 38.),
            Hit::ResetWidgets,
            if confirming {
                "Confirm reset"
            } else {
                "Reset positions"
            },
            Some('\u{e777}'),
            confirming,
        );
    }
    pub(super) fn appearance(&mut self, area: Rect) {
        let (s, p) = (self.s, self.p);
        self.title(
            area,
            "Windual settings",
            "Manage the toolbar and desktop widgets together.",
            false,
        );
        self.button(
            rect(area.r() - 146., area.y + 1., 146., 38.),
            Hit::Exit,
            "Exit Windual",
            Some('\u{e7e8}'),
            false,
        );
        let top = area.y + 75.;
        let height = ((area.h - 383.) / 2.).clamp(62., 85.);
        for (i, title, desc, icon, action) in [
            (
                0,
                "Start with Windows",
                "Restore the toolbar and widgets at sign-in.",
                '\u{e7e8}',
                Hit::Startup,
            ),
            (
                1,
                "Toolbar settings",
                "Display, position, shortcuts and controls.",
                '\u{e7f4}',
                Hit::Toolbar,
            ),
        ] {
            let b = rect(area.x, top + i as f32 * (height + 10.), area.w, height);
            let hot = self.add(b, action);
            p.fill(b, 14., if hot { 0x21ffffff } else { 0x10ffffff });
            p.stroke(b.inset(0.5), 14., 0x20ffffff, 1.);
            p.glyph(rect(b.x + 12., b.y, 43., b.h), icon, 20., self.accent);
            p.label(
                rect(b.x + 62., b.cy() - 23., b.w - 190., 26.),
                title,
                15.5,
                600,
                INK,
                0,
            );
            p.label(
                rect(b.x + 62., b.cy() + 2., b.w - 190., 22.),
                desc,
                13.,
                420,
                TEXT,
                0,
            );
            let switch = rect(b.r() - 99., b.cy() - 17., 79., 34.);
            if i == 0 {
                let on = s.startup;
                p.label(
                    rect(switch.x - 19., switch.y, 43., switch.h),
                    if on { "On" } else { "Off" },
                    13.5,
                    500,
                    TEXT,
                    2,
                );
                p.fill(
                    rect(switch.r() - 44., switch.cy() - 11., 44., 22.),
                    11.,
                    if on { self.accent } else { 0x3affffff },
                );
                p.fill(
                    rect(
                        switch.r() - if on { 19. } else { 41. },
                        switch.cy() - 8.,
                        16.,
                        16.,
                    ),
                    8.,
                    if on { 0xff251833 } else { INK },
                );
            } else {
                p.label(
                    rect(switch.x - 18., switch.y, 68., switch.h),
                    "Open",
                    13.5,
                    560,
                    self.accent,
                    2,
                );
                p.glyph(
                    rect(switch.r() - 21., switch.y, 21., switch.h),
                    '\u{e76c}',
                    14.,
                    self.accent,
                );
            }
        }
        let mat = rect(area.x, top + 2. * (height + 10.) + 2., area.w, 181.);
        self.glass(mat, self.accent);
        p.label(
            rect(mat.x + 20., mat.y + 9., 149., 32.),
            "Appearance",
            17.,
            610,
            INK,
            0,
        );
        let desc = if s.book.glass && !s.glass() {
            "Glass unavailable on this display"
        } else if s.book.color_style >= windual_glass::STYLE_COUNT {
            "Custom colors"
        } else {
            "Toolbar and desktop"
        };
        p.label(
            rect(mat.x + 144., mat.y + 10., mat.w - 311., 31.),
            desc,
            13.,
            430,
            TEXT,
            0,
        );
        let sync = rect(mat.r() - 143., mat.y + 9., 125., 32.);
        self.button(sync, Hit::Colors, "Glass & sync", Some('\u{e895}'), false);
        let width = (mat.w - 30.) / windual_glass::STYLE_COUNT as f32;
        for i in 0..windual_glass::STYLE_COUNT {
            let swatch = windual_glass::palette(i).unwrap_or_else(|| windows_palette(s.accent));
            let r = rect(mat.x + 19. + i as f32 * width, mat.y + 51., width - 8., 65.);
            let chosen = s.book.color_style == i;
            let hot = self.add(r, Hit::ColorStyle(i));
            p.gradient(
                r,
                11.,
                mix(swatch.glow, swatch.background, 0.08),
                swatch.background,
            );
            p.clip(rect(r.x, r.y + 36., r.w, 29.));
            p.fill(r, 11., rgba(swatch.background, 217));
            p.unclip();
            p.fill(rect(r.x + 11., r.y + 10., 16., 16.), 8., swatch.accent);
            p.fill(rect(r.x + 22., r.y + 14., 12., 12.), 6., swatch.secondary);
            p.stroke(
                r,
                11.,
                rgba(
                    swatch.accent,
                    if chosen {
                        255
                    } else if hot {
                        188
                    } else {
                        85
                    },
                ),
                if chosen { 2. } else { 1. },
            );
            if chosen {
                let tick = rect(r.r() - 26., r.y + 9., 18., 18.);
                p.fill(tick, 9., swatch.accent);
                p.glyph(tick, '\u{e73e}', 11., swatch.background);
            }
            p.label(
                rect(r.x, r.y + 35., r.w, 30.),
                swatch.name,
                13.,
                560,
                if chosen { swatch.accent } else { INK },
                1,
            );
        }
        let width = (mat.w - 30.) / 4.;
        for (i, finish) in [1, 0, 2, 3].into_iter().enumerate() {
            let r = rect(
                mat.x + 19. + i as f32 * width,
                mat.y + 128.,
                width - 8.,
                36.,
            );
            if let Some(&name) = windual_glass::MATERIALS.get(finish) {
                self.button(
                    r,
                    Hit::Material(finish),
                    name,
                    None,
                    s.book.glass && s.book.material == finish,
                );
            } else {
                self.button(r, Hit::Glass(false), "Solid", None, !s.book.glass);
            }
        }
        p.label(
            rect(area.x + 1., mat.b() + 13., area.w, 31.),
            "Windows personalization",
            15.,
            600,
            TEXT,
            0,
        );
        let w = (area.w - 20.) / 3.;
        for (i, (name, ic, uri)) in [
            ("Colors", '\u{e790}', "ms-settings:colors"),
            ("Themes", '\u{e771}', "ms-settings:themes"),
            (
                "Visual effects",
                '\u{e7f4}',
                "ms-settings:easeofaccess-visualeffects",
            ),
        ]
        .into_iter()
        .enumerate()
        {
            let b = rect(area.x + i as f32 * (w + 10.), mat.b() + 52., w, 43.);
            self.button(b, Hit::System(uri), name, Some(ic), false);
            p.glyph(rect(b.r() - 34., b.y, 26., b.h), '\u{e8a7}', 13., DIM);
        }
    }
}
