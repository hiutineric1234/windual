//! Render the actual Direct2D widget over the bundled artwork. No desktop or
//! capture pixels are written. For local comparisons, set WINDUAL_GLASS_PREVIEW
//! to an output directory and run the ignored release tests with --nocapture.
use super::*;
use crate::{
    paint::rect,
    wallpaper::Picture,
    widgets::{Part, Widget},
};
use std::time::Instant;
use windows::Win32::UI::Shell::DWPOS_FILL;
use windual_glass::liquid::{Finish, Surface};
use windual_optics::Backdrop;

fn picture() -> Picture {
    Picture {
        path: PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .unwrap()
            .join("Wallpapers")
            .join("Afterglow.png"),
        position: DWPOS_FILL,
        color: 0,
    }
}

fn samples() -> State {
    let mut s = sample_state("glass");
    s.book.color_style = 1;
    s.book.glass = true;
    for (group, names) in s.book.groups.iter_mut().zip([
        ["Mail", "Calendar", "Photos", "Notes"],
        ["Arcade", "Racing", "Puzzle", "Strategy"],
        ["News", "Travel", "Library", "Music"],
        ["Terminal", "Timer", "Capture", "Editor"],
    ]) {
        for (link, name) in group.links.iter_mut().zip(names) {
            link.name = name.into();
        }
    }
    for n in 0..60 {
        let x = n as f64;
        let last = n == 59;
        s.live.samples.push_back(crate::usage::Sample {
            cpu: Some(if last {
                25.
            } else {
                17. + 6. * (x * 0.22).sin() + 4. * (x * 1.35).cos() + 3.6 * (x * 2.81).sin()
            }),
            ram: Some(if last {
                51.
            } else {
                53. + 2.6 * (x * 0.17).sin() + 0.9 * (x * 0.87).cos()
            }),
            gpu: Some(if last {
                13.
            } else {
                10. + 3. * (x * 0.46).sin() + 1.9 * (x * 1.79).cos()
            }),
            down: Some((2.3 + (x * 0.55).sin() + (x * 1.31).cos() * 0.4) * 1048576.),
            up: Some((132. + 95. * (x * 0.18).sin() + 16. * (x * 1.33).cos()) * 1024.),
            read: Some((30. + 18. * (x * 0.38).sin() + 7. * (x * 1.91).cos()) * 1048576.),
            write: Some(2. * 1048576.),
            ..Default::default()
        });
    }
    s
}

#[test]
#[ignore = "Offscreen D2D and a background WIC worker, writes only fixture data"]
fn launcher_glass() {
    let out = PathBuf::from(std::env::var_os("WINDUAL_GLASS_PREVIEW").unwrap());
    fs::create_dir_all(&out).unwrap();
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let mut s = samples();
        let mut c = Canvas::new().unwrap();
        let launcher = crate::surface::Launcher::fixture();
        for (name, page, w, h, scale) in [
            ("home", Page::Home, 1144, 762, 1.),
            ("monitor", Page::Monitor, 1430, 953, 1.25),
            ("settings", Page::Appearance, 1144, 762, 1.),
        ] {
            s.page = page;
            let start = Instant::now();
            let mut frames = 0;
            loop {
                launcher.accept(&c);
                launcher.begin(&s, w, h, scale);
                c.begin(w, h, scale * 96.).unwrap();
                let layout = crate::view::render_launcher(
                    &c,
                    &s,
                    w as f32 / scale,
                    h as f32 / scale,
                    Some(&launcher),
                );
                c.finish().unwrap();
                assert!(!layout.boxes.is_empty());
                assert!(launcher.requested() > 1);
                if launcher.requested() == launcher.loaded() {
                    break;
                }
                assert!(
                    start.elapsed().as_secs() < 8,
                    "{name}: {}/{} ready",
                    launcher.loaded(),
                    launcher.requested()
                );
                frames += 1;
                std::thread::sleep(std::time::Duration::from_millis(16));
            }
            println!(
                "{name}   {} textures ready in {:?}, {frames} frames",
                launcher.loaded(),
                start.elapsed()
            );
            c.dump(&out.join(format!("launcher-{name}.bmp"))).unwrap();
        }
        s.book.glass = false;
        launcher.begin(&s, 1144, 762, 1.);
        assert_eq!(launcher.requested(), 0);
    }
    unsafe {
        CoUninitialize();
    }
}
fn surface(w: u32, h: u32, scale: f32, state: u8) -> Surface {
    Surface {
        shape: windual_glass::Lens {
            width: w,
            height: h,
            radius: 18. * scale,
            scale,
            accent: 0x7dccff,
            secondary: 0x69e5d1,
            material: 0,
        },
        header: 36.,
        finish: Finish {
            light_tint: state & 1 != 0,
            refraction: state & 2 != 0,
            ..Finish::DEFAULT
        },
    }
}

#[test]
fn direct2d_glass_preserves_widget_targets_and_all_four_finishes() {
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let s = samples();
        let mut c = Canvas::new().unwrap();
        let pixels = picture().raster([0, 0, 560, 260]).unwrap();
        for scale in [1., 1.25, 1.5] {
            let bg = Backdrop::new(560, 260, 560 * 4, &pixels, scale).unwrap();
            let (w, h) = ((344. * scale) as u32, (128. * scale) as u32);
            let mut frames = Vec::new();
            for flags in 0..4 {
                let surf = surface(w, h, scale, flags);
                let lens = surf.lens().unwrap();
                let mut tile = vec![0; lens.byte_len()];
                lens.draw(&bg, 35, 30, &mut tile).unwrap();
                surf.grade(&mut tile, 255);
                let uploaded = c.upload(w, h, &tile).unwrap();
                c.begin(w as i32, h as i32, scale * 96.).unwrap();
                let targets = crate::view::draw_widget_surface(
                    &c,
                    &s,
                    Widget::Performance,
                    344.,
                    128.,
                    Default::default(),
                    Some(&uploaded),
                );
                c.finish().unwrap();
                assert_eq!(targets.hit(56., 10.), Part::Title);
                assert_eq!(targets.hit(40., 80.), Part::Activity);
                assert_eq!(targets.hit(335., 119.), Part::Resize);
                let result = c.pixels().to_vec();
                assert_eq!(result[3], 0);
                assert!(
                    result
                        .chunks_exact(4)
                        .filter(|p| p[0] > 220 && p[1] > 220 && p[2] > 220)
                        .count()
                        > 100
                );
                assert!(!frames.contains(&result));
                frames.push(result);
            }
        }
    }
    unsafe {
        CoUninitialize();
    }
}

/// A 1:1 crop with a narrow diagonal highlight crossing the chart, a title,
/// and a data table. A large 2x preview alone can hide aliasing at 96 DPI.
#[test]
#[ignore = "Full resolution 1440p wallpaper, synthetic data only"]
fn desktop_detail() {
    let out = PathBuf::from(std::env::var_os("WINDUAL_GLASS_PREVIEW").unwrap());
    fs::create_dir_all(&out).unwrap();
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let mut s = samples();
        s.live.apps = Some(
            ["Browser", "Studio", "Files", "Music", "Terminal"]
                .iter()
                .enumerate()
                .map(|(i, name)| crate::top_apps::AppLoad {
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
        let mut c = Canvas::new().unwrap();
        let pixels = picture().raster([0, 0, 2560, 1440]).unwrap();
        let start = Instant::now();
        let bg = Backdrop::new(2560, 1440, 2560 * 4, &pixels, 1.).unwrap();
        println!("QHD optical source prepared in {:?}", start.elapsed());
        let wallpaper = c.upload(2560, 1440, &pixels).unwrap();
        let mut panels = vec![];
        for (id, x, y, w, h) in [
            (Widget::Network, 644, 357, 285, 148),
            (Widget::Disk, 943, 357, 285, 148),
            (Widget::TopApps, 644, 519, 584, 270),
        ] {
            let surf = surface(w, h, 1., 3);
            let lens = surf.lens().unwrap();
            let mut pixels = vec![0; lens.byte_len()];
            lens.draw(&bg, x, y, &mut pixels).unwrap();
            surf.grade(&mut pixels, 255);
            let tile = c.upload(w, h, &pixels).unwrap();
            c.begin(w as i32, h as i32, 96.).unwrap();
            crate::view::draw_widget_surface(
                &c,
                &s,
                id,
                w as f32,
                h as f32,
                Default::default(),
                Some(&tile),
            );
            c.finish().unwrap();
            panels.push((
                rect(x as f32 - 600., y as f32 - 310., w as f32, h as f32),
                c.upload(w, h, c.pixels()).unwrap(),
            ));
        }
        c.begin(860, 524, 96.).unwrap();
        c.draw_upload(rect(-600., -310., 2560., 1440.), &wallpaper);
        for (r, image) in panels {
            c.draw_upload(r, &image);
        }
        c.finish().unwrap();
        c.dump(&out.join("desktop-detail.bmp")).unwrap();
    }
    unsafe {
        CoUninitialize();
    }
}

#[test]
#[ignore = "Optional visual comparison, writes only bundled artwork and fixture data"]
fn compare_afterglow() {
    let out = PathBuf::from(std::env::var_os("WINDUAL_GLASS_PREVIEW").unwrap());
    fs::create_dir_all(&out).unwrap();
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
    }
    {
        let s = samples();
        let start = Instant::now();
        let mut c = Canvas::new().unwrap();
        let pixels = picture().raster([0, 0, 1472, 670]).unwrap();
        let bg = Backdrop::new(1472, 670, 1472 * 4, &pixels, 2.).unwrap();
        println!("Prepare Afterglow + D2D {:?}", start.elapsed());
        let wallpaper = c.upload(1472, 670, &pixels).unwrap();
        for (flags, name) in ["clear", "tint", "refraction", "liquid"].iter().enumerate() {
            let surf = surface(860, 304, 2., flags as u8);
            let build = Instant::now();
            let lens = surf.lens().unwrap();
            let time = build.elapsed();
            let mut tile = vec![0; lens.byte_len()];
            let render = Instant::now();
            for x in 310..=330 {
                lens.draw(&bg, x, 179, &mut tile).unwrap();
                surf.grade(&mut tile, 255);
            }
            println!(
                "{}   lens {:?}, draw + grade {:?} average",
                name,
                time,
                render.elapsed() / 21
            );
            let upload = c.upload(860, 304, &tile).unwrap();
            c.begin(860, 304, 192.).unwrap();
            crate::view::draw_widget_surface(
                &c,
                &s,
                Widget::Performance,
                430.,
                152.,
                Default::default(),
                Some(&upload),
            );
            c.finish().unwrap();
            let panel = c.upload(860, 304, c.pixels()).unwrap();
            c.begin(1472, 670, 96.).unwrap();
            c.draw_upload(rect(0., 0., 1472., 670.), &wallpaper);
            c.draw_upload(rect(330., 179., 860., 304.), &panel);
            c.finish().unwrap();
            c.dump(&out.join(format!("performance-{name}.bmp")))
                .unwrap();
        }
    }
    unsafe {
        CoUninitialize();
    }
}
