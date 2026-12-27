use crate::library::wide;
use std::{
    path::{Path, PathBuf},
    process::Command,
};
use windows::{
    core::{Interface, PCWSTR},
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
    if let Some(base) = std::env::var_os("LUMA_TEST_FOLDER") {
        return Ok(PathBuf::from(base).join("Windual.launch-test.lnk"));
    }
    unsafe {
        let path = SHGetKnownFolderPath(&FOLDERID_Startup, KF_FLAG_DEFAULT, None)?;
        let text = path.to_string();
        CoTaskMemFree(Some(path.0.cast()));
        Ok(PathBuf::from(text?).join("Windual.lnk"))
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
        let mut args = [0u16; 128];
        link.GetArguments(&mut args)?;
        let n = args.iter().position(|c| *c == 0).unwrap_or(args.len());
        if !String::from_utf16_lossy(&args[..n])
            .trim()
            .eq_ignore_ascii_case("--startup")
        {
            return Err("Another shortcut already uses this name.".into());
        }
    }
    Ok(true)
}
#[cfg(any(debug_assertions, test))]
fn set_link(path: &Path, exe: &Path, on: bool) -> Outcome<bool> {
    use windows::core::w;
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
        link.SetDescription(w!("Restore Windual at sign-in"))?;
        let file: IPersistFile = link.cast()?;
        file.Save(PCWSTR(wide(&path.to_string_lossy()).as_ptr()), true)?;
    }
    inspect(path, exe)
}

fn target() -> Outcome<PathBuf> {
    #[cfg(debug_assertions)]
    if std::env::var_os("LUMA_TEST_FOLDER").is_some() {
        return Ok(std::env::current_exe()?);
    }
    crate::suite::host_path().ok_or_else(|| "Windual.exe is missing.".into())
}
pub fn enabled() -> bool {
    location()
        .and_then(|link| inspect(&link, &target()?))
        .unwrap_or(false)
}
pub fn set(on: bool) -> Outcome<bool> {
    let exe = target()?;
    #[cfg(debug_assertions)]
    if std::env::var_os("LUMA_TEST_FOLDER").is_some() {
        return set_link(&location()?, &exe, on);
    }
    // The host owns changes and upgrades its two old shortcuts as one operation.
    let result = Command::new(&exe)
        .arg(if on {
            "--enable-startup"
        } else {
            "--disable-startup"
        })
        .current_dir(exe.parent().ok_or("Missing Windual folder.")?)
        .status()?;
    if !result.success() || enabled() != on {
        return Err("Unable to update the Windual startup shortcut.".into());
    }
    Ok(on)
}

#[test]
fn isolated_startup_shortcut() -> Outcome<()> {
    use std::env;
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
    // An ordinary link to the same executable is not a login shortcut.
    unsafe {
        let link: IShellLinkW = CoCreateInstance(&ShellLink, None, CLSCTX_INPROC_SERVER)?;
        link.SetPath(PCWSTR(wide(&exe.to_string_lossy()).as_ptr()))?;
        let file: IPersistFile = link.cast()?;
        file.Save(PCWSTR(wide(&temp.to_string_lossy()).as_ptr()), true)?;
    }
    assert!(set_link(&temp, &exe, false).is_err());
    std::fs::remove_file(&temp)?;
    unsafe {
        CoUninitialize();
    }
    Ok(())
}
