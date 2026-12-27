use crate::library::wide;
use std::{
    env,
    path::{Path, PathBuf},
};
use windows::{
    core::{w, Interface, PCWSTR},
    Win32::{
        System::Com::*,
        UI::Shell::{
            FOLDERID_Startup, IShellLinkW, SHGetKnownFolderPath, ShellLink, KF_FLAG_DEFAULT,
        },
    },
};

type Outcome<T> = Result<T, Box<dyn std::error::Error>>;
fn location() -> Outcome<PathBuf> {
    #[cfg(debug_assertions)]
    if let Some(base) = env::var_os("LUMA_TEST_FOLDER") {
        return Ok(PathBuf::from(base).join("Luma desktop.launch-test.lnk"));
    }
    unsafe {
        let path = SHGetKnownFolderPath(&FOLDERID_Startup, KF_FLAG_DEFAULT, None)?;
        let text = path.to_string();
        CoTaskMemFree(Some(path.0.cast()));
        Ok(PathBuf::from(text?).join("Luma desktop.lnk"))
    }
}

fn inspect(path: &Path, exe: &Path) -> Outcome<bool> {
    if !path.try_exists()? {
        return Ok(false);
    }
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER)?;
        let file: IPersistFile = link.cast()?;
        file.Load(PCWSTR(wide(&path.to_string_lossy()).as_ptr()), STGM_READ)?;
        let mut name = vec![0u16; 32768];
        link.GetPath(&mut name, std::ptr::null_mut(), 0)?;
        let n = name.iter().position(|c| *c == 0).unwrap_or(name.len());
        if !String::from_utf16_lossy(&name[..n]).eq_ignore_ascii_case(&exe.to_string_lossy()) {
            return Err("Another shortcut already uses this name.".into());
        }
    }
    Ok(true)
}
fn set_link(path: &Path, exe: &Path, on: bool) -> Outcome<bool> {
    if inspect(path, exe)? == on {
        return Ok(on);
    }
    if !on {
        std::fs::remove_file(path)?;
        return Ok(false);
    }
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER)?;
        link.SetPath(PCWSTR(wide(&exe.to_string_lossy()).as_ptr()))?;
        if let Some(parent) = exe.parent() {
            link.SetWorkingDirectory(PCWSTR(wide(&parent.to_string_lossy()).as_ptr()))?;
        }
        link.SetArguments(w!("--startup"))?;
        link.SetDescription(w!("Open Luma on your desktop at sign-in"))?;
        let file: IPersistFile = link.cast()?;
        file.Save(PCWSTR(wide(&path.to_string_lossy()).as_ptr()), true)?;
    }
    inspect(path, exe)
}

pub fn enabled() -> bool {
    location()
        .and_then(|link| inspect(&link, &env::current_exe()?))
        .unwrap_or(false)
}
pub fn set(on: bool) -> Outcome<bool> {
    set_link(&location()?, &env::current_exe()?, on)
}

#[test]
fn isolated_startup_shortcut() -> Outcome<()> {
    let temp = env::temp_dir().join(format!("luma-startup-test-{}.lnk", std::process::id()));
    let exe = env::current_exe()?;
    assert!(!temp.exists());
    unsafe {
        CoInitializeEx(None, COINIT_APARTMENTTHREADED).ok()?;
    }
    assert!(set_link(&temp, &exe, true)?);
    assert!(inspect(&temp, &exe)?);
    assert!(set_link(&temp, &exe.with_file_name("different.exe"), false).is_err());
    assert!(temp.exists());
    assert!(!set_link(&temp, &exe, false)?);
    assert!(!temp.exists());
    unsafe {
        CoUninitialize();
    }
    Ok(())
}
