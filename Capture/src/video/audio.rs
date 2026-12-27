//! Default-device WASAPI capture. Neither endpoint is created in silent mode.
//! Each source supplies native packets, placed on one 48 kHz stereo clock.
use super::{encoder::Writer, Reply, Sound, RATE, TICKS};
use std::collections::VecDeque;
use windows::Win32::{
    Media::{
        Audio::*,
        MediaFoundation::{MFAudioFormat_Float, MFAudioFormat_PCM},
    },
    System::Com::{CoCreateInstance, CoTaskMemFree, CLSCTX_ALL},
};

type Stereo = [f32; 2];
#[derive(Clone, Copy)]
struct Pcm {
    rate: u32,
    channels: usize,
    stride: usize,
    bytes: usize,
    float: bool,
}
impl Pcm {
    unsafe fn parse(p: *const WAVEFORMATEX) -> Reply<Self> {
        if p.is_null() {
            return Err("This device has no audio format.".into());
        }
        let w = p.read_unaligned();
        let tag = if w.wFormatTag == 0xfffe && w.cbSize >= 22 {
            let guid = p.cast::<WAVEFORMATEXTENSIBLE>().read_unaligned().SubFormat;
            if guid == MFAudioFormat_PCM {
                1
            } else if guid == MFAudioFormat_Float {
                3
            } else {
                0
            }
        } else {
            w.wFormatTag
        };
        let channels = w.nChannels as usize;
        let rate = w.nSamplesPerSec;
        let stride = w.nBlockAlign as usize;
        let bits = w.wBitsPerSample;
        let bytes = bits as usize / 8;
        if !matches!((tag, bits), (1, 8 | 16 | 24 | 32) | (3, 32))
            || !(1..=32).contains(&channels)
            || !(8000..=768_000).contains(&rate)
            || stride < channels * bytes
            || stride > 256
        {
            return Err("This audio device does not offer a supported PCM format.".into());
        }
        Ok(Self {
            rate,
            channels,
            stride,
            bytes,
            float: tag == 3,
        })
    }
    fn value(self, b: &[u8]) -> f32 {
        match (self.float, self.bytes) {
            (true, 4) => {
                let x = f32::from_le_bytes([b[0], b[1], b[2], b[3]]);
                if x.is_finite() {
                    x.clamp(-1., 1.)
                } else {
                    0.
                }
            }
            (_, 1) => (b[0] as f32 - 128.) / 128.,
            (_, 2) => i16::from_le_bytes([b[0], b[1]]) as f32 / 32768.,
            (_, 3) => i32::from_le_bytes([0, b[0], b[1], b[2]]) as f32 / 2147483648.,
            (_, 4) => i32::from_le_bytes([b[0], b[1], b[2], b[3]]) as f32 / 2147483648.,
            _ => 0.,
        }
    }
    fn sample(self, bytes: &[u8], i: usize) -> Stereo {
        if bytes.is_empty() {
            return [0., 0.];
        }
        let frame = &bytes[i * self.stride..];
        let ch = |i: usize| self.value(&frame[i * self.bytes..]);
        match self.channels {
            1 => [ch(0); 2],
            2 => [ch(0), ch(1)],
            _ => {
                // Standard Windows 5.1/7.1 order. Preserve dialogue in the
                // center channel and fold the rear and side pairs to stereo.
                let center = if self.channels == 4 {
                    0.
                } else {
                    0.707 * ch(2)
                };
                let mut pair = [ch(0) + center, ch(1) + center];
                let first = if self.channels == 4 {
                    2
                } else if self.channels == 5 {
                    3
                } else {
                    4
                };
                for i in first..self.channels {
                    pair[(i - first) % 2] += 0.5 * ch(i);
                }
                [pair[0] * 0.6, pair[1] * 0.6]
            }
        }
    }
}

#[derive(Default)]
struct Track {
    queue: VecDeque<Stereo>,
    base: u64,
    next: Option<i64>,
    fraction: u64,
}
impl Track {
    fn restart(&mut self, at: u64) {
        self.base = at;
        self.next = None;
        self.fraction = 0;
        self.queue.clear();
    }
    fn add(&mut self, format: Pcm, bytes: &[u8], frames: usize, at: i64) {
        if frames == 0 {
            return;
        }
        // Timestamp jitter between successive device packets should not
        // insert or delete samples. Real gaps (including silent loopback)
        // are represented by zeroes on the presentation timeline.
        let start = self
            .next
            .filter(|next| next.abs_diff(at) < (RATE / 250) as u64)
            .unwrap_or(at);
        let rate = format.rate as u64;
        let scaled = frames as u64 * RATE as u64 + self.fraction;
        let count = (scaled / rate) as usize;
        self.fraction = scaled % rate;
        self.next = Some(start + count as i64);
        for n in 0..count {
            let pos = start + n as i64 - self.base as i64;
            if pos < 0 {
                continue;
            }
            if pos >= RATE as i64 * 2 {
                break;
            }
            let src = n as f64 * format.rate as f64 / RATE as f64;
            let i = (src as usize).min(frames - 1);
            let a = format.sample(bytes, i);
            let b = format.sample(bytes, (i + 1).min(frames - 1));
            let f = src.fract() as f32;
            let pos = pos as usize;
            if self.queue.len() <= pos {
                self.queue.resize(pos + 1, [0., 0.]);
            }
            self.queue[pos] = [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f];
        }
    }
    fn pop(&mut self) -> Stereo {
        self.base += 1;
        self.queue.pop_front().unwrap_or([0., 0.])
    }
}

struct Endpoint {
    capture: IAudioCaptureClient,
    client: IAudioClient,
    format: Pcm,
    label: &'static str,
    track: Track,
}
impl Endpoint {
    fn open(devices: &IMMDeviceEnumerator, system: bool) -> Reply<Self> {
        let label = if system { "System audio" } else { "Microphone" };
        let info = |e: windows::core::Error| {
            if system {
                format!(
                    "System audio is unavailable. Check the default speakers or choose Silent. {e}"
                )
            } else {
                format!("Microphone unavailable. Check your default input and Windows microphone access for desktop apps, or choose Silent. {e}")
            }
        };
        unsafe {
            let device = devices
                .GetDefaultAudioEndpoint(if system { eRender } else { eCapture }, eConsole)
                .map_err(info)?;
            let client: IAudioClient = device.Activate(CLSCTX_ALL, None).map_err(info)?;
            let raw = client.GetMixFormat().map_err(info)?;
            let parsed = Pcm::parse(raw);
            let flags = if system {
                AUDCLNT_STREAMFLAGS_LOOPBACK
            } else {
                0
            };
            let init = client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 5_000_000, 0, raw, None);
            CoTaskMemFree(Some(raw.cast()));
            let format = parsed?;
            init.map_err(info)?;
            let capture = client.GetService::<IAudioCaptureClient>().map_err(info)?;
            Ok(Self {
                capture,
                client,
                format,
                label,
                track: Track::default(),
            })
        }
    }
    fn read(&mut self, epoch: i64, now: i64) -> Reply<()> {
        let fail = |e: windows::core::Error| format!("{} stopped responding. {e}", self.label);
        unsafe {
            // Bound each pass even if a busy endpoint keeps producing data.
            for _ in 0..128 {
                if self.capture.GetNextPacketSize().map_err(fail)? == 0 {
                    break;
                }
                let (mut data, mut frames, mut flags, mut stamp) = (std::ptr::null_mut(), 0, 0, 0);
                self.capture
                    .GetBuffer(&mut data, &mut frames, &mut flags, None, Some(&mut stamp))
                    .map_err(fail)?;
                if frames == 0 {
                    break;
                }
                let dur = frames as i64 * TICKS as i64 / self.format.rate as i64;
                let stamp = if flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR.0 as u32 != 0
                    || stamp == 0
                    || (stamp as i64).abs_diff(now) > TICKS * 2
                {
                    now - dur
                } else {
                    stamp as i64
                };
                let pos = ((stamp - epoch) as i128 * RATE as i128 / TICKS as i128) as i64;
                let silent = flags & AUDCLNT_BUFFERFLAGS_SILENT.0 as u32 != 0 || data.is_null();
                let buf = if silent {
                    &[][..]
                } else {
                    std::slice::from_raw_parts(data, frames as usize * self.format.stride)
                };
                self.track.add(self.format, buf, frames as usize, pos);
                self.capture.ReleaseBuffer(frames).map_err(fail)?;
            }
        }
        Ok(())
    }
}
impl Drop for Endpoint {
    fn drop(&mut self) {
        unsafe {
            let _ = self.client.Stop();
        }
    }
}
fn quantize(x: f32) -> i16 {
    (x.clamp(-1., 1.) * 32767.).round() as i16
}
fn mix(left: Stereo, right: Option<Stereo>) -> [i16; 2] {
    let sample = |i: usize| {
        let x = if let Some(b) = right {
            (left[i] + b[i]) * 0.65
        } else {
            left[i]
        };
        quantize(x)
    };
    [sample(0), sample(1)]
}

pub struct Audio {
    inputs: Vec<Endpoint>,
    written: u64,
    pcm: Vec<i16>,
}
impl Audio {
    pub fn open(mode: Sound) -> Reply<Self> {
        let mut inputs = vec![];
        if mode != Sound::Silent {
            let devices: IMMDeviceEnumerator =
                unsafe { CoCreateInstance(&MMDeviceEnumerator, None, CLSCTX_ALL) }
                    .map_err(|e| format!("Windows audio is unavailable. {e}"))?;
            if mode.system() {
                inputs.push(Endpoint::open(&devices, true)?);
            }
            if mode.mic() {
                inputs.push(Endpoint::open(&devices, false)?);
            }
        }
        Ok(Self {
            inputs,
            written: 0,
            pcm: Vec::with_capacity(2048),
        })
    }
    pub fn start(&mut self) -> Reply<()> {
        for input in &mut self.inputs {
            input.track.restart(self.written);
            unsafe { input.client.Start() }
                .map_err(|e| format!("Could not start {}. {e}", input.label))?;
        }
        Ok(())
    }
    pub fn stop(&mut self) {
        for input in &self.inputs {
            unsafe {
                let _ = input.client.Stop();
                let _ = input.client.Reset();
            }
        }
    }
    pub fn poll(&mut self, epoch: i64, now: i64) -> Reply<()> {
        for input in &mut self.inputs {
            input.read(epoch, now)?;
        }
        Ok(())
    }
    pub fn flush(&mut self, writer: &Writer, until: u64) -> Reply<()> {
        if self.inputs.is_empty() {
            return Ok(());
        }
        let end = until * RATE as u64 / TICKS;
        while self.written < end {
            let frames = (end - self.written).min(1024) as usize;
            self.pcm.clear();
            for _ in 0..frames {
                let a = self.inputs[0].track.pop();
                let b = self.inputs.get_mut(1).map(|x| x.track.pop());
                self.pcm.extend(mix(a, b));
            }
            let start = self.written * TICKS / RATE as u64;
            self.written += frames as u64;
            writer.write_audio(&self.pcm, start, self.written * TICKS / RATE as u64 - start)?;
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn mix_loopback_and_microphone_with_gaps_and_different_rates() {
        let format = Pcm {
            rate: 44100,
            channels: 1,
            stride: 2,
            bytes: 2,
            float: false,
        };
        let mono = [0u8, 64].repeat(441);
        let mut a = Track::default();
        a.add(format, &mono, 441, 48);
        assert_eq!(a.queue.len(), 528);
        for _ in 0..48 {
            assert_eq!(a.pop(), [0., 0.])
        }
        let mut b = Track::default();
        let stereo = [0.25f32.to_le_bytes(), (-0.5f32).to_le_bytes()]
            .concat()
            .repeat(480);
        b.add(
            Pcm {
                rate: 48000,
                channels: 2,
                stride: 8,
                bytes: 4,
                float: true,
            },
            &stereo,
            480,
            0,
        );
        let sample = mix(a.pop(), Some(b.pop()));
        assert!((sample[0] as i32 - 15974).abs() < 4 && sample[1] == 0);
        assert_eq!(mix([1., -1.], Some([1., -1.])), [32767, -32767]);
        assert!(Audio::open(Sound::Silent).unwrap().inputs.is_empty());
        assert!(Sound::System.system() && !Sound::System.mic());
        assert!(Sound::Mic.mic() && !Sound::Mic.system());
        assert!(Sound::Both.mic() && Sound::Both.system());
    }
    #[test]
    fn bounded_queue_and_clock_reset_after_pause() {
        let mut a = Track::default();
        let format = Pcm {
            rate: 96000,
            channels: 2,
            stride: 8,
            bytes: 4,
            float: true,
        };
        a.add(format, &[], 960, 10_000_000);
        assert!(a.queue.is_empty());
        a.restart(48000);
        a.add(format, &[], 960, 48000);
        assert_eq!(a.queue.len(), 480);
        a.restart(50000);
        assert_eq!(a.pop(), [0., 0.]);
        assert_eq!(a.base, 50001);
    }
}
