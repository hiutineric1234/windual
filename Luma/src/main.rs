#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
mod app_feed;
#[allow(dead_code)]
#[path = "../../Capture/src/link.rs"]
mod capture_link;
mod clips;
mod displays;
mod frequent;
mod library;
mod notices;
mod paint;
mod sensors;
mod state;
mod surface;
mod suite;
mod top_apps;
mod usage;
mod view;
mod wallpaper;
mod widgets;
fn previews(path: &std::path::Path) -> Result<(), Box<dyn std::error::Error>> {
    use crate::{
        library::{installed, Key, Library},
        paint::Canvas,
        state::{Hit, Page, Panel, State},
    };
    std::fs::create_dir_all(path)?;
    let catalog = installed();
    let book = Library::new(&catalog);
    println!(
        "{} apps, {} shortcuts, {} groups",
        catalog.len(),
        book.count(),
        book.groups.len()
    );
    let mut s = State::new(book, catalog, path.join("example.json"));
    let mut c = Canvas::new()?;
    for i in 0..60 {
        let v = i as f64;
        s.live.samples.push_back(usage::Sample {
            cpu: Some(23. + (v * 0.33).sin() * 8. + (v * 1.43).cos() * 6. + (v * 0.83).sin() * 4.),
            ram: Some(61. + v * 0.1 + (v * 0.32).cos() * 3.),
            gpu: Some(39. + (v * 0.23).sin() * 18. + (v * 1.76).cos() * 9.),
            down: Some((4. + (v * 0.56).cos() * 2. + (v * 1.35).sin() * 0.7) * 1048576.),
            up: Some(23000. + v * 1080.),
            total: 33_405_018_000.,
            read: Some(9200. + v * 470.),
            write: Some(78191.),
            ..Default::default()
        });
    }
    for (name, w, h, dpi) in [
        ("home", 1144, 762, 96),
        ("compact", 930, 645, 96),
        ("large", 1674, 1140, 144),
        ("new", 1144, 762, 96),
        ("add", 1144, 762, 96),
        ("monitor", 1144, 762, 96),
        ("manage", 1144, 762, 96),
        ("search", 1144, 762, 96),
        ("appearance", 1144, 762, 96),
    ] {
        s.dismiss();
        s.page = Page::Home;
        s.clear_search();
        match name {
            "new" => {
                s.action(Hit::AddWeb);
            }
            "add" => s.panel = Panel::Add,
            "monitor" => s.page = Page::Monitor,
            "manage" => {
                s.action(Hit::Edit(Key(0, 0)));
            }
            "appearance" => s.page = Page::Appearance,
            "search" => s.fields[0] = "dis".into(),
            _ => {}
        }
        c.begin(w, h, dpi as f32)?;
        let d = dpi as f32 / 96.;
        let l = view::render(&c, &s, w as f32 / d, h as f32 / d);
        c.finish()?;
        c.dump(&path.join(format!("{name}.bmp")))?;
        println!(
            "{name}: {} targets, {:.0} scroll",
            l.boxes.len(),
            l.max_scroll
        );
    }
    Ok(())
}
mod native;
mod player;
mod shell;
mod startup;
#[cfg(test)]
mod tests;
fn main() {
    use windows::{
        core::{w, PCWSTR},
        Win32::{System::Com::*, UI::WindowsAndMessaging::*},
    };
    unsafe {
        let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
        let result =
            if cfg!(debug_assertions) && std::env::args().nth(1).as_deref() == Some("--preview") {
                previews(std::path::Path::new(&std::env::args().nth(2).unwrap()))
            } else {
                native::run()
            };
        if let Err(e) = result {
            let _ = MessageBoxW(
                None,
                PCWSTR(library::wide(&e.to_string()).as_ptr()),
                w!("Windual"),
                MB_OK | MB_ICONERROR,
            );
        }
        CoUninitialize();
    }
}
