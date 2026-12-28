//! Painting for independent desktop panels. Pixels outside each rounded
//! surface have zero alpha, so other desktop items stay visible and clickable.
use super::*;
use crate::usage::Sample;
use crate::widgets::{Interaction, Part, Targets, BAR};

#[cfg(test)]
pub fn draw_widget(p: &Canvas, s: &State, id: Widget, w: f32, h: f32, ui: Interaction) -> Targets {
    draw_widget_surface(p, s, id, w, h, ui, None)
}

pub fn draw_widget_surface(
    p: &Canvas,
    s: &State,
    id: Widget,
    w: f32,
    h: f32,
    ui: Interaction,
    tile: Option<&Uploaded>,
) -> Targets {
    let accent = theme(s).accent;
    let mut v = View {
        p,
        launcher: None,
        s,
        w,
        h,
        l: Layout::default(),
        accent,
        clip: None,
    };
    v.widget_panel(id, ui, tile)
}

pub(super) fn hue(book: &Library, id: Widget) -> Color {
    match id {
        Widget::Group(i) => GROUP[book.groups[i].hue % GROUP.len()],
        Widget::Performance => LINES[0],
        Widget::Graphics => LINES[2],
        Widget::Network => LINES[1],
        Widget::Disk => LINES[3],
        Widget::Cores => LINES[4],
        Widget::Drives => LINES[5],
        Widget::TopApps => LINES[0],
        Widget::Frequent => LINES[1],
        Widget::Music => LINES[4],
        Widget::Capture => 0xffa4c5ff,
        Widget::Notifications => 0xffffcb88,
        Widget::Clipboard => 0xff86e2d6,
    }
}
#[derive(Copy, Clone)]
enum Signal {
    Cpu,
    Ram,
    Gpu,
    Down,
    Up,
    Read,
    Write,
    Temp,
    Vram,
    Fan,
    Clock,
}
impl Signal {
    fn label(self) -> &'static str {
        match self {
            Self::Cpu => "CPU",
            Self::Ram => "Memory",
            Self::Gpu => "GPU",
            Self::Down => "Download",
            Self::Up => "Upload",
            Self::Read => "Read",
            Self::Write => "Write",
            Self::Temp => "Temperature",
            Self::Vram => "VRAM",
            Self::Fan => "Fan",
            Self::Clock => "Clock",
        }
    }
    fn color(self) -> Color {
        match self {
            Self::Cpu => LINES[0],
            Self::Ram | Self::Down | Self::Fan => LINES[1],
            Self::Gpu | Self::Vram | Self::Up => LINES[2],
            Self::Temp | Self::Read => LINES[3],
            Self::Write => LINES[4],
            Self::Clock => 0xffc2b0fe,
        }
    }
    fn get(self, m: &Sample) -> Option<f64> {
        match self {
            Self::Cpu => m.cpu,
            Self::Ram => m.ram,
            Self::Gpu => m.gpu,
            Self::Down => m.down,
            Self::Up => m.up,
            Self::Read => m.read,
            Self::Write => m.write,
            Self::Temp => m.extra.temperature,
            Self::Vram => m.extra.dedicated,
            Self::Fan => m.extra.fan,
            Self::Clock => m.extra.clock,
        }
    }
    fn value(self, m: &Sample) -> String {
        let Some(n) = self.get(m) else {
            return "—".into();
        };
        match self {
            Self::Cpu | Self::Ram | Self::Gpu => format!("{n:.0}%"),
            Self::Temp => format!("{n:.0}°C"),
            Self::Fan => format!("{n:.0} rpm"),
            Self::Vram => format!("{:.1} GB", n / 1073741824.),
            Self::Clock => format!("{n:.0} MHz"),
            _ => format!("{}/s", bytes(n)),
        }
    }
    fn scale(self, m: &Sample, values: &[f64]) -> f64 {
        match self {
            Self::Cpu | Self::Ram | Self::Gpu => 100.,
            Self::Temp => 100.,
            Self::Vram => m.extra.capacity.unwrap_or(1.),
            Self::Fan | Self::Clock => values.iter().copied().fold(1000., f64::max) * 1.12,
            _ => values.iter().copied().fold(1024., f64::max) * 1.10,
        }
    }
}
impl View<'_> {
    fn widget_panel(&mut self, id: Widget, ui: Interaction, tile: Option<&Uploaded>) -> Targets {
        let mut targets = Targets::default();
        let (w, h, p, s) = (self.w, self.h, self.p, self.s);
        let c = hue(&s.book, id);
        let glass = s.glass();
        let face = rect(0.7, 0.7, w - 1.4, h - 1.4);
        let folded = h <= BAR + 2.;
        let title_height = if !folded && glass { 36. } else { BAR };
        let radius = if folded {
            10.
        } else if tile.is_some() {
            18.
        } else {
            14.
        };
        let style = theme(s);
        if let Some(image) = tile {
            // The tile already contains the tint, title wash and specular edge.
            p.draw_upload(rect(0., 0., w, h), image);
        } else {
            let tint = mix(mix(style.surface, style.glow, 0.13), c, 0.08);
            let shadow = mix(style.background, style.shade, 0.13);
            p.gradient(
                face,
                radius,
                rgba(tint, opacity(s, 211, 166, 239)),
                rgba(shadow, opacity(s, 198, 159, 231)),
            );
            // The narrow header is the handle, separate from launch targets.
            p.clip(rect(0., 0., w, title_height));
            p.fill(
                face,
                radius,
                rgba(style.background, if glass { 113 } else { 173 }),
            );
            p.gradient(face, radius, rgba(c, 21), 0x00171625);
            p.unclip();
        }
        if !folded {
            p.line(
                1.,
                title_height - 0.5,
                w - 1.,
                title_height - 0.5,
                0x36ffffff,
                1.,
            );
        }
        let lit = ui.hover.is_some() || ui.pressed.is_some();
        let rim = if ui.receiving {
            rgba(c, 246)
        } else if lit {
            rgba(mix(c, INK, 0.35), 135)
        } else {
            rgba(mix(c, INK, 0.55), 66)
        };
        if tile.is_none() || ui.receiving || lit {
            p.stroke(face, radius, rim, if ui.receiving { 2.2 } else { 1. });
        }
        if glass && tile.is_none() {
            p.lens(face, radius, style.accent, style.secondary, s.book.material);
        }
        targets.header(w);
        let pad = if lit { 32. } else { 12. };
        let label = id.title(&s.book);
        if !lit && w > 180. {
            // A small color key matches the folder color in the library.
            p.fill(rect(17., title_height / 2. - 2., 14., 4.), 2., rgba(c, 235));
        }
        p.label(
            rect(pad, 0.5, w - 2. * pad, title_height - 1.),
            label,
            if w < 150. {
                12.5
            } else if glass {
                14.5
            } else {
                13.5
            },
            550,
            INK,
            1,
        );
        {
            let mut control = |part: Part, x: f32, ic: char| {
                let r = rect(x, 3., 25., 26.);
                targets.add(r, part);
                if !lit {
                    return;
                }
                if ui.hover == Some(part) {
                    p.fill(r, 7., rgba(c, 55));
                }
                p.glyph(r, ic, 14., if ui.hover == Some(part) { INK } else { TEXT });
            };
            control(Part::Manage, w - 30., '\u{e712}');
            if id.group().is_some() {
                control(Part::Add, 5., '\u{e710}');
            }
        }
        if folded {
            return targets;
        }
        let area = rect(2., BAR, w - 4., h - BAR - 2.);
        p.clip(area);
        if let Some(i) = id.group() {
            let g = &s.book.groups[i];
            let grid = area.inset(6.);
            let cols = ((grid.w / 83.).floor() as usize).max(1);
            let count = g.links.len();
            let cols = if count > 0 && count <= cols {
                cols.min(count)
            } else {
                cols
            };
            let rows = ((grid.h / 81.).floor() as usize)
                .max(1)
                .min(count.div_ceil(cols).max(1));
            let tile_w = (grid.w / cols as f32).min(134.);
            let tile_h = (grid.h / rows as f32).min(116.);
            let slack = (grid.w - tile_w * cols as f32) * 0.5;
            let total = count.div_ceil(cols);
            targets.max_row = total.saturating_sub(rows);
            let offset = ui.row.min(targets.max_row);
            if count == 0 {
                let r = rect(grid.x, grid.y, grid.w, grid.h.min(100.));
                targets.add(r, Part::Add);
                p.glyph(rect(r.x, r.cy() - 24., r.w, 22.), '\u{e710}', 18., c);
                p.label(
                    rect(r.x, r.cy() + 3., r.w, 22.),
                    if w > 154. { "Add a shortcut" } else { "Add" },
                    13.,
                    500,
                    TEXT,
                    1,
                );
            }
            for j in 0..rows * cols {
                let n = offset * cols + j;
                let Some(link) = g.links.get(n) else { break };
                let r = rect(
                    grid.x + slack + (j % cols) as f32 * tile_w,
                    grid.y + (j / cols) as f32 * tile_h,
                    tile_w,
                    tile_h,
                );
                let part = Part::Shortcut(Key(i, n));
                targets.add(r, part);
                let hot = ui.hover == Some(part);
                if hot {
                    p.fill(r.inset(1.5), 11., rgba(c, 30));
                    p.stroke(r.inset(2.), 11., rgba(c, 65), 1.);
                }
                let d = (tile_h * 0.49).clamp(34., 47.)
                    - if ui.pressed == Some(part) { 3. } else { 0. };
                let y = r.cy() - (d + 26.) / 2. - if hot { 1. } else { 0. };
                self.icon(rect(r.cx() - d / 2., y, d, d), link);
                p.label(
                    rect(r.x + 3., y + d + 4., r.w - 6., 22.),
                    &link.name,
                    13.,
                    490,
                    if hot { INK } else { TEXT },
                    1,
                );
            }
            if total > rows {
                let length = grid.h - 10.;
                let thumb = (length * rows as f32 / total as f32).max(12.);
                let y = grid.y + (length - thumb) * offset as f32 / (total - rows) as f32;
                p.fill(rect(w - 6., y, 2.7, thumb), 1.3, rgba(c, 134));
            }
        } else {
            if !matches!(
                id,
                Widget::Notifications | Widget::Capture | Widget::Music | Widget::Clipboard
            ) {
                targets.add(area, Part::Activity);
            }
            use Signal::*;
            match id {
                Widget::Performance => self.measures(
                    rect(area.x, title_height, area.w, area.b() - title_height),
                    &[Cpu, Ram, Gpu],
                ),
                Widget::Graphics => self.measures(area, &[Temp, Vram, Fan, Clock]),
                Widget::Network => self.measures(area, &[Down, Up]),
                Widget::Disk => self.measures(area, &[Read, Write]),
                Widget::Cores => self.cpu_bars(area),
                Widget::Drives => self.drive_bars(area, ui.row, &mut targets),
                Widget::TopApps => self.usage_table(area.inset(10.), true),
                Widget::Frequent => self.history_table(area.inset(10.), Some((&mut targets, ui))),
                Widget::Music => self.music_view(area, ui, &mut targets),
                Widget::Capture => self.capture_view(area, ui, &mut targets),
                Widget::Notifications => self.notifications_view(area, ui, &mut targets),
                Widget::Clipboard => self.clipboard_view(area, ui, &mut targets),
                Widget::Group(_) => {}
            }
        }
        p.unclip();
        if !s.book.layout_locked {
            targets.add(rect(w - 19., h - 19., 19., 19.), Part::Resize);
            if lit {
                let ink = if ui.hover == Some(Part::Resize) {
                    INK
                } else {
                    rgba(c, 187)
                };
                for d in [12., 16.] {
                    p.line(w - d, h - 6., w - 6., h - d, ink, 1.3);
                }
            }
        }
        targets
    }
    fn capture_view(&self, area: Rect, ui: Interaction, targets: &mut Targets) {
        let p = self.p;
        let area = if let Some(pic) = self.s.preview.as_ref() {
            if area.h < 160. {
                self.preview_view(area, ui, targets, pic, true);
                return;
            }
            self.preview_view(
                rect(area.x, area.y + 56., area.w, area.h - 56.),
                ui,
                targets,
                pic,
                false,
            );
            rect(area.x, area.y, area.w, 56.)
        } else {
            area
        };
        let tint = hue(&self.s.book, Widget::Capture);
        let width = (area.w - 38.) / 3.;
        let height = (area.h - 16.).min(56.);
        for (i, (part, icon, label)) in [
            (Part::Screenshot, '\u{e722}', "Screenshot"),
            (Part::RecordGif, '\u{e8b9}', "Record GIF"),
            (Part::RecordVideo, '\u{e714}', "Record video"),
        ]
        .into_iter()
        .enumerate()
        {
            let primary = part == Part::Screenshot;
            let hot = ui.hover == Some(part);
            let pressed = hot && ui.pressed == Some(part);
            let rect_btn = rect(
                area.x + 11. + (width + 8.) * i as f32,
                area.cy() - height / 2.,
                width,
                height,
            );
            targets.add(rect_btn, part);
            let r = rect_btn.inset(if pressed { 1.5 } else { 0. });
            let ink = if primary { 0xff201935 } else { INK };
            if primary {
                let light = if hot { 0.32 } else { 0.08 };
                p.gradient(r, 10., mix(tint, INK, light), mix(self.accent, INK, light));
            } else {
                p.fill(r, 10., rgba(tint, if hot { 56 } else { 23 }));
            }
            p.stroke(r.inset(0.5), 10., rgba(INK, if hot { 105 } else { 48 }), 1.);
            if r.w < 121. {
                p.label(r, label, if r.w < 100. { 12. } else { 13. }, 610, ink, 1);
                continue;
            }
            let small = r.w < 150.;
            let offset = match part {
                Part::RecordGif => {
                    if small {
                        45.
                    } else {
                        50.
                    }
                }
                Part::RecordVideo => {
                    if small {
                        53.
                    } else {
                        58.
                    }
                }
                _ => {
                    if small {
                        50.
                    } else {
                        54.
                    }
                }
            };
            let x = r.cx() - offset;
            p.glyph(
                rect(x, r.y, 21., r.h),
                icon,
                if small { 16. } else { 18. },
                if primary { ink } else { tint },
            );
            p.label(
                rect(x + 28., r.y, r.r() - x - 30., r.h),
                label,
                if small { 13. } else { 14.5 },
                610,
                ink,
                0,
            );
        }
    }
    fn preview_view(
        &self,
        r: Rect,
        ui: Interaction,
        targets: &mut Targets,
        pic: &crate::capture_link::Preview,
        compact: bool,
    ) {
        use crate::capture_link::{Command as Action, BUSY, COPIED, SAVED};
        let p = self.p;
        let color = hue(&self.s.book, Widget::Capture);
        let cached = pic.kind == crate::capture_link::Kind::CachedMovie;
        let movie = cached || pic.kind == crate::capture_link::Kind::Movie;
        let sticker = pic.kind == crate::capture_link::Kind::Sticker;
        let gif = pic.duration > 0;
        let side = !compact && r.w >= 470. && r.h >= 213.;
        let thumb = if compact {
            rect(
                r.x + 10.,
                r.y + 6.,
                (r.w - 234.).clamp(56., 196.),
                r.h - 12.,
            )
        } else if side {
            rect(r.x + 11., r.y + 1., r.w - 191., r.h - 12.)
        } else {
            rect(r.x + 11., r.y + 1., r.w - 22., r.h - 55.)
        };
        let edit = Part::Photo(if movie { Action::Play } else { Action::Edit });
        targets.add(thumb, edit);
        p.fill(thumb, 10., 0xab080711);
        let fit = ((thumb.w - 6.) / pic.tw as f32).min((thumb.h - 6.) / pic.th as f32);
        let (w, h) = (fit * pic.tw as f32, fit * pic.th as f32);
        let image = rect(thumb.cx() - w / 2., thumb.cy() - h / 2., w, h);
        p.image(image, pic.tw, pic.th, &pic.pixels);
        if movie {
            let radius = (thumb.h * 0.35).min(23.);
            p.dot(
                thumb.cx(),
                thumb.cy(),
                radius,
                if ui.hover == Some(edit) {
                    color
                } else {
                    0xe31a172b
                },
            );
            p.glyph(
                rect(
                    thumb.cx() - radius + 1.,
                    thumb.cy() - radius,
                    radius * 2.,
                    radius * 2.,
                ),
                '\u{e768}',
                radius * 0.8,
                if ui.hover == Some(edit) { FIELD } else { INK },
            );
        }
        p.stroke(
            thumb,
            10.,
            if ui.hover == Some(edit) {
                color
            } else {
                0x30ffffff
            },
            1.,
        );
        let info = if movie {
            format!(
                "MP4  ·  {}",
                crate::player::stamp(pic.duration as f64 / 1000.)
            )
        } else if sticker {
            "WebP sticker".into()
        } else if gif {
            format!("GIF   ·   {:.1}s", pic.duration as f32 / 1000.)
        } else {
            "PNG".into()
        };
        let status = match pic.status {
            COPIED => "Copied",
            SAVED => "Saved",
            BUSY => "Working…",
            _ => &info,
        };
        let x = thumb.r() + 12.;
        let space = r.r() - x - 13.;
        if side {
            p.label(
                rect(x + 2., r.y + 2., space, 26.),
                status,
                14.,
                650,
                if matches!(pic.status, COPIED | SAVED) {
                    MINT
                } else {
                    color
                },
                0,
            );
            p.label(
                rect(x + 2., r.y + 27., space, 22.),
                &format!(
                    "{} × {}{}",
                    pic.width,
                    pic.height,
                    if cached { "  ·  Unsaved" } else { "" }
                ),
                12.5,
                470,
                TEXT,
                0,
            );
        }
        let copy = (
            Part::Photo(Action::Copy),
            '\u{e8c8}',
            if pic.status == COPIED {
                "Copied"
            } else if movie {
                "Copy file"
            } else if sticker {
                "Copy WebP"
            } else if gif {
                "Copy GIF"
            } else {
                "Copy"
            },
        );
        let options = [
            if movie {
                (edit, '\u{e768}', "Play video")
            } else {
                copy
            },
            if movie {
                copy
            } else {
                (edit, '\u{e70f}', "Edit")
            },
            (Part::Photo(Action::Redact), '\u{e72e}', "Redact"),
            if movie && !cached {
                (Part::Photo(Action::Folder), '\u{e8b7}', "Folder")
            } else {
                (Part::Photo(Action::Save), '\u{e74e}', "Save as")
            },
            (Part::Photo(Action::Dismiss), '\u{e711}', "Clear"),
            (Part::Screenshot, '\u{e722}', "Screenshot"),
            (Part::RecordGif, '\u{e8b9}', "Record GIF"),
            (Part::RecordVideo, '\u{e714}', "Record video"),
        ];
        let count = if compact { 7 } else { 4 } + usize::from(!movie);
        let label_redact = compact && !movie && space >= 328.;
        for (i, (part, icon, title)) in options
            .into_iter()
            .filter(|(part, _, _)| !movie || *part != Part::Photo(Action::Redact))
            .take(count)
            .enumerate()
        {
            let k = i as f32;
            let b = if side {
                let step = ((r.h - 62.) / count as f32).min(45.);
                rect(x, r.y + 54. + step * k, space, step - 6.)
            } else if compact {
                let extra = if label_redact { 35. } else { 0. };
                let step = (space - extra) / count as f32;
                let before = if i > 2 { extra } else { 0. };
                rect(
                    x + k * step + before,
                    r.cy() - 17.,
                    step - 3. + if i == 2 { extra } else { 0. },
                    34.,
                )
            } else {
                let step = (r.w - 18.) / count as f32;
                rect(r.x + 11. + step * k, r.b() - 46., step - 5., 35.)
            };
            if pic.status != BUSY || part == edit {
                targets.add(b, part);
            }
            let hot = ui.hover == Some(part);
            let b = b.inset(if hot && ui.pressed == Some(part) {
                1.
            } else {
                0.
            });
            let primary = if movie && pic.status == COPIED {
                i == 1
            } else if cached {
                i == 2
            } else {
                i == 0
            };
            let ink = if primary {
                FIELD
            } else if part == Part::Photo(Action::Dismiss) && hot {
                SALMON
            } else {
                INK
            };
            p.fill(
                b,
                8.,
                if primary {
                    if pic.status == COPIED {
                        MINT
                    } else if hot {
                        INK
                    } else {
                        self.accent
                    }
                } else if hot {
                    0x2fffffff
                } else {
                    0x14ffffff
                },
            );
            if label_redact && part == Part::Photo(Action::Redact) {
                p.label(b, title, 12., 615, ink, 1);
            } else if compact {
                p.glyph(b, icon, 15., ink);
            } else if b.w > 109. {
                p.glyph(rect(b.x + 9., b.y, 23., b.h), icon, 15., ink);
                p.label(
                    rect(b.x + 35., b.y, b.w - 39., b.h),
                    title,
                    13.,
                    600,
                    ink,
                    0,
                );
            } else {
                p.label(b, title, 12., 600, ink, 1);
            }
        }
    }
    fn music_view(&self, area: Rect, ui: Interaction, targets: &mut Targets) {
        let player = &self.s.music;
        let p = self.p;
        let color = mix(LINES[4], self.accent, 0.42);
        let size = (area.h - 28.).min(110.).min(area.w * 0.23);
        let cover = rect(area.x + 16., area.cy() - size / 2., size, size);
        if !p.artwork(cover, &player.art) {
            p.gradient(
                cover,
                14.,
                mix(color, 0xff261334, 0.42),
                mix(self.accent, 0xff1a173c, 0.78),
            );
            p.dot(cover.cx(), cover.cy(), size * 0.39, 0x420e0c21);
            p.dot(cover.cx(), cover.cy(), size * 0.31, 0x1effffff);
            p.dot(cover.cx(), cover.cy(), size * 0.27, 0x840d0924);
            p.glyph(cover, '\u{e8d6}', size * 0.27, INK);
        }
        let x = cover.r() + 17.;
        let end = area.r() - 18.;
        let width = end - x;
        let active = player.flags & 1 != 0;
        let playing = player.flags & 2 != 0;
        targets.add(area, Part::Media(4));
        let title = if !player.connected {
            "Open music controls"
        } else if !active {
            "Nothing playing"
        } else if player.title.trim().is_empty() {
            &player.source
        } else {
            &player.title
        };
        let subtitle = if !active {
            "Choose a player or open audio files".to_owned()
        } else if player.artist.is_empty() {
            player.source.clone()
        } else {
            format!("{}   ·   {}", player.artist, player.source)
        };
        let top = area.cy() - 53.;
        p.label(
            rect(x, top, width - 33., 26.),
            title,
            if width < 285. { 15. } else { 17.5 },
            620,
            INK,
            0,
        );
        p.label(rect(x, top + 25., width, 20.), &subtitle, 13., 450, TEXT, 0);
        let more = rect(end - 26., top, 26., 25.);
        if ui.hover == Some(Part::Media(4)) {
            p.fill(more, 7., 0x25ffffff);
        }
        p.glyph(more, '\u{e8a7}', 14., TEXT);
        let progress = if player.duration > 0. {
            (player.at / player.duration).clamp(0., 1.) as f32
        } else {
            0.
        };
        p.fill(rect(x, top + 53., width, 3.5), 1.7, 0x27ffffff);
        if progress > 0. {
            p.fill(rect(x, top + 53., width * progress, 3.5), 1.7, color);
        }
        let y = top + 69.;
        if active && player.duration > 0. {
            p.label(
                rect(x, y, 64., 32.),
                &crate::player::stamp(player.at),
                12.,
                510,
                TEXT,
                0,
            );
            p.label(
                rect(end - 64., y, 64., 32.),
                &crate::player::stamp(player.duration),
                12.,
                510,
                TEXT,
                2,
            );
        }
        for (i, ic) in [
            '\u{e892}',
            if playing { '\u{e769}' } else { '\u{e768}' },
            '\u{e893}',
        ]
        .into_iter()
        .enumerate()
        {
            let enabled = player.flags & (4 << i) != 0;
            let part = if enabled {
                Part::Media(i as u8 + 1)
            } else {
                Part::Media(4)
            };
            let center = x + width / 2. + (i as f32 - 1.) * 43.;
            let r = rect(center - 17., y - 1., 34., 34.);
            targets.add(r, part);
            let hot = ui.hover == Some(part) && enabled;
            if i == 1 {
                p.fill(r, 17., if hot { INK } else { color });
            } else if hot {
                p.fill(r, 17., 0x2bffffff);
            }
            p.glyph(
                r,
                ic,
                15.,
                if i == 1 {
                    0xff20152c
                } else if enabled {
                    INK
                } else {
                    0x78ffffff
                },
            );
        }
    }
    fn measures(&self, area: Rect, signals: &[Signal]) {
        let p = self.p;
        let w = area.w / signals.len() as f32;
        let current = self.s.live.latest();
        for (i, metric) in signals.iter().copied().enumerate() {
            let x = area.x + i as f32 * w;
            let side = if w >= 140. { 18. } else { 10. };
            if i > 0 {
                p.line(x, area.y + 13., x, area.b() - 14., 0x30ffffff, 1.);
            }
            let c = metric.color();
            let label = metric.label();
            let value = metric.value(&current);
            let space = w - 2. * side;
            p.dot(x + side + 3., area.y + 21., 3., c);
            p.label(
                rect(x + side + 13., area.y + 9., space - 9., 23.),
                label,
                if w < 120. { 11.5 } else { 13. },
                510,
                INK,
                0,
            );
            let font = if value.len() > 8 {
                17.5
            } else if value.len() > 5 {
                19.
            } else {
                24.
            };
            p.label(
                rect(x + side, area.y + 30., space + 4., 29.),
                &value,
                font,
                550,
                INK,
                0,
            );
            let chart = rect(
                x + side + 1.,
                area.y + 64.,
                space - 3.,
                (area.h - 80.).max(9.),
            );
            let values: Vec<_> = self
                .s
                .live
                .samples
                .iter()
                .filter_map(|v| metric.get(v))
                .collect();
            p.line(chart.x, chart.b(), chart.r(), chart.b(), 0x25ffffff, 0.9);
            let max = metric.scale(&current, &values).max(1.);
            if !values.is_empty() {
                let mut points = Vec::with_capacity(values.len());
                for (n, value) in values.iter().enumerate() {
                    let xx = chart.r() - (values.len() - 1 - n) as f32 / 59. * chart.w;
                    let yy = chart.b() - 1. - (*value / max).clamp(0., 1.) as f32 * (chart.h - 1.);
                    points.push((xx, yy));
                }
                if points.len() > 1 {
                    let mut under = points.clone();
                    under.push((chart.r(), chart.b()));
                    under.push((points[0].0, chart.b()));
                    p.polygon(&under, rgba(c, 34));
                    for pair in points.windows(2) {
                        p.line(pair[0].0, pair[0].1, pair[1].0, pair[1].1, c, 1.24);
                        p.dot(pair[0].0, pair[0].1, 0.62, c);
                    }
                }
                if let Some(&(x, y)) = points.last() {
                    p.dot(x, y, 4.5, rgba(c, 48));
                    p.dot(x, y, 2.25, c);
                }
            }
        }
    }

    fn cpu_bars(&self, area: Rect) {
        let now = self.s.live.latest();
        let cores = &now.extra.cores;
        let p = self.p;
        if cores.is_empty() {
            p.label(area, "Waiting for CPU readings", 13., 470, DIM, 1);
            return;
        }
        let bounds = area.inset(12.);
        let possible = ((bounds.w / 102.).floor() as usize).max(1);
        let cols = (2..=possible)
            .rev()
            .find(|n| cores.len() % n == 0)
            .filter(|n| *n * 2 >= possible)
            .unwrap_or(possible);
        let rows = cores.len().div_ceil(cols);
        let row_h = bounds.h / rows.max(1) as f32;
        let w = bounds.w / cols as f32;
        for (n, (index, v)) in cores.iter().enumerate() {
            let x = bounds.x + (n % cols) as f32 * w;
            let y = bounds.y + (n / cols) as f32 * row_h;
            let r = rect(x + 3., y, w - 12., row_h);
            let c = mix(LINES[0], LINES[4], *v as f32 / 100.);
            if row_h >= 15. {
                p.label(
                    rect(r.x, r.y, 23., r.h),
                    &format!("{index:02}"),
                    11.,
                    500,
                    DIM,
                    0,
                );
                p.label(r, &format!("{v:.0}%"), 11.5, 550, TEXT, 2);
            }
            let track = if row_h >= 15. {
                rect(r.x + 21., r.cy() - 3., r.w - 59., 6.)
            } else {
                rect(r.x, r.cy() - row_h * 0.28, r.w, row_h * 0.56)
            };
            p.fill(track, 2.5, 0x21ffffff);
            p.fill(
                rect(
                    track.x,
                    track.y,
                    (track.w * (*v as f32 / 100.)).max(1.),
                    track.h,
                ),
                2.5,
                c,
            );
        }
    }
    fn drive_bars(&self, area: Rect, row: usize, targets: &mut Targets) {
        let now = self.s.live.latest();
        let drives = &now.extra.drives;
        let p = self.p;
        if drives.is_empty() {
            p.label(area, "Waiting for fixed drives", 13., 470, DIM, 1);
            return;
        }
        let box_ = area.inset(13.);
        let shown = ((box_.h / 44.).floor() as usize).max(1);
        targets.max_row = drives.len().saturating_sub(shown);
        let start = row.min(targets.max_row);
        for (i, d) in drives.iter().skip(start).take(shown).enumerate() {
            let y = box_.y + i as f32 * (box_.h / shown as f32);
            let used = 1. - d.free as f64 / d.total as f64;
            p.label(
                rect(box_.x + 3., y, 60., 23.),
                &format!("{}:", d.letter),
                14.,
                600,
                INK,
                0,
            );
            p.label(
                rect(box_.x + 51., y, box_.w - 56., 23.),
                &format!("{} free of {}", bytes(d.free as f64), bytes(d.total as f64)),
                13.,
                450,
                TEXT,
                2,
            );
            p.fill(rect(box_.x + 3., y + 29., box_.w - 6., 6.), 3., 0x24ffffff);
            p.fill(
                rect(
                    box_.x + 3.,
                    y + 29.,
                    ((box_.w - 6.) * used as f32).max(2.),
                    6.,
                ),
                3.,
                if used > 0.9 {
                    SALMON
                } else {
                    LINES[(i + start + 1) % 6]
                },
            );
        }
        if targets.max_row > 0 {
            let thumb = box_.h * shown as f32 / drives.len() as f32;
            let y = box_.y + (box_.h - thumb) * start as f32 / targets.max_row as f32;
            p.fill(rect(area.r() - 5., y, 2.5, thumb), 1.25, DIM);
        }
    }
}
