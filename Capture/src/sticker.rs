//! WhatsApp image export. Preserves the crop and duration. A transparent
//! margin fits any aspect ratio inside the square without stretching it.
use crate::{document::Document, screen::Image};
use libwebp_sys::*;
use std::ptr::{null, null_mut};

const SIDE: usize = 512;
const INNER: usize = 480;
pub const LIMIT: u32 = 10_000;
const ANIM_BYTES: usize = 500_000;
const STATIC_BYTES: usize = 100_000;
type Reply<T> = Result<T, String>;

struct Picture(WebPPicture);
impl Picture {
    fn import(w: u32, h: u32, bgra: &[u8]) -> Reply<Self> {
        if w == 0 || h == 0 || w > 16383 || h > 16383 || bgra.len() != w as usize * h as usize * 4 {
            return Err("Invalid sticker frame.".into());
        }
        let mut p = Self(WebPPicture::new().map_err(|_| "Could not prepare a sticker.")?);
        p.0.width = w as i32;
        p.0.height = h as i32;
        p.0.use_argb = 1;
        if unsafe { WebPPictureImportBGRA(&mut p.0, bgra.as_ptr(), (w * 4) as i32) } == 0 {
            return Err("Could not read a sticker frame.".into());
        }
        Ok(p)
    }
}
impl Drop for Picture {
    fn drop(&mut self) {
        unsafe { WebPPictureFree(&mut self.0) }
    }
}
struct Animation(*mut WebPAnimEncoder);
impl Drop for Animation {
    fn drop(&mut self) {
        unsafe { WebPAnimEncoderDelete(self.0) }
    }
}
struct Data(WebPData);
impl Drop for Data {
    fn drop(&mut self) {
        unsafe { WebPDataClear(&mut self.0) }
    }
}
struct Decoder(*mut WebPAnimDecoder);
impl Drop for Decoder {
    fn drop(&mut self) {
        unsafe { WebPAnimDecoderDelete(self.0) }
    }
}

pub fn square(image: &Image) -> Reply<Image> {
    let mut src = Picture::import(image.w, image.h, &image.pixels)?;
    let factor = INNER as f64 / image.w.max(image.h) as f64;
    let w = (image.w as f64 * factor).round().clamp(1., INNER as f64) as usize;
    let h = (image.h as f64 * factor).round().clamp(1., INNER as f64) as usize;
    let mut pixels = vec![0u8; SIDE * SIDE * 4];
    unsafe {
        if WebPPictureRescale(&mut src.0, w as i32, h as i32) == 0 || src.0.argb.is_null() {
            return Err("Could not resize a sticker.".into());
        }
        for y in 0..h {
            let i = ((y + (SIDE - h) / 2) * SIDE + (SIDE - w) / 2) * 4;
            let row = src.0.argb.add(y * src.0.argb_stride as usize).cast::<u8>();
            pixels[i..i + w * 4].copy_from_slice(std::slice::from_raw_parts(row, w * 4));
        }
    }
    Ok(Image {
        w: SIDE as u32,
        h: SIDE as u32,
        pixels,
    })
}
fn attempt(doc: &Document, times: &[(usize, u32)], quality: f32) -> Reply<Vec<u8>> {
    unsafe {
        let mut opts = std::mem::MaybeUninit::uninit();
        if WebPAnimEncoderOptionsInitInternal(opts.as_mut_ptr(), WEBP_MUX_ABI_VERSION as _) == 0 {
            return Err("The WebP encoder is unavailable.".into());
        }
        let mut opts: WebPAnimEncoderOptions = opts.assume_init();
        opts.anim_params.bgcolor = 0;
        opts.anim_params.loop_count = 0;
        let ptr =
            WebPAnimEncoderNewInternal(SIDE as i32, SIDE as i32, &opts, WEBP_MUX_ABI_VERSION as _);
        if ptr.is_null() {
            return Err("Could not initialize the WebP encoder.".into());
        }
        let encoder = Animation(ptr);
        let mut cfg = WebPConfig::new().map_err(|_| "Could not configure WebP.")?;
        cfg.quality = quality;
        cfg.method = 3;
        cfg.thread_level = 1;
        for &(index, stamp) in times {
            let frame = square(&doc.rendered(index)?)?;
            let mut picture = Picture::import(frame.w, frame.h, &frame.pixels)?;
            if WebPAnimEncoderAdd(encoder.0, &mut picture.0, stamp as i32, &cfg) == 0 {
                return Err("Could not encode a WebP frame.".into());
            }
        }
        let mut data = Data(WebPData::default());
        if WebPAnimEncoderAdd(encoder.0, null_mut(), doc.duration() as i32, null()) == 0
            || WebPAnimEncoderAssemble(encoder.0, &mut data.0) == 0
            || data.0.bytes.is_null()
        {
            return Err("The WebP animation could not be completed.".into());
        }
        Ok(std::slice::from_raw_parts(data.0.bytes, data.0.size).to_vec())
    }
}

// Validate the actual file, including the encoder's optimization of a
// motionless recording to a single, static WebP.
fn inspect(bytes: &[u8]) -> Reply<(u32, u32)> {
    let data = WebPData {
        bytes: bytes.as_ptr(),
        size: bytes.len(),
    };
    unsafe {
        let p = WebPAnimDecoderNew(&data, null());
        if p.is_null() {
            return Err("The finished WebP could not be read.".into());
        }
        let dec = Decoder(p);
        let mut info = WebPAnimInfo::default();
        if WebPAnimDecoderGetInfo(dec.0, &mut info) == 0
            || info.canvas_width != 512
            || info.canvas_height != 512
            || info.frame_count == 0
        {
            return Err("A sticker must have a 512 × 512 canvas.".into());
        }
        let mut end = 0;
        let mut frames = 0;
        while WebPAnimDecoderHasMoreFrames(dec.0) != 0 {
            let mut buf = null_mut();
            let mut t = 0;
            if WebPAnimDecoderGetNext(dec.0, &mut buf, &mut t) == 0
                || buf.is_null()
                || *buf.add(3) != 0
                || t > LIMIT as i32
                || (info.frame_count > 1 && t - end < 8)
            {
                return Err("The finished sticker failed the transparency or timing check.".into());
            }
            end = t;
            frames += 1;
        }
        if frames != info.frame_count {
            return Err("Incomplete sticker.".into());
        }
        Ok((frames, end.max(0) as u32))
    }
}
fn sample_times(times: &[(usize, u32)], count: usize) -> Vec<(usize, u32)> {
    if times.len() <= count {
        return times.to_vec();
    }
    (0..count)
        .map(|i| times[i * (times.len() - 1) / (count - 1)])
        .collect()
}
pub fn encode(doc: &Document) -> Reply<Vec<u8>> {
    if !doc.video() || doc.duration() > LIMIT {
        return Err("Trim the timeline to 10 seconds or less for a WhatsApp sticker.".into());
    }
    let mut ms = 0;
    let times: Vec<_> = (doc.first..=doc.last)
        .map(|i| {
            let t = ms;
            ms += doc.delay(i);
            (i, t)
        })
        .collect();
    let mut count = times.len();
    for quality in [84., 67., 52., 38., 24., 10., 2.] {
        let chosen = sample_times(&times, count);
        let bytes = attempt(doc, &chosen, quality)?;
        let (frames, duration) = inspect(&bytes)?;
        let max = if frames > 1 { ANIM_BYTES } else { STATIC_BYTES };
        if frames > 1 && duration != ms {
            return Err("The sticker duration changed during encoding.".into());
        }
        if bytes.len() <= max {
            return Ok(bytes);
        }
        // Reduce frame density instead of truncating motion or changing
        // playback speed. Keep the first and last sampled frames.
        if frames > 1 && count > 2 {
            let ratio = max as f64 / bytes.len() as f64;
            let target = (count as f64 * (ratio * 1.35).min(0.92)).ceil() as usize;
            count = target.clamp(2, count - 1);
            if quality <= 24. {
                count = 2;
            }
        }
    }
    Err("Sticker is still too large. Trim the clip or crop a smaller area.".into())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::document::{encode_frame, fixture, Edit};
    #[test]
    fn square_margin_aspect_and_still_budget() {
        let image = fixture(320, 160, 0);
        let out = square(&image).unwrap();
        assert_eq!((out.w, out.h), (512, 512));
        let alpha = |x: usize, y: usize| out.pixels[(y * 512 + x) * 4 + 3];
        assert_eq!(
            (
                alpha(15, 256),
                alpha(16, 256),
                alpha(256, 135),
                alpha(256, 136)
            ),
            (0, 255, 0, 255)
        );
        let doc = Document::clip(2, vec![encode_frame(&image)]).unwrap();
        let bytes = encode(&doc).unwrap();
        assert!(bytes.len() <= STATIC_BYTES);
        assert_eq!(inspect(&bytes).unwrap().0, 1);
    }
    #[test]
    fn detailed_recording_adapts_to_file_limit_without_shortening() {
        let mut seed = 89u32;
        let frames = (0..17)
            .map(|_| {
                let mut f = fixture(320, 320, 0);
                for pixel in f.pixels.chunks_exact_mut(4) {
                    seed ^= seed << 13;
                    seed ^= seed >> 17;
                    seed ^= seed << 5;
                    let color = seed as u8;
                    pixel.copy_from_slice(&[
                        color,
                        color.wrapping_mul(17),
                        color.wrapping_mul(31),
                        255,
                    ]);
                }
                encode_frame(&f)
            })
            .collect();
        let doc = Document::clip(2, frames).unwrap();
        let bytes = encode(&doc).unwrap();
        let (frames, duration) = inspect(&bytes).unwrap();
        println!(
            "VIDEO complex sticker {} bytes, {} frames, {} ms",
            bytes.len(),
            frames,
            duration
        );
        assert!(bytes.len() <= ANIM_BYTES && frames >= 2);
        assert_eq!(duration, 1700);
    }
    #[test]
    fn animated_sticker_roundtrip_and_ten_second_boundary() {
        let mut frames: Vec<_> = (0..5)
            .map(|i| encode_frame(&fixture(150, 190, i * 15)))
            .collect();
        for f in &mut frames {
            f.delay = 250;
        }
        let mut doc = Document::clip(1, frames).unwrap();
        assert!(encode(&doc).is_err());
        doc.apply(Edit::Trim(0, 3));
        let bytes = encode(&doc).unwrap();
        assert!(bytes.len() <= ANIM_BYTES);
        assert_eq!(inspect(&bytes).unwrap(), (4, 10000));
    }
}
