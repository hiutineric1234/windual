//! Glass compositor. The application owns the backdrop and draws text last.
//! All dimensions/coordinates are physical pixels unless marked as logical.
//! Input pixels are opaque BGRA. Output is a premultiplied BGRA tile.
#![forbid(unsafe_code)]

use std::fmt;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Error {
    Geometry,
    Buffer,
    OutsideBackdrop,
    Allocation,
}
impl fmt::Display for Error {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(match self {
            Self::Geometry => "invalid glass geometry, dimensions or scale",
            Self::Buffer => "invalid pixel buffer or stride",
            Self::OutsideBackdrop => "glass rectangle is outside the supplied image",
            Self::Allocation => "insufficient memory",
        })
    }
}
impl std::error::Error for Error {}

fn area(w: usize, h: usize, limit: usize) -> Result<usize, Error> {
    w.checked_mul(h)
        .filter(|&n| n != 0 && n <= limit && w <= 32768 && h <= 32768)
        .ok_or(Error::Geometry)
}
fn alloc<T: Default + Clone>(n: usize) -> Result<Vec<T>, Error> {
    let mut v = Vec::new();
    v.try_reserve_exact(n).map_err(|_| Error::Allocation)?;
    v.resize(n, T::default());
    Ok(v)
}
fn valid_scale(s: f32) -> bool {
    (0.25..=8.0).contains(&s)
}
fn unit(x: f32) -> f32 {
    x.clamp(0., 1.)
}
fn sq(x: f32) -> f32 {
    x * x
}
fn byte(x: f32) -> u8 {
    (x + 0.5) as u8
}
fn mix(a: f32, b: f32, t: f32) -> f32 {
    a + (b - a) * t
}

/// Each channel in these public color fields is in RGB order.
#[derive(Clone, Copy, Debug)]
pub struct Material {
    pub light_tint: bool,
    pub refraction: bool,
    pub radius: f32,       // logical px
    pub header: f32,       // logical px, set to zero for controls without a title
    pub bevel: f32,        // logical px
    pub displacement: f32, // logical px
    pub accent: [u8; 3],
    pub secondary: [u8; 3],
}
impl Default for Material {
    fn default() -> Self {
        Self {
            light_tint: true,
            refraction: true,
            radius: 18.,
            header: 36.,
            bevel: 15.5,
            displacement: 20.,
            accent: [125, 204, 255],
            secondary: [105, 229, 209],
        }
    }
}

// Full-resolution, separable tent filter. The raw and soft layers share one
// pixel grid, including thin oblique lines at 96 DPI. Keep only a few filtered
// scanlines so even a 4K desktop needs no third full-size image.
fn soften(raw: &[u8], w: usize, h: usize, scale: f32) -> Result<Vec<u8>, Error> {
    let radius = (1.8 * scale).round().clamp(1., 14.) as usize;
    let taps = 2 * radius + 1;
    let total = ((radius + 1) * (radius + 1)) as u32;
    let divisor = total * total;
    let mut output = alloc::<u8>(w * h * 4)?;
    let mut rows = alloc::<[u16; 3]>(w * taps)?;
    let mut sums = alloc::<[u32; 3]>(w)?;
    let mut next = 0;
    for y in 0..h {
        while next <= (y + radius).min(h - 1) {
            let offset = next * w * 4;
            let input = &raw[offset..offset + w * 4];
            let index = (next % taps) * w;
            for (x, pixel) in rows[index..index + w].iter_mut().enumerate() {
                let mut acc = [0u16; 3];
                for k in 0..taps {
                    let i = (x + k).saturating_sub(radius).min(w - 1) * 4;
                    let weight = (radius + 1 - k.abs_diff(radius)) as u16;
                    for c in 0..3 {
                        acc[c] += input[i + c] as u16 * weight;
                    }
                }
                *pixel = acc;
            }
            next += 1;
        }
        sums.fill([0; 3]);
        for k in 0..taps {
            let row = (y + k).saturating_sub(radius).min(h - 1);
            let i = row % taps * w;
            let weight = (radius + 1 - k.abs_diff(radius)) as u32;
            for (sum, rgb) in sums.iter_mut().zip(&rows[i..i + w]) {
                for c in 0..3 {
                    sum[c] += rgb[c] as u32 * weight;
                }
            }
        }
        let i = y * w * 4;
        for (pixel, sum) in output[i..i + w * 4].chunks_exact_mut(4).zip(&sums) {
            for c in 0..3 {
                pixel[c] = ((sum[c] + divisor / 2) / divisor) as u8;
            }
            pixel[3] = 255;
        }
    }
    Ok(output)
}
/// Two immutable layers. Make once per wallpaper/layout/scale change, not per paint.
pub struct Backdrop {
    w: usize,
    h: usize,
    raw: Vec<u8>,
    soft: Vec<u8>,
}
impl Backdrop {
    /// A stride is measured in BYTES. Row padding is accepted. Alpha is ignored.
    pub fn new(
        w: usize,
        h: usize,
        stride: usize,
        pixels: &[u8],
        scale: f32,
    ) -> Result<Self, Error> {
        let n = area(w, h, 40_000_000)?;
        if !valid_scale(scale) {
            return Err(Error::Geometry);
        }
        if stride < w * 4
            || stride
                .checked_mul(h - 1)
                .and_then(|s| s.checked_add(w * 4))
                .filter(|&v| v <= pixels.len())
                .is_none()
        {
            return Err(Error::Buffer);
        }
        let mut raw = alloc(n * 4)?;
        for (i, dst) in raw.chunks_exact_mut(w * 4).enumerate() {
            dst.copy_from_slice(&pixels[i * stride..i * stride + w * 4]);
        }
        let soft = soften(&raw, w, h, scale)?;
        Ok(Self { w, h, raw, soft })
    }
    /// Supply prefiltered BGRA layers from a host, or reuse a custom blur pass.
    pub fn from_layers(w: usize, h: usize, raw: Vec<u8>, soft: Vec<u8>) -> Result<Self, Error> {
        let n = area(w, h, 40_000_000)?;
        if raw.len() != n * 4 || soft.len() != n * 4 {
            return Err(Error::Buffer);
        }
        Ok(Self { w, h, raw, soft })
    }
    pub fn original(&self) -> &[u8] {
        &self.raw
    }
}

#[derive(Default, Clone, Copy)]
struct Tap {
    x: u16,
    y: u16,
    fx: f32,
    fy: f32,
    soft: f32,
    gain: f32,
    bias: [f32; 3],
    alpha: u8,
}

/// Local geometry and lighting. Reuse while moving the same shape over the image.
pub struct Lens {
    w: usize,
    h: usize,
    taps: Vec<Tap>,
}
impl Lens {
    pub fn new(w: usize, h: usize, scale: f32, m: Material) -> Result<Self, Error> {
        let n = area(w, h, 4 * 1024 * 1024)?;
        if !valid_scale(scale)
            || ![m.radius, m.header, m.displacement]
                .iter()
                .all(|v| (0.0..=32768.).contains(v))
            || !(0.001..=32768.).contains(&m.bevel)
        {
            return Err(Error::Geometry);
        }
        let mut taps = alloc::<Tap>(n)?;
        let (hx, hy) = (0.5 * w as f32, 0.5 * h as f32);
        let r = (m.radius * scale).min(hx.min(hy));
        for j in 0..h {
            let y = j as f32 + 0.5 - hy;
            let by = y.abs() - hy + r;
            let v = j as f32 / h as f32;
            let opacity = if m.light_tint {
                0.19 + 0.09 * v
            } else {
                (166. - 7. * v) / 255.
            };
            let head = if (j as f32) < m.header * scale {
                if m.light_tint {
                    0.18
                } else {
                    113. / 255.
                }
            } else {
                0.
            };
            let sky = if m.refraction { 0.054 * sq(1. - v) } else { 0. };
            for i in 0..w {
                let x = i as f32 + 0.5 - hx;
                let bx = x.abs() - hx + r;
                let (ox, oy) = (bx.max(0.), by.max(0.));
                let mag = (ox * ox + oy * oy).sqrt();
                let d = r - mag - bx.max(by).min(0.);
                if d < -0.5 {
                    continue;
                }
                let sign = |f: f32| if f == 0. { 0. } else { f.signum() };
                let (nx, ny) = if mag > 0. {
                    (ox / mag * sign(x), oy / mag * sign(y))
                } else if bx > by {
                    (sign(x), 0.)
                } else {
                    (0., sign(y))
                };
                let z = d / scale;
                let t = unit(1. - z / m.bevel);
                let u = 0.5 + 0.25 * (x / hx + y / hy);
                let force = if m.refraction {
                    scale * m.displacement * sq(t) * (0.9 + 0.1 * t)
                } else {
                    0.
                };
                let sx = (i as f32 - force * nx).clamp(0., (w - 1) as f32);
                let sy = (j as f32 - force * ny).clamp(0., (h - 1) as f32);
                let light = -0.61 * nx - 0.79 * ny;
                let shine = sq(light.max(0.) * (1. - u) + (-light).max(0.) * u * 0.74);
                let edge = unit(1.05 * scale - d + 0.5);
                let lit = 1.19 * edge * (36. + 164. * shine) / 255.;
                let inner = (1. - (z - 1.65).abs() / 1.2).max(0.) * 36. / 255.;
                let glow =
                    sq(unit(1. - (z - 2.4).abs() / 5.6)) * unit(d) * 1.19 * (8. + shine * 26.)
                        / 255.;
                let (extra, dark) = if m.refraction {
                    (
                        (0.23 + 0.64 * shine) * (-0.5 * sq(z / 0.8)).exp()
                            + 0.135 * sq(t) * (0.64 + 0.36 * (z * 0.54).cos())
                            + 0.22 * light.powi(8) * (-sq((z - 3.8) / 2.1)).exp(),
                        0.26 * (-sq((z - 2.1) / 1.4)).exp(),
                    )
                } else {
                    (0., 0.)
                };
                let mul = 1. - unit(lit + inner + glow + dark + extra);
                let mut bias = [0.; 3];
                for c in 0..3 {
                    let blue = mix(m.accent[c] as f32, m.secondary[c] as f32, u);
                    let color = mix([34., 58., 91.][c], [13., 30., 58.][c], v);
                    bias[2 - c] = mul
                        * ((opacity * color * (1. - head) + [8., 23., 44.][c] * head) * (1. - sky)
                            + sky * 255.)
                        + lit * (176. + 0.31 * blue)
                        + glow * blue
                        + extra * [224., 243., 255.][c];
                }
                taps[j * w + i] = Tap {
                    x: sx as u16,
                    y: sy as u16,
                    fx: sx.fract(),
                    fy: sy.fract(),
                    // Preserve detail in the flat centre. The curved bevel
                    // needs a little more filtering where samples converge.
                    soft: if m.refraction { 0.30 + 0.44 * t } else { 0. },
                    gain: (1. - opacity) * (1. - head) * mul * (1. - sky),
                    bias,
                    alpha: byte(255. * unit(0.5 + d)),
                };
            }
        }
        Ok(Self { w, h, taps })
    }
    pub fn byte_len(&self) -> usize {
        self.w * self.h * 4
    }

    /// Draw only the optical surface for a system-composited backdrop.
    /// The lens normally computes `bias + gain * incoming_light`. Without a
    /// source we leave the transmitted part transparent for the compositor.
    /// There is no image lookup, fabricated scenery or second blur pass.
    pub fn overlay(
        &self,
        dst: &mut [u8],
        tint: [u8; 3],
        density: u8,
        reflection: u8,
    ) -> Result<(), Error> {
        if dst.len() < self.byte_len() {
            return Err(Error::Buffer);
        }
        let weight = reflection as f32 / 255.;
        let density = density as f32 / 255.;
        for (tap, px) in self.taps.iter().zip(dst.chunks_exact_mut(4)) {
            if tap.alpha == 0 {
                px.fill(0);
                continue;
            }
            let spec = weight * (1. - tap.gain);
            let base = density * (1. - spec);
            let coverage = tap.alpha as f32 / 255.;
            let alpha = byte((spec + base) * tap.alpha as f32);
            // Reduce the blue cast of the transmission layer. A narrow strip
            // is mostly viewed over a neutral DWM surface.
            let luma = tap.bias[0] * 0.072 + tap.bias[1] * 0.715 + tap.bias[2] * 0.213;
            for (c, out) in px[..3].iter_mut().enumerate() {
                let shine = mix(tap.bias[c], luma, 0.46);
                *out = byte((shine * weight + tint[2 - c] as f32 * base) * coverage).min(alpha);
            }
            px[3] = alpha;
        }
        Ok(())
    }

    /// Origin is relative to the supplied image, in physical pixels. Writes no
    /// data if the rectangle does not fit. No memory allocation during drawing.
    pub fn draw(&self, bg: &Backdrop, x: usize, y: usize, dst: &mut [u8]) -> Result<(), Error> {
        if dst.len() < self.byte_len() {
            return Err(Error::Buffer);
        }
        if x > bg.w || y > bg.h || self.w > bg.w - x || self.h > bg.h - y {
            return Err(Error::OutsideBackdrop);
        }
        let start = (x + y * bg.w) * 4;
        for (t, px) in self.taps.iter().zip(dst.chunks_exact_mut(4)) {
            if t.alpha == 0 {
                px.fill(0);
                continue;
            }
            let ix = t.x as usize;
            let iy = t.y as usize;
            let a = start + 4 * (ix + iy * bg.w);
            let b = a + if ix + 1 < self.w { 4 } else { 0 };
            let row = if iy + 1 < self.h { bg.w * 4 } else { 0 };
            // Both layers follow the same sub-pixel ray. Rounding only the
            // filtered sample creates a second, stepped line along the rim.
            let at = |i: usize| mix(bg.raw[i] as f32, bg.soft[i] as f32, t.soft);
            for (c, out) in px[..3].iter_mut().enumerate() {
                let mut sample = at(a + c);
                if t.fx != 0. || t.fy != 0. {
                    sample = mix(
                        mix(sample, at(b + c), t.fx),
                        mix(at(a + row + c), at(b + row + c), t.fx),
                        t.fy,
                    );
                }
                let channel = byte(t.bias[c] + t.gain * sample);
                *out = ((channel as u32 * t.alpha as u32 + 127) / 255) as u8;
            }
            px[3] = t.alpha;
        }
        Ok(())
    }
}
