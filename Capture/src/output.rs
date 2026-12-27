//! Encode before touching the clipboard. Copying a still supplies native DIB
//! and PNG. A copied GIF also has a file representation for chat attachments.
use crate::{document::Document, library::wide, screen::Image};
use std::{
    ffi::OsString,
    io::Write,
    mem::size_of,
    os::windows::ffi::{OsStrExt, OsStringExt},
    path::{Path, PathBuf},
    time::Duration,
};
use windows::{
    core::{w, PCWSTR, PWSTR},
    Win32::{
        Foundation::{GlobalFree, HANDLE, HGLOBAL, HWND},
        System::{
            DataExchange::*,
            Memory::*,
            Ole::{CF_DIB, CF_HDROP},
            SystemInformation::GetLocalTime,
        },
        UI::Controls::Dialogs::*,
    },
};

pub fn png(src: &Image) -> Result<Vec<u8>, String> {
    let mut out = vec![];
    {
        let mut enc = png::Encoder::new(&mut out, src.w, src.h);
        enc.set_color(png::ColorType::Rgb);
        enc.set_depth(png::BitDepth::Eight);
        enc.set_compression(png::Compression::Fast);
        let mut dst = enc.write_header().map_err(|e| e.to_string())?;
        let mut raw = Vec::with_capacity(src.pixels.len() / 4 * 3);
        for pix in src.pixels.chunks_exact(4) {
            raw.extend_from_slice(&[pix[2], pix[1], pix[0]]);
        }
        dst.write_image_data(&raw).map_err(|e| e.to_string())?;
        dst.finish().map_err(|e| e.to_string())?;
    }
    Ok(out)
}
fn dib(src: &Image) -> Vec<u8> {
    let mut out = Vec::with_capacity(40 + src.pixels.len());
    for value in [
        40,
        src.w,
        src.h,
        0x00200001,
        0,
        src.pixels.len() as u32,
        0,
        0,
        0,
        0,
    ] {
        out.extend(value.to_le_bytes());
    }
    for row in src.pixels.chunks_exact(src.w as usize * 4).rev() {
        out.extend_from_slice(row);
    }
    out
}
fn drop_files(path: &Path) -> Vec<u8> {
    let mut out = Vec::new();
    for n in [20u32, 0, 0, 0, 1] {
        out.extend(n.to_le_bytes());
    }
    for c in path.as_os_str().encode_wide().chain([0, 0]) {
        out.extend(c.to_le_bytes());
    }
    out
}
pub(crate) fn basename() -> String {
    let t = unsafe { GetLocalTime() };
    format!(
        "Windual {:04}-{:02}-{:02} {:02}.{:02}.{:02}.{:03}",
        t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds
    )
}
#[derive(Clone, Copy)]
pub enum FileType {
    Png,
    Gif,
    Sticker,
    Mp4,
}
pub fn choose(hwnd: HWND, kind: FileType) -> Result<Option<PathBuf>, String> {
    let (title, label, ext) = match kind {
        FileType::Mp4 => ("Save video as", "MP4 video", "mp4"),
        FileType::Sticker => ("Save WhatsApp sticker", "WhatsApp sticker", "webp"),
        FileType::Gif => ("Save animated GIF", "Animated GIF", "gif"),
        FileType::Png => ("Save screenshot", "PNG image", "png"),
    };
    let mut name = wide(&format!("{}.{ext}", basename()));
    name.resize(32768, 0);
    let types = wide(&format!("{label} (*.{ext})\0*.{ext}\0"));
    let title = wide(title);
    let ext = wide(ext);
    let mut dialog = OPENFILENAMEW {
        lStructSize: size_of::<OPENFILENAMEW>() as u32,
        hwndOwner: hwnd,
        lpstrFilter: PCWSTR(types.as_ptr()),
        nFilterIndex: 1,
        lpstrFile: PWSTR(name.as_mut_ptr()),
        nMaxFile: name.len() as u32,
        lpstrTitle: PCWSTR(title.as_ptr()),
        lpstrDefExt: PCWSTR(ext.as_ptr()),
        Flags: OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR | OFN_EXPLORER,
        ..Default::default()
    };
    unsafe {
        if !GetSaveFileNameW(&mut dialog).as_bool() {
            let status = CommDlgExtendedError().0;
            return if status == 0 {
                Ok(None)
            } else {
                Err(format!("Could not open Save as ({status})."))
            };
        }
    }
    let end = name.iter().position(|c| *c == 0).unwrap_or(name.len());
    Ok(Some(OsString::from_wide(&name[..end]).into()))
}
pub enum Payload {
    Saved,
    Picture(Vec<u8>, Vec<u8>),
    Animation(Vec<u8>, PathBuf, bool),
    Movie(PathBuf),
    MovieSaved(PathBuf),
}
fn animation_file(bytes: &[u8], sticker: bool) -> Result<PathBuf, String> {
    let ext = if sticker { ".webp" } else { ".gif" };
    let dir = std::env::temp_dir().join("Windual").join(if sticker {
        "Copied Stickers"
    } else {
        "Copied GIFs"
    });
    std::fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    if let Ok(list) = std::fs::read_dir(&dir) {
        for item in list.flatten() {
            let name = item.file_name();
            let name = name.to_string_lossy();
            if name
                .strip_prefix("Windual ")
                .and_then(|s| s.strip_suffix(ext))
                .is_some_and(|s| {
                    s.len() == 23
                        && s.bytes().zip(b"0000-00-00 00.00.00.000").all(|(b, f)| {
                            if *f == b'0' {
                                b.is_ascii_digit()
                            } else {
                                b == *f
                            }
                        })
                })
                && item.file_type().is_ok_and(|t| t.is_file())
                && item
                    .metadata()
                    .and_then(|m| m.modified())
                    .ok()
                    .and_then(|t| t.elapsed().ok())
                    .is_some_and(|age| age.as_secs() > 86400)
            {
                let _ = std::fs::remove_file(item.path());
            }
        }
    }
    let path = dir.join(format!("{}{ext}", basename()));
    let mut f = std::fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&path)
        .map_err(|e| e.to_string())?;
    f.write_all(bytes).map_err(|e| e.to_string())?;
    Ok(path)
}

pub fn prepare(
    doc: &Document,
    path: Option<PathBuf>,
    frame: Option<usize>,
) -> Result<Payload, String> {
    let gif = doc.video() && frame.is_none();
    let bytes = if gif && doc.sticker {
        crate::sticker::encode(doc)?
    } else if gif {
        doc.encode_gif()?
    } else {
        let pixels = doc.rendered(frame.unwrap_or(doc.first))?;
        let data = png(&pixels)?;
        if path.is_none() {
            return Ok(Payload::Picture(dib(&pixels), data));
        }
        data
    };
    if let Some(dest) = path {
        std::fs::write(dest, bytes).map_err(|e| e.to_string())?;
        Ok(Payload::Saved)
    } else {
        let file = animation_file(&bytes, doc.sticker)?;
        Ok(Payload::Animation(bytes, file, doc.sticker))
    }
}
struct Block(HGLOBAL);
impl Drop for Block {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            unsafe {
                let _ = GlobalFree(Some(self.0));
            }
        }
    }
}
impl Block {
    fn new(bytes: &[u8]) -> Result<Self, String> {
        unsafe {
            let h = Self(GlobalAlloc(GMEM_MOVEABLE, bytes.len()).map_err(|e| e.to_string())?);
            let data = GlobalLock(h.0);
            if data.is_null() {
                return Err("Could not allocate clipboard memory.".into());
            }
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), data.cast::<u8>(), bytes.len());
            let _ = GlobalUnlock(h.0);
            Ok(h)
        }
    }
    fn transfer(mut self, format: u32) -> Result<(), String> {
        unsafe {
            SetClipboardData(format, Some(HANDLE(self.0 .0))).map_err(|e| e.to_string())?;
        }
        self.0 = HGLOBAL::default();
        Ok(())
    }
}
pub fn deliver(owner: HWND, data: Payload) -> Result<(), String> {
    let (format, primary, extra, other) = match data {
        Payload::Saved | Payload::MovieSaved(_) => return Ok(()),
        Payload::Picture(bitmap, png) => (
            CF_DIB.0 as u32,
            bitmap,
            unsafe { RegisterClipboardFormatW(w!("PNG")) },
            png,
        ),
        Payload::Movie(path) => {
            if !path.is_file() {
                return Err("That recording has moved or was deleted.".into());
            }
            (CF_HDROP.0 as u32, drop_files(&path), 0, vec![])
        }
        Payload::Animation(bytes, path, sticker) => (
            CF_HDROP.0 as u32,
            drop_files(&path),
            unsafe { RegisterClipboardFormatW(if sticker { w!("image/webp") } else { w!("GIF") }) },
            bytes,
        ),
    };
    let a = Block::new(&primary)?;
    let b = if extra == 0 {
        None
    } else {
        Some(Block::new(&other)?)
    };
    for attempt in 0..8 {
        unsafe {
            if OpenClipboard(Some(owner)).is_ok() {
                let result = EmptyClipboard()
                    .map_err(|e| e.to_string())
                    .and_then(|_| a.transfer(format));
                if result.is_ok() {
                    if let Some(b) = b {
                        let _ = b.transfer(extra);
                    }
                }
                let _ = CloseClipboard();
                return result;
            }
        }
        if attempt < 7 {
            std::thread::sleep(Duration::from_millis(28));
        }
    }
    Err("The clipboard is busy. Try Copy again.".into())
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn redacted_png_dib_file_and_thumbnail_hide_the_same_source_pixels() {
        use crate::{
            document::{Edit, Mark, Tool},
            link,
        };
        use windows::Win32::System::Com::*;
        unsafe {
            CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok().unwrap();
        }
        let make = |secret: [u8; 4]| {
            let mut image = Image {
                w: 1367,
                h: 709,
                pixels: [185, 217, 230, 255].repeat(1367 * 709),
            };
            for y in 5..74 {
                for x in 10..114 {
                    let k = (y * 1367 + x) * 4;
                    image.pixels[k..k + 4].copy_from_slice(&secret);
                }
            }
            let mut doc = Document::still(42, image);
            let mut mark = Mark::new(Tool::Redact, (109.3, 69.85), 0, 1.);
            mark.padding = 4;
            mark.extend((14.7, 9.2));
            doc.apply(Edit::Mark(mark));
            doc
        };
        let mut a = make([0, 60, 50, 100]);
        let mut b = make([77, 241, 180, 255]);
        assert_ne!(a.frame(0).unwrap().pixels, b.frame(0).unwrap().pixels);
        let flat = a.rendered(0).unwrap();
        for (index, px) in flat.pixels.as_chunks::<4>().0.iter().enumerate() {
            let hidden = (10..114).contains(&(index % 1367)) && (5..74).contains(&(index / 1367));
            assert_eq!(
                px,
                if hidden {
                    &[26, 18, 18, 255]
                } else {
                    &[185, 217, 230, 255]
                }
            );
        }
        let payload = |d: &Document| {
            let Payload::Picture(bitmap, png) = prepare(d, None, None).unwrap() else {
                panic!("missing still")
            };
            (bitmap, png)
        };
        let original = payload(&a);
        assert!(original == payload(&b));
        let captured = a.preview(link::READY).unwrap();
        assert!(captured.tw < flat.w && captured.pixels == b.preview(link::READY).unwrap().pixels);
        let path = std::env::temp_dir().join(format!(
            "Windual-redaction-{}-{}.png",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        assert!(!path.exists());
        assert!(matches!(
            prepare(&a, Some(path.clone()), None).unwrap(),
            Payload::Saved
        ));
        let saved = std::fs::read(&path).unwrap();
        std::fs::remove_file(&path).unwrap();
        assert!(saved == original.1);
        let mut decoded = png::Decoder::new(std::io::Cursor::new(saved))
            .read_info()
            .unwrap();
        let mut pixels = vec![0; decoded.output_buffer_size().unwrap()];
        decoded.next_frame(&mut pixels).unwrap();
        for (x, y) in [(10, 5), (113, 73), (26, 28)] {
            let png_at = (y * 1367 + x) * 3;
            let dib_at = 40 + ((708 - y) * 1367 + x) * 4;
            assert_eq!(&pixels[png_at..png_at + 3], &[18, 18, 26]);
            assert_eq!(&original.0[dib_at..dib_at + 4], &[26, 18, 18, 255]);
        }
        // A later annotation crosses the mask and the crop cuts through it.
        for d in [&mut a, &mut b] {
            let mut pen = Mark::new(Tool::Pen, (1., 32.), 0xffff0000, 4.);
            pen.extend((134., 32.));
            d.apply(Edit::Mark(pen));
            let mut crop = Mark::new(Tool::Crop, (24., 18.), 0, 2.);
            crop.extend((221., 159.));
            d.apply(Edit::Mark(crop));
            assert_eq!(d.redactions(), 1);
            assert_eq!(
                &d.rendered(0).unwrap().pixels[14 * 197 * 4..14 * 197 * 4 + 4],
                &[26, 18, 18, 255]
            );
        }
        assert!(payload(&a) == payload(&b));
        assert!(a.preview(link::READY).unwrap().pixels == b.preview(link::READY).unwrap().pixels);
        unsafe {
            CoUninitialize();
        }
    }
    #[test]
    fn lossless_png_and_windows_formats_without_touching_clipboard() {
        let image = crate::document::fixture(120, 80, 0);
        let data = png(&image).unwrap();
        let mut decode = png::Decoder::new(std::io::Cursor::new(data))
            .read_info()
            .unwrap();
        let mut buf = vec![0; decode.output_buffer_size().unwrap()];
        let info = decode.next_frame(&mut buf).unwrap();
        assert_eq!((info.width, info.height), (120, 80));
        for (rgb, src) in buf.chunks_exact(3).zip(image.pixels.chunks_exact(4)) {
            assert_eq!(rgb, &[src[2], src[1], src[0]]);
        }
        let raw = dib(&image);
        assert_eq!(raw.len(), 40 + 120 * 80 * 4);
        assert_eq!(&raw[40..44], &image.pixels[79 * 480..79 * 480 + 4]);
        let path = drop_files(Path::new(r"C:\Example\螢幕.gif"));
        assert_eq!(path[0], 20);
        assert_eq!(path[16], 1);
        assert!(path.ends_with(&[0; 4]));
    }
}
