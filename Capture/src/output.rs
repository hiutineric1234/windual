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
fn basename() -> String {
    let t = unsafe { GetLocalTime() };
    format!(
        "Windual {:04}-{:02}-{:02} {:02}.{:02}.{:02}.{:03}",
        t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds
    )
}
pub fn choose(hwnd: HWND, gif: bool) -> Result<Option<PathBuf>, String> {
    let mut name = wide(&basename());
    name.resize(32768, 0);
    let types = wide(if gif {
        "Animated GIF (*.gif)\0*.gif\0"
    } else {
        "PNG image (*.png)\0*.png\0"
    });
    let mut dialog = OPENFILENAMEW {
        lStructSize: size_of::<OPENFILENAMEW>() as u32,
        hwndOwner: hwnd,
        lpstrFilter: PCWSTR(types.as_ptr()),
        nFilterIndex: 1,
        lpstrFile: PWSTR(name.as_mut_ptr()),
        nMaxFile: name.len() as u32,
        lpstrTitle: if gif {
            w!("Save animated GIF")
        } else {
            w!("Save screenshot")
        },
        lpstrDefExt: if gif { w!("gif") } else { w!("png") },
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
    Animation(Vec<u8>, PathBuf),
}
fn gif_file(bytes: &[u8]) -> Result<PathBuf, String> {
    let dir = std::env::temp_dir().join("Windual").join("Copied GIFs");
    std::fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    if let Ok(list) = std::fs::read_dir(&dir) {
        for item in list.flatten() {
            let name = item.file_name();
            let name = name.to_string_lossy();
            if name
                .strip_prefix("Windual ")
                .and_then(|s| s.strip_suffix(".gif"))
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
    let path = dir.join(format!("{}.gif", basename()));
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
    let bytes = if gif {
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
        let file = gif_file(&bytes)?;
        Ok(Payload::Animation(bytes, file))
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
        Payload::Saved => return Ok(()),
        Payload::Picture(bitmap, png) => (
            CF_DIB.0 as u32,
            bitmap,
            unsafe { RegisterClipboardFormatW(w!("PNG")) },
            png,
        ),
        Payload::Animation(bytes, path) => (
            CF_HDROP.0 as u32,
            drop_files(&path),
            unsafe { RegisterClipboardFormatW(w!("GIF")) },
            bytes,
        ),
    };
    let a = Block::new(&primary)?;
    let b = Block::new(&other)?;
    for attempt in 0..8 {
        unsafe {
            if OpenClipboard(Some(owner)).is_ok() {
                let result = EmptyClipboard()
                    .map_err(|e| e.to_string())
                    .and_then(|_| a.transfer(format));
                if extra != 0 && result.is_ok() {
                    let _ = b.transfer(extra);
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
