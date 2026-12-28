# Windual

**Windual** brings your toolbar, app groups, live hardware charts and desktop widgets together in one Windows app. It remembers positions on stacked and side-by-side displays.

Open **Windual.exe** to manage everything. The [C# host](HardwareBar/README.md) runs the toolbar and the [Rust desktop component](Luma/README.md) draws the widgets. [Windual Capture](Capture/README.md) opens on demand. The components share one sign-in switch, glass style and Top apps list size.

If you hide the toolbar, open **Windual** again from Start or click its tray icon to bring it back. You can also run `Windual.exe --show` to restore just the bar. Pinned panels return with it. **Hide over full-screen apps** still applies on each display.

| Desktop widgets | Toolbar and capture |
| --- | --- |
| Group apps, websites, files, folders and scripts | Dock the bar at the top, left or right of a display |
| Drag, resize, fold or lock individual panels | Open display, sound and microphone controls on the same screen |
| See CPU, GPU, memory, network, disk and drive data | Mark up screenshots, export GIFs or WebP stickers and record video with optional audio |
| Rank apps by current resource use or visits | Switch windows, pin apps and scripts, and see up to three suggestions |
| Fit widgets on a smaller display when monitors change | Open Capture, Timer, Clipboard, Pin app, Music and Calculator from one Tools button |
| Show notifications from the apps you choose | Preview captures on the desktop, then copy, edit or save |
| Reuse a copied picture or text from the desktop | Search the same clipboard history from the toolbar |
| Control the selected player from **Now playing** | Choose a Windows media session or open local audio files |

![Example desktop widgets showing live charts, app rankings and playback controls](docs/widgets.png)

## Colors and glass

Open **Settings → Appearance → Glass & sync**, or right-click a blank part of the toolbar and choose **Appearance & effects**.

| Tab | What you can change |
| --- | --- |
| **Colors** | Follow the Windows accent or pick Ocean, Jade, Sunset, Orchid or Graphite. Choose which companion apps can follow your colors. |
| **Glass** | Choose Clear, Regular, Frosted or Solid. On a transparent finish, try the **Light tint** and **Refraction** switches in the live preview. **Windows glass** uses the lighter native backdrop. |
| **Layout** | Mix custom colors, adjust opacity and change icon size and corners. |
| **Effects** | Move the pointer along the bar to see a soft reflection. Switch off **Pointer light** independently, or set motion to **Off**. |

![Performance widget rendered with sample data over Afterglow](docs/performance-glass.png)

With **Desktop widget background → Auto**, widgets refract the local wallpaper at the display's native pixel size. The toolbar and its panels draw a transparent tint and highlights over the Windows backdrop. They never paint a wallpaper image inside the bar. Capture reuses its frozen selection image. The [shared Rust optics](Optics/src/lib.rs) draw the glass before text and controls. See [how the layers work](docs/liquid-glass.md) for limitations and performance settings.

**Colors → Desktop wallpaper** lets you **Preview** [Afterglow](Wallpapers/Afterglow.png). Choose **Use on all displays → Apply** to change the Windows desktop. Use **Previous background → Restore** to return to the saved picture or solid color. Selecting a style alone keeps your desktop unchanged.

Under **Also match colors in**, choose **Neither**, **Sable**, **Flow** or **Both**. Compatible builds of Sable and Flow can follow [the local style file](docs/appearance-v1.md). Each app controls its own rendering and can override the shared colors. Windual retains its Direct2D and Windows Forms interfaces, with visual inspiration from [Glassloom](https://github.com/cloakyard/glassloom).

## Apps and tools

Click the **magnifying glass** beside the four colored squares to search on that display. Type an app name, use ↑ or ↓ to select a result and press **Enter**. **Esc** closes search. With an empty query, click a **Most used** app to launch it or switch to its window. Windual shows pinned or running apps under **Quick access** when there are no matching visits.

![App search with six example shortcuts](docs/app-search.png)

Click the **four colored squares** to open Tools. Choose **Pin app** to add an app, script, file or website. Right-click a tile for its options. When an app opens, its icon appears on the bar. A number on the icon means you can choose between windows. A small star marks a suggestion based on visits this week.

![Example of the Tools grid, live app buttons and suggested apps](docs/apps-and-tools.png)

Click the **⌃** beside the system controls to open Explorer's hidden icons beside the bar. Click again to close it. You can toggle this button under **Controls → Hidden system tray icons**. If the Windows chevron is disabled or unavailable, Windual offers taskbar settings and a way to show the Windows taskbar.

To try Windual in place of the Windows taskbar, right-click a blank part of the bar and choose **Hide Windows taskbar while running**. It starts off on a new installation. Press **Ctrl + Alt + Shift + T** to bring the Windows taskbar back, or run `WindualRecovery.exe`. Your Windows auto-hide preference still applies. See [app switching and taskbar recovery](HardwareBar/README.md#apps-and-tools).

## Build and run

Use Windows 11 x64. For a standard Rust build, install [Rust](https://www.rust-lang.org/tools/install) with the x64 MSVC target and the Visual Studio C++ build tools with a Windows SDK. Use an x64 Developer Command Prompt where `cargo.exe`, `cl.exe`, `link.exe` and `rc.exe` are on PATH. Capture builds the bundled WebP encoder with the C compiler and uses Windows Media Foundation for MP4. Hardware Bar uses the .NET Framework compiler, WPF and Windows metadata included in Windows 11.

```bat
git clone https://github.com/hiutineric1234/windual.git
cd windual
Build.cmd
Windual.exe
```

Keep the `Optics`, `Luma` and `Capture` source folders together. The first build uses their pinned Rust dependencies. Keep `Windual.exe` together with `WindualRecovery.exe`, `Luma\Luma.exe`, `Luma\windual_glass.dll`, `Wallpapers\Afterglow.png` and `Capture\WindualCapture.exe` in the built folder layout. In a source checkout, **Windual.cmd** also builds any missing components before launching. **Build.cmd test** runs the portable optics tests, the Windows Rust suites and the toolbar checks.

## First use

- **Open Windual** from the tray icon or the Start menu shortcut if installed. Click **Widgets**, then choose **Tools**, **Hardware** or **Groups**. Use **+ Add** to pin a card, or **Remove** to hide it. Right-click supported toolbar icons to show or remove the matching desktop widget.
- **Manage startup** under **Settings → Start with Windows**. The single shortcut runs `Windual.exe --startup` to restore the bar and your pinned widgets without opening the manager. Choose **Toolbar settings** for monitors, position and shortcuts. Open **Glass & sync** to choose the shared color style and finish.
- **Arrange the desktop** by dragging each title. Double-click a title to fold it. Drag the lower-right corner to resize. Open **Widgets → Lock layout** to prevent accidental moves.
- **Check performance** by clicking a live widget. Under **Device → Top apps**, choose CPU, Memory or GPU, then choose 3, 5 or 8 apps. Select **Add to desktop** for a persistent panel. The toolbar's CPU, memory and GPU panels share these rankings. The Windual row groups its components so you can see their total private memory use.
- **Open frequent apps** from **Widgets → Tools → Most used**. Click any app row to switch to it or launch it. To start local counting, choose **Device → Most used → Start counting**. Choose visits or active time for today or the last seven days.
- **Choose notifications** under **Widgets → Tools → Notifications → + Add**. Click **Apps** in the widget, allow notification access if prompted, then search and switch on individual senders. **Selected only** lists your choices. Text previews start off.
- **Pin Capture** from **Widgets → Tools → Capture → + Add**. Choose **Screenshot**, **Record GIF** or **Record video**. Select a region on either monitor. For a recording, check the format on the bar and click **Record**. Click **Stop** to see the result in the widget.
- **Redact a screenshot or GIF** from its desktop preview or press **R** in the editor. Drag a rectangle, check the result, then use **Copy** or **Save as**. See [redaction and margins](Capture/README.md#redact-before-sharing).
- **Set a capture key** by opening **Tools**, right-clicking **Capture** and choosing **Capture shortcut → Print Screen** or **Ctrl + Print Screen**. This is optional. The key and the camera open the same selector with MP4 first. See [Capture](Capture/README.md) for audio options and sticker export.
- **Choose music** by clicking the title or cover inside **Now playing**. Use the toolbar's Music panel to select a source. Playback controls depend on the source.
- **Share clipboard history** under **Widgets → Tools → Clipboard → + Add**. History starts off. Choose whether to remember text only or include pictures. Click an entry to copy, then press Ctrl + V in your destination. See [clipboard controls and privacy](Luma/README.md#clipboard).
- **Pause clipboard history** with **Pause 10m** on the desktop widget, **Pause 10 min** in the toolbar panel or a right-click on **Clipboard** in **Tools**. This hides previous entries and skips new copies in Windual. The Windows clipboard still works. Select **Resume now** to finish early.
- **Close the manager** with **×** and keep the toolbar and widgets running. Use **Settings → Exit Windual** to close both. Before rebuilding, save anything you want to keep in Capture and close it separately.

![Windual widget manager with Tools selected](docs/tools.png)

![Windual settings for startup, toolbar and appearance](docs/settings.png)

![A temporary recording in the Capture widget with Play video, Copy file and Save as](docs/video-widget.png)

## Privacy and compatibility

Shortcut and layout settings are local to the Windows user. Live resource rankings stay in memory. Optional usage history stores daily visit counts and active seconds by app name. The optional clipboard list keeps up to 20 text and picture entries in memory, with a 48 MiB limit on retained data. The list clears on lock, exit or disabling history. Masking can miss unmarked passwords, especially in a browser. Use **Hide text** to mask all text previews. Luma filters notifications locally and keeps message previews in memory. Currency rates come from Frankfurter when you use currency conversion.

Capture keeps one preview. **Stop** puts an MP4 in a temporary disk cache. Choose **Save as** to keep it. Completing another capture or clearing the preview discards the unsaved video without asking. Cancelling the selector keeps the previous result. Save screenshots and GIFs to keep them too. Copying a GIF or WebP creates a temporary file for pasting. Each new recording starts with **Silent** selected. Audio devices open only after you choose an audio source and start recording.

The desktop panels use Explorer's desktop view. If that view is unavailable, open Windual as a normal launcher. GPU telemetry and monitor controls depend on the driver and display. Some protected windows cannot be captured. The examples in this repository use synthetic data.

See the guides for [desktop widgets](Luma/README.md), [Hardware Bar](HardwareBar/README.md) and [Windual Capture](Capture/README.md), along with the [third-party notices](ThirdPartyNotices.txt).
