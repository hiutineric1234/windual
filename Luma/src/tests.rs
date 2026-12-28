use crate::{
    library::{Key, Kind, Library, Link},
    paint::Canvas,
    state::{Hit, Page, Panel, Request, State},
    view::render,
};
use std::{fs, path::PathBuf};
use windows::Win32::System::Com::*;

#[path = "optics_tests.rs"]
mod optics_tests;

fn sample_state(name: &str) -> State {
    let path = std::env::temp_dir().join(format!("luma-{name}-{}.json", std::process::id()));
    let mut book = Library::empty();
    for (i, name) in ["Apps", "Games", "Web", "Tools"].iter().enumerate() {
        book.name_group(None, name, i).unwrap();
        for j in 0..4 {
            book.add(
                i,
                Link::site(&format!("{name} {j}"), &format!("example.org/{i}/{j}")).unwrap(),
            )
            .unwrap();
        }
    }
    State::new(book, Vec::new(), path)
}

#[test]
fn desktop_position_group_edits_and_undo() {
    let mut s = sample_state("desktop");
    assert!(s.book.pinned);
    s.book.position = Some([-766, -1407, 1144, 732]);
    s.action(Hit::Pin);
    let load = |s: &State| Library::read(&s.target, &[]).unwrap();
    assert!(!load(&s).pinned);
    assert_eq!(load(&s).position, s.book.position);
    s.action(Hit::Pin);
    s.action(Hit::NewGroup);
    s.fields[1] = "工作".into();
    s.action(Hit::Save);
    assert_eq!(s.page, Page::Group(4));
    s.action(Hit::Add(4));
    s.action(Hit::AddWeb);
    s.fields[1] = "匯率".into();
    s.fields[2] = "example.com/currency".into();
    s.action(Hit::Save);
    let k = Key(4, 0);
    assert_eq!(
        load(&s).get(k).unwrap().target,
        "https://example.com/currency"
    );
    s.action(Hit::Star(k));
    s.change_group(k, 0);
    assert!(load(&s).get(Key(0, 4)).unwrap().star);
    s.action(Hit::ColorStyle(3));
    s.action(Hit::Material(2));
    s.action(Hit::Glass(false));
    s.action(Hit::Undo);
    assert!(s.book.get(k).unwrap().star);
    let current = load(&s);
    assert!(!current.glass && current.pinned);
    assert_eq!((current.color_style, current.material), (3, 2));
    s.action(Hit::ColorStyle(0));
    assert!(!s.book.glass);
    s.action(Hit::ColorStyle(2));
    s.action(Hit::Material(1));
    assert!(s.book.glass);
    s.action(Hit::ColorStyle(usize::MAX));
    s.action(Hit::Material(usize::MAX));
    assert_eq!((s.book.color_style, s.book.material), (2, 1));
    assert_eq!(current.position, Some([-766, -1407, 1144, 732]));
    s.action(Hit::EditGroup(4));
    s.action(Hit::Delete);
    assert_eq!(s.panel, Panel::RemoveGroup(4));
    s.action(Hit::Dismiss);
    assert_eq!(load(&s).groups.len(), 5);
    fs::remove_file(s.target).unwrap();
}

#[test]
fn script_confirm_and_removal_only_affect_the_shortcut() {
    let mut s = sample_state("scripts");
    let script = s.target.with_extension("ps1");
    fs::write(&script, "# Empty test script").unwrap();
    s.drop_files(1, vec![script.clone(), script.clone()]);
    let key = Key(1, 4);
    assert_eq!(s.book.get(key).unwrap().kind, Kind::Script);
    assert_eq!(s.book.count(), 17);
    assert!(matches!(s.action(Hit::Open(key)), Request::None));
    assert_eq!(s.panel, Panel::Run(key));
    assert!(matches!(s.action(Hit::Dismiss), Request::None));
    s.action(Hit::Open(key));
    if let Request::Launch(link) = s.action(Hit::Save) {
        assert_eq!(PathBuf::from(&link.target), script);
    } else {
        panic!("Confirmation did not return a launch request")
    }
    s.action(Hit::Edit(key));
    s.action(Hit::Delete);
    s.action(Hit::Save);
    assert_eq!(s.book.count(), 16);
    assert!(script.exists());
    fs::remove_file(script).unwrap();
    fs::remove_file(s.target).unwrap();
}

#[test]
fn native_controls_fit_and_remain_clickable() {
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let mut s = sample_state("render");
        let mut canvas = Canvas::new().unwrap();
        for (width, height, dpi) in [
            (923, 630, 96),
            (1144, 732, 96),
            (1144, 732, 144),
            (1280, 840, 192),
        ] {
            let (w, h) = (width as f32, height as f32);
            let mut draw = |s: &State| {
                canvas
                    .begin(width * dpi / 96, height * dpi / 96, dpi as f32)
                    .unwrap();
                let layout = render(&canvas, s, w, h);
                canvas.finish().unwrap();
                for (r, hit) in &layout.boxes {
                    assert!(
                        r.x >= 0. && r.y >= 0. && r.r() <= w + 0.1 && r.b() <= h + 0.1,
                        "{hit:?} {r:?} outside {w} x {h}"
                    );
                }
                layout
            };
            s.action(Hit::Go(Page::Home));
            let l = draw(&s);
            assert_eq!(l.hit(w - 200., 38.), Some(Hit::Go(Page::Desktop)));
            assert_eq!(l.hit(w - 34., 38.), Some(Hit::Close));
            assert_eq!(l.hit(322., 37.), Some(Hit::Search));
            assert_eq!(l.hit(171., 270.), Some(Hit::NewGroup));
            assert_eq!(l.drop_at(307., 191.), Some(0));
            assert_eq!(l.drop_at(44., 361.), Some(1));
            if height >= 732 {
                assert_eq!(l.max_scroll, 0.);
            }
            s.action(Hit::Go(Page::Monitor));
            draw(&s);
            for page in [Page::TopApps, Page::Frequent] {
                s.action(Hit::Go(page));
                let layout = draw(&s);
                assert!(layout
                    .boxes
                    .iter()
                    .any(|(_, h)| *h == Hit::Go(Page::Monitor)));
                assert!(layout.boxes.iter().any(|(_, h)| *h
                    == if page == Page::TopApps {
                        Hit::AppRows(8)
                    } else {
                        Hit::TrackUsage
                    }));
            }
            s.action(Hit::Go(Page::Desktop));
            use crate::widgets::{Section, Widget};
            s.action(Hit::WidgetTab(Section::Tools));
            let tools = draw(&s);
            for id in Section::Tools.widgets(&s.book) {
                assert!(tools.boxes.iter().any(|(_, h)| *h == Hit::SelectWidget(id)));
            }
            assert!(tools
                .boxes
                .iter()
                .any(|(_, h)| *h == Hit::OpenTool(Widget::Clipboard)));
            assert!(tools
                .boxes
                .iter()
                .any(|(_, h)| *h == Hit::Go(Page::Notifications)));
            s.action(Hit::WidgetTab(Section::Hardware));
            let desktop = draw(&s);
            assert!(desktop.boxes.iter().any(|(_, h)| *h == Hit::Pin));
            assert!(desktop.boxes.iter().any(|(_, h)| *h == Hit::LockWidgets));
            assert!(desktop
                .boxes
                .iter()
                .any(|(_, h)| *h == Hit::SelectWidget(crate::widgets::Widget::Drives)));
            s.action(Hit::Go(Page::Appearance));
            let options = draw(&s);
            assert!(options.boxes.iter().any(|(_, h)| *h == Hit::Startup));
            assert!(options.boxes.iter().any(|(_, h)| *h == Hit::Toolbar));
            assert!(options.boxes.iter().any(|(_, h)| *h == Hit::Exit));
            for action in (0..6)
                .map(Hit::ColorStyle)
                .chain((0..3).map(Hit::Material))
                .chain([Hit::Glass(false), Hit::Colors])
            {
                let (r, _) = options.boxes.iter().find(|(_, h)| *h == action).unwrap();
                assert_eq!(options.hit(r.cx(), r.cy()), Some(action));
            }
            s.action(Hit::Add(0));
            s.action(Hit::AddWeb);
            let modal = draw(&s);
            assert!(
                modal.fields[0].is_none() && modal.fields[1].is_some() && modal.fields[2].is_some()
            );
            assert!(!modal.boxes.iter().any(|(_, h)| matches!(h, Hit::Open(_))));
            s.dismiss();
            s.fields[0] = "games 2".into();
            let matches = draw(&s);
            assert_eq!(matches.results, vec![Hit::Open(Key(1, 2))]);
        }
    }
    unsafe {
        CoUninitialize();
    }
}

#[test]
fn each_widget_has_independent_targets_and_respects_lock() {
    use crate::widgets::{Interaction, Part, Widget};
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let mut s = sample_state("widget-targets");
        s.frequency.sample_ranking();
        s.book.extra.tracking = true;
        s.music.connected = true;
        s.music.flags = 31;
        let mut c = Canvas::new().unwrap();
        for scale in [0.76, 0.92, 1., 1.5, 2.] {
            for id in s.book.widgets().collect::<Vec<_>>() {
                let (minw, minh) = id.minimum();
                for (w, h) in [(minw, minh), (minw * 2, 259)] {
                    let draw = |s: &State, c: &mut Canvas| {
                        c.begin(
                            (w as f32 * scale) as i32,
                            (h as f32 * scale) as i32,
                            96. * scale,
                        )
                        .unwrap();
                        let l = crate::view::draw_widget(
                            c,
                            s,
                            id,
                            w as f32,
                            h as f32,
                            Interaction {
                                hover: Some(Part::Title),
                                ..Default::default()
                            },
                        );
                        c.finish().unwrap();
                        l
                    };
                    s.book.layout_locked = false;
                    let l = draw(&s, &mut c);
                    assert_eq!(l.hit(0.5 * w as f32, 15.), Part::Title);
                    assert_eq!(l.hit(w as f32 - 15., 15.), Part::Manage);
                    assert_eq!(l.hit(w as f32 - 9., h as f32 - 9.), Part::Resize);
                    if let Widget::Group(g) = id {
                        assert_eq!(l.hit(15., 15.), Part::Add);
                        assert!(l.boxes.iter().any(|(_, p)| *p == Part::Shortcut(Key(g, 0))));
                    } else if id == Widget::Clipboard {
                        assert!(l
                            .boxes
                            .iter()
                            .any(|(_, p)| *p == Part::Clip(crate::clips::Action::Start)));
                        assert!(!l.boxes.iter().any(|(_, p)| *p == Part::Activity));
                    } else if id == Widget::Notifications {
                        assert!(l.boxes.iter().any(|(_, p)| *p == Part::NoticeApps));
                    } else if id == Widget::Capture {
                        let y = (h as f32 + crate::widgets::BAR) / 2.;
                        assert_eq!(l.hit(w as f32 * 0.25, y), Part::Screenshot);
                        assert_eq!(l.hit(w as f32 * 0.5, y), Part::RecordGif);
                        assert_eq!(l.hit(w as f32 * 0.8, y), Part::RecordVideo);
                        assert!(!l.boxes.iter().any(|(_, p)| *p == Part::Activity));
                    } else if id == Widget::Music {
                        for cmd in 1..=4 {
                            assert!(l.boxes.iter().any(|(_, p)| *p == Part::Media(cmd)));
                        }
                    } else if id == Widget::Frequent {
                        let rows: Vec<_> = l
                            .boxes
                            .iter()
                            .filter_map(|(r, p)| {
                                if let Part::Frequent(key) = p {
                                    assert_eq!(l.hit(r.x + 5., r.cy()), *p);
                                    assert_eq!(l.hit(r.r() - 5., r.cy()), *p);
                                    Some(*key)
                                } else {
                                    None
                                }
                            })
                            .collect();
                        assert_eq!(rows.len(), 5);
                        let first = crate::frequent::identity("notepad");
                        assert_eq!(rows[0], first);
                        s.frequency.by_time = true;
                        assert!(
                            matches!(s.action(Hit::SwitchApp(first)), Request::QuickOpen(n) if n=="notepad")
                        );
                        s.frequency.by_time = false;
                        s.session_locked = true;
                        assert!(matches!(s.action(Hit::SwitchApp(first)), Request::None));
                        s.session_locked = false;
                        s.book.layout_locked = true;
                        assert!(draw(&s, &mut c)
                            .boxes
                            .iter()
                            .any(|(_, p)| *p == Part::Frequent(first)));
                    } else {
                        assert!(l.boxes.iter().any(|(_, p)| *p == Part::Activity));
                    }
                    s.book.layout_locked = true;
                    assert!(!draw(&s, &mut c)
                        .boxes
                        .iter()
                        .any(|(_, p)| *p == Part::Resize));
                }
            }
        }
    }
    unsafe {
        CoUninitialize();
    }
}

#[test]
fn desktop_selections_and_lock_survive_restart() {
    use crate::widgets::Widget;
    let mut s = sample_state("widget-settings");
    let count = s.book.count();
    s.action(Hit::LockWidgets);
    s.action(Hit::SelectWidget(Widget::Cores));
    s.action(Hit::SelectWidget(Widget::Group(1)));
    s.action(Hit::SelectWidget(Widget::Drives));
    let b = Library::read(&s.target, &[]).unwrap();
    let active = b.visible_widgets();
    assert!(b.layout_locked && active.contains(&Widget::Cores) && active.contains(&Widget::Drives));
    assert!(!active.contains(&Widget::Group(1)));
    assert_eq!(b.count(), count);
    s.action(Hit::Pin);
    assert!(s.book.visible_widgets().is_empty());
    s.action(Hit::Pin);
    assert_eq!(active, s.book.visible_widgets());
    s.action(Hit::SelectWidget(Widget::TopApps));
    s.action(Hit::SelectWidget(Widget::Frequent));
    assert!(s.book.extra.capture.hidden && s.book.extra.clipboard.hidden);
    s.action(Hit::SelectWidget(Widget::Clipboard));
    s.action(Hit::SelectWidget(Widget::Capture));
    s.action(Hit::AppOrder(1));
    s.action(Hit::AppRows(8));
    let reload = Library::read(&s.target, &[]).unwrap();
    assert!(!reload.extra.top.hidden && !reload.extra.frequent.hidden);
    assert!(reload.visible_widgets().contains(&Widget::Capture));
    assert!(reload.visible_widgets().contains(&Widget::Clipboard));
    assert!(!reload.extra.tracking && reload.extra.count() == 8 && reload.extra.sort() == 1);
    fs::remove_file(s.target).unwrap();
}

#[test]
fn example_views_use_only_fixtures() {
    use crate::{top_apps::AppLoad, widgets::Widget};
    let mut s = sample_state("example");
    s.frequency.sample_ranking();
    s.book.extra.tracking = true;
    s.music.connected = true;
    s.music.flags = 31;
    s.music.title = "Midnight Drive".into();
    s.music.artist = "Studio session".into();
    s.music.source = "Local files".into();
    s.music.duration = 216.;
    s.music.at = 81.;
    s.live.apps = Some(
        ["Browser", "Studio", "Files", "Music", "Terminal"]
            .iter()
            .enumerate()
            .map(|(i, name)| AppLoad {
                name: name.to_string(),
                count: 5 - i,
                values: [
                    Some([23.5, 12.4, 8.3, 6.5, 1.5][i]),
                    Some((890. - 106. * i as f64) * 1048576.),
                    Some(13. - i as f64 * 2.5),
                ],
            })
            .collect(),
    );
    for n in 0..60 {
        let v = n as f64;
        let mut sample = crate::usage::Sample {
            cpu: Some(27. + 9. * (v * 0.35).cos() + 6. * (v * 1.81).sin()),
            ram: Some(48. + 3. * (v * 0.17).cos() + 0.1 * v),
            gpu: Some(17. + 12. * (v * 0.29).cos() + 3. * (v * 2.3).sin()),
            total: 34359738368.,
            down: Some(1200000. + 999999. * (0.27 * v).sin()),
            up: Some(19000. + 2800. * (0.45 * v).cos()),
            read: Some(18000000. + 5500000. * (0.5 * v).cos()),
            write: Some(3700000. + 1550000. * (0.33 * v).sin()),
            ..Default::default()
        };
        sample.extra.temperature = Some(43. + 3. * (0.2 * v).cos());
        sample.extra.fan = Some(1140. + 40. * (0.25 * v).cos());
        sample.extra.clock = Some(1490. + 510. * (0.9 * v).cos());
        sample.extra.dedicated = Some(3100000000. + 25300000. * v);
        sample.extra.capacity = Some(17179869184.);
        s.live.samples.push_back(sample);
    }
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let folder = std::env::var_os("LUMA_SAMPLE_RENDER").map(PathBuf::from);
        let mut c = Canvas::new().unwrap();
        s.notices.push(
            &s.book.extra.sources,
            crate::notices::CAPTURE,
            "Screenshot ready",
        );
        s.notices.push(
            &s.book.extra.sources,
            crate::notices::TIMER,
            "Countdown finished",
        );
        for (name, id, w, h) in [
            ("music", Widget::Music, 584, 166),
            ("notices", Widget::Notifications, 412, 270),
            ("capture", Widget::Capture, 616, 90),
            ("capture-small", Widget::Capture, 310, 86),
            ("top", Widget::TopApps, 584, 292),
            ("frequent", Widget::Frequent, 584, 270),
            ("frequent-small", Widget::Frequent, 370, 232),
            ("performance", Widget::Performance, 584, 148),
            ("graphics", Widget::Graphics, 584, 148),
            ("network", Widget::Network, 285, 148),
            ("disk", Widget::Disk, 285, 148),
        ] {
            c.begin(w, h, 96.).unwrap();
            crate::view::draw_widget(&c, &s, id, w as f32, h as f32, Default::default());
            c.finish().unwrap();
            if let Some(path) = folder.as_ref() {
                c.dump(&path.join(format!("{name}.bmp"))).unwrap();
            }
        }
        // Only mocked data and the synthetic performance chart above are used
        // for documentation. No capture or notification access is requested.
        c.begin(855, 444, 288.).unwrap();
        crate::view::draw_widget(&c, &s, Widget::Disk, 285., 148., Default::default());
        c.finish().unwrap();
        let chart = c.pixels().to_vec();
        {
            use crate::clips::{Action, Content, Row, Tab};
            use crate::widgets::{Interaction, Part};
            s.clips.ready = true;
            s.clips.enabled = true;
            s.clips.pictures = true;
            let mut thumb = Vec::new();
            for y in 0..66 {
                for x in 0..128 {
                    let i = (y * 444 / 66 * 855 + x * 855 / 128) * 4;
                    thumb.extend_from_slice(&chart[i..i + 4]);
                }
            }
            s.clips.rows = vec![
                Row {
                    id: 21,
                    minute: 14 * 60 + 32,
                    content: Content::Text("Compare the two monitor layouts".into()),
                },
                Row {
                    id: 20,
                    minute: 14 * 60 + 30,
                    content: Content::Image {
                        width: 1140,
                        height: 592,
                        tw: 128,
                        th: 66,
                        pixels: thumb,
                    },
                },
                Row {
                    id: 19,
                    minute: 14 * 60 + 27,
                    content: Content::Hidden,
                },
                Row {
                    id: 18,
                    minute: 14 * 60 + 25,
                    content: Content::Text("https://example.org/design".into()),
                },
                Row {
                    id: 17,
                    minute: 14 * 60 + 22,
                    content: Content::Text("週五下午三點開會".into()),
                },
                Row {
                    id: 16,
                    minute: 14 * 60 + 16,
                    content: Content::Text("Finish the presentation slides".into()),
                },
                Row {
                    id: 15,
                    minute: 14 * 60 + 12,
                    content: Content::Text("Support both displays at full resolution".into()),
                },
                Row {
                    id: 14,
                    minute: 14 * 60 + 4,
                    content: Content::Text(
                        "Recheck the display scaling after reconnecting the second monitor".into(),
                    ),
                },
            ];
            for scale in [1., 1.25, 1.5, 2.] {
                for (w, h) in [(440, 542), (346, 222), (432, 354)] {
                    for variant in [
                        "history", "settings", "pictures", "disabled", "empty", "confirm",
                        "copied", "paused",
                    ] {
                        s.clips.pause_until = (variant == "paused").then(|| {
                            std::time::Instant::now() + std::time::Duration::from_secs(566)
                        });
                        s.clips.enabled = variant != "disabled";
                        s.clips.settings = variant == "settings";
                        s.clips.tab = if variant == "pictures" {
                            Tab::Pictures
                        } else {
                            Tab::All
                        };
                        s.clips.confirm = (variant == "confirm").then_some(Action::Clear);
                        s.clips.copied = if variant == "copied" { 21 } else { 0 };
                        let original =
                            (variant == "empty").then(|| std::mem::take(&mut s.clips.rows));
                        c.begin(
                            (w as f32 * scale).round() as i32,
                            (h as f32 * scale).round() as i32,
                            96. * scale,
                        )
                        .unwrap();
                        let targets = crate::view::draw_widget(
                            &c,
                            &s,
                            Widget::Clipboard,
                            w as f32,
                            h as f32,
                            Interaction::default(),
                        );
                        c.finish().unwrap();
                        let has = |a| targets.boxes.iter().any(|(_, p)| *p == Part::Clip(a));
                        for (rect, part) in &targets.boxes {
                            if matches!(part, Part::Clip(_)) {
                                assert_eq!(targets.hit(rect.cx(), rect.cy()), *part);
                                assert!(
                                    rect.x >= 0.
                                        && rect.y >= crate::widgets::BAR
                                        && rect.b() <= h as f32
                                        && rect.r() <= w as f32
                                );
                            }
                        }
                        match variant {
                            "settings" => assert!(
                                has(Action::Mask) && has(Action::Pictures) && has(Action::Off)
                            ),
                            "pictures" => assert!(has(Action::Copy(20)) && !has(Action::Copy(21))),
                            "disabled" => assert!(
                                has(Action::Enable(true))
                                    && has(Action::Enable(false))
                                    && !has(Action::Copy(21))
                            ),
                            "paused" => assert!(
                                has(Action::Resume)
                                    && has(Action::Pause)
                                    && !has(Action::Copy(21))
                                    && !has(Action::Settings)
                                    && !has(Action::Clear)
                            ),
                            "empty" => assert!(
                                !has(Action::Clear) && has(Action::Settings) && has(Action::Pause)
                            ),
                            _ => assert!(
                                has(Action::Copy(21))
                                    && has(Action::Forget(21))
                                    && has(Action::Clear)
                                    && has(Action::Pause)
                                    && targets.max_row > 0
                            ),
                        }
                        if scale == 1. {
                            if let Some(dir) = folder.as_ref() {
                                c.dump(&dir.join(format!("clipboard-{variant}-{w}-{h}.bmp")))
                                    .unwrap();
                            }
                        }
                        s.clips.pause_until = None;
                        if let Some(rows) = original {
                            s.clips.rows = rows;
                        }
                    }
                }
            }
            s.clips = Default::default();
        }

        s.preview = Some(crate::capture_link::Preview {
            id: 1,
            width: 1140,
            height: 592,
            tw: 855,
            th: 444,
            pixels: chart,
            ..Default::default()
        });
        for (width, height) in [(616, 344), (310, 86), (380, 326), (616, 90)] {
            c.begin(width, height, 96.).unwrap();
            let t = crate::view::draw_widget(
                &c,
                &s,
                Widget::Capture,
                width as f32,
                height as f32,
                Default::default(),
            );
            c.finish().unwrap();
            for op in [
                crate::capture_link::Command::Copy,
                crate::capture_link::Command::Edit,
                crate::capture_link::Command::Redact,
                crate::capture_link::Command::Save,
                crate::capture_link::Command::Dismiss,
            ] {
                assert!(t
                    .boxes
                    .iter()
                    .any(|(r, p)| *p == crate::widgets::Part::Photo(op)
                        && t.hit(r.cx(), r.cy()) == *p));
            }
            if let Some(path) = folder.as_ref() {
                c.dump(&path.join(format!("captured-{width}-{height}.bmp")))
                    .unwrap();
            }
        }
        for (name, kind, command) in [
            (
                "movie",
                crate::capture_link::Kind::Movie,
                crate::capture_link::Command::Folder,
            ),
            (
                "cached",
                crate::capture_link::Kind::CachedMovie,
                crate::capture_link::Command::Save,
            ),
        ] {
            if let Some(preview) = s.preview.as_mut() {
                preview.kind = kind;
                preview.duration = 64000;
            }
            for (width, height) in [(616, 344), (310, 86), (380, 326)] {
                c.begin(width, height, 96.).unwrap();
                let t = crate::view::draw_widget(
                    &c,
                    &s,
                    Widget::Capture,
                    width as f32,
                    height as f32,
                    Default::default(),
                );
                c.finish().unwrap();
                use crate::capture_link::Command;
                for op in [Command::Play, Command::Copy, command, Command::Dismiss] {
                    assert!(t
                        .boxes
                        .iter()
                        .any(|(r, p)| *p == crate::widgets::Part::Photo(op)
                            && t.hit(r.cx(), r.cy()) == *p));
                }
                assert!(t
                    .boxes
                    .iter()
                    .any(|(r, p)| *p == crate::widgets::Part::RecordVideo
                        && t.hit(r.cx(), r.cy()) == *p));
                if let Some(path) = folder.as_ref() {
                    c.dump(&path.join(format!("{name}-{width}-{height}.bmp")))
                        .unwrap();
                }
            }
        }
        s.preview = None;
        s.page = Page::Notifications;
        s.notices.windows = true;
        for (id, name) in [
            ("windual:capture", "Windual Capture"),
            ("windual:timer", "Windual timer"),
            ("browser", "Browser"),
            ("studio", "Studio"),
            ("mail", "Mail"),
            ("chat", "Chat"),
            ("design", "Design"),
            ("files", "Files"),
        ] {
            s.notices.sources.push(crate::notices::Source {
                id: id.into(),
                name: name.into(),
            });
        }
        s.book.extra.sources.toggle(s.notices.sources[4].clone());
        c.begin(923, 630, 96.).unwrap();
        let layout = render(&c, &s, 923., 630.);
        c.finish().unwrap();
        assert!(layout.boxes.iter().any(|(_, h)| *h == Hit::ToggleSource(4)));
        if let Some(path) = folder.as_ref() {
            c.dump(&path.join("notifications.bmp")).unwrap();
        }
        for (page, name) in [
            (Page::TopApps, "ranking"),
            (Page::Frequent, "visits"),
            (Page::Monitor, "overview"),
            (Page::Desktop, "options"),
            (Page::Desktop, "hardware"),
            (Page::Appearance, "settings"),
        ] {
            s.action(Hit::Go(page));
            if name == "hardware" {
                s.action(Hit::WidgetTab(crate::widgets::Section::Hardware));
            }
            if name == "settings" {
                s.startup = true;
            }
            c.begin(923, 630, 96.).unwrap();
            render(&c, &s, 923., 630.);
            c.finish().unwrap();
            if let Some(path) = folder.as_ref() {
                c.dump(&path.join(format!("{name}.bmp"))).unwrap();
            }
        }
    }
    unsafe {
        CoUninitialize();
    }
}
