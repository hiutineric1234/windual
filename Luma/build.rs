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
                    for (i, c) in [[255, 216, 238], [255, 151, 177], [231, 94, 111]]
                        .iter()
                        .enumerate()
                    {
                        let dy = y - 12. - i as f32 * 7.5;
                        if (x - 20.).abs() / 18.5 + dy.abs() / 10.7 < 1. {
                            for j in 0..3 {
                                sum[j] += if dy > 2. { c[j] * 86 / 100 } else { c[j] };
                            }
                            sum[3] += 1;
                            break;
                        }
                    }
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
    println!("cargo:rerun-if-changed=assets/Luma.manifest");
    println!("cargo:rerun-if-changed=build.rs");
    let dir = PathBuf::from(env::var_os("OUT_DIR").unwrap());
    write_icon(&dir.join("luma.ico"));
    fs::copy("assets/Luma.manifest", dir.join("app.manifest")).unwrap();
    fs::write(
        dir.join("luma.rc"),
        r#"
1 ICON "luma.ico"
1 24 "app.manifest"
1 VERSIONINFO
FILEVERSION 0,1,0,0
PRODUCTVERSION 0,1,0,0
BEGIN
 BLOCK "StringFileInfo"
 BEGIN
  BLOCK "040904b0"
  BEGIN
   VALUE "FileDescription", "Windual desktop widgets\0"
   VALUE "ProductName", "Windual\0"
   VALUE "FileVersion", "0.1.0\0"
  END
 END
END
"#,
    )
    .unwrap();
    let gnu = env::var("CARGO_CFG_TARGET_ENV").unwrap() == "gnu";
    let mut proc = Command::new(if gnu { "windres.exe" } else { "rc.exe" });
    let file = if gnu { "luma.o" } else { "luma.res" };
    if gnu {
        proc.args(["-i", "luma.rc", "-O", "coff", "-o", file]);
    } else {
        proc.args(["/nologo", "/fo", "luma.res", "luma.rc"]);
        println!("cargo:rustc-link-arg-bin=luma=/MANIFEST:NO");
    }
    assert!(proc.current_dir(&dir).status().unwrap().success());
    println!("cargo:rustc-link-arg-bin=luma={}", dir.join(file).display());
}
