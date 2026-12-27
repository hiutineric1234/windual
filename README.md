# Windual

Windual puts a launcher, live hardware charts, media controls and a capture editor on a Windows desktop. It is designed for two monitors, including displays arranged above or to the left of the primary screen.

[**Luma**](Luma/README.md) is the Rust desktop widget host. [**Hardware Bar**](HardwareBar/README.md) is the C# toolbar. They run as separate native Windows apps and share a player, navigation and Windows accent styling. You can build and start both from this folder.

| Desktop widgets | Toolbar and capture |
| --- | --- |
| Group apps, websites, files, folders and scripts | Dock the bar at the top, left or right of a display |
| Drag, resize, fold or lock individual panels | Open display, sound and microphone controls on the same screen |
| See CPU, GPU, memory, network, disk and drive data | Take screenshots, record short GIFs and mark up the result |
| Rank apps by current resource use or visits | Pin tools including a timer, clipboard, calculator and currency converter |
| Control the selected player from **Now playing** | Choose a Windows media session or open local audio files |

![Example desktop widgets showing live charts, app rankings and playback controls](docs/widgets.png)

## Build and run

Use Windows 11 x64. For a standard Rust build, install [Rust](https://www.rust-lang.org/tools/install) with the x64 MSVC target and the Visual Studio C++ build tools with a Windows SDK. Use an x64 Developer Command Prompt where `cargo.exe`, `link.exe` and `rc.exe` are on PATH. The toolbar uses the x64 .NET Framework compiler, WPF and Windows metadata already present on a standard Windows 11 installation.

```bat
git clone https://github.com/hiutineric1234/windual.git
cd windual
Build.cmd
Windual.cmd
```

Cargo retrieves the dependencies pinned in `Luma/Cargo.lock` on the first build. The build produces `Luma\Luma.exe` and `HardwareBar\HardwareBar.exe`. Keep the two folders together. Running **Windual.cmd** starts both apps and builds missing executables. **Build.cmd test** runs the Rust suite and the toolbar's rendering, counter, capture and layout checks.

## First use

- **Manage widgets** from the toolbar's sliders menu under **Desktop widgets…**, or run **Luma.exe**. In Luma, select **Widgets**. Hover a widget title and choose **…** to get there from the desktop.
- **Arrange the desktop** by dragging each title. Double-click a title to fold it. Drag the lower-right corner to resize. Open **Widgets → Lock layout** to prevent accidental moves.
- **Check performance** by clicking a live widget. Under **Device → Top apps**, choose CPU, Memory or GPU, then choose 3, 5 or 8 apps. Select **Add to desktop** for a persistent panel. The toolbar's CPU, memory and GPU panels also open **Top apps**.
- **See frequent apps** under **Device → Most used → Start counting**. This is optional and starts from zero. Choose visits or active time, for today or the last seven days.
- **Capture** by clicking the camera. Drag a region or pick **Full screen**. Select **Record GIF** before drawing a region to make an animation. Edit the result, then click **Copy** or **Save as**.
- **Choose music** by clicking the title or cover inside **Now playing**. Use the toolbar's Music panel to select a source. Playback controls depend on the source.
- **Start at sign-in** from the toolbar settings and Luma's **Appearance** page. Each app has its own switch. To rebuild, use **Widgets → Exit Luma** and **Exit Hardware Bar** before replacing the running executables.

## Privacy and compatibility

Shortcut and layout settings are local to the Windows user. Live resource rankings stay in memory. Optional usage history stores daily visit counts and active seconds by app name. Clipboard history is also opt-in. Captures stay in the editor until you copy or save them. Copying a GIF creates a temporary file for pasting. Currency rates come from Frankfurter when you use currency conversion.

The desktop panels use Explorer's desktop view. If that view is unavailable, open Luma as a normal launcher. GPU telemetry and monitor controls depend on the driver and display. Some protected windows cannot be captured. The examples in this repository use synthetic data.

See the [Luma controls and data guide](Luma/README.md) and [Hardware Bar tools and settings](HardwareBar/README.md) for details.
