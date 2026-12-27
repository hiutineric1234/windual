use crate::{
    library::{wide, Kind, Link},
    state::State,
};
use std::{
    path::{Path, PathBuf},
    process::Command,
};
use windows::{
    core::{w, Result, PCWSTR},
    Win32::{
        Foundation::HWND,
        Graphics::Dwm::*,
        System::{Com::*, Registry::*},
        UI::{
            Controls::MARGINS,
            Shell::{Common::COMDLG_FILTERSPEC, *},
            WindowsAndMessaging::SW_SHOWNORMAL,
        },
    },
};

pub fn choose(owner: HWND, kind: Kind) -> Result<PathBuf> {
    unsafe {
        let dlg: IFileOpenDialog = CoCreateInstance(&FileOpenDialog, None, CLSCTX_INPROC_SERVER)?;
        let mut flags = dlg.GetOptions()?
            | FOS_FORCEFILESYSTEM
            | FOS_PATHMUSTEXIST
            | FOS_NOCHANGEDIR
            | FOS_DONTADDTORECENT
            | FOS_NODEREFERENCELINKS;
        if kind == Kind::Folder {
            flags |= FOS_PICKFOLDERS;
            dlg.SetTitle(w!("Choose a folder"))?;
        } else {
            flags |= FOS_FILEMUSTEXIST;
            if kind == Kind::Script {
                dlg.SetTitle(w!("Choose a trusted local script"))?;
                dlg.SetFileTypes(&[COMDLG_FILTERSPEC {
                    pszName: w!("Scripts"),
                    pszSpec: w!("*.ps1;*.bat;*.cmd;*.py;*.pyw;*.ahk;*.vbs;*.js;*.wsf"),
                }])?;
            } else {
                dlg.SetTitle(w!("Choose an app or file"))?;
                dlg.SetFileTypes(&[
                    COMDLG_FILTERSPEC {
                        pszName: w!("All files"),
                        pszSpec: w!("*.*"),
                    },
                    COMDLG_FILTERSPEC {
                        pszName: w!("Apps and shortcuts"),
                        pszSpec: w!("*.exe;*.lnk"),
                    },
                ])?;
            }
        }
        dlg.SetOptions(flags)?;
        dlg.Show(Some(owner))?;
        let path = dlg.GetResult()?.GetDisplayName(SIGDN_FILESYSPATH)?;
        let local = path.to_string();
        CoTaskMemFree(Some(path.0.cast()));
        Ok(PathBuf::from(local?))
    }
}
fn open(hwnd: HWND, target: &str) -> std::result::Result<(), String> {
    let file = wide(target);
    unsafe {
        let value = ShellExecuteW(
            Some(hwnd),
            w!("open"),
            PCWSTR(file.as_ptr()),
            PCWSTR::null(),
            PCWSTR::null(),
            SW_SHOWNORMAL,
        );
        if (value.0 as usize) <= 32 {
            return Err("Windows could not open this item. Check its file association.".into());
        }
    }
    Ok(())
}
pub fn settings(hwnd: HWND, uri: &str) -> std::result::Result<(), String> {
    if !matches!(
        uri,
        "ms-settings:colors" | "ms-settings:themes" | "ms-settings:easeofaccess-visualeffects"
    ) {
        return Err("Unknown settings page.".into());
    }
    open(hwnd, uri)
}
pub fn launch(hwnd: HWND, link: &Link) -> std::result::Result<(), String> {
    if link.kind == Kind::Site {
        let safe = Link::site(&link.name, &link.target)?;
        return open(hwnd, &safe.target);
    }
    let path = Path::new(&link.target);
    if !path.is_absolute() || !path.exists() || link.target.contains('\0') {
        return Err("This item has moved or is unavailable.".into());
    }
    let ext = path.extension().and_then(|x| x.to_str()).unwrap_or("");
    if ext.eq_ignore_ascii_case("ps1") {
        let exe =
            PathBuf::from(std::env::var_os("SystemRoot").unwrap_or_else(|| r"C:\Windows".into()))
                .join(r"System32\WindowsPowerShell\v1.0\powershell.exe");
        Command::new(exe)
            .args(["-NoLogo", "-NoProfile", "-NoExit", "-File"])
            .arg(path)
            .current_dir(path.parent().unwrap_or(path))
            .spawn()
            .map_err(|e| e.to_string())?;
        return Ok(());
    }
    open(hwnd, &link.target)
}
pub fn open_toolbar() -> std::result::Result<(), String> {
    open_bar("--settings")
}
pub fn capture(action: crate::capture_link::Command, id: u32) -> std::result::Result<(), String> {
    use crate::capture_link::{self as link, Command as Action};
    use windows::Win32::{
        Foundation::{LPARAM, WPARAM},
        UI::WindowsAndMessaging::{
            AllowSetForegroundWindow, GetWindowThreadProcessId, PostMessageW,
        },
    };
    if let Some(app) = link::peer(link::APP, link::CAPTURE) {
        if unsafe {
            if !matches!(action, Action::Sync | Action::Copy) {
                let mut pid = 0;
                GetWindowThreadProcessId(app, Some(&mut pid));
                if pid != 0 {
                    let _ = AllowSetForegroundWindow(pid);
                }
            }
            PostMessageW(
                Some(app),
                link::COMMAND,
                WPARAM(action as usize),
                LPARAM(id as isize),
            )
        }
        .is_ok()
        {
            return Ok(());
        }
    }
    let arg = match action {
        Action::Screenshot => "--capture",
        Action::Gif => "--gif",
        Action::Video => "--video",
        _ => return Err("Capture closed. Take a new screenshot.".into()),
    };
    if let Some(exe) = link::sibling(link::CAPTURE).filter(|path| path.is_file()) {
        return Command::new(&exe)
            .arg(arg)
            .current_dir(exe.parent().unwrap())
            .spawn()
            .map(|_| ())
            .map_err(|_| "Could not open Windual Capture.".into());
    }
    open_bar(arg)
}

pub fn open_bar(action: &str) -> std::result::Result<(), String> {
    let bar = crate::suite::host_path().ok_or("Windual.exe could not be found.")?;
    Command::new(&bar)
        .arg(action)
        .current_dir(bar.parent().ok_or("Windual folder not found.")?)
        .spawn()
        .map(|_| ())
        .map_err(|_| "Could not open the Windual toolbar.".into())
}
fn transparency() -> bool {
    use windows::Win32::UI::{
        Accessibility::{HCF_HIGHCONTRASTON, HIGHCONTRASTW},
        WindowsAndMessaging::{
            GetSystemMetrics, SystemParametersInfoW, SM_REMOTESESSION, SPI_GETHIGHCONTRAST,
        },
    };
    let mut contrast = HIGHCONTRASTW {
        cbSize: std::mem::size_of::<HIGHCONTRASTW>() as u32,
        ..Default::default()
    };
    unsafe {
        if GetSystemMetrics(SM_REMOTESESSION) != 0
            || (SystemParametersInfoW(
                SPI_GETHIGHCONTRAST,
                contrast.cbSize,
                Some((&mut contrast as *mut HIGHCONTRASTW).cast()),
                Default::default(),
            )
            .is_ok()
                && contrast.dwFlags.contains(HCF_HIGHCONTRASTON))
        {
            return false;
        }
    }
    let (mut value, mut size) = (1u32, 4u32);
    unsafe {
        let _ = RegGetValueW(
            HKEY_CURRENT_USER,
            w!(r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"),
            w!("EnableTransparency"),
            RRF_RT_REG_DWORD,
            None,
            Some((&mut value as *mut u32).cast()),
            Some(&mut size),
        );
    }
    value != 0
}
pub fn theme(hwnd: HWND, s: &mut State) {
    unsafe {
        let mut color = 0;
        let mut opaque = Default::default();
        if DwmGetColorizationColor(&mut color, &mut opaque).is_ok() {
            s.accent = color | 0xff000000;
        }
        s.transparency = transparency();
        let set = |attr: DWMWINDOWATTRIBUTE, i: i32| {
            DwmSetWindowAttribute(hwnd, attr, (&i as *const i32).cast(), 4)
        };
        let _ = set(DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
        let _ = set(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND.0);
        let wanted = s.transparency && s.book.glass;
        let applied = set(
            DWMWA_SYSTEMBACKDROP_TYPE,
            if wanted {
                DWMSBT_TRANSIENTWINDOW.0
            } else {
                DWMSBT_NONE.0
            },
        )
        .is_ok();
        let n = if wanted && applied { -1 } else { 0 };
        s.glass_ok = DwmExtendFrameIntoClientArea(
            hwnd,
            &MARGINS {
                cxLeftWidth: n,
                cxRightWidth: n,
                cyTopHeight: n,
                cyBottomHeight: n,
            },
        )
        .is_ok()
            && applied;
    }
}
