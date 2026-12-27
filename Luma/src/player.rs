//! The music widget shares the toolbar's playback source and queue.
//! The mapping exists only in memory in this Windows session.
use windows::{
    core::w,
    Win32::{
        Foundation::{CloseHandle, WAIT_ABANDONED, WAIT_OBJECT_0},
        System::{Memory::*, SystemInformation::GetTickCount, Threading::*},
    },
};

#[derive(Default)]
pub struct Track {
    pub connected: bool,
    pub flags: u32,
    pub at: f64,
    pub duration: f64,
    pub title: String,
    pub artist: String,
    pub source: String,
    pub art: Vec<u8>,
}
const LEN: usize = 768 + 128 * 128 * 4;
fn read_text(bytes: &[u8]) -> String {
    let text: Vec<u16> = bytes
        .chunks_exact(2)
        .map(|b| u16::from_le_bytes([b[0], b[1]]))
        .take_while(|u| *u != 0)
        .collect();
    String::from_utf16_lossy(&text).replace(['\n', '\r'], " ")
}
impl Track {
    pub fn refresh(&mut self, command: u8) -> bool {
        let success = unsafe { self.exchange(command) }.unwrap_or(false);
        if !success {
            *self = Self::default();
        }
        success
    }
    unsafe fn exchange(&mut self, command: u8) -> Option<bool> {
        #[cfg(not(debug_assertions))]
        let (lock, file) = (
            w!("Local\\Windual_MusicLock_1"),
            w!("Local\\Windual_Music_1"),
        );
        #[cfg(debug_assertions)]
        let (lock, file) = (
            w!("Local\\Windual_MusicLock_1_Test"),
            w!("Local\\Windual_Music_1_Test"),
        );
        let gate = OpenMutexW(SYNCHRONIZATION_ACCESS_RIGHTS(0x100001), false, lock).ok()?;
        if !matches!(
            WaitForSingleObject(gate, if command > 0 { 30 } else { 3 }),
            WAIT_OBJECT_0 | WAIT_ABANDONED
        ) {
            let _ = CloseHandle(gate);
            return Some(self.connected);
        }
        let mut ok = false;
        if let Ok(mapping) = OpenFileMappingW(FILE_MAP_WRITE.0, false, file) {
            let view = MapViewOfFile(mapping, FILE_MAP_WRITE, 0, 0, LEN);
            if !view.Value.is_null() {
                // Hardware Bar holds the same mutex around all access and
                // validates the command. No pointer leaves this transaction.
                let data = std::slice::from_raw_parts_mut(view.Value.cast::<u8>(), LEN);
                if &data[..4] == b"1UMW" {
                    data[4..8].copy_from_slice(&GetTickCount().to_le_bytes());
                    if command > 0 && command <= 4 {
                        data[8..12].copy_from_slice(&(command as u32).to_le_bytes());
                    }
                    *self = Self::parse(data);
                    ok = true;
                }
                let _ = UnmapViewOfFile(view);
            }
            let _ = CloseHandle(mapping);
        }
        let _ = ReleaseMutex(gate);
        let _ = CloseHandle(gate);
        Some(ok)
    }
    fn parse(data: &[u8]) -> Self {
        let duration = f64::from_le_bytes(data[24..32].try_into().unwrap());
        let duration = if (0.0..=2_592_000.).contains(&duration) {
            duration
        } else {
            0.
        };
        let at = f64::from_le_bytes(data[16..24].try_into().unwrap());
        Self {
            connected: true,
            flags: u32::from_le_bytes(data[12..16].try_into().unwrap()) & 31,
            duration,
            at: if at.is_finite() {
                at.clamp(0., duration)
            } else {
                0.
            },
            title: read_text(&data[32..352]),
            artist: read_text(&data[352..592]),
            source: read_text(&data[592..720]),
            art: if data[720..724] != [0, 0, 0, 0] {
                data[768..].to_vec()
            } else {
                Vec::new()
            },
        }
    }
}
pub fn stamp(value: f64) -> String {
    let seconds = value as u32;
    if seconds >= 3600 {
        format!(
            "{}:{:02}:{:02}",
            seconds / 3600,
            seconds / 60 % 60,
            seconds % 60
        )
    } else {
        format!("{}:{:02}", seconds / 60, seconds % 60)
    }
}
#[test]
fn bridge_text_and_timeline() {
    let mut data = vec![0; LEN];
    data[12] = 11;
    data[16..24].copy_from_slice(&319f64.to_le_bytes());
    data[24..32].copy_from_slice(&287f64.to_le_bytes());
    for (i, u) in "Demo 音樂".encode_utf16().enumerate() {
        data[32 + i * 2..34 + i * 2].copy_from_slice(&u.to_le_bytes());
    }
    let result = Track::parse(&data);
    assert_eq!(result.title, "Demo 音樂");
    assert_eq!(result.flags, 11);
    assert_eq!(stamp(result.at), "4:47");
    assert!(result.art.is_empty());
}
