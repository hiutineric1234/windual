use crate::{
    library::{Key, Kind, Library, Link},
    paint::Canvas,
    state::{Hit, Page, Panel, Request, State},
    view::render,
};
use std::{fs, path::PathBuf};
use windows::Win32::System::Com::*;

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
    s.action(Hit::Glass(false));
    s.action(Hit::Undo);
    assert!(s.book.get(k).unwrap().star);
    let current = load(&s);
    assert!(!current.glass && current.pinned);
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
            let desktop = draw(&s);
            assert!(desktop.boxes.iter().any(|(_, h)| *h == Hit::Pin));
            assert!(desktop.boxes.iter().any(|(_, h)| *h == Hit::Toolbar));
            assert!(desktop
                .boxes
                .iter()
                .any(|(_, h)| *h == Hit::SelectWidget(crate::widgets::Widget::Drives)));
            s.action(Hit::Go(Page::Appearance));
            let options = draw(&s);
            assert!(options.boxes.iter().any(|(_, h)| *h == Hit::Startup));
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
        s.music.connected = true;
        s.music.flags = 31;
        let mut c = Canvas::new().unwrap();
        for scale in [1., 1.5, 2.] {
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
    assert!(s.book.extra.capture.hidden);
    s.action(Hit::SelectWidget(Widget::Capture));
    s.action(Hit::AppOrder(1));
    s.action(Hit::AppRows(8));
    let reload = Library::read(&s.target, &[]).unwrap();
    assert!(!reload.extra.top.hidden && !reload.extra.frequent.hidden);
    assert!(reload.visible_widgets().contains(&Widget::Capture));
    assert!(!reload.extra.tracking && reload.extra.count() == 8 && reload.extra.sort() == 1);
    fs::remove_file(s.target).unwrap();
}

#[test]
fn example_views_use_only_fixtures() {
    use crate::{top_apps::AppLoad, widgets::Widget};
    let mut s = sample_state("example");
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
            ("windual:timer", "Hardware Bar timer"),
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
        ] {
            s.action(Hit::Go(page));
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
