//! Shared optical edge for the native toolbar and the Direct2D desktop.
//! Windows composites the actual backdrop. This pass neither samples the
//! desktop nor blurs text. The transparent centre leaves both intact.
use std::sync::LazyLock;

pub const STYLE_COUNT: usize = 6;
pub const SWATCHES: usize = 5;
pub const ALL_STYLES: usize = STYLE_COUNT + SWATCHES * SWATCHES;
const COLORS: &str = include_str!("../../HardwareBar/ColorStyles.txt");
pub const MATERIALS: [&str; 3] = ["Regular", "Clear", "Frosted"];

#[derive(Clone, Copy, Debug)]
pub struct Palette {
    pub name: &'static str,
    pub background: u32,
    pub surface: u32,
    pub accent: u32,
    pub secondary: u32,
    pub glow: u32,
    pub shade: u32,
}

pub fn palette(index: usize) -> Option<Palette> {
    static STYLES: LazyLock<Vec<Palette>> = LazyLock::new(|| {
        let mut values: Vec<Palette> = COLORS
            .lines()
            .take(STYLE_COUNT - 1)
            .filter_map(|line| {
                let mut fields = line.split_ascii_whitespace();
                let name = fields.next()?;
                let mut color = || {
                    u32::from_str_radix(fields.next()?, 16)
                        .ok()
                        .map(|c| c | 0xff000000)
                };
                Some(Palette {
                    name,
                    background: color()?,
                    surface: color()?,
                    accent: color()?,
                    secondary: color()?,
                    glow: color()?,
                    shade: color()?,
                })
            })
            .collect();
        let swatches = |row: &str| -> Vec<u32> {
            COLORS
                .lines()
                .find(|l| l.starts_with(row))
                .unwrap_or_default()
                .split_ascii_whitespace()
                .skip(1)
                .filter_map(|s| u32::from_str_radix(s, 16).ok().map(|v| v | 0xff000000))
                .collect()
        };
        let mix = |a: u32, b: u32, t: f32| {
            let mut c = 0xff000000u32;
            for shift in [0, 8, 16] {
                let (from, to) = (((a >> shift) & 255) as f32, ((b >> shift) & 255) as f32);
                c |= ((from + (to - from) * t) as u32) << shift;
            }
            c
        };
        let bases = swatches("Bases");
        for accent in swatches("Accents") {
            for &background in &bases {
                values.push(Palette {
                    name: "Custom",
                    background,
                    accent,
                    surface: mix(background, 0xffffffff, 0.074),
                    secondary: mix(accent, 0xff78e8ff, 0.6),
                    glow: mix(accent, 0xff665cdf, 0.47),
                    shade: mix(background, 0xff4e649e, 0.64),
                });
            }
        }
        values
    });
    STYLES.get(index.checked_sub(1)?).copied()
}

#[derive(Debug, Copy, Clone, PartialEq)]
pub struct Lens {
    pub width: u32,
    pub height: u32,
    /// Device pixels, as are width and height.
    pub radius: f32,
    pub scale: f32,
    pub accent: u32,
    pub secondary: u32,
    pub material: usize,
}

// Signed distance (positive inside) and outward normal on the rounded edge.
fn normal(dx: f32, dy: f32, hx: f32, hy: f32, r: f32) -> (f32, f32, f32) {
    let qx = dx.abs() - hx + r;
    let qy = dy.abs() - hy + r;
    let (ex, ey) = (qx.max(0.), qy.max(0.));
    let len = (ex * ex + ey * ey).sqrt();
    let d = r - len - qx.max(qy).min(0.);
    if len > 0.001 {
        (d, ex * dx.signum() / len, ey * dy.signum() / len)
    } else if qx > qy {
        (d, dx.signum(), 0.)
    } else {
        (d, 0., dy.signum())
    }
}

impl Lens {
    pub fn size(self) -> Option<usize> {
        if self.width == 0
            || self.height == 0
            || self.width > 16384
            || self.height > 16384
            || !self.radius.is_finite()
            || self.radius < 0.
            || !(0.25..=8.).contains(&self.scale)
            || self.material >= MATERIALS.len()
        {
            return None;
        }
        let area = self.width as usize * self.height as usize;
        (area <= 4 * 1024 * 1024).then_some(4 * area)
    }

    /// Refract an opaque BGRA frame the caller already owns. Only Capture's
    /// selection UI uses this. The source is immutable and never retained.
    pub fn refract(self, frame: &[u8], stride: u32, origin: (i32, i32)) -> Option<Vec<u8>> {
        let size = self.size()?;
        if stride == 0 || stride > 32768 || size > 8 * 1024 * 1024 {
            return None;
        }
        let pitch = stride as usize * 4;
        let rows = frame.len() / pitch;
        if rows == 0 || rows > 32768 || frame.len() % pitch != 0 {
            return None;
        }
        let (w, h) = (self.width as usize, self.height as usize);
        let (x0, y0) = origin;
        if x0 < 0 || y0 < 0 || x0 as usize + w > stride as usize || y0 as usize + h > rows {
            return None;
        }
        // A small padded tile, downsampled before two separable tent passes.
        // Allocate in proportion to the bar, independent of monitor size.
        let scale = self.scale;
        let step = ([2., 1.25, 3.5][self.material] * scale)
            .round()
            .clamp(1., 12.) as usize;
        let pad = 8usize;
        let (tw, th) = (
            w.div_ceil(step) + pad * 2 + 1,
            h.div_ceil(step) + pad * 2 + 1,
        );
        let mut tile = vec![[0.0f32; 3]; tw * th];
        let mut scratch = vec![[0.0f32; 3]; tw * th];
        let clamped = |i: i32, n: usize| i.clamp(0, n as i32 - 1) as usize;
        for (index, cell) in tile.iter_mut().enumerate() {
            let left = x0 + (index % tw) as i32 * step as i32 - (pad * step) as i32;
            let top = y0 + (index / tw) as i32 * step as i32 - (pad * step) as i32;
            for oy in 0..step {
                let line = clamped(top + oy as i32, rows) * pitch;
                for ox in 0..step {
                    let n = line + clamped(left + ox as i32, stride as usize) * 4;
                    for c in 0..3 {
                        cell[c] += frame[n + c] as f32;
                    }
                }
            }
            for v in cell {
                *v /= (step * step) as f32;
            }
        }
        for _ in 0..2 {
            for y in 0..th {
                for x in 1..tw - 1 {
                    let i = y * tw + x;
                    for c in 0..3 {
                        scratch[i][c] = (tile[i - 1][c] + 2. * tile[i][c] + tile[i + 1][c]) * 0.25;
                    }
                }
            }
            for y in 1..th - 1 {
                for x in 1..tw - 1 {
                    let i = y * tw + x;
                    for c in 0..3 {
                        tile[i][c] =
                            (scratch[i - tw][c] + 2. * scratch[i][c] + scratch[i + tw][c]) * 0.25;
                    }
                }
            }
        }
        let mut result = vec![0; size];
        let (hx, hy) = (w as f32 / 2., h as f32 / 2.);
        let radius = self.radius.min(hx.min(hy));
        let sample = |n: f32, limit: usize| {
            (pad as f32 + n / step as f32 - 0.5).clamp(1.0, (limit - 3) as f32)
        };
        for (i, pixel) in result.chunks_exact_mut(4).enumerate() {
            let (x, y) = ((i % w) as f32 + 0.5, (i / w) as f32 + 0.5);
            let (d, nx, ny) = normal(x - hx, y - hy, hx, hy, radius);
            if d < -0.5 {
                continue;
            }
            let t = (1. - d / (10. * scale)).clamp(0., 1.);
            let bend = t * t * [5.2, 6., 3.8][self.material] * scale;
            let (sx, sy) = (sample(x - nx * bend, tw), sample(y - ny * bend, th));
            let (fx, fy) = (sx.fract(), sy.fract());
            let k = sy as usize * tw + sx as usize;
            let coverage = (d + 0.5).clamp(0., 1.);
            for c in 0..3 {
                let a = tile[k][c] * (1. - fx) + tile[k + 1][c] * fx;
                let b = tile[k + tw][c] * (1. - fx) + tile[k + tw + 1][c] * fx;
                pixel[c] = ((a * (1. - fy) + b * fy) * coverage).round() as u8;
            }
            pixel[3] = (255. * coverage).round() as u8;
        }
        Some(result)
    }

    /// Write a premultiplied BGRA overlay. All lighting is computed in local
    /// coordinates, so a window can move between displays without resampling.
    pub fn render(self, pixels: &mut [u8]) -> bool {
        let Some(bytes) = self.size() else {
            return false;
        };
        let Some(dst) = pixels.get_mut(..bytes) else {
            return false;
        };
        dst.fill(0);
        let w = self.width as usize;
        let h = self.height as usize;
        let (hx, hy) = (w as f32 / 2., h as f32 / 2.);
        let r = self.radius.min(hx.min(hy));
        let s = self.scale;
        let reach = 8. * s;
        let side = (r.max(reach).ceil() as usize).min(w / 2);
        let (light, depth) = [(1., 1.), (1.19, 0.8), (0.84, 1.14)][self.material];
        let components = |v: u32| {
            [
                (v & 255) as f32,
                ((v >> 8) & 255) as f32,
                ((v >> 16) & 255) as f32,
            ]
        };
        let a = components(self.accent);
        let b = components(self.secondary);
        for y in 0..h {
            let dy = y as f32 + 0.5 - hy;
            let qy = dy.abs() - hy + r;
            // Skip the entire flat middle of long scanlines.
            let stop = if hy - dy.abs() > reach && qy <= 0. {
                side
            } else {
                w
            };
            for x in (0..stop).chain(if stop == w { w..w } else { w - side..w }) {
                let dx = x as f32 + 0.5 - hx;
                let (d, nx, ny) = normal(dx, dy, hx, hy, r);
                if d < -0.5 || d > reach {
                    continue;
                }
                // A cool key light from the top left and a secondary bounce below.
                let angle = -0.61 * nx - 0.79 * ny;
                let u = 0.5 + 0.25 * (dx / hx + dy / hy);
                let shine = (angle.max(0.) * (1. - u) + (-angle).max(0.) * u * 0.74).powi(2);
                let z = d / s;
                let edge = (d + 0.5).clamp(0., 1.) * (1.05 * s - d + 0.5).clamp(0., 1.);
                let lit = light * edge * (36. + 164. * shine);
                let inner = (1. - (z - 1.65).abs() / 1.2).max(0.) * 45. * depth;
                let halo = (1. - (z - 2.4).abs() / 5.6).max(0.).powi(2)
                    * d.clamp(0., 1.)
                    * (8. + shine * 26.)
                    * light;
                let opacity = (lit + inner + halo).round().min(255.) as u8;
                let pixel = &mut dst[(y * w + x) * 4..][..4];
                for c in 0..3 {
                    let color = a[c] * (1. - u) + b[c] * u;
                    let value = lit * (0.69 + 0.31 * color / 255.) + halo * color / 255.;
                    pixel[c] = (value.round() as u8).min(opacity);
                }
                pixel[3] = opacity;
            }
        }
        true
    }
}

/// C ABI used by Windual's Windows Forms host. No buffer crosses ownership.
///
/// # Safety
/// For a non-null pointer the caller must own a writable buffer of at least
/// `len` bytes for this call, with tightly packed 32-bit BGRA rows.
#[no_mangle]
pub unsafe extern "C" fn windual_lens_v1(
    dst: *mut u8,
    len: usize,
    width: u32,
    height: u32,
    radius: f32,
    scale: f32,
    accent: u32,
    secondary: u32,
    material: u32,
) -> i32 {
    let lens = Lens {
        width,
        height,
        radius,
        scale,
        accent,
        secondary,
        material: material as usize,
    };
    if dst.is_null() || lens.size() != Some(len) {
        return 0;
    }
    lens.render(unsafe { std::slice::from_raw_parts_mut(dst, len) }) as i32
}

#[cfg(test)]
mod tests {
    use super::*;

    const TEST: Lens = Lens {
        width: 121,
        height: 54,
        radius: 15.,
        scale: 1.,
        accent: 0xff88ccff,
        secondary: 0xff88ffcc,
        material: 0,
    };

    #[test]
    fn palettes_are_shared_and_ordered() {
        assert!(palette(0).is_none());
        let names: Vec<_> = (1..STYLE_COUNT).map(|i| palette(i).unwrap().name).collect();
        assert_eq!(names, ["Ocean", "Jade", "Sunset", "Orchid", "Graphite"]);
        assert_eq!(palette(1).unwrap().accent, 0xff7dccff);
        let custom = palette(STYLE_COUNT + 3 * 5 + 4).unwrap();
        assert_eq!((custom.background, custom.accent), (0xff1f172f, 0xffffc876));
        assert!(palette(ALL_STYLES - 1).is_some() && palette(ALL_STYLES).is_none());
    }

    #[test]
    fn lit_edges_leave_content_clear() {
        let mut sums = vec![];
        for material in 0..3 {
            let lens = Lens { material, ..TEST };
            let mut out = vec![255; lens.size().unwrap()];
            assert!(lens.render(&mut out));
            let at = |x: usize, y: usize| out[(121 * y + x) * 4 + 3];
            assert_eq!(at(0, 0), 0);
            assert_eq!(at(60, 27), 0);
            assert!(at(20, 0) > at(90, 0));
            assert!(at(0, 25) > 0 && at(120, 25) > 0);
            assert!(out
                .chunks_exact(4)
                .all(|p| p[..3].iter().all(|c| *c <= p[3])));
            sums.push(at(20, 0));
        }
        assert!(sums[1] > sums[0] && sums[0] > sums[2]);
    }

    #[test]
    fn refraction_preserves_flat_color_and_bends_the_rim() {
        let mut src = vec![201; TEST.size().unwrap()];
        let flat = TEST.refract(&src, TEST.width, (0, 0)).unwrap();
        assert_eq!(&flat[..4], &[0; 4]);
        let k = (TEST.width as usize * 25 + 70) * 4;
        assert_eq!(&flat[k..k + 4], &[201, 201, 201, 255]);
        for (i, p) in src.chunks_exact_mut(4).enumerate() {
            p[1] = (i % TEST.width as usize) as u8 * 2;
        }
        let copy = src.clone();
        let first = TEST.refract(&src, TEST.width, (0, 0)).unwrap();
        assert_eq!(src, copy);
        let left = TEST.width as usize * 25 * 4 + 1;
        assert!(first[left] > src[left] + 5);
        assert!(first[k + 1].abs_diff(src[k + 1]) <= 1);
        for start in [(-1, 0), (1, 0), (0, i32::MAX)] {
            assert!(TEST.refract(&src, TEST.width, start).is_none());
        }
        assert!(TEST.refract(&[], 0, (0, 0)).is_none());
    }

    #[test]
    fn ffi_rejects_invalid_buffers_without_writing() {
        let mut c = [17; 32];
        for (w, h, s, m) in [
            (0, 3, 1., 0),
            (5, 5, 1., 0),
            (u32::MAX, 4, 1., 0),
            (2, 4, f32::NAN, 0),
            (2, 4, 1., 3),
        ] {
            assert_eq!(
                unsafe { windual_lens_v1(c.as_mut_ptr(), c.len(), w, h, 2., s, 0, 0, m) },
                0
            );
            assert_eq!(c, [17; 32]);
        }
        assert_eq!(
            unsafe { windual_lens_v1(c.as_mut_ptr(), c.len(), 2, 4, 2., 1., 0, 0, 0) },
            1
        );
        assert!(Lens {
            width: 4096,
            height: 4096,
            ..TEST
        }
        .size()
        .is_none());
    }
}
