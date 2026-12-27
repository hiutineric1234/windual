use serde::{Deserialize, Serialize};
use std::{
    collections::HashSet,
    env, fs, io,
    path::{Path, PathBuf},
};
use url::Url;
use windows::{
    core::PCWSTR,
    Win32::Storage::FileSystem::{MoveFileExW, MOVEFILE_REPLACE_EXISTING, MOVEFILE_WRITE_THROUGH},
};

pub fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain(Some(0)).collect()
}
pub fn folder() -> PathBuf {
    env::var_os("LOCALAPPDATA")
        .map(PathBuf::from)
        .unwrap_or_else(env::temp_dir)
        .join("Luma")
}

#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
pub enum Kind {
    App,
    Site,
    File,
    Folder,
    Script,
}
impl Kind {
    pub fn name(self) -> &'static str {
        match self {
            Self::App => "App",
            Self::Site => "Website",
            Self::File => "File",
            Self::Folder => "Folder",
            Self::Script => "Script",
        }
    }
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
pub struct Link {
    pub name: String,
    pub target: String,
    pub kind: Kind,
    #[serde(default)]
    pub star: bool,
}
pub fn classify(path: &Path) -> Kind {
    if path.is_dir() {
        return Kind::Folder;
    }
    let ext = path
        .extension()
        .and_then(|p| p.to_str())
        .unwrap_or("")
        .to_lowercase();
    match ext.as_str() {
        "ps1" | "bat" | "cmd" | "py" | "pyw" | "vbs" | "js" | "wsf" | "ahk" | "psm1" | "sh"
        | "reg" | "hta" => Kind::Script,
        "lnk" | "exe" | "msc" | "appref-ms" => Kind::App,
        _ => Kind::File,
    }
}
fn label(s: &str) -> Result<String, String> {
    let name = s.trim();
    if name.is_empty() || name.chars().count() > 64 || name.chars().any(char::is_control) {
        return Err("Enter a name of 1 to 64 characters.".into());
    }
    Ok(name.to_owned())
}
impl Link {
    pub fn from_path(p: &Path) -> Result<Self, String> {
        if !p.is_absolute() || !p.exists() {
            return Err("Choose an existing file, app or folder.".into());
        }
        let target = p
            .to_str()
            .ok_or("This path cannot be displayed.")?
            .to_string();
        let ext = p.extension().and_then(|i| i.to_str()).unwrap_or("");
        let title = if p.is_dir() {
            p.file_name()
        } else {
            p.file_stem()
        };
        let title = title
            .and_then(|f| f.to_str())
            .unwrap_or(&target)
            .chars()
            .take(64)
            .collect::<String>();
        if ext.eq_ignore_ascii_case("url") {
            let s = fs::read_to_string(p).map_err(|_| "Enter the web address instead.")?;
            let address = s
                .lines()
                .find_map(|line| {
                    line.split_once('=')
                        .filter(|(key, _)| key.trim().eq_ignore_ascii_case("URL"))
                })
                .ok_or("This internet shortcut has no address.")?
                .1;
            return Self::site(&title, address);
        }
        Ok(Self {
            name: title,
            target,
            kind: classify(p),
            star: false,
        })
    }
    pub fn site(name: &str, addr: &str) -> Result<Self, String> {
        let input = addr.trim();
        if input.is_empty()
            || input.contains('\\')
            || input.chars().any(char::is_control)
            || input.starts_with('/')
        {
            return Err("Enter a website such as example.com.".into());
        }
        let raw = if input.contains("://") {
            input.to_owned()
        } else {
            if input.contains(':')
                && !input.split_once(':').is_some_and(|(host, end)| {
                    !host.is_empty()
                        && end
                            .split('/')
                            .next()
                            .unwrap_or_default()
                            .parse::<u16>()
                            .is_ok()
                })
            {
                return Err("Only HTTP and HTTPS web links are supported.".into());
            }
            format!("https://{input}")
        };
        let url = Url::parse(&raw).map_err(|_| "Enter a valid website address.")?;
        if !matches!(url.scheme(), "http" | "https")
            || !url.username().is_empty()
            || url.password().is_some()
            || url.host_str().is_none()
        {
            return Err("Use an HTTP or HTTPS address without login details.".into());
        }
        let host = url.host_str().unwrap().trim_start_matches("www.");
        let name = label(if name.trim().is_empty() { host } else { name })?;
        Ok(Self {
            name,
            target: url.into(),
            kind: Kind::Site,
            star: false,
        })
    }
    pub fn matches(&self, query: &str) -> bool {
        let text = format!(
            "{} {} {}",
            self.name,
            self.kind.name(),
            if self.kind == Kind::Site {
                self.target.as_str()
            } else {
                ""
            }
        )
        .to_lowercase();
        query
            .split_whitespace()
            .all(|w| text.contains(&w.to_lowercase()))
    }
    pub fn same(&self, b: &Self) -> bool {
        if self.kind == Kind::Site {
            self.target == b.target
        } else {
            self.target.eq_ignore_ascii_case(&b.target)
        }
    }
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
pub struct Group {
    #[serde(default)]
    pub widget: crate::widgets::Placement,
    pub name: String,
    pub hue: usize,
    pub links: Vec<Link>,
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
pub struct Library {
    pub version: u8,
    pub groups: Vec<Group>,
    pub glass: bool,
    #[serde(default)]
    pub color_style: usize,
    #[serde(default)]
    pub material: usize,
    pub list: bool,
    #[serde(default)]
    pub position: Option<[i32; 4]>,
    #[serde(default)]
    pub pinned: bool,
    #[serde(default)]
    pub layout_locked: bool,
    #[serde(default = "crate::widgets::device_defaults")]
    pub devices: [crate::widgets::Placement; 6],
    #[serde(default)]
    pub extra: crate::widgets::Extras,
}
#[derive(Debug, PartialEq, Eq, Copy, Clone, Hash)]
pub struct Key(pub usize, pub usize);
impl Library {
    pub fn empty() -> Self {
        Self {
            version: 1,
            groups: vec![],
            glass: true,
            color_style: 0,
            material: 0,
            list: false,
            position: None,
            pinned: true,
            layout_locked: false,
            devices: crate::widgets::device_defaults(),
            extra: Default::default(),
        }
    }
    pub fn name_group(
        &mut self,
        g: Option<usize>,
        name: &str,
        hue: usize,
    ) -> Result<usize, String> {
        let name = label(name)?;
        if self
            .groups
            .iter()
            .enumerate()
            .any(|(i, x)| Some(i) != g && x.name.to_lowercase() == name.to_lowercase())
        {
            return Err("A group already uses this name.".into());
        }
        if let Some(i) = g {
            let item = self.groups.get_mut(i).ok_or("Group unavailable.")?;
            item.name = name;
            item.hue = hue;
            Ok(i)
        } else {
            self.groups.push(Group {
                widget: Default::default(),
                name,
                hue,
                links: vec![],
            });
            Ok(self.groups.len() - 1)
        }
    }
    pub fn count(&self) -> usize {
        self.groups.iter().map(|g| g.links.len()).sum()
    }
    pub fn get(&self, k: Key) -> Option<&Link> {
        self.groups.get(k.0)?.links.get(k.1)
    }
    pub fn keys(&self) -> impl Iterator<Item = Key> + '_ {
        self.groups
            .iter()
            .enumerate()
            .flat_map(|(i, g)| (0..g.links.len()).map(move |j| Key(i, j)))
    }
    pub fn add(&mut self, g: usize, link: Link) -> Result<Key, String> {
        let group = self.groups.get_mut(g).ok_or("Choose a group.")?;
        if group.links.iter().any(|l| l.same(&link)) {
            return Err("Already in this group.".to_string());
        }
        group.links.push(link);
        Ok(Key(g, group.links.len() - 1))
    }
    pub fn edit(&mut self, k: Key, g: usize, mut link: Link) -> Result<(), String> {
        link.name = label(&link.name)?;
        if self.get(k).is_none() || g >= self.groups.len() {
            return Err("Item unavailable.".into());
        }
        if k.0 != g {
            self.add(g, link)?;
            self.groups[k.0].links.remove(k.1);
        } else {
            if self.groups[g]
                .links
                .iter()
                .enumerate()
                .any(|(j, l)| j != k.1 && l.same(&link))
            {
                return Err("Already in this group.".to_string());
            }
            self.groups[g].links[k.1] = link;
        }
        Ok(())
    }
    pub fn new(catalog: &[Link]) -> Self {
        let mut b = Self::empty();
        for (i, name) in ["Essentials", "Gaming", "Websites", "Utilities"]
            .iter()
            .enumerate()
        {
            b.name_group(None, name, i).unwrap();
        }
        let sys = PathBuf::from(env::var_os("SystemRoot").unwrap_or_else(|| r"C:\Windows".into()));
        let system = sys.join("System32");
        let mut pin = |g: usize, name: &str, choice: &str, file: PathBuf| {
            let found = catalog
                .iter()
                .find(|i| i.name.eq_ignore_ascii_case(choice))
                .cloned();
            if let Some(mut link) = found.or_else(|| Link::from_path(&file).ok()) {
                link.name = name.to_owned();
                let _ = b.add(g, link);
            }
        };
        pin(
            0,
            "Chrome",
            "Google Chrome",
            PathBuf::from(r"C:\Program Files\Google\Chrome\Application\chrome.exe"),
        );
        pin(0, "Explorer", "File Explorer", sys.join("explorer.exe"));
        pin(0, "PicPick", "PicPick", PathBuf::new());
        pin(0, "VS Code", "Visual Studio Code", PathBuf::new());
        pin(1, "Steam", "Steam", PathBuf::new());
        pin(1, "League", "League of Legends", PathBuf::new());
        pin(1, "Discord", "Discord", PathBuf::new());
        pin(1, "OP.GG", "OP.GG", PathBuf::new());
        if b.groups[1].links.is_empty() {
            b.groups[1].name = "Workspace".into();
            if let Some(path) = env::var_os("USERPROFILE") {
                for n in ["Documents", "Pictures", "Downloads", "Music"] {
                    if let Ok(l) = Link::from_path(&PathBuf::from(&path).join(n)) {
                        let _ = b.add(1, l);
                    }
                }
            }
        }
        for (name, addr) in [
            ("YouTube", "youtube.com"),
            ("Google", "google.com"),
            ("GitHub", "github.com"),
            ("Twitch", "twitch.tv"),
        ] {
            let _ = b.add(2, Link::site(name, addr).unwrap());
        }
        for (name, file) in [
            ("Task Manager", "Taskmgr.exe"),
            ("Calculator", "calc.exe"),
            ("Notepad", "notepad.exe"),
            ("Resources", "resmon.exe"),
        ] {
            if let Ok(mut item) = Link::from_path(&system.join(file)) {
                item.name = name.into();
                let _ = b.add(3, item);
            }
        }
        b
    }
    pub fn read(path: &Path, catalog: &[Link]) -> Result<Self, String> {
        if !path.exists() {
            return Ok(Self::new(catalog));
        }
        let file = fs::read(path).map_err(|e| e.to_string())?;
        let mut b: Self = serde_json::from_slice(&file).map_err(|_| {
            "The library is damaged. The original file has been preserved.".to_string()
        })?;
        if b.version != 1
            || b.groups.is_empty()
            || b.groups.iter().any(|g| {
                label(&g.name).is_err()
                    || g.links
                        .iter()
                        .any(|l| l.target.is_empty() || l.target.contains('\0'))
            })
        {
            return Err(
                "This library cannot be loaded. The original file has been preserved.".into(),
            );
        }
        if b.color_style >= windual_glass::ALL_STYLES {
            b.color_style = 0;
        }
        if b.material >= windual_glass::MATERIALS.len() {
            b.material = 0;
        }
        Ok(b)
    }
    pub fn save(&self, path: &Path) -> io::Result<()> {
        save_json(self, path)
    }
}
pub fn save_json<T: Serialize>(data: &T, path: &Path) -> io::Result<()> {
    if let Some(parent) = path.parent() {
        fs::create_dir_all(parent)?
    }
    let tmp = path.with_extension("json.tmp");
    let bytes = serde_json::to_vec_pretty(data)?;
    fs::write(&tmp, bytes)?;
    let name = wide(&tmp.to_string_lossy());
    let dest = wide(&path.to_string_lossy());
    unsafe {
        MoveFileExW(
            PCWSTR(name.as_ptr()),
            PCWSTR(dest.as_ptr()),
            MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH,
        )
    }
    .map_err(io::Error::other)
}
pub fn installed() -> Vec<Link> {
    fn visit(root: &Path, depth: u8, seen: &mut HashSet<String>, output: &mut Vec<Link>) {
        if depth > 6 || output.len() > 4000 {
            return;
        }
        let Ok(folder) = fs::read_dir(root) else {
            return;
        };
        for entry in folder.flatten() {
            let path = entry.path();
            if path.is_symlink() {
                continue;
            }
            if path.is_dir() {
                visit(&path, depth + 1, seen, output);
                continue;
            }
            if !path
                .extension()
                .is_some_and(|e| e.eq_ignore_ascii_case("lnk"))
            {
                continue;
            }
            let Ok(link) = Link::from_path(&path) else {
                continue;
            };
            let key = link.name.to_lowercase();
            if key.starts_with("uninstall") || key.contains("解除安裝") || !seen.insert(key) {
                continue;
            }
            output.push(link);
        }
    }
    let mut output = vec![];
    let mut seen = HashSet::new();
    for var in ["APPDATA", "PROGRAMDATA"] {
        if let Some(path) = env::var_os(var) {
            visit(
                &PathBuf::from(path).join(r"Microsoft\Windows\Start Menu\Programs"),
                0,
                &mut seen,
                &mut output,
            );
        }
    }
    output.sort_by_key(|i| i.name.to_lowercase());
    output
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn sites() {
        assert_eq!(
            Link::site("", "example.com/abc").unwrap().target,
            "https://example.com/abc"
        );
        assert_eq!(
            Link::site("名稱", "https://example.com/").unwrap().name,
            "名稱"
        );
        for bad in [
            "",
            "javascript:alert(1)",
            "cmd.exe:foo",
            "file:///c:/hello",
            "https://foo:pass@bad.xyz",
            "ms-settings:",
            "https://hello.com/\nfoo",
            "//bad.com",
        ] {
            assert!(Link::site("", bad).is_err(), "{bad}")
        }
    }
    #[test]
    fn edits() {
        let mut lib = Library::empty();
        let g = lib.name_group(None, "Work", 3).unwrap();
        assert!(lib.name_group(None, "work", 3).is_err());
        let k = lib.add(g, Link::site("Docs", "docs.rs").unwrap()).unwrap();
        let l = lib.get(k).unwrap().clone();
        assert!(lib.add(g, l.clone()).is_err());
        let next = lib.name_group(None, "工具", 1).unwrap();
        lib.edit(k, next, l).unwrap();
        assert_eq!(lib.count(), 1);
        assert_eq!(lib.get(Key(1, 0)).unwrap().name, "Docs");
        let file = env::temp_dir().join(format!("luma-test-{}.json", std::process::id()));
        lib.save(&file).unwrap();
        assert_eq!(Library::read(&file, &[]).unwrap(), lib);
        lib.list = true;
        lib.save(&file).unwrap();
        assert!(Library::read(&file, &[]).unwrap().list);
        let _ = fs::remove_file(file);
    }
}
