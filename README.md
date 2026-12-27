# Windual

Windual puts a launcher, live hardware charts, media controls and a capture editor on a Windows desktop. It is designed for two monitors, including displays arranged above or to the left of the primary screen.

[**Luma**](Luma/README.md) hosts the desktop widgets in Rust. [**Hardware Bar**](HardwareBar/README.md) provides the C# toolbar. [**Windual Capture**](Capture/README.md) is an on-demand Rust app for screenshots, GIFs and MP4 recordings. They share your Windows accent color and work together across displays.

| Desktop widgets | Toolbar and capture |
| --- | --- |
| Group apps, websites, files, folders and scripts | Dock the bar at the top, left or right of a display |
| Drag, resize, fold or lock individual panels | Open display, sound and microphone controls on the same screen |
| See CPU, GPU, memory, network, disk and drive data | Mark up screenshots, export GIFs or WebP stickers and record video with optional audio |
| Rank apps by current resource use or visits | Pin tools including a timer, clipboard, calculator and currency converter |
| Show notifications from the apps you choose | Preview captures on the desktop, then copy, edit or save |
| Control the selected player from **Now playing** | Choose a Windows media session or open local audio files |

![Example desktop widgets showing live charts, app rankings and playback controls](docs/widgets.png)

## Build and run

Use Windows 11 x64. For a standard Rust build, install [Rust](https://www.rust-lang.org/tools/install) with the x64 MSVC target and the Visual Studio C++ build tools with a Windows SDK. Use an x64 Developer Command Prompt where `cargo.exe`, `cl.exe`, `link.exe` and `rc.exe` are on PATH. Capture builds the bundled WebP encoder with the C compiler and uses Windows Media Foundation for MP4. Hardware Bar uses the .NET Framework compiler, WPF and Windows metadata included in Windows 11.

```bat
git clone https://github.com/hiutineric1234/windual.git
cd windual
Build.cmd
Windual.cmd
```

The first build uses the pinned dependencies in `Luma/Cargo.lock` and `Capture/Cargo.lock`. Keep `Luma\Luma.exe`, `HardwareBar\HardwareBar.exe` and `Capture\WindualCapture.exe` in their sibling folders. **Windual.cmd** starts the desktop and toolbar, building missing executables if needed. **Build.cmd test** runs both Rust suites and the toolbar checks.

## First use

- **Manage widgets** from the toolbar's sliders menu under **Desktop widgets…**, or run **Luma.exe**. In Luma, select **Widgets**. Hover a widget title and choose **…** to get there from the desktop.
- **Arrange the desktop** by dragging each title. Double-click a title to fold it. Drag the lower-right corner to resize. Open **Widgets → Lock layout** to prevent accidental moves.
- **Check performance** by clicking a live widget. Under **Device → Top apps**, choose CPU, Memory or GPU, then choose 3, 5 or 8 apps. Select **Add to desktop** for a persistent panel. The toolbar's CPU, memory and GPU panels also open **Top apps**.
- **See frequent apps** under **Device → Most used → Start counting**. This is optional and starts from zero. Choose visits or active time for today or the last seven days. Pin **Most used** under **Widgets → Tools**.
- **Choose notifications** under **Widgets → Tools → Notifications → + Add**. Click **Apps** in the widget, allow notification access if prompted, then search and switch on individual senders. **Selected only** lists your choices. Text previews start off.
- **Pin Capture** from **Widgets → Tools → Capture → + Add**. Choose **Screenshot**, **Record GIF** or **Record video**. Select a region on either monitor. For a recording, check the format on the bar and click **Record**. Click **Stop** to see the result in the widget.
- **Set a capture key** by right-clicking the toolbar camera and choosing **Capture shortcut → Print Screen** or **Ctrl + Print Screen**. This is optional. The key and the camera open the same selector with MP4 first. See [Capture](Capture/README.md) for audio options and sticker export.
- **Choose music** by clicking the title or cover inside **Now playing**. Use the toolbar's Music panel to select a source. Playback controls depend on the source.
- **Start at sign-in** from the toolbar settings and Luma's **Appearance** page. Each app has its own switch. Before rebuilding, save your work, clear the current capture and exit Luma and Hardware Bar.

![A temporary recording in the Capture widget with Play video, Copy file and Save as](docs/video-widget.png)

## Privacy and compatibility

Shortcut and layout settings are local to the Windows user. Live resource rankings stay in memory. Optional usage history stores daily visit counts and active seconds by app name. Clipboard history is also opt-in. Luma filters notifications locally and keeps message previews in memory. Currency rates come from Frankfurter when you use currency conversion.

Capture keeps one preview. **Stop** puts an MP4 in a temporary disk cache. Choose **Save as** to keep it. Completing another capture or clearing the preview discards the unsaved video without asking. Cancelling the selector keeps the previous result. Save screenshots and GIFs to keep them too. Copying a GIF or WebP creates a temporary file for pasting. Each new recording starts with **Silent** selected. Audio devices open only after you choose an audio source and start recording.

The desktop panels use Explorer's desktop view. If that view is unavailable, open Luma as a normal launcher. GPU telemetry and monitor controls depend on the driver and display. Some protected windows cannot be captured. The examples in this repository use synthetic data.

See the guides for [Luma](Luma/README.md), [Hardware Bar](HardwareBar/README.md) and [Windual Capture](Capture/README.md), along with the [third-party notices](ThirdPartyNotices.txt).
