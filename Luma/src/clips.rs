//! Transient desktop view of Hardware Bar's history. It has no clipboard
//! listener, file store, original image or unmasked copy of protected text.
use crate::suite::peer;
use std::time::{Duration, Instant};
use windows::{
    core::GUID,
    Win32::{
        Foundation::{HWND, LPARAM, WPARAM},
        System::DataExchange::COPYDATASTRUCT,
        UI::WindowsAndMessaging::*,
    },
};

const REQUEST: usize = 0x57444351;
pub const TAG: usize = 0x57444352;
pub const MAX_LEN: usize = 48 + 20 * (32 + 128 * 80 * 4);
const ZERO: [u8; 16] = [0; 16];

#[derive(Clone, Copy, Debug, PartialEq, Eq, Default)]
pub enum Tab {
    #[default]
    All,
    Text,
    Pictures,
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    Filter(Tab),
    Settings,
    Pause,
    Resume,
    Start,
    Enable(bool),
    Off,
    Pictures,
    Mask,
    Copy(u32),
    Forget(u32),
    Clear,
}
pub enum Content {
    Text(String),
    Hidden,
    Image {
        width: u32,
        height: u32,
        tw: u32,
        th: u32,
        pixels: Vec<u8>,
    },
}
pub struct Row {
    pub id: u32,
    pub minute: u32,
    pub content: Content,
}
impl Row {
    pub fn matches(&self, tab: Tab) -> bool {
        match tab {
            Tab::All => true,
            Tab::Pictures => matches!(self.content, Content::Image { .. }),
            Tab::Text => !matches!(self.content, Content::Image { .. }),
        }
    }
}

#[derive(Default)]
struct Link {
    owner: HWND,
    bar: HWND,
    challenge: [u8; 16],
    key: [u8; 16],
    checked: Option<Instant>,
}
#[derive(Default)]
pub struct Board {
    link: Option<Link>,
    pub ready: bool,
    pub enabled: bool,
    pub pictures: bool,
    pub masked: bool,
    pub pause_until: Option<Instant>,
    pub rows: Vec<Row>,
    pub tab: Tab,
    pub settings: bool,
    pub copied: u32,
    pub error: Option<&'static str>,
    pub confirm: Option<Action>,
    deadline: Option<Instant>,
}
struct Snapshot {
    challenge: [u8; 16],
    key: [u8; 16],
    flags: u32,
    pause_seconds: Option<u32>,
    copied: u32,
    rows: Vec<Row>,
}
fn take<const N: usize>(input: &mut &[u8]) -> Option<[u8; N]> {
    let (a, b) = input.split_at_checked(N)?;
    *input = b;
    a.try_into().ok()
}
fn number(input: &mut &[u8]) -> Option<u32> {
    Some(u32::from_le_bytes(take(input)?))
}
impl Snapshot {
    fn parse(mut bytes: &[u8]) -> Option<Self> {
        let version = number(&mut bytes)?;
        if bytes.len() + 4 > MAX_LEN || !matches!(version, 1 | 2) {
            return None;
        }
        let challenge = take(&mut bytes)?;
        let key = take(&mut bytes)?;
        let flags = number(&mut bytes)?;
        let copied = number(&mut bytes)?;
        let n = number(&mut bytes)?;
        if challenge == ZERO
            || key == ZERO
            || flags & !15 != 0
            || n > 20
            || (flags & 1 == 0 && n != 0)
        {
            return None;
        }
        // A pause packet must never contain a preview or a copied item ID.
        let pause_seconds = if version == 2 {
            let seconds = number(&mut bytes)?;
            if n != 0 || copied != 0 || flags & 1 == 0 || !(1..=600).contains(&seconds) {
                return None;
            }
            Some(seconds)
        } else {
            None
        };
        let mut rows = Vec::with_capacity(n as usize);
        for _ in 0..n {
            let id = number(&mut bytes)?;
            let minute = number(&mut bytes)?;
            let width = number(&mut bytes)?;
            let height = number(&mut bytes)?;
            let tw = number(&mut bytes)?;
            let th = number(&mut bytes)?;
            let kind = number(&mut bytes)?;
            let len = number(&mut bytes)? as usize;
            if id == 0
                || rows.iter().any(|r: &Row| r.id == id)
                || minute >= 24 * 60
                || (kind != 1 && [width, height, tw, th] != [0; 4])
            {
                return None;
            }
            let (body, tail) = bytes.split_at_checked(len)?;
            bytes = tail;
            let content = match kind {
                0 if flags & 4 == 0 && len <= 640 => {
                    let s = std::str::from_utf8(body).ok()?;
                    if s.chars().any(char::is_control) || s.encode_utf16().count() > 160 {
                        return None;
                    }
                    Content::Text(s.to_owned())
                }
                1 if flags & 2 != 0
                    && (1..=16384).contains(&width)
                    && (1..=16384).contains(&height)
                    && width * height <= 16 * 1024 * 1024
                    && (1..=width.min(128)).contains(&tw)
                    && (1..=height.min(80)).contains(&th)
                    && len == (tw * th * 4) as usize =>
                {
                    Content::Image {
                        width,
                        height,
                        tw,
                        th,
                        pixels: body.to_vec(),
                    }
                }
                2 if len == 0 => Content::Hidden,
                _ => return None,
            };
            rows.push(Row {
                id,
                minute,
                content,
            });
        }
        if !bytes.is_empty() || (copied != 0 && !rows.iter().any(|r| r.id == copied)) {
            return None;
        }
        Some(Self {
            challenge,
            key,
            flags,
            pause_seconds,
            copied,
            rows,
        })
    }
}

impl Link {
    fn connect(owner: HWND) -> Option<Self> {
        let link = Self {
            owner,
            bar: crate::suite::host()?,
            challenge: GUID::new().ok()?.to_u128().to_le_bytes(),
            key: ZERO,
            checked: Some(Instant::now()),
        };
        link.request(0, 0).then_some(link)
    }
    fn request(&self, code: u32, id: u32) -> bool {
        let mut fields = [0u8; 24];
        fields[..4].copy_from_slice(&code.to_le_bytes());
        fields[4..8].copy_from_slice(&id.to_le_bytes());
        fields[8..].copy_from_slice(if code == 0 {
            &self.challenge
        } else {
            &self.key
        });
        let packet = COPYDATASTRUCT {
            dwData: REQUEST,
            cbData: fields.len() as u32,
            lpData: fields.as_mut_ptr().cast(),
        };
        let mut result = 0;
        unsafe {
            SendMessageTimeoutW(
                self.bar,
                WM_COPYDATA,
                WPARAM(self.owner.0 as usize),
                LPARAM(std::ptr::from_ref(&packet) as isize),
                SMTO_BLOCK | SMTO_ABORTIFHUNG,
                180,
                Some(&mut result),
            )
            .0 != 0
                && result == 1
        }
    }
}

impl Board {
    pub fn wanted(s: &crate::state::State) -> bool {
        let cfg = &s.book.extra.clipboard;
        !s.session_locked && s.desktop_ok && s.book.pinned && !cfg.hidden && !cfg.collapsed
    }

    // Called by the launcher window only. The request nonce binds the first
    // response to this subscription. Later messages also need its session key.
    pub fn receive(&mut self, sender: HWND, bytes: &[u8]) -> bool {
        let Some(link) = self.link.as_mut() else {
            return false;
        };
        if sender != link.bar || !peer(sender) {
            return false;
        }
        let Some(msg) = Snapshot::parse(bytes) else {
            return false;
        };
        if msg.challenge != link.challenge || (link.key != ZERO && msg.key != link.key) {
            return false;
        }
        link.key = msg.key;
        link.checked = Some(Instant::now());
        self.ready = true;
        self.enabled = msg.flags & 1 != 0;
        self.pictures = msg.flags & 2 != 0;
        self.masked = msg.flags & 4 != 0;
        self.pause_until = msg
            .pause_seconds
            .map(|s| Instant::now() + Duration::from_secs(u64::from(s)));
        self.rows = msg.rows;
        if !self.enabled || !self.pictures && self.tab == Tab::Pictures {
            self.tab = Tab::All;
        }
        if !self.enabled || self.pause_until.is_some() {
            self.settings = false;
        }
        self.clear_feedback();
        if msg.flags & 8 != 0 {
            self.fail("Couldn’t complete that action. Try again.");
        } else if msg.copied != 0 {
            self.copied = msg.copied;
            self.deadline = Some(Instant::now() + Duration::from_secs(2));
        }
        true
    }
    fn clear_feedback(&mut self) {
        self.copied = 0;
        self.error = None;
        self.confirm = None;
        self.deadline = None;
    }
    fn fail(&mut self, message: &'static str) {
        self.clear_feedback();
        self.error = Some(message);
        self.deadline = Some(Instant::now() + Duration::from_secs(4));
    }
    pub fn tick(&mut self, owner: HWND, wanted: bool) -> bool {
        if !wanted {
            let changed = self.ready;
            if let Some(link) = self.link.take() {
                if link.key != ZERO && peer(link.bar) {
                    link.request(8, 0);
                }
            }
            if changed || self.error.is_some() {
                *self = Self::default();
            }
            return changed;
        }
        // Keep the list concealed at zero until the host confirms resumption.
        let mut repaint = self.pause_until.is_some();
        if self.deadline.is_some_and(|t| t <= Instant::now()) {
            self.clear_feedback();
            repaint = true;
        }
        if let Some(link) = self.link.as_mut() {
            let since = link.checked.map_or(Duration::MAX, |t| t.elapsed());
            let alive = unsafe { IsWindow(Some(link.bar)).as_bool() };
            if !alive
                || (!self.ready && since >= Duration::from_secs(3))
                || (since >= Duration::from_secs(20) && (!peer(link.bar) || !link.request(10, 0)))
            {
                *self = Self::default();
                repaint = true;
            } else if since >= Duration::from_secs(20) {
                link.checked = Some(Instant::now());
            }
        }
        if self.link.is_none() {
            self.link = Link::connect(owner);
        }
        repaint
    }

    /// Return true to move the view to the beginning of a new list.
    pub fn act(&mut self, action: Action) -> bool {
        use Action::*;
        if self.pause_until.is_some() && !matches!(action, Pause | Resume) {
            return false;
        }
        let confirmed =
            self.confirm == Some(action) && self.deadline.is_some_and(|t| t > Instant::now());
        self.clear_feedback();
        let destructive = matches!(action, Clear | Off)
            || (action == Pictures
                && self.pictures
                && self.rows.iter().any(|r| r.matches(Tab::Pictures)));
        if destructive && !confirmed {
            self.confirm = Some(action);
            self.deadline = Some(Instant::now() + Duration::from_secs(4));
            return false;
        }
        let (code, id) = match action {
            Filter(tab) => {
                self.tab = tab;
                self.settings = false;
                return true;
            }
            Settings => {
                self.settings = !self.settings;
                return false;
            }
            Start => {
                if crate::shell::open_bar("--host-only").is_err() {
                    self.fail("The Windual toolbar is missing.");
                }
                return false;
            }
            Enable(true) => (1, 0),
            Enable(false) => (9, 0),
            Off => (2, 0),
            Pictures => (3, 0),
            Mask => (4, 0),
            Copy(id) => (5, id),
            Forget(id) => (6, id),
            Clear => (7, 0),
            Pause => (11, 0),
            Resume => (12, 0),
        };
        if !self.ready
            || !self
                .link
                .as_ref()
                .is_some_and(|link| peer(link.bar) && link.request(code, id))
        {
            *self = Self::default();
            self.fail("The toolbar is unavailable. Try again.");
        } else if action == Pause {
            // Drop the old view immediately, before the asynchronous reply.
            self.rows.clear();
            self.settings = false;
            self.pause_until = Some(Instant::now() + Duration::from_secs(600));
        }
        matches!(action, Off | Clear | Enable(_) | Copy(_) | Pause | Resume)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    fn packet() -> Vec<u8> {
        let mut b = Vec::new();
        for v in [
            1u32, 1, 2, 3, 4, 5, 6, 7, 8, 3, 5, 3, 5, 482, 0, 0, 0, 0, 0, 5,
        ] {
            b.extend(v.to_le_bytes());
        }
        b.extend(b"hello");
        for v in [4u32, 40, 0, 0, 0, 0, 2, 0, 3, 70, 640, 480, 2, 1, 1, 8] {
            b.extend(v.to_le_bytes());
        }
        b.extend([1, 2, 3, 4, 5, 6, 7, 8]);
        b
    }
    #[test]
    fn pause_packet_cannot_carry_a_preview() {
        let mut b = packet();
        b.truncate(48);
        b[0] = 2;
        b[40..48].fill(0);
        b.extend(600u32.to_le_bytes());
        let paused = Snapshot::parse(&b).unwrap();
        assert_eq!(paused.pause_seconds, Some(600));
        assert!(paused.rows.is_empty());
        for (at, v) in [(36, 0u32), (40, 1), (44, 1), (48, 601), (48, 0), (0, 3)] {
            let mut bad = b.clone();
            bad[at..at + 4].copy_from_slice(&v.to_le_bytes());
            assert!(Snapshot::parse(&bad).is_none());
        }
        b.push(0);
        assert!(Snapshot::parse(&b).is_none());
    }
    #[test]
    fn decode_bounded_clipboard_snapshots() {
        let bytes = packet();
        let msg = Snapshot::parse(&bytes).unwrap();
        assert_eq!(msg.copied, 5);
        assert!(matches!(msg.rows[1].content, Content::Hidden));
        assert_eq!(msg.rows.iter().filter(|r| r.matches(Tab::Text)).count(), 2);
        assert_eq!(
            msg.rows.iter().filter(|r| r.matches(Tab::Pictures)).count(),
            1
        );
        for n in 0..bytes.len() {
            assert!(Snapshot::parse(&bytes[..n]).is_none());
        }
        for (offset, value) in [
            (0, 2u32),
            (36, 1),
            (36, 7),
            (36, 2),
            (36, 19),
            (40, 6),
            (44, 500),
            (48, 0),
            (52, 1440),
            (64, 55),
            (72, 2),
            (76, 641),
            (85, 5),
            (109, 1),
            (113, 4),
            (125, u32::MAX),
            (133, 129),
            (137, 81),
            (141, 0),
        ] {
            let mut b = bytes.clone();
            b[offset..offset + 4].copy_from_slice(&value.to_le_bytes());
            assert!(Snapshot::parse(&b).is_none(), "bad header at {offset}");
        }
        let mut b = bytes.clone();
        b[80] = 0xff;
        assert!(Snapshot::parse(&b).is_none());
        let mut b = bytes.clone();
        b.push(0);
        assert!(Snapshot::parse(&b).is_none());
        let mut b = bytes;
        b.truncate(48);
        b[36..48].fill(0);
        assert!(Snapshot::parse(&b).unwrap().rows.is_empty());
    }
    #[test]
    fn toolbar_clipboard_fixture_if_present() {
        let Some(path) = std::env::var_os("WINDUAL_CLIP_TEST_INPUT") else {
            return;
        };
        let data = std::fs::read(path).unwrap();
        let msg = Snapshot::parse(&data).unwrap();
        assert_eq!(msg.rows.len(), 3);
        assert!(matches!(
            msg.rows[0].content,
            Content::Image {
                width: 320,
                height: 160,
                tw: 128,
                th: 64,
                ..
            }
        ));
        assert!(matches!(msg.rows[1].content, Content::Hidden));
        assert!(matches!(&msg.rows[2].content,Content::Text(s) if s=="First line Second line"));
    }
    #[test]
    fn destructive_actions_need_confirmation_and_hiding_drops_previews() {
        let mut board = Board {
            ready: true,
            enabled: true,
            pictures: true,
            rows: Snapshot::parse(&packet()).unwrap().rows,
            ..Default::default()
        };
        for action in [Action::Off, Action::Pictures, Action::Clear] {
            assert!(!board.act(action));
            assert_eq!(board.confirm, Some(action));
            assert_eq!(board.rows.len(), 3);
            assert!(board.act(Action::Filter(Tab::All)));
            assert!(board.confirm.is_none());
        }
        assert!(board.tick(HWND::default(), false));
        assert!(!board.ready && board.rows.is_empty());
    }
}
