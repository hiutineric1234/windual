//! The Windows sink writer muxes H.264 video and optional stereo AAC directly to
//! disk. All of these COM objects live and die on the recording thread.
use super::{Format, Reply, Sound, RATE};
use std::{os::windows::ffi::OsStrExt, path::Path};
use windows::{
    core::{Result as WinResult, PCWSTR},
    Win32::{
        Media::MediaFoundation::*,
        System::Com::{CoInitializeEx, CoUninitialize, COINIT_MULTITHREADED},
    },
};

pub struct Media;
impl Media {
    pub fn start() -> Reply<Self> {
        unsafe {
            CoInitializeEx(None, COINIT_MULTITHREADED)
                .ok()
                .map_err(|e| e.to_string())?;
            if let Err(err) = MFStartup(MF_VERSION, MFSTARTUP_FULL) {
                CoUninitialize();
                return Err(format!(
                    "Windows Media Foundation could not start. Check the Media Feature Pack. {err}"
                ));
            }
        }
        Ok(Self)
    }
}
impl Drop for Media {
    fn drop(&mut self) {
        unsafe {
            let _ = MFShutdown();
            CoUninitialize();
        }
    }
}

fn pair(a: u32, b: u32) -> u64 {
    (a as u64) << 32 | b as u64
}

unsafe fn video_type(fmt: Format, output: bool) -> WinResult<IMFMediaType> {
    let ty = MFCreateMediaType()?;
    ty.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Video)?;
    let subtype = if output {
        MFVideoFormat_H264
    } else {
        MFVideoFormat_NV12
    };
    ty.SetGUID(&MF_MT_SUBTYPE, &subtype)?;
    ty.SetUINT64(&MF_MT_FRAME_SIZE, pair(fmt.width, fmt.height))?;
    ty.SetUINT64(&MF_MT_FRAME_RATE, pair(fmt.fps, 1))?;
    ty.SetUINT64(&MF_MT_PIXEL_ASPECT_RATIO, pair(1, 1))?;
    ty.SetUINT32(&MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive.0 as _)?;
    ty.SetUINT32(&MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709.0 as _)?;
    ty.SetUINT32(&MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235.0 as _)?;
    ty.SetUINT32(&MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709.0 as _)?;
    ty.SetUINT32(&MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709.0 as _)?;
    if output {
        ty.SetUINT32(&MF_MT_AVG_BITRATE, fmt.bit_rate())?;
        ty.SetUINT32(&MF_MT_MPEG2_PROFILE, eAVEncH264VProfile_Main.0 as _)?;
    } else {
        ty.SetUINT32(&MF_MT_DEFAULT_STRIDE, fmt.width)?;
        ty.SetUINT32(&MF_MT_ALL_SAMPLES_INDEPENDENT, 1)?;
        ty.SetUINT32(&MF_MT_FIXED_SIZE_SAMPLES, 1)?;
        ty.SetUINT32(&MF_MT_SAMPLE_SIZE, fmt.width * fmt.height * 3 / 2)?;
    }
    Ok(ty)
}
unsafe fn audio_type(output: bool) -> WinResult<IMFMediaType> {
    let ty = MFCreateMediaType()?;
    ty.SetGUID(&MF_MT_MAJOR_TYPE, &MFMediaType_Audio)?;
    let subtype = if output {
        MFAudioFormat_AAC
    } else {
        MFAudioFormat_PCM
    };
    ty.SetGUID(&MF_MT_SUBTYPE, &subtype)?;
    ty.SetUINT32(&MF_MT_AUDIO_NUM_CHANNELS, 2)?;
    ty.SetUINT32(&MF_MT_AUDIO_SAMPLES_PER_SECOND, RATE)?;
    ty.SetUINT32(&MF_MT_AUDIO_BITS_PER_SAMPLE, 16)?;
    if output {
        ty.SetUINT32(&MF_MT_AUDIO_AVG_BYTES_PER_SECOND, 20_000)?;
        ty.SetUINT32(&MF_MT_AAC_PAYLOAD_TYPE, 0)?;
    } else {
        ty.SetUINT32(&MF_MT_AUDIO_BLOCK_ALIGNMENT, 4)?;
        ty.SetUINT32(&MF_MT_AUDIO_AVG_BYTES_PER_SECOND, RATE * 4)?;
        ty.SetUINT32(&MF_MT_ALL_SAMPLES_INDEPENDENT, 1)?;
    }
    Ok(ty)
}
pub struct Writer {
    sink: IMFSinkWriter,
    video: u32,
    audio: Option<u32>,
    fmt: Format,
}
impl Writer {
    pub fn create(path: &Path, fmt: Format) -> Reply<Self> {
        let url: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
        let url = PCWSTR(url.as_ptr());
        unsafe {
            Self::open(url,fmt,true).or_else(|_| Self::open(url,fmt,false))
                .map_err(|err|format!("Could not start the Windows MP4 encoder at {} × {}. Try a smaller area or lower quality. {err}",fmt.width,fmt.height))
        }
    }
    unsafe fn open(url: PCWSTR, fmt: Format, prefer_device: bool) -> WinResult<Self> {
        let mut attrs = None;
        MFCreateAttributes(&mut attrs, 2)?;
        let attrs = attrs.unwrap();
        attrs.SetUINT32(
            &MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS,
            prefer_device as u32,
        )?;
        // Use the default sink throttling so a slow codec cannot queue the
        // entire recording in memory.
        let sink = MFCreateSinkWriterFromURL(url, None, &attrs)?;
        let video = sink.AddStream(&video_type(fmt, true)?)?;
        let audio = if fmt.sound != Sound::Silent {
            Some(sink.AddStream(&audio_type(true)?)?)
        } else {
            None
        };
        sink.SetInputMediaType(video, &video_type(fmt, false)?, None)?;
        if let Some(a) = audio {
            sink.SetInputMediaType(a, &audio_type(false)?, None)?;
        }
        sink.BeginWriting()?;
        Ok(Self {
            sink,
            video,
            audio,
            fmt,
        })
    }
    pub fn write_video(&self, pixels: &[u8], time: u64, duration: u64) -> Reply<()> {
        let (w, h) = (self.fmt.width as usize, self.fmt.height as usize);
        if pixels.len() != w * h * 4 {
            return Err("The video frame size changed.".into());
        }
        unsafe {
            self.write(self.video, time, duration, w * h * 3 / 2, |p| {
                nv12(pixels, p, w)
            })
            .map_err(|e| format!("Could not encode a video frame. {e}"))
        }
    }
    pub fn write_audio(&self, pcm: &[i16], time: u64, duration: u64) -> Reply<()> {
        let Some(stream) = self.audio else {
            return Ok(());
        };
        if pcm.is_empty() {
            return Ok(());
        }
        unsafe {
            let bytes =
                std::slice::from_raw_parts(pcm.as_ptr().cast::<u8>(), std::mem::size_of_val(pcm));
            self.write(stream, time, duration, bytes.len(), |p| {
                p.copy_from_slice(bytes)
            })
            .map_err(|e| format!("Could not encode audio. {e}"))
        }
    }
    unsafe fn write(
        &self,
        stream: u32,
        time: u64,
        duration: u64,
        len: usize,
        fill: impl FnOnce(&mut [u8]),
    ) -> WinResult<()> {
        let buf = MFCreateMemoryBuffer(len as u32)?;
        let mut ptr = std::ptr::null_mut();
        buf.Lock(&mut ptr, None, None)?;
        fill(std::slice::from_raw_parts_mut(ptr, len));
        buf.Unlock()?;
        buf.SetCurrentLength(len as u32)?;
        let sample = MFCreateSample()?;
        sample.AddBuffer(&buf)?;
        sample.SetSampleTime(time as i64)?;
        sample.SetSampleDuration(duration.max(1) as i64)?;
        self.sink.WriteSample(stream, &sample)
    }
    pub fn finish(self) -> Reply<()> {
        unsafe { self.sink.Finalize() }.map_err(|e| format!("Could not finish the MP4. {e}"))
    }
}

// Top-down BGRA to studio-range BT.709. One chroma pair per 2 × 2 block.
// The capture dimensions are always even, with no extra row padding.
pub(super) fn nv12(src: &[u8], out: &mut [u8], width: usize) {
    let (y, uv) = out.split_at_mut(src.len() / 4);
    for (rgb, lum) in src.chunks_exact(4).zip(y.iter_mut()) {
        *lum = ((47 * rgb[2] as i32 + 157 * rgb[1] as i32 + 16 * rgb[0] as i32 + 128) / 256 + 16)
            as u8;
    }
    for (two, chroma) in src.chunks_exact(width * 8).zip(uv.chunks_exact_mut(width)) {
        let (above, below) = two.split_at(width * 4);
        for ((a, b), pair) in above
            .chunks_exact(8)
            .zip(below.chunks_exact(8))
            .zip(chroma.chunks_exact_mut(2))
        {
            let sum = |i: usize| a[i] as i32 + a[i + 4] as i32 + b[i] as i32 + b[i + 4] as i32;
            let (r, g, b) = (sum(2), sum(1), sum(0));
            pair[0] = ((112 * b - 86 * g - 26 * r + (128 << 10) + 512) >> 10) as u8;
            pair[1] = ((112 * r - 102 * g - 10 * b + (128 << 10) + 512) >> 10) as u8;
        }
    }
}
