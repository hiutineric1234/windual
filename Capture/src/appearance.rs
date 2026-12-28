//! Capture styles its controls only. The source image, annotations, redactions
//! and encoders never read the toolbar's appearance file.
use crate::paint::{mix, rgba, Canvas, Color, Rect};
use std::{cell::Cell, io::Read, path::PathBuf};

#[derive(Debug, Copy, Clone, PartialEq, Eq)]
pub struct Appearance {
    pub background: Color,
    pub surface: Color,
    pub accent: Color,
    pub secondary: Color,
    pub glow: Color,
    pub shade: Color,
    pub finish: Option<usize>,
    pub optics: windual_glass::liquid::Finish,
}
const DEFAULT: Appearance = Appearance {
    background: 0xff1b192c,
    surface: 0xff302b45,
    accent: 0xffd0b1ff,
    secondary: 0xffabceff,
    glow: 0xff7049dc,
    shade: 0xff394575,
    finish: Some(0),
    optics: windual_glass::liquid::Finish::DEFAULT,
};
thread_local! { static CURRENT:Cell<Appearance> = const {Cell::new(DEFAULT)}; }
pub fn current() -> Appearance {
    CURRENT.get()
}

fn parse(bytes: &[u8]) -> Option<Appearance> {
    if bytes.len() > 4096 {
        return None;
    }
    let data: serde_json::Value = serde_json::from_slice(bytes).ok()?;
    if data.get("version")?.as_u64()? != 1 {
        return None;
    }
    let color = |key: &str| {
        let raw = data.get(key)?.as_str()?.strip_prefix('#')?;
        if raw.len() != 6 || !raw.bytes().all(|b| b.is_ascii_hexdigit()) {
            return None;
        }
        Some(u32::from_str_radix(raw, 16).ok()? | 0xff000000)
    };
    let enabled = data.get("glass")?.as_bool()?
        && data
            .get("transparency")
            .map_or(Some(true), |v| v.as_bool())?;
    let finish = if enabled {
        match data
            .get("material")
            .map_or(Some("regular"), |v| v.as_str())?
        {
            "regular" => Some(0),
            "clear" => Some(1),
            "frosted" => Some(2),
            "solid" => None,
            _ => return None,
        }
    } else {
        None
    };
    Some(Appearance {
        background: color("background")?,
        surface: color("surface")?,
        accent: color("accent")?,
        secondary: color("secondary")?,
        glow: color("glow")?,
        shade: color("shade")?,
        finish,
        optics: windual_glass::liquid::Finish::parse(&data)?,
    })
}

pub fn refresh() {
    let Some(root) = std::env::var_os("LOCALAPPDATA") else {
        return;
    };
    let path = PathBuf::from(root)
        .join("Windual")
        .join("appearance-v1.json");
    let Ok(file) = std::fs::File::open(path) else {
        return;
    };
    let mut bytes = Vec::new();
    if file.take(4097).read_to_end(&mut bytes).is_ok() {
        if let Some(style) = parse(&bytes) {
            CURRENT.set(style);
        }
    }
}

impl Appearance {
    pub fn panel(self, p: &Canvas, r: Rect, radius: f32) {
        // Only the selector has the frozen selection backdrop below it.
        let alpha = if radius > 0. {
            match self.finish {
                Some(1) => 164,
                Some(2) => 231,
                Some(_) => 195,
                None => 255,
            }
        } else {
            255
        };
        p.gradient(
            r,
            radius,
            rgba(mix(self.surface, self.glow, 0.14), alpha),
            rgba(mix(self.background, self.shade, 0.08), alpha),
        );
        p.stroke(r.inset(0.5), radius, rgba(self.accent, 83), 1.);
        if let Some(material) = self.finish {
            p.lens(r, radius, self.accent, self.secondary, material);
        }
    }
    pub fn editor(self, p: &Canvas, w: f32, h: f32) {
        p.gradient(
            crate::paint::rect(0., 0., w, h),
            0.,
            self.surface,
            self.background,
        );
        if self.finish.is_some() {
            p.glow(w * 0.22, 0., w * 0.74, 260., rgba(self.glow, 65));
            p.glow(w * 0.9, h, w * 0.5, 210., rgba(self.shade, 56));
        }
    }
}

#[cfg(test)]
pub fn fixture(style: usize, finish: Option<usize>) {
    let p = windual_glass::palette(style).unwrap();
    CURRENT.set(Appearance {
        background: p.background,
        surface: p.surface,
        accent: p.accent,
        secondary: p.secondary,
        glow: p.glow,
        shade: p.shade,
        finish,
        optics: windual_glass::liquid::Finish::DEFAULT,
    });
}
#[test]
fn validates_the_windual_contract() {
    let source = include_str!("../../docs/appearance-v1.md")
        .split("```json")
        .nth(1)
        .unwrap()
        .split("```")
        .next()
        .unwrap();
    let initial = parse(source.as_bytes()).unwrap();
    assert_eq!(initial.accent, windual_glass::palette(1).unwrap().accent);
    for (name, m) in [
        ("regular", Some(0)),
        ("clear", Some(1)),
        ("frosted", Some(2)),
        ("solid", None),
    ] {
        assert_eq!(
            parse(source.replace("regular", name).as_bytes())
                .unwrap()
                .finish,
            m
        );
    }
    assert_eq!(
        parse(
            source
                .replace("\"glass\": true", "\"glass\": false")
                .as_bytes()
        )
        .unwrap()
        .finish,
        None
    );
    for bad in [
        source.replace("#7DCCFF", "#7DCCFG"),
        source.replace("#7DCCFF", "#+12345"),
        source.replace("\"version\": 1", "\"version\": 2"),
        " ".repeat(4097),
    ] {
        assert!(parse(bad.as_bytes()).is_none());
    }
}
