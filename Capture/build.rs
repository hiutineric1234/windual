use std::{
    env, fs,
    path::{Path, PathBuf},
    process::Command,
};

fn icon(size: i32) -> Vec<u8> {
    let mut data = vec![];
    for n in [40, size, size * 2, 0x200001, 0, size * size * 4, 0, 0, 0, 0] {
        data.extend(n.to_le_bytes())
    }
    for y in (0..size).rev() {
        for x in 0..size {
            let mut sum = [0u32; 4];
            for a in 0..4 {
                for b in 0..4 {
                    let x = (x as f32 + (a as f32 + 0.5) * 0.25) * 40. / size as f32;
                    let y = (y as f32 + (b as f32 + 0.5) * 0.25) * 40. / size as f32;
                    let rounded = |cx: f32, cy: f32, hx: f32, hy: f32, r: f32| {
                        ((x - cx).abs() - hx + r).max(0.).powi(2)
                            + ((y - cy).abs() - hy + r).max(0.).powi(2)
                            <= r * r
                    };
                    if !rounded(20., 20., 19., 19., 10.) {
                        continue;
                    }
                    let lens = (x - 20.).hypot(y - 21.);
                    let body = rounded(20., 21., 13., 9., 3.) || rounded(20., 13., 6., 4., 2.);
                    let ink = if lens < 4. {
                        [255, 206, 152]
                    } else if lens < 6. || !body {
                        [((74. + y * 1.1) as u32), 30, 37]
                    } else if x > 26. && x < 30. && y > 14. && y < 16. {
                        [148, 50, 108]
                    } else {
                        [255, (213. - 1.8 * x) as u32, (132. + 2. * y) as u32]
                    };
                    for j in 0..3 {
                        sum[j] += ink[j];
                    }
                    sum[3] += 1;
                }
            }
            for j in 0..3 {
                data.push((sum[j] / sum[3].max(1)) as u8)
            }
            data.push((sum[3] * 255 / 16) as u8);
        }
    }
    data.resize(data.len() + (((size + 31) / 32) * 4 * size) as usize, 0);
    data
}
fn write_icon(path: &Path) {
    let sizes = [16, 32, 48, 64, 128];
    let mut directory = vec![0, 0, 1, 0, sizes.len() as u8, 0];
    let mut images = Vec::new();
    for size in sizes {
        let data = icon(size);
        directory.extend([size as u8, size as u8, 0, 0, 1, 0, 32, 0]);
        directory.extend((data.len() as u32).to_le_bytes());
        directory.extend(((6 + 16 * sizes.len() + images.len()) as u32).to_le_bytes());
        images.extend(data);
    }
    directory.extend(images);
    fs::write(path, directory).unwrap()
}
fn main() {
    println!("cargo:rerun-if-changed=assets/Capture.manifest");
    println!("cargo:rerun-if-changed=build.rs");
    let dir = PathBuf::from(env::var_os("OUT_DIR").unwrap());
    write_icon(&dir.join("capture.ico"));
    fs::copy("assets/Capture.manifest", dir.join("app.manifest")).unwrap();
    fs::write(
        dir.join("capture.rc"),
        r#"
1 ICON "capture.ico"
1 24 "app.manifest"
1 VERSIONINFO
FILEVERSION 0,1,0,0
PRODUCTVERSION 0,1,0,0
BEGIN
 BLOCK "StringFileInfo"
 BEGIN
  BLOCK "040904b0"
  BEGIN
   VALUE "FileDescription", "Windual Capture\0"
   VALUE "ProductName", "Windual Capture\0"
   VALUE "FileVersion", "0.1.0\0"
  END
 END
END
"#,
    )
    .unwrap();
    let gnu = env::var("CARGO_CFG_TARGET_ENV").unwrap() == "gnu";
    let mut proc = Command::new(if gnu { "windres.exe" } else { "rc.exe" });
    let file = if gnu { "capture.o" } else { "capture.res" };
    if gnu {
        proc.args(["-i", "capture.rc", "-O", "coff", "-o", file]);
    } else {
        proc.args(["/nologo", "/fo", "capture.res", "capture.rc"]);
        println!("cargo:rustc-link-arg=/MANIFEST:NO");
    }
    assert!(proc.current_dir(&dir).status().unwrap().success());
    println!("cargo:rustc-link-arg={}", dir.join(file).display());
}
