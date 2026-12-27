//! Wire format shared by the two native Rust processes. This sends a bounded
//! display copy, never a file path, encoded document or borrowed pixel pointer.
use std::path::PathBuf;
use windows::{
    core::{w, PCWSTR, PWSTR},
    Win32::{
        Foundation::{CloseHandle, HWND},
        System::Threading::{
            OpenProcess, QueryFullProcessImageNameW, PROCESS_NAME_WIN32,
            PROCESS_QUERY_LIMITED_INFORMATION,
        },
        UI::WindowsAndMessaging::{FindWindowW, GetWindowThreadProcessId, WM_APP},
    },
};
pub const APP: PCWSTR = w!("Windual.Capture.Rust.1");
pub const LUMA: PCWSTR = w!("Luma.Desktop.Launcher.1");
pub const CAPTURE: &str = "Capture/WindualCapture.exe";
pub const LAUNCHER: &str = "Luma/Luma.exe";
pub const COMMAND: u32 = WM_APP + 83;
pub const TAG: usize = 0x31435057;
pub const MAX_W: u32 = 900;
pub const MAX_H: u32 = 540;
pub const HEADER: usize = 32;
pub const MAX_LEN: usize = HEADER + (MAX_W * MAX_H * 4) as usize;
pub const READY: u32 = 0;
pub const COPIED: u32 = 1;
pub const SAVED: u32 = 2;
pub const EDITED: u32 = 3;
pub const BUSY: u32 = 4;
pub const CLEAR: u32 = 5;
pub const REFRESH: u32 = 6;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(usize)]
pub enum Command {
    Screenshot = 1,
    Gif,
    Edit,
    Copy,
    Save,
    Dismiss,
    Sync,
    Video,
    Play,
    Folder,
    Redact,
}
impl Command {
    pub fn from_code(code: usize) -> Option<Self> {
        use Command::*;
        [
            Screenshot, Gif, Edit, Copy, Save, Dismiss, Sync, Video, Play, Folder, Redact,
        ]
        .get(code.checked_sub(1)?)
        .copied()
    }
}
// Legacy picture packets distinguish GIF from PNG via duration.
#[derive(Clone, Copy, Default, Debug, PartialEq, Eq)]
#[repr(u32)]
pub enum Kind {
    #[default]
    Picture = 1,
    Movie = 2,
    Sticker = 3,
    CachedMovie = 4,
}
#[derive(Default, Debug)]
pub struct Preview {
    pub kind: Kind,
    pub id: u32,
    pub width: u32,
    pub height: u32,
    pub tw: u32,
    pub th: u32,
    pub duration: u32,
    pub status: u32,
    pub pixels: Vec<u8>,
}
impl Preview {
    pub fn packet(&self) -> Vec<u8> {
        let mut data = Vec::with_capacity(HEADER + self.pixels.len());
        for n in [
            self.kind as u32,
            self.id,
            self.width,
            self.height,
            self.tw,
            self.th,
            self.duration,
            self.status,
        ] {
            data.extend(n.to_le_bytes());
        }
        data.extend_from_slice(&self.pixels);
        data
    }
    pub fn parse(data: &[u8]) -> Option<Self> {
        if !(HEADER..=MAX_LEN).contains(&data.len()) {
            return None;
        }
        let n = |i: usize| u32::from_le_bytes(data[i * 4..i * 4 + 4].try_into().unwrap());
        let (id, width, height, tw, th, duration, status) =
            (n(1), n(2), n(3), n(4), n(5), n(6), n(7));
        let kind = match n(0) {
            1 => Kind::Picture,
            2 => Kind::Movie,
            3 => Kind::Sticker,
            4 => Kind::CachedMovie,
            _ => return None,
        };
        if id == 0 || status > REFRESH {
            return None;
        }
        if status == CLEAR && data.len() == HEADER {
            return Some(Self {
                id,
                status,
                ..Default::default()
            });
        }
        if !(1..=MAX_W).contains(&tw)
            || !(1..=MAX_H).contains(&th)
            || !(1..=32768).contains(&width)
            || !(1..=32768).contains(&height)
            || match kind {
                Kind::Picture => duration > 60_000,
                Kind::Movie | Kind::CachedMovie => !(1..=86_401_000).contains(&duration),
                Kind::Sticker => width != 512 || height != 512 || duration > 10_000,
            }
            || data.len() != HEADER + (tw * th * 4) as usize
        {
            return None;
        }
        Some(Self {
            kind,
            id,
            width,
            height,
            tw,
            th,
            duration,
            status,
            pixels: data[HEADER..].to_vec(),
        })
    }
}
pub fn sibling(relative: &str) -> Option<PathBuf> {
    Some(
        std::env::current_exe()
            .ok()?
            .parent()?
            .parent()?
            .join(relative),
    )
}
/// Match the window to a companion at this installation, even with more than
/// one copy of Windual on the computer.
pub fn peer(class: PCWSTR, relative: &str) -> Option<HWND> {
    let expected = sibling(relative)?.canonicalize().ok()?;
    unsafe {
        let window = FindWindowW(class, PCWSTR::null()).ok()?;
        let mut pid = 0;
        GetWindowThreadProcessId(window, Some(&mut pid));
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid).ok()?;
        let mut path = vec![0u16; 32768];
        let mut count = path.len() as u32;
        let query = QueryFullProcessImageNameW(
            process,
            PROCESS_NAME_WIN32,
            PWSTR(path.as_mut_ptr()),
            &mut count,
        );
        let _ = CloseHandle(process);
        query.ok()?;
        let actual = PathBuf::from(String::from_utf16(&path[..count as usize]).ok()?)
            .canonicalize()
            .ok()?;
        expected
            .as_os_str()
            .eq_ignore_ascii_case(actual.as_os_str())
            .then_some(window)
    }
}
#[test]
fn validate_desktop_payload() {
    let p = Preview {
        id: 1,
        width: 3840,
        height: 2160,
        tw: 2,
        th: 2,
        pixels: vec![177; 16],
        ..Default::default()
    };
    let mut bytes = p.packet();
    assert_eq!(Preview::parse(&bytes).unwrap().pixels, p.pixels);
    for len in 0..bytes.len() {
        assert!(Preview::parse(&bytes[..len]).is_none());
    }
    bytes[16..20].copy_from_slice(&u32::MAX.to_le_bytes());
    assert!(Preview::parse(&bytes).is_none());
    let cleared = Preview {
        id: 8,
        status: CLEAR,
        ..Default::default()
    };
    assert_eq!(Preview::parse(&cleared.packet()).unwrap().status, CLEAR);
    let mut movie = p;
    movie.kind = Kind::Movie;
    movie.duration = 3_610_000;
    assert_eq!(Preview::parse(&movie.packet()).unwrap().kind, Kind::Movie);
    movie.kind = Kind::CachedMovie;
    assert_eq!(
        Preview::parse(&movie.packet()).unwrap().kind,
        Kind::CachedMovie
    );
    movie.kind = Kind::Sticker;
    assert!(Preview::parse(&movie.packet()).is_none());
    movie.width = 512;
    movie.height = 512;
    movie.duration = 10000;
    assert_eq!(Preview::parse(&movie.packet()).unwrap().kind, Kind::Sticker);
    assert_eq!(Command::from_code(8), Some(Command::Video));
    assert_eq!(Command::from_code(4), Some(Command::Copy));
    assert_eq!(Command::from_code(11), Some(Command::Redact));
    assert!(Command::from_code(0).is_none() && Command::from_code(999).is_none());
}
