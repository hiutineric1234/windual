//! MP4s stay temporary until Save as succeeds. The only files removed here
//! are our uncommitted cache entries and incomplete staging copies.
use super::Reply;
use std::{
    fs, io,
    os::windows::{ffi::OsStrExt, fs::OpenOptionsExt},
    path::{Path, PathBuf},
};
use windows::{
    core::{w, GUID, PCWSTR},
    Win32::{
        Storage::FileSystem::{GetDiskFreeSpaceExW, FILE_FLAG_DELETE_ON_CLOSE},
        UI::{Shell::*, WindowsAndMessaging::SW_SHOWNORMAL},
    },
};
fn wide(path: &Path) -> Vec<u16> {
    path.as_os_str().encode_wide().chain([0]).collect()
}
pub fn cache_dir() -> PathBuf {
    std::env::temp_dir().join("Windual").join("Video cache")
}
pub fn free_space(folder: &Path) -> Reply<u64> {
    let mut bytes = 0;
    unsafe { GetDiskFreeSpaceExW(PCWSTR(wide(folder).as_ptr()), Some(&mut bytes), None, None) }
        .map_err(|e| format!("Could not check recording space. {e}"))?;
    Ok(bytes)
}
fn unique() -> Reply<String> {
    GUID::new()
        .map(|g| format!("Windual-{:032x}", g.to_u128()))
        .map_err(|e| e.to_string())
}
fn cache_name(name: &str) -> bool {
    name.strip_prefix("Windual-")
        .and_then(|v| v.strip_suffix(".mp4"))
        .is_some_and(|id| id.len() == 32 && id.bytes().all(|b| b.is_ascii_hexdigit()))
}

// Keep a Windows delete-on-close marker open for the duration of a clip.
// Another process may be recording or exporting at the same time. If a
// player held a file open at Clear, the next recording can retry removal.
fn clean_unused(folder: &Path) {
    let Ok(entries) = fs::read_dir(folder) else {
        return;
    };
    for entry in entries.flatten() {
        if !entry.file_type().is_ok_and(|ty| ty.is_file())
            || !entry.file_name().to_str().is_some_and(cache_name)
        {
            continue;
        }
        let path = entry.path();
        if matches!(path.with_extension("active").try_exists(), Ok(false)) {
            let _ = fs::remove_file(path);
        }
    }
}

pub struct Output {
    pub path: PathBuf,
    marker: Option<fs::File>,
}
impl Output {
    pub fn reserve(folder: &Path) -> Reply<Self> {
        fs::create_dir_all(folder).map_err(|e| format!("Could not create the video cache. {e}"))?;
        clean_unused(folder);
        if free_space(folder)? < 256 * 1024 * 1024 {
            return Err("The video cache needs at least 256 MB of free disk space.".into());
        }
        let path = folder.join(unique()?).with_extension("mp4");
        let marker = fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .custom_flags(FILE_FLAG_DELETE_ON_CLOSE.0)
            .open(path.with_extension("active"))
            .map_err(|e| format!("Could not reserve the video cache. {e}"))?;
        fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&path)
            .map_err(|e| format!("Could not start a temporary video. {e}"))?;
        Ok(Self {
            path,
            marker: Some(marker),
        })
    }
    pub fn cached(&self) -> bool {
        self.marker.is_some()
    }
    pub fn saved(path: PathBuf) -> Self {
        Self { path, marker: None }
    }
}
impl Drop for Output {
    fn drop(&mut self) {
        if self.cached() {
            let _ = fs::remove_file(&self.path);
        }
    }
}

fn same_path(a: &Path, b: &Path) -> bool {
    matches!((a.canonicalize(),b.canonicalize()), (Ok(x),Ok(y)) if x.as_os_str().eq_ignore_ascii_case(y.as_os_str()))
}

pub fn save_as(source: &Path, destination: &Path, cached: bool) -> Reply<()> {
    if !destination
        .extension()
        .is_some_and(|e| e.eq_ignore_ascii_case("mp4"))
    {
        return Err("Choose a file name ending in .mp4.".into());
    }
    if !source.is_file() {
        return Err("That recording has moved or was deleted.".into());
    }
    let parent = destination
        .parent()
        .ok_or("Choose a folder for the video.")?;
    if same_path(parent, &cache_dir())
        || (cached && source.parent().is_some_and(|dir| same_path(parent, dir)))
    {
        return Err("Choose a location outside the temporary video cache.".into());
    }
    if same_path(source, destination) {
        return if cached {
            Err("Choose another location to keep the video.".into())
        } else {
            Ok(())
        };
    }
    // A new file on the same volume can reuse the completed MP4 without a
    // second full-size allocation. Drop releases the temporary name only.
    if cached && fs::hard_link(source, destination).is_ok() {
        return Ok(());
    }
    // Copy to an exclusive sibling before replacing a confirmed destination.
    // A full drive or a sharing violation leaves the original files intact.
    let tmp = parent.join(unique()?).with_extension("part");
    let mut src = fs::File::open(source).map_err(|e| format!("Could not read the video. {e}"))?;
    let mut out = fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&tmp)
        .map_err(|e| format!("Could not create the video in the selected folder. {e}"))?;
    let result = (|| -> io::Result<()> {
        let expected = src.metadata()?.len();
        if io::copy(&mut src, &mut out)? != expected {
            return Err(io::Error::new(
                io::ErrorKind::UnexpectedEof,
                "The source video changed.",
            ));
        }
        out.sync_all()?;
        drop(out);
        fs::rename(&tmp, destination)
    })();
    result.map_err(|e| {
        let _ = fs::remove_file(&tmp);
        format!("Could not save the video. The preview is still available. {e}")
    })
}
pub fn open(path: &Path, folder: bool) -> Reply<()> {
    if !path.is_file()
        || path
            .extension()
            .is_none_or(|e| !e.eq_ignore_ascii_case("mp4"))
    {
        return Err("That recording has moved or was deleted.".into());
    }
    let words = wide(path);
    let path = PCWSTR(words.as_ptr());
    unsafe {
        if folder {
            let item = ILCreateFromPathW(path);
            if item.is_null() {
                return Err("Could not locate the recording in Explorer.".into());
            }
            let res = SHOpenFolderAndSelectItems(item, None, 0);
            ILFree(Some(item));
            res.map_err(|e| e.to_string())
        } else {
            let app = ShellExecuteW(
                None,
                w!("open"),
                path,
                PCWSTR::null(),
                PCWSTR::null(),
                SW_SHOWNORMAL,
            );
            if (app.0 as isize) <= 32 {
                Err("Choose a default video player in Windows to play MP4 files.".into())
            } else {
                Ok(())
            }
        }
    }
}
