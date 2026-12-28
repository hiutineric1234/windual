use windual_optics::{Backdrop, Error, Lens, Material};

fn image(w: usize, h: usize) -> Vec<u8> {
    let mut out = vec![0; w * h * 4];
    for (i, p) in out.chunks_exact_mut(4).enumerate() {
        p.copy_from_slice(&[
            (i % w * 2) as u8,
            (i / w * 3) as u8,
            if i % w < 31 { 211 } else { 30 },
            255,
        ]);
    }
    out
}

#[test]
fn memory_and_geometry_checks() {
    let m = Material::default();
    assert!(Lens::new(0, 1, 1., m).is_err());
    assert!(Lens::new(usize::MAX, 2, 1., m).is_err());
    assert!(Lens::new(16, 16, f32::NAN, m).is_err());
    assert!(Lens::new(16, 16, 1., Material { bevel: 0., ..m }).is_err());
    assert!(Backdrop::new(5, 2, usize::MAX, &[0; 32], 1.).is_err());
    assert!(Backdrop::new(4, 2, 16, &[0; 31], 1.).is_err());
    assert!(Backdrop::from_layers(1, 1, vec![0; 3], vec![0; 4]).is_err());
    let lens = Lens::new(5, 5, 1., m).unwrap();
    let bg = Backdrop::new(8, 8, 32, &[0; 256], 1.).unwrap();
    let mut dst = vec![99; 100];
    assert_eq!(lens.draw(&bg, 4, 0, &mut dst), Err(Error::OutsideBackdrop));
    assert_eq!(
        lens.draw(&bg, usize::MAX, 1, &mut dst),
        Err(Error::OutsideBackdrop)
    );
    assert_eq!(lens.draw(&bg, 0, 0, &mut dst[..99]), Err(Error::Buffer));
    assert_eq!(dst, [99; 100]);
}
#[test]
fn tiny_and_high_dpi_layers_are_premultiplied() {
    for (w, h) in [(1, 1), (1, 20), (3, 1), (31, 42), (93, 45)] {
        for scale in [0.25, 1., 1.25, 1.5, 2., 8.] {
            let v = image(w, h);
            let bg = Backdrop::new(w, h, w * 4, &v, scale).unwrap();
            let lens = Lens::new(w, h, scale, Material::default()).unwrap();
            let mut buf = vec![77; lens.byte_len() + 8];
            lens.draw(&bg, 0, 0, &mut buf).unwrap();
            assert_eq!(bg.original(), v);
            assert!(buf[..lens.byte_len()]
                .chunks_exact(4)
                .all(|p| p[0] <= p[3] && p[1] <= p[3] && p[2] <= p[3]));
            assert_eq!(buf[lens.byte_len()..], [77; 8]);
        }
    }
}
#[test]
fn origin_changes_backdrop_not_shape_and_handles_row_padding() {
    let raw = image(150, 92);
    let mut padded = Vec::new();
    for row in raw.chunks_exact(600) {
        padded.extend(row);
        padded.extend([3, 2, 1, 0]);
    }
    let bg = Backdrop::new(150, 92, 604, &padded, 1.).unwrap();
    assert_eq!(bg.original(), raw);
    let lens = Lens::new(95, 62, 1., Material::default()).unwrap();
    let mut a = vec![0; lens.byte_len()];
    let mut b = a.clone();
    lens.draw(&bg, 0, 0, &mut a).unwrap();
    lens.draw(&bg, 55, 30, &mut b).unwrap();
    assert_eq!(a[..4], [0, 0, 0, 0]);
    assert_ne!(a, b);
    assert!(a.iter().skip(3).step_by(4).eq(b.iter().skip(3).step_by(4)));
    lens.draw(&bg, 0, 0, &mut b).unwrap();
    assert_eq!(a, b);
}

#[test]
fn displacement_moves_rim_but_leaves_center_unchanged() {
    let raw = image(120, 84);
    let bg = Backdrop::from_layers(120, 84, raw.clone(), raw).unwrap();
    let render = |amount| {
        let lens = Lens::new(
            120,
            84,
            1.,
            Material {
                displacement: amount,
                ..Default::default()
            },
        )
        .unwrap();
        let mut buf = vec![0; lens.byte_len()];
        lens.draw(&bg, 0, 0, &mut buf).unwrap();
        buf
    };
    let a = render(0.);
    let b = render(20.);
    let mid = 4 * (42 * 120 + 60);
    let rim = 4 * (42 * 120 + 3);
    assert_eq!(a[mid..mid + 4], b[mid..mid + 4]);
    assert!(b[rim] > a[rim] + 8);
}

#[test]
fn one_pixel_scroll_does_not_change_a_diagonal_highlight() {
    // A downsampled blur grid changes the brightness of a thin line when
    // translated by one physical pixel. Render the same view at two origins.
    let w = 241;
    let h = 127;
    let fixture = |shift: usize, scale: f32| {
        let mut bytes = vec![0; w * h * 4];
        for y in 0..h {
            let i = (y * w + 26 + shift + y * 5 / 4) * 4;
            bytes[i..i + 8].copy_from_slice(&[255, 240, 128, 255, 96, 64, 32, 255]);
        }
        Backdrop::new(w, h, 4 * w, &bytes, scale).unwrap()
    };
    for scale in [0.85, 1., 1.25, 1.5, 2.] {
        let lens = Lens::new(178, 92, scale, Material::default()).unwrap();
        let mut a = vec![0; lens.byte_len()];
        let mut b = a.clone();
        lens.draw(&fixture(0, scale), 22, 12, &mut a).unwrap();
        lens.draw(&fixture(1, scale), 23, 12, &mut b).unwrap();
        assert_eq!(a, b, "subpixel flicker at {scale}");
        let k = (45 * 178 + 26 + 57 * 5 / 4 - 22) * 4;
        assert!(a[k].saturating_sub(a[k + 4 * 5]) > 95);
    }
}

#[test]
fn optical_overlay_without_any_background() {
    let lens = Lens::new(76, 112, 1., Material::default()).unwrap();
    let mut px = vec![99; lens.byte_len() + 4];
    assert_eq!(
        lens.overlay(&mut px[..100], [8, 16, 22], 92, 120),
        Err(Error::Buffer)
    );
    assert!(px.iter().all(|v| *v == 99));
    lens.overlay(&mut px, [8, 16, 22], 92, 120).unwrap();
    assert_eq!(px[..4], [0; 4]);
    assert_eq!(px[lens.byte_len()..], [99; 4]);
    let inner = (56 * 76 + 38) * 4;
    assert!((92..145).contains(&px[inner + 3]));
    assert!(px[38 * 4 + 3] > px[inner + 3]);
    assert!(px[..lens.byte_len()]
        .chunks_exact(4)
        .all(|p| p[..3].iter().all(|c| *c <= p[3])));
}

#[test]
fn four_finishes_are_visibly_distinct() {
    let bg = Backdrop::new(128, 80, 512, &image(128, 80), 1.).unwrap();
    let mut states = Vec::new();
    for i in 0..4 {
        let lens = Lens::new(
            100,
            64,
            1.,
            Material {
                light_tint: i & 1 != 0,
                refraction: i & 2 != 0,
                ..Default::default()
            },
        )
        .unwrap();
        let mut frame = vec![0; lens.byte_len()];
        lens.draw(&bg, 20, 7, &mut frame).unwrap();
        assert!(!states.contains(&frame));
        states.push(frame);
    }
}
