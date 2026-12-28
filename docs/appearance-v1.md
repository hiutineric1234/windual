# Windual appearance sync

Windual publishes the current user's chosen colors in `%LOCALAPPDATA%\Windual\appearance-v1.json`. This local UTF-8 file contains only a style ID, material and sync preferences, and colors. Windual writes the whole file atomically on launch and after a change. Other apps can follow the style without a background service or a network connection.

## Example

```json
{
  "version": 1,
  "style": "ocean",
  "glass": true,
  "transparency": true,
  "material": "regular",
  "liquidGlass": true,
  "lightTint": true,
  "refraction": true,
  "glassSource": "auto",
  "syncBrowser": true,
  "syncIme": true,
  "background": "#08172C",
  "surface": "#142D48",
  "accent": "#7DCCFF",
  "secondary": "#69E5D1",
  "text": "#F1F8FF",
  "muted": "#B2C5D9",
  "border": "#385A77",
  "glow": "#266CC3",
  "shade": "#354F96"
}
```

| Field | Meaning |
| --- | --- |
| `version` | Integer `1` |
| `style` | Lowercase ID. The current IDs are `windows`, `custom`, `ocean`, `jade`, `sunset`, `orchid` and `graphite`. |
| `glass` | Boolean indicating the user's preference. Use a solid surface where transparency is unavailable. |
| `transparency` | Optional boolean reflecting Windows transparency availability. Use an opaque fallback when false. |
| `material` | Optional finish. Use `clear`, `regular` (default) or `frosted` when glass is enabled. Use `solid` when glass is disabled. |
| `liquidGlass` | Optional boolean, default true. False selects the lighter Windows glass path. Respect `glass`, `transparency` and local accessibility settings first. |
| `lightTint`, `refraction` | Optional booleans, each defaulting to true. Clients that own an input image can bend its pixels. The image-free toolbar can adjust the appearance of the glass edge. |
| `glassSource` | Optional desktop source. `auto` (default) uses a local wallpaper with Afterglow as fallback. `afterglow` requests Windual's bundled picture. `wallpaper` skips the bundled fallback. See [Liquid Glass](liquid-glass.md) for how the launcher and other surfaces use these settings. |
| `syncBrowser`, `syncIme` | Optional booleans, default true. When its flag is false, the corresponding client returns to its own local theme. Client overrides take precedence. |
| `background`, `surface` | Window background and raised cards or menus |
| `accent`, `secondary` | Selection, focus and complementary highlights |
| `text`, `muted`, `border` | Primary text, secondary text and outlines |
| `glow`, `shade` | Optional gradient colors |

Each color is an opaque sRGB string of exactly seven characters in `#RRGGBB` form. The values in the file take precedence over any preset name. The [shared palette table](../HardwareBar/ColorStyles.txt) lists the name, background, surface, accent, secondary, glow and shade in that order. The last two rows hold the five background and five accent swatches used for custom combinations. Preset indices are stable. Clients use the published colors for a custom combination.

## Reading the style

Read the file only when following Windual. Keep the last valid colors or the local theme if the file is missing, too large (over 4 KiB), malformed or an unsupported version. Allow unknown extra fields. Treat the contents as data and validate colors before using them. Read on launch and recheck on activation, on the next popup or after a file replacement. A client may provide an independent override. Follow Windows high contrast and reduced transparency preferences where supported.

Windual is the sole writer. The file does not include wallpaper paths, clipboard history, shortcuts, window titles, browsing data or typed text. Only the separate **Apply** and **Restore** wallpaper actions change the desktop background. **Pointer light** is local to the toolbar.
