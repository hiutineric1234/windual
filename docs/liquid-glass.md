# Liquid Glass in Windual

Right-click a blank part of the toolbar and open **Appearance & effects → Glass**. From the manager, open **Settings → Appearance → Glass & sync**. Start with **Regular**, **Liquid Glass**, **Light tint** and **Refraction**. Switch each option separately to see what changes.

<img src="liquid-glass.png" width="356" alt="Glass panel with the finish, renderer, tint, refraction and desktop widget background controls">

## What the glass can see

| Surface | Source and behavior |
| --- | --- |
| Toolbar, app shelf and flyouts | Windows supplies the backdrop. Windual adds a transparent tint, a fine highlight, inner shading and a rounded edge. **Refraction** changes the edge profile. The toolbar contains no wallpaper image and cannot bend the contents of another window. |
| Desktop widgets | Windual reads the monitor's local wallpaper picture and renders it in physical screen coordinates. The lens bends lines near the glass edge. The center stays legible. Pictures under the widgets move with the desktop as you drag a widget. |
| Manager cards | Windual uses a shared view of Afterglow for the cards when **Auto** or **Afterglow** is selected. **Wallpaper** leaves the manager on its native finish. |
| Capture selector | Windual reuses a crop of the frame that Capture already froze for your selection. The controls and their reflections stay out of the exported file. |

**Desktop widget background** controls the picture available to widgets. **Auto** uses a local desktop picture and falls back to the bundled Afterglow when no picture is available. **Afterglow** always requests the bundled image. **Wallpaper** uses the current desktop picture only. If the picture cannot be decoded, a surface falls back to its simpler finish. A video wallpaper or an application behind a widget cannot provide live refraction. Windual never starts a screen recording to draw glass.

To change the actual Windows desktop, open **Colors → Desktop wallpaper**. **Preview** opens the image without applying it. **Use on all displays → Apply** saves the previous background locally before setting Afterglow. **Previous background → Restore** uses that backup. Changing colors or the widget source alone leaves Windows wallpaper settings untouched.

## Sharpness and motion

The [Rust optics](../Optics/src/lib.rs) prepare the sharp and softened layers on the same physical pixel grid. A separable tent filter keeps the soft layer at full resolution. Both layers follow the same subpixel displacement with bilinear interpolation. Only the background passes through the lens. The renderer draws text, icons, numbers and charts afterward.

The toolbar uses the actual window size in physical pixels, including the last row or column when Windows scaling and toolbar zoom combine to produce a fraction. It requests higher-resolution icons when available and retains custom application icons if the artwork differs.

Move along the bar to see a small reflected light. **Effects → Pointer light** disables it separately from icon animations. **Motion → Off** removes motion. For a simpler backdrop, choose **Windows glass**. **Solid** removes transparency, which can also be disabled by Windows.

## Rendering and resource use

- The [desktop worker](../Luma/src/surface.rs) prepares the picture and lens away from the UI thread. It coalesces pending updates to each surface, discards stale results and reuses the uploaded Direct2D image when a graph changes. The manager releases its separate cache when dismissed.
- A raw and a softened BGRA image cost eight bytes per source pixel together. Two 2560 × 1440 monitors need about 56.25 MiB for those two layers on both screens. This excludes the application, foreground, textures, intermediate buffers and lens. The desktop worker limits cached sources to 16.8 million pixels combined and nine million per display. A single lens covers at most 1,048,576 pixels. Oversized surfaces use the simpler finish.
- The [toolbar](../HardwareBar/LiquidGlass.cs) caches its transparent layer by size, scale, finish, colors and shelf bounds. Pointer light uses the existing motion timer and settles when the pointer stops. Only the toolbar receives these pointer events.
- The [shared library](../Luma/src/liquid.rs) keeps `windual_lens_v1` available for existing clients. `windual_overlay_v1` draws a premultiplied BGRA overlay without an image input. `windual_lens_v2` accepts a caller-owned source and a separate output buffer. These functions keep no caller pointers after returning. Capture links the Rust implementation directly.
- The [appearance file](appearance-v1.md) shares colors and optional preferences. It contains no image data or desktop paths. Sable and Flow choose how to render the preferences they support.

## Reproducing the checks

Run `Build.cmd test` from the repository root on Windows. To run only the portable optical checks, use `cargo test --locked --manifest-path Optics\Cargo.toml`.

For optional visual comparisons, run these commands from the repository root in Command Prompt. The first test group writes sample images using fixture data and bundled artwork. The final test reads the current wallpaper on each connected display and requires a static local picture with visible detail. It prints timings and geometry without saving desktop images.

```bat
set "WINDUAL_GLASS_PREVIEW=%TEMP%\Windual-visuals"
if not exist "%WINDUAL_GLASS_PREVIEW%" mkdir "%WINDUAL_GLASS_PREVIEW%"
cargo test --locked --release --manifest-path Luma\Cargo.toml --bin luma -- --include-ignored --nocapture optics_tests
cargo test --locked --release --manifest-path Luma\Cargo.toml --bin luma -- --ignored --nocapture connected_wallpapers
```

View the output at 100% zoom. In `desktop-detail.bmp`, follow the thin cyan line into the Disk activity widget. The curve should bend smoothly near the rim while the chart, label and values stay sharp.
