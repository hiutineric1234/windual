use crate::{document::*, editor::Editor, paint::*, screen::Image, ui::*};
use windows::Win32::System::Com::*;

fn sample(p: &mut Canvas) -> Image {
    p.begin(924, 470, 96.).unwrap();
    let full = rect(0., 0., 924., 470.);
    p.gradient(full, 0., 0xff221d3a, 0xff131326);
    p.glow(760., 30., 460., 293., 0x5a7049dc);
    p.label(
        rect(32., 23., 550., 48.),
        "System activity",
        28.,
        640,
        INK,
        0,
    );
    p.label(
        rect(590., 25., 298., 44.),
        "Last 60 seconds",
        16.,
        470,
        MUTED,
        2,
    );
    for (j, (text, reading, color)) in [
        ("CPU", "28%", crate::appearance::current().accent),
        ("Memory", "62%", MINT),
        ("GPU", "14%", 0xffffba85),
    ]
    .iter()
    .enumerate()
    {
        let x = 32. + j as f32 * 292.;
        let panel = rect(x, 95., 274., 336.);
        p.fill(panel, 19., 0x1cffffff);
        p.stroke(panel, 19., RIM, 1.);
        p.dot(x + 24., 128., 4., *color);
        p.label(rect(x + 38., 107., 181., 42.), text, 17., 540, MUTED, 0);
        p.label(rect(x + 17., 148., 215., 73.), reading, 40., 630, INK, 0);
        for i in 0..5 {
            p.line(
                x + 20.,
                244. + i as f32 * 36.,
                x + 254.,
                244. + i as f32 * 36.,
                0x14ffffff,
                1.,
            );
        }
        let f = |i: usize| {
            329. - (i as f32 * 0.268 + j as f32).sin() * 31.
                - (i as f32 * 0.73).cos() * 17.
                - j as f32 * 12.
        };
        for i in 0..58 {
            p.line(
                x + 21. + 4. * i as f32,
                f(i),
                x + 25. + 4. * i as f32,
                f(i + 1),
                *color,
                2.4,
            );
        }
    }
    p.finish().unwrap();
    Image {
        w: 924,
        h: 470,
        pixels: p.pixels().to_vec(),
    }
}
#[test]
fn redaction_editor_limits_output_until_the_selection_is_finished() {
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    let mut c = Canvas::new().unwrap();
    c.begin(652, 316, 96.).unwrap();
    c.gradient(rect(0., 0., 652., 316.), 0., 0xffeff3fa, 0xfff7faff);
    c.label(
        rect(34., 19., 560., 45.),
        "Support request",
        26.,
        675,
        0xff192442,
        0,
    );
    c.label(
        rect(34., 60., 566., 24.),
        "Display setup   /   Case WD-0214",
        15.,
        510,
        0xff626984,
        0,
    );
    for (i, (key, value)) in [
        ("Contact", "sample@example.org"),
        ("Device", "Desktop PC"),
        ("Display", "3840 × 2160   ·   150%"),
        ("Reference", "WD-31415926"),
    ]
    .into_iter()
    .enumerate()
    {
        let y = 101. + i as f32 * 48.;
        c.line(34., y, 618., y, 0xffd4dcec, 1.);
        c.label(rect(35., y, 170., 48.), key, 16., 520, 0xff56647e, 0);
        c.label(rect(228., y, 352., 48.), value, 17., 605, 0xff26324b, 0);
    }
    c.finish().unwrap();
    let demo = Image {
        w: 652,
        h: 316,
        pixels: c.pixels().to_vec(),
    };
    let mut e = Editor::new(Document::still(73, demo)).unwrap();
    e.key_action(Action::Tool(Tool::Redact));
    assert!(e.export_guard().is_some());
    for (w, h, dpi) in [(844, 472, 1.), (940, 590, 1.5), (1000, 560, 1.)] {
        e.set_display_scale(dpi);
        c.begin((w as f32 * dpi) as i32, (h as f32 * dpi) as i32, 96. * dpi)
            .unwrap();
        e.draw(&c, w as f32, h as f32).unwrap();
        c.finish().unwrap();
        for (r, a) in &e.ui.hits {
            assert_eq!(e.ui.hit(r.cx(), r.cy()), Some(*a));
            assert!(r.x >= 0. && r.r() <= w as f32 && r.b() <= h as f32);
        }
        for pad in [0, 4, 8] {
            assert!(e.ui.hits.iter().any(|(_, a)| *a == Action::Padding(pad)));
        }
        assert!(!e
            .ui
            .hits
            .iter()
            .any(|(_, a)| matches!(a, Action::Color(_) | Action::Weight)));
    }
    let v = e.image;
    e.down((v.x + 30.2, v.y + 12.4), false);
    e.up((v.x + 30.2, v.y + 12.4));
    assert!(e.export_guard().is_some() && e.doc.redactions() == 0);
    for (i, (x, y)) in [(428., 125.), (373., 269.)].into_iter().enumerate() {
        e.down((v.x + x, v.y + y + 10.), false);
        let finish = (v.x + 228., v.y + y - 10.);
        e.moving(finish);
        assert!(e.export_guard().is_some());
        e.up(finish);
        assert!(e.export_guard().is_none());
        assert_eq!(e.doc.redactions(), i + 1);
    }
    let flat = e.doc.rendered(0).unwrap();
    for (x, y) in [(224, 111), (431, 138), (228, 269)] {
        let i = (y * 652 + x) * 4;
        assert_eq!(&flat.pixels[i..i + 4], &[26, 18, 18, 255]);
    }
    for (w, h) in [(844, 472), (1000, 560)] {
        c.begin(w, h, 96.).unwrap();
        e.draw(&c, w as f32, h as f32).unwrap();
        c.finish().unwrap();
        if let Some(dir) = std::env::var_os("CAPTURE_SAMPLE_RENDER") {
            c.dump(&std::path::PathBuf::from(dir).join(format!("redact-{w}.bmp")))
                .unwrap();
        }
    }
    e.key_action(Action::Padding(8));
    e.key_action(Action::Undo);
    assert_eq!(e.doc.redactions(), 1);
    e.key_action(Action::Undo);
    assert!(e.export_guard().is_some());
    e.key_action(Action::Redo);
    e.key_action(Action::Redo);
    assert_eq!(e.doc.redactions(), 2);
    assert!(flat.pixels == e.doc.rendered(0).unwrap().pixels);
    drop(c);
    unsafe {
        CoUninitialize();
    }
}
#[test]
fn editor_and_capture_strip_use_only_fixtures() {
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let mut c = Canvas::new().unwrap();
        let folder = std::env::var_os("CAPTURE_SAMPLE_RENDER").map(std::path::PathBuf::from);
        let save = |c: &Canvas, name: &str| {
            if let Some(path) = folder.as_ref() {
                c.dump(&path.join(format!("{name}.bmp"))).unwrap();
            }
        };
        let img = sample(&mut c);
        let mut editor = Editor::new(Document::still(23, img.clone())).unwrap();
        let unchanged = editor.doc.rendered(0).unwrap();
        for (i, finish) in [(1, Some(1)), (2, Some(2)), (4, None), (3, Some(0))] {
            crate::appearance::fixture(i, finish);
            c.begin(914, 572, 96.).unwrap();
            editor.draw(&c, 914., 572.).unwrap();
            c.finish().unwrap();
            assert!(editor.doc.rendered(0).unwrap().pixels == unchanged.pixels);
        }
        crate::appearance::fixture(1, Some(0));
        for (w, h) in [(1080, 720), (844, 472), (1600, 815)] {
            c.begin(w, h, 96.).unwrap();
            editor.draw(&c, w as f32, h as f32).unwrap();
            c.finish().unwrap();
            for (r, a) in &editor.ui.hits {
                assert!(r.x >= 0. && r.r() <= w as f32 && r.b() <= h as f32);
                assert_eq!(editor.ui.hit(r.cx(), r.cy()), Some(*a));
            }
            save(&c, &format!("editor-{w}"));
        }
        editor.key_action(Action::Actual);
        for dpi in [1.0, 1.25, 1.5, 2.0, 1.0] {
            editor.set_display_scale(dpi);
            c.begin((1080. * dpi) as i32, (721. * dpi) as i32, dpi * 96.)
                .unwrap();
            editor.draw(&c, 1080., 721.).unwrap();
            c.finish().unwrap();
            assert!((editor.image.w * dpi - img.w as f32).abs() < 0.001);
            assert!((editor.image.h * dpi - img.h as f32).abs() < 0.001);
            let ox = editor.image.x * dpi;
            let oy = editor.image.y * dpi;
            assert!((ox - ox.round()).abs() < 0.001 && (oy - oy.round()).abs() < 0.001);
            let row = (1080. * dpi) as usize * 4;
            let top = oy.round() as usize * row + ox.round() as usize * 4;
            let pix = c.pixels();
            for y in [0, 32, 256, 469] {
                let k = top + y * row;
                let start = y * img.w as usize * 4;
                assert_eq!(
                    &pix[k..k + img.w as usize * 4],
                    &img.pixels[start..start + img.w as usize * 4],
                    "source row changed at {dpi}"
                );
            }
        }
        let r = editor.image;
        editor.down((r.x + 5., r.y + 5.), false);
        editor.up((r.x + 80., r.y + 50.));
        assert_eq!(editor.doc.cursor, 1);
        editor.key_action(Action::Undo);
        assert_eq!(editor.doc.cursor, 0);
        editor.key_action(Action::Redo);
        assert_eq!(editor.doc.cursor, 1);
        editor.key_action(Action::Tool(Tool::Text));
        editor.down((r.cx(), r.cy()), false);
        editor.commit_text("測試".into());
        assert_eq!(editor.doc.cursor, 2);
        editor.key_action(Action::Fit);
        let mut ui = Ui::default();
        c.begin(924, 470, 96.).unwrap();
        c.image(rect(0., 0., 924., 470.), img.w, img.h, &img.pixels);
        let mut setup = Setup::new(Mode::Video);
        ui.selection(&c, 924., 470., false, setup, None, 1., &img);
        c.finish().unwrap();
        save(&c, "selector");
        assert_eq!(ui.hit(240., 50.), Some(Action::Mode(Mode::Video)));
        assert_eq!(ui.hit(360., 50.), Some(Action::Mode(Mode::Screenshot)));
        assert_eq!(ui.hit(500., 54.), Some(Action::Mode(Mode::Gif)));
        assert_eq!(ui.hit(634., 54.), Some(Action::Full));
        assert_eq!(
            ui.hit(273., 90.),
            Some(Action::Size(crate::video::Quality::Original))
        );
        for mode in [Mode::Video, Mode::Gif, Mode::Screenshot] {
            setup.adjust(Action::Mode(mode));
            if mode == Mode::Gif {
                setup.adjust(Action::GifQuality(GifPreset::Sticker));
            }
            c.begin(924, 470, 96.).unwrap();
            c.image(rect(0., 0., 924., 470.), img.w, img.h, &img.pixels);
            ui.selection(&c, 924., 470., false, setup, None, 1., &img);
            c.finish().unwrap();
            if mode == Mode::Gif {
                save(&c, "sticker-selector");
                assert_eq!(
                    ui.hit(666., 98.),
                    Some(Action::GifQuality(GifPreset::Sticker))
                );
            }
            for (rect, a) in &ui.hits {
                assert_eq!(ui.hit(rect.cx(), rect.cy()), Some(*a));
            }
            if mode == Mode::Screenshot {
                continue;
            }
            for phase in [
                Phase::Ready,
                Phase::Armed(1),
                Phase::Live(3750),
                Phase::Finishing,
            ] {
                let (w, h) = setup.size(phase);
                c.begin(w, h, 96.).unwrap();
                ui.recording(
                    &c,
                    crate::screen::Area::new(-400, -300, 1920, 1080),
                    setup,
                    phase,
                );
                c.finish().unwrap();
                for (rect, a) in &ui.hits {
                    assert!(rect.r() <= w as f32 && rect.b() <= h as f32);
                    assert_eq!(ui.hit(rect.cx(), rect.cy()), Some(*a));
                }
                match phase {
                    Phase::Ready => {
                        save(
                            &c,
                            if mode == Mode::Video {
                                "mp4-ready"
                            } else {
                                "sticker-ready"
                            },
                        );
                        assert_eq!(ui.hit(505., 30.), Some(Action::Record));
                        if mode == Mode::Video {
                            for (x, sound) in [
                                (100., crate::video::Sound::Silent),
                                (208., crate::video::Sound::System),
                                (366., crate::video::Sound::Mic),
                                (531., crate::video::Sound::Both),
                            ] {
                                assert_eq!(ui.hit(x, 133.), Some(Action::Sound(sound)));
                            }
                        }
                    }
                    Phase::Live(_) => {
                        save(
                            &c,
                            if mode == Mode::Video {
                                "mp4-live"
                            } else {
                                "record"
                            },
                        );
                        assert_eq!(ui.hit(363., 27.), Some(Action::Stop));
                    }
                    _ => {}
                }
            }
        }
        let mut video = crate::video::Clip::fixture(
            crate::video::Options::default().format(crate::screen::Area::new(0, 0, 1920, 1080)),
        );
        let temp = video.path().to_owned();
        for saved in [false, true] {
            if saved {
                video.saved_as(std::path::PathBuf::from("Windual sample.mp4"));
                assert!(!temp.exists());
            }
            c.begin(940, 604, 96.).unwrap();
            editor.draw_movie(&c, 940., 604., &video).unwrap();
            c.finish().unwrap();
            save(&c, if saved { "mp4-saved" } else { "mp4-preview" });
            assert_eq!(editor.ui.hit(380., 289.), Some(Action::Play));
            assert_eq!(editor.ui.hit(820., 560.), Some(Action::Save));
            assert_eq!(editor.ui.hit(680., 560.), Some(Action::Copy));
            assert_eq!(
                editor.ui.hits.iter().any(|(_, a)| *a == Action::Folder),
                saved
            );
        }
        let _ = std::fs::remove_dir(temp.parent().unwrap());
        let mut clip = Editor::new(
            Document::clip(
                27,
                (0..4)
                    .map(|i| encode_frame(&fixture(320, 160, i * 20)))
                    .collect(),
            )
            .unwrap(),
        )
        .unwrap();
        c.begin(936, 560, 96.).unwrap();
        clip.draw(&c, 936., 560.).unwrap();
        c.finish().unwrap();
        save(&c, "timeline");
        clip.down((clip.timeline.x, clip.timeline.cy()), false);
        clip.up((clip.timeline.x + clip.timeline.w / 3., clip.timeline.cy()));
        assert_eq!(clip.doc.first, 1);
    }
    unsafe {
        CoUninitialize();
    }
}
