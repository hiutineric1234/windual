#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
mod library {
    pub fn wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain([0]).collect()
    }
}
mod appearance;
mod document;
mod editor;
#[allow(dead_code)]
mod link;
mod output;
#[allow(dead_code)]
#[path = "../../Luma/src/paint.rs"]
mod paint;
mod runtime;
mod screen;
mod sticker;
#[cfg(test)]
mod tests;
mod ui;
mod video;
fn main() {
    runtime::launch();
}
