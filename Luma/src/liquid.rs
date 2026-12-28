//! Windual's adapter around the portable reference renderer. Only the supplied
//! source is read. It can be a wallpaper, local artwork or Capture's frozen frame.
use super::Lens as Shape;
use windual_optics::{Backdrop, Lens, Material};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Source {
    Auto,
    Artwork,
    Wallpaper,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Finish {
    pub enabled: bool,
    pub light_tint: bool,
    pub refraction: bool,
    pub source: Source,
}
impl Finish {
    pub const DEFAULT: Self = Self {
        enabled: true,
        light_tint: true,
        refraction: true,
        source: Source::Auto,
    };

    // These fields extend appearance-v1. Each client still owns its policy
    // for transparency, reduced motion, high contrast and local overrides.
    pub fn parse(v: &serde_json::Value) -> Option<Self> {
        if v.get("version")?.as_u64()? != 1 {
            return None;
        }
        let flag = |name: &str| v.get(name).map_or(Some(true), |x| x.as_bool());
        Some(Self {
            enabled: flag("liquidGlass")?,
            light_tint: flag("lightTint")?,
            refraction: flag("refraction")?,
            source: match v.get("glassSource").map_or(Some("auto"), |x| x.as_str())? {
                "auto" => Source::Auto,
                "afterglow" => Source::Artwork,
                "wallpaper" => Source::Wallpaper,
                _ => return None,
            },
        })
    }
}

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct Surface {
    pub shape: Shape,
    pub header: f32, // logical pixels
    pub finish: Finish,
}

pub const MAX_PIXELS: usize = 1_048_576;

fn rgb(value: u32) -> [u8; 3] {
    let [_, r, g, b] = value.to_be_bytes();
    [r, g, b]
}

impl Surface {
    pub fn byte_len(self) -> Option<usize> {
        let n = self.shape.size()?;
        (self.finish.enabled
            && n <= MAX_PIXELS * 4
            && self.shape.radius <= 32768. * self.shape.scale
            && (0.0..=32768.).contains(&self.header))
        .then_some(n)
    }

    pub fn lens(self) -> Option<Lens> {
        self.byte_len()?;
        let s = self.shape;
        let short = s.width.min(s.height) as f32 / s.scale;
        let depth = (short / 86.).clamp(0.16, 1.);
        let m = Material {
            radius: s.radius / s.scale,
            header: self.header,
            bevel: 15.5 * depth,
            displacement: 20. * depth,
            light_tint: self.finish.light_tint,
            refraction: self.finish.refraction,
            accent: rgb(s.accent),
            secondary: rgb(s.secondary),
        };
        Lens::new(s.width as usize, s.height as usize, s.scale, m).ok()
    }

    /// Keep the reference lighting on dark surfaces. Compress highlights under
    /// foreground text on bright wallpaper, leaving the polished rim intact.
    /// Apply the DWM coverage exactly once to all premultiplied channels.
    pub fn grade(self, pixels: &mut [u8], coverage: u8) {
        let s = self.shape;
        let w = s.width as usize;
        let h = s.height as usize;
        let edge = (2.5 * s.scale).ceil() as usize;
        let feather = (4.0 * s.scale).ceil() as usize;
        let radius = s.radius.round().clamp(0., w.min(h) as f32 / 2.) as usize;
        let frost = [0u32, 0, 70][s.material];
        // Preserve narrow highlights on otherwise dark backgrounds.
        let mut total = 0;
        let mut count = 0;
        for row in pixels
            .chunks_exact(w * 4)
            .skip(edge)
            .step_by((h / 18).max(1))
        {
            for p in row.chunks_exact(4).skip(edge).step_by((w / 32).max(1)) {
                if p[3] == 255 {
                    total += (19 * p[0] as u32 + 183 * p[1] as u32 + 54 * p[2] as u32) >> 8;
                    count += 1;
                }
            }
        }
        let room = 96u32.saturating_sub(total / count.max(1)).min(64);
        let knee = [65u32, 76, 60][s.material] + room / 2;
        let shoulder = 34 + room / 3;
        for (y, row) in pixels.chunks_exact_mut(w * 4).take(h).enumerate() {
            for (x, p) in row.chunks_exact_mut(4).enumerate() {
                if p[3] == 0 {
                    continue;
                }
                let dx = x.min(w - x - 1);
                let dy = y.min(h - y - 1);
                if dx.min(dy) >= edge && p[3] == 255 {
                    let light = (19 * p[0] as u32 + 183 * p[1] as u32 + 54 * p[2] as u32) >> 8;
                    let gain = if light > knee {
                        let excess = light - knee;
                        (knee + shoulder * excess / (shoulder + excess)) * 256 / light
                    } else {
                        256
                    };
                    if gain < 256 || frost > 0 {
                        let distance = if dx.max(dy) < radius {
                            let (u, v) = (radius - dx, radius - dy);
                            radius.saturating_sub(((u * u + v * v) as f32).sqrt() as usize)
                        } else {
                            dx.min(dy)
                        };
                        let amount =
                            (distance.saturating_sub(edge).min(feather) * 256 / feather) as u32;
                        for (c, blue) in p[..3].iter_mut().zip([60, 33, 19]) {
                            let raw = (*c as u32 * gain + 128) >> 8;
                            let toned = (raw * (256 - frost) + blue * frost + 128) >> 8;
                            *c = ((toned * amount + *c as u32 * (256 - amount) + 128) >> 8) as u8;
                        }
                    }
                }
                if coverage < 255 {
                    for c in p {
                        *c = ((*c as u32 * coverage as u32 + 127) / 255) as u8;
                    }
                }
            }
        }
    }

    /// One-shot input for small local surfaces. Trim a large immutable frame
    /// before preparing the blur, retaining a narrow margin for the filter.
    pub fn composite(
        self,
        source: &[u8],
        size: [usize; 2],
        stride: usize,
        at: [i32; 2],
        dst: &mut [u8],
        coverage: u8,
    ) -> Option<()> {
        let n = self.byte_len()?;
        let dst = dst.get_mut(..n)?;
        let [sw, sh] = size;
        let (x, y) = (usize::try_from(at[0]).ok()?, usize::try_from(at[1]).ok()?);
        let (w, h) = (self.shape.width as usize, self.shape.height as usize);
        if sw > 32768
            || sh > 32768
            || x.checked_add(w)? > sw
            || y.checked_add(h)? > sh
            || stride < sw * 4
            || stride.checked_mul(sh - 1)?.checked_add(sw * 4)? > source.len()
        {
            return None;
        }
        let margin = (11.2 * self.shape.scale).ceil() as usize;
        let (left, top) = (x.saturating_sub(margin), y.saturating_sub(margin));
        let (right, bottom) = ((x + w + margin).min(sw), (y + h + margin).min(sh));
        let start = top * stride + left * 4;
        let bg = Backdrop::new(
            right - left,
            bottom - top,
            stride,
            &source[start..],
            self.shape.scale,
        )
        .ok()?;
        self.lens()?.draw(&bg, x - left, y - top, dst).ok()?;
        self.grade(dst, coverage);
        Some(())
    }
}

/// Transparent glass for the floating or docked toolbar and its panels.
/// Windows composes the live backdrop. This call never opens an image or
/// reads pixels from a desktop, a window, or the output buffer.
///
/// # Safety
/// The caller provides a writable, tightly packed BGRA buffer for this call.
/// The address is never retained.
#[no_mangle]
pub unsafe extern "C" fn windual_overlay_v1(
    dst: *mut u8,
    bytes: usize,
    width: u32,
    height: u32,
    radius: f32,
    scale: f32,
    accent: u32,
    secondary: u32,
    material: u32,
    flags: u32,
    color: u32,
    density: u32,
    reflection: u32,
) -> i32 {
    let surface = Surface {
        shape: Shape {
            width,
            height,
            radius,
            scale,
            accent,
            secondary,
            material: material as usize,
        },
        header: 0.,
        finish: Finish {
            light_tint: flags & 1 != 0,
            refraction: flags & 2 != 0,
            ..Finish::DEFAULT
        },
    };
    if dst.is_null()
        || flags > 3
        || density > 255
        || reflection > 255
        || surface.byte_len() != Some(bytes)
        || (dst as usize).checked_add(bytes).is_none()
    {
        return 0;
    }
    let Some(lens) = surface.lens() else {
        return 0;
    };
    let output = unsafe { std::slice::from_raw_parts_mut(dst, bytes) };
    lens.overlay(output, rgb(color), density as u8, reflection as u8)
        .is_ok() as i32
}

/// Optional toolbar ABI. All dimensions and the radius are device pixels.
/// The top-down source has a byte stride, the destination is tightly packed.
/// Flags 1 and 2 enable light tint and refraction respectively.
///
/// # Safety
/// The caller owns valid read-only source and writable destination allocations
/// for this call. Neither pointer is retained. Buffers must not overlap.
#[no_mangle]
pub unsafe extern "C" fn windual_lens_v2(
    src: *const u8,
    src_len: usize,
    sw: u32,
    sh: u32,
    stride: usize,
    x: i32,
    y: i32,
    dst: *mut u8,
    dst_len: usize,
    width: u32,
    height: u32,
    radius: f32,
    scale: f32,
    accent: u32,
    secondary: u32,
    material: u32,
    flags: u32,
    coverage: u32,
) -> i32 {
    let surface = Surface {
        shape: Shape {
            width,
            height,
            radius,
            scale,
            accent,
            secondary,
            material: material as usize,
        },
        header: 0.,
        finish: Finish {
            light_tint: flags & 1 != 0,
            refraction: flags & 2 != 0,
            ..Finish::DEFAULT
        },
    };
    if src.is_null()
        || dst.is_null()
        || flags > 3
        || coverage > 255
        || src_len == 0
        || src_len > 160_000_000
        || surface.byte_len() != Some(dst_len)
        || stride < (sw as usize).saturating_mul(4)
        || !(1..=32768).contains(&sw)
        || !(1..=32768).contains(&sh)
        || stride
            .checked_mul(sh as usize - 1)
            .and_then(|n| n.checked_add(sw as usize * 4))
            .is_none_or(|end| end > src_len)
    {
        return 0;
    }
    let (a, b) = (src as usize, dst as usize);
    let (Some(sa), Some(db)) = (a.checked_add(src_len), b.checked_add(dst_len)) else {
        return 0;
    };
    if a < db && b < sa {
        return 0;
    }
    let source = unsafe { std::slice::from_raw_parts(src, src_len) };
    let out = unsafe { std::slice::from_raw_parts_mut(dst, dst_len) };
    surface
        .composite(
            source,
            [sw as usize, sh as usize],
            stride,
            [x, y],
            out,
            coverage as u8,
        )
        .is_some() as i32
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn pure_overlay_checks_lengths_and_leaves_the_body_translucent() {
        let mut pixels = vec![187; 82 * 130 * 4];
        let n = pixels.len();
        let p = pixels.as_mut_ptr();
        let run = |dst, size, flags, density, shine| unsafe {
            windual_overlay_v1(
                dst, size, 82, 130, 18., 0.85, 0xadddff, 0xb898ff, 0, flags, 0x111421, density,
                shine,
            )
        };
        assert_eq!(run(std::ptr::null_mut(), n, 3, 96, 83), 0);
        assert_eq!(run(p, n - 1, 3, 96, 83), 0);
        assert_eq!(run(p, n, 4, 96, 83), 0);
        assert_eq!(run(p, n, 3, 256, 83), 0);
        assert_eq!(run(p, n, 3, 96, 256), 0);
        assert!(pixels.iter().all(|x| *x == 187));
        assert_eq!(run(p, n, 3, 96, 83), 1);
        assert_eq!(&pixels[..4], &[0; 4]);
        assert!((96..136).contains(&pixels[(65 * 82 + 41) * 4 + 3]));
        assert!(pixels
            .chunks_exact(4)
            .all(|p| p[..3].iter().all(|c| *c <= p[3])));
    }

    #[test]
    fn checked_abi_and_source_stride() {
        let mut src = vec![0; 256 * 48];
        for (i, p) in src.chunks_exact_mut(4).enumerate() {
            p.copy_from_slice(&[(i % 64 * 3) as u8, (i / 64 * 2) as u8, 65, 255]);
        }
        let saved = src.clone();
        let mut dst = vec![193u8; 40 * 30 * 4];
        let ptr = dst.as_mut_ptr();
        let run = |src: *const u8,
                   len: usize,
                   stride: usize,
                   x: i32,
                   y: i32,
                   dst: *mut u8,
                   n: usize,
                   scale: f32,
                   flags: u32| unsafe {
            windual_lens_v2(
                src, len, 59, 48, stride, x, y, dst, n, 40, 30, 9., scale, 0x7dccff, 0x69e5d1, 0,
                flags, 193,
            )
        };
        let (p, n, m) = (src.as_ptr(), src.len(), dst.len());
        for (x, y) in [(-1, 0), (0, -1), (20, 18), (19, 19), (i32::MAX, 1)] {
            assert_eq!(run(p, n, 256, x, y, ptr, m, 1., 3), 0);
        }
        for (stride, bytes) in [(235, n), (256, n - 21), (usize::MAX, n), (256, usize::MAX)] {
            assert_eq!(run(p, bytes, stride, 0, 0, ptr, m, 1., 3), 0);
        }
        for scale in [0., f32::INFINITY, f32::NAN, -1.] {
            assert_eq!(run(p, n, 256, 0, 0, ptr, m, scale, 3), 0);
        }
        assert_eq!(run(p, n, 256, 0, 0, ptr, m - 1, 1., 3), 0);
        assert_eq!(run(p, n, 256, 0, 0, ptr, m, 1., 4), 0);
        assert_eq!(run(std::ptr::null(), n, 256, 0, 0, ptr, m, 1., 3), 0);
        assert_eq!(run(p, n, 256, 0, 0, std::ptr::null_mut(), m, 1., 3), 0);
        assert_eq!(run(p, n, 256, 0, 0, src.as_mut_ptr(), m, 1., 3), 0);
        assert!(dst.iter().all(|v| *v == 193));
        for scale in [0.85, 1., 1.25, 1.5, 2.] {
            let mut finishes = Vec::new();
            for flags in 0..4 {
                assert_eq!(run(p, n, 256, 19, 18, ptr, m, scale, flags), 1);
                assert!(dst
                    .chunks_exact(4)
                    .all(|p| p[..3].iter().all(|c| *c <= p[3]) && p[3] <= 193));
                assert!(!finishes.contains(&dst));
                finishes.push(dst.clone());
            }
            assert_eq!(run(p, n, 256, 0, 0, ptr, m, scale, 3), 1);
            assert_ne!(finishes[3], dst);
        }
        assert_eq!(src, saved);
    }
    #[test]
    fn legible_white_background_and_precise_dark_reference() {
        let s = Surface {
            shape: Shape {
                width: 120,
                height: 60,
                radius: 15.,
                scale: 1.,
                accent: 0x7dccff,
                secondary: 0x69e5d1,
                material: 0,
            },
            header: 0.,
            finish: Finish::DEFAULT,
        };
        for value in [8, 255] {
            let mut pixels = vec![value; 120 * 60 * 4];
            s.composite(&pixels.clone(), [120, 60], 480, [0, 0], &mut pixels, 255)
                .unwrap();
            let center = (30 * 120 + 60) * 4;
            assert!(pixels[center..center + 3].iter().all(|x| *x < 120));
            assert!(pixels[60 * 4] > pixels[center]);
            assert_eq!(pixels[3], 0);
            if value == 8 {
                let mut raw = vec![value; 120 * 60 * 4];
                let bg = Backdrop::new(120, 60, 480, &raw, 1.).unwrap();
                s.lens().unwrap().draw(&bg, 0, 0, &mut raw).unwrap();
                assert_eq!(pixels[center..center + 4], raw[center..center + 4]);
            }
        }
    }
    #[test]
    fn optional_preferences_survive_old_and_future_clients() {
        use serde_json::json;
        assert_eq!(
            Finish::parse(&json!({"version":1,"extra":false})),
            Some(Finish::DEFAULT)
        );
        assert_eq!(Finish::parse(&json!({"version":2})), None);
        assert_eq!(
            Finish::parse(&json!({"version":1,"lightTint":"true"})),
            None
        );
        assert_eq!(
            Finish::parse(&json!({"version":1,"glassSource":"https://example.org"})),
            None
        );
        assert_eq!(
            Finish::parse(
                &json!({"version":1,"liquidGlass":false,"lightTint":false,"refraction":false,"glassSource":"wallpaper"})
            ),
            Some(Finish {
                enabled: false,
                light_tint: false,
                refraction: false,
                source: Source::Wallpaper
            })
        );
    }
}
