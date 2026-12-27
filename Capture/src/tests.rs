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
        ("CPU", "28%", ACCENT),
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
        ui.selection(&c, 924., 470., false, false, None, 1.);
        c.finish().unwrap();
        save(&c, "selector");
        assert_eq!(ui.hit(288., 50.), Some(Action::Mode(false)));
        assert_eq!(ui.hit(416., 54.), Some(Action::Mode(true)));
        c.begin(448, 66, 96.).unwrap();
        ui.recording(&c, (738, 270), true, Phase::Ready);
        c.finish().unwrap();
        save(&c, "record");
        assert_eq!(ui.hit(335., 27.), Some(Action::Record));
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
