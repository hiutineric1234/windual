//! MP4 capture. The worker owns Media Foundation and the optional audio clients.
//! The UI keeps a small poster and owns the lifetime of the cached movie.
mod audio;
mod encoder;
mod files;
mod recording;
pub use files::save_as;
pub use recording::{record, Clip, Progress};

use crate::screen::Area;

pub const RATE: u32 = 48_000;
pub const TICKS: u64 = 10_000_000;
pub type Reply<T> = Result<T, String>;

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Sound {
    #[default]
    Silent,
    System,
    Mic,
    Both,
}
impl Sound {
    pub fn label(self) -> &'static str {
        match self {
            Self::Silent => "Silent",
            Self::System => "System audio",
            Self::Mic => "Microphone",
            Self::Both => "Both",
        }
    }
    pub fn system(self) -> bool {
        matches!(self, Self::System | Self::Both)
    }
    pub fn mic(self) -> bool {
        matches!(self, Self::Mic | Self::Both)
    }
}

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Quality {
    Hd,
    Full,
    #[default]
    Original,
}
impl Quality {
    pub fn label(self) -> &'static str {
        match self {
            Self::Hd => "720p",
            Self::Full => "1080p",
            Self::Original => "Original",
        }
    }
    fn limits(self) -> (i32, i32) {
        match self {
            Self::Hd => (1280, 720),
            Self::Full => (1920, 1080),
            Self::Original => (3840, 2160),
        }
    }
}
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Options {
    pub sound: Sound,
    pub quality: Quality,
    pub fps: u32,
}
impl Default for Options {
    fn default() -> Self {
        Self {
            sound: Sound::Silent,
            quality: Quality::Original,
            fps: 30,
        }
    }
}

#[derive(Clone, Copy, Debug)]
pub struct Format {
    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub sound: Sound,
}
impl Options {
    pub fn format(self, area: Area) -> Format {
        let (long, short) = self.quality.limits();
        let (x, y) = if area.w >= area.h {
            (long, short)
        } else {
            (short, long)
        };
        let scale = (x as f64 / area.w.max(1) as f64)
            .min(y as f64 / area.h.max(1) as f64)
            .min(1.);
        let even = |n: i32| {
            ((n as f64 * scale * 0.5).round() as u32 * 2)
                .min(n.max(2) as u32 & !1)
                .max(2)
        };
        Format {
            width: even(area.w),
            height: even(area.h),
            fps: self.fps.clamp(10, 60),
            sound: self.sound,
        }
    }
}
impl Format {
    fn bit_rate(self) -> u32 {
        // Give fine text more headroom than a low-motion webcam stream.
        (self.width as u64 * self.height as u64 * (self.fps + 30) as u64 / 12)
            .clamp(1_200_000, 52_000_000) as u32
    }
    pub fn size(self) -> (i32, i32) {
        (self.width as i32, self.height as i32)
    }
}
pub fn clock(ms: u64) -> String {
    let seconds = ms / 1000;
    if seconds >= 3600 {
        format!(
            "{}:{:02}:{:02}",
            seconds / 3600,
            seconds / 60 % 60,
            seconds % 60
        )
    } else {
        format!("{:02}:{:02}", seconds / 60, seconds % 60)
    }
}
#[cfg(test)]
mod tests;
