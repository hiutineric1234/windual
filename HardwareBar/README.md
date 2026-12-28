# Hardware Bar

Hardware Bar provides the toolbar and Windows host in [Windual](../README.md). Open **Windual.exe** in the parent folder to use the toolbar and [desktop widgets](../Luma/README.md) together. Click the tray icon to open Windual, or right-click it for the toolbar menu.

Click the **sliders** near the clock for settings. You can also right-click an empty part of the toolbar or its tray icon. The same menu controls all three sections of the bar.

| Section | What belongs there |
| --- | --- |
| **Hardware** | Live readings and performance graphs |
| **Apps & tools** | Tools, pinned shortcuts, open windows and optional app suggestions |
| **Controls** | Bluetooth, Wi-Fi, Display, Sound, safe removal, keyboard layout, toolbar settings and clock |

## Hardware

Click a reading for its 60-second graph. **RAM** shows memory use across the whole PC. To check the toolbar itself, find **Windual.exe** in Task Manager and look at its working set. The bar tracks CPU and memory use, GPU load, video memory, GPU temperature, fan speed, network traffic and disk activity. A dash means a reading is unavailable or still loading. Choose which readings appear under **Hardware**. **Hardware → Refresh interval** controls how often they update.

Click CPU, RAM or GPU and select **Top apps** to compare 3, 5 or 8 applications. The list size also applies to the desktop. Right-click a reading to pin its matching widget. The panel groups processes by app name. It reuses the desktop's live rankings and falls back to its own counters if the desktop becomes unavailable. The Windual row adds up the private working sets of the toolbar, desktop and Capture. Choose CPU, private memory or GPU usage. Hover over a row to see all three metrics. Back closes the extra counters. **Most used apps** opens Luma's optional local visit history.

GPU readings depend on the driver. Load represents the busiest engine on the selected GPU. Hardware Bar does not collect CPU temperature.

## Apps and tools

Click the **⌃** beside the system controls to show Windows' own hidden tray icons next to this bar. Click it again to close the popup. Explorer owns the icons and handles their menus. The bar looks for a known Windows chevron through UI Automation. If the chevron is turned off, missing or unrecognized in the current display language, use **Taskbar settings** or restore the Windows taskbar. Toggle the Windual button under **Controls → Hidden system tray icons**.

Click the **four colored squares** in the middle of the bar. Choose **Capture**, **Timer**, **Clipboard**, **Pin app**, **Music** or **Calculator**. Use the arrow keys or Tab to move between tools and Enter to select. Right-click a tool or press Shift + F10 for options. **Alt + Left** returns to the grid. **Esc** closes it.

### Searching for apps

Click the **magnifying glass** next to Tools or right-click the bar and choose **Apps & tools → Search apps**. Type a name, initials or part of a name. Search includes local Start menu and desktop shortcuts, Windows apps, toolbar pins and known running applications. Common apps also accept Chinese names such as 記事本 or 檔案總管. Queries stay in the search window and clear when you close it.

- Select a result with **↑** or **↓** and press **Enter**, or click the result. **Esc** dismisses the window. While an input method is composing text, it handles these keys.
- Clear the query to see up to six **Most used** shortcuts based on the last seven days of visits. A dot marks an open app. **Quick access** shows pinned or running apps when there are no matching visits.
- Toggle **Apps & tools → Show search button** in the grouped layout. In the separate layout, choose **+ → Search apps** to pin it.

### Switching apps

- **Pin app or script** adds an app, file, folder, website or trusted script. You can also drag files onto the bar. A pinned script runs only when you open it. PowerShell uses the existing execution policy. Other scripts use their Windows file association.
- A dot marks a running app. The active app has a longer accent line. Click an icon to switch to its window, minimize the active window or restore a minimized window. A number opens a list of that app’s windows with the display and state of each. Use the arrows and Enter to choose.
- Open windows on the current Windows desktop appear automatically, including windows on another monitor. Windual groups them by program. A pinned executable or a plain local app shortcut can share its button with the running app. A shortcut with special arguments keeps its own launch action. Temporary buttons disappear when their last window closes.
- **+N** opens the rest of the list when space is tight. When the active app is in that list, its icon appears on the button and it comes first in the list. Right-click a running app or use **…** in that list to pin an app when a launch target is available. Right-click a pin to edit, move or remove it. Removing a pin leaves the original file intact. An open window remains available until it closes.
- Right-click a blank part of the bar for **Apps & tools → Show open windows** and **Most used suggestions**. Choose Off, 1, 2 or 3. Windual defaults to two suggestions after you enable **Device → Most used → Start counting**. A star marks a suggested app. Windual skips apps that are already open or pinned and apps without a known local launch target.
- The desktop shares up to 16 app names from seven days of local visit counts. Pausing counting removes suggestions. The bar reads window titles when you open the window picker or its menu and keeps them out of the usage history.
- In **Appearance & effects → Effects → Motion**, **Full** slides the entire Tools panel a short distance away from the bar. All six tiles are available immediately. Choose **Fade** for less motion or **Off** for none. Windual also respects the Windows menu animation setting.

### Replacing the Windows taskbar

On a new installation, the Windows taskbar stays visible. To hide it across displays, right-click the Windual bar and select **Hide Windows taskbar while running**. Explorer keeps running. Windual leaves the Windows Start menu and notification area with Explorer. Press the Windows key for Start. Restore the Windows taskbar when you need its tray icons.

| To bring back the Windows taskbar | Action |
| --- | --- |
| From Windual | Open **Tools → Show Windows taskbar** or use the same command on the bar’s right-click menu. |
| From the keyboard | Press **Ctrl + Alt + Shift + T**. |
| If Windual stops responding | Run **WindualRecovery.exe** next to Windual, or run `Windual.exe --restore-taskbar`. |

Windual starts a separate recovery helper only for this option. It checks the recovery shortcut before hiding the taskbar. If the shortcut is busy, Windual leaves the taskbar available. The helper restores the taskbar on exit or after about seven seconds without a response. Choosing **Hide toolbar** temporarily restores it too. If Windows auto-hide was on before, move the pointer to the taskbar edge to reveal it after recovery.

### Using the tools

Right-click a tile and choose **Pin panel** to keep a tool open while you use another. Capture has its own window and desktop widget.

- **Capture** opens the [Windual capture bar](#capture-and-print-screen). Right-click the camera for individual modes, the open preview, the keyboard shortcut and alternate capture tools.
- **Clipboard history** starts off. Enable text or text and pictures in either the toolbar or the [Clipboard widget](../Luma/README.md#clipboard). They share a single list of up to 20 new copies in memory, with a 48 MiB data limit. Type to search visible text, click an entry to copy, then paste with Ctrl + V. The × removes an entry. Choose **Pause 10 min** to temporarily hide earlier entries and skip new text and pictures. The Clipboard icon shows a pause badge. Right-click it to pause or resume. **Hide text** masks all text previews while continuing to collect entries. The list clears on lock, exit or disabling history. Windows clipboard history is independent. Password detection can miss unmarked browser copies.
- **Position shortcut** moves a pin to a different spot. Pick **Shortcuts** to return it to the center.
- For separate tool icons, turn off **Apps & tools → Group tools in one button**. Your existing tool choices return. Use **+** or **Manage shortcuts** to add and remove individual tools in that layout.

### Capture and Print Screen

Choose **Tools → Capture** to open [Windual Capture](../Capture/README.md). **Record video** is selected first. Choose **Screenshot** or **Record GIF** to switch. Right-click the **Capture** tile to open a mode directly. The toolbar has a fallback screenshot and GIF editor if the separate Rust app is missing.

To open the same selector from another app, right-click **Capture** and choose **Capture shortcut → Print Screen** or **Ctrl + Print Screen**. You can also use **Apps & tools → Capture shortcut** in the toolbar menu. New installations start with the shortcut **Off**. Windows reserves the chosen combination while Hardware Bar is running with Windual as the default camera. If it is taken, select the other combination or free the key in the app that owns it. Changing the camera provider or choosing **Off** releases the key.

![Windual Capture with MP4 selected](../docs/capture-modes.png)

Select an area on either monitor. MP4 and GIF wait for **Record**. For MP4, select **Silent**, **System audio**, **Microphone** or **Both**. Click **Stop** to preview. Choose **Save as** to keep a video before you replace the preview. Pin **Windual → Widgets → Tools → Capture → + Add** to preview the result. Use **Redact** or press **R** in the image editor to cover sensitive areas before sharing. The [Capture guide](../Capture/README.md) covers editing, stickers and recording limits.

Use `Windual.exe --capture` or `Windual.exe --gif` for Windows shortcuts. Both commands work with a running toolbar or start it as needed. `Windual.exe --video` launches the Rust selector directly.

**Apps & tools → Screenshot tool** or **right-click Capture → Default camera action** lets you choose Windual, PicPick or Windows Snipping Tool. PicPick uses its own Region shortcut under **Options → Hotkeys**. Choose a Print Screen combination. If PicPick is closed, the first capture can take a few seconds.

### Music

The desktop **Now playing** widget in Luma uses the same selected player and local queue as this panel.

Open **Music → Playback source** to choose a running media app. The available playback and seek buttons depend on the app. For local music, select **Open audio files**, choose one or more files and press Play. Closing the panel keeps local playback going. **Play queue → Clear queue** stops it and removes the list.

### Calculator and currency

Click the keys or type while the calculator is focused. Enter calculates, Backspace deletes a digit and Ctrl + C copies the result. **History** keeps the last 12 calculations until you clear it or exit.

Choose **Currency** and select each currency by name or code. The middle arrows swap the pair. Use the keypad or keyboard to calculate in the source currency. The conversion updates as you type.

- To total two prices, type `80 + 20 =`. The source amount becomes 100 and the converted total appears below it.
- For a 10% discount on 200, type `200 − 10 % =`. The new amount is 180.
- **=** or Enter finishes the calculation and keeps the Currency tab open. **Copy result** or Ctrl + C copies the converted amount. **Use result** brings it into Standard.

The panel shows the date of the [Frankfurter](https://frankfurter.dev/) reference rate. Banks may use a different rate or charge fees. Hardware Bar downloads a rate table and calculates locally. Your amount stays on your PC. Opening the tab checks for updates if the saved table is over an hour old. The circular arrow refreshes it manually. If an update fails, the last saved rates remain available with an **Offline** label.

### Timer

Click **Tools → Timer**. The Tools icon shows progress while the grid is closed.

1. Pick a preset or use the arrows for hours, minutes and seconds.
2. Select **Visual**, **Sound** or **Both**. For sound, choose **Glass** or **Wood** and select **Play once**, **Play twice** or **Play 3 times**. **Alert volume** adjusts this timer independently of Windows volume. **Preview** lets you try the alert without starting or changing a countdown.
3. Click **Start countdown**. The Timer tile shows the remaining time. Close the panel to keep working. Reopen Timer to pause, resume or reset.
4. At zero, the tile displays **Done**. In visual mode the open timer turns into a completion card. With the panel closed, a small card appears next to the bar for ten seconds without taking keyboard focus. **Dismiss** stops the sound immediately. **Repeat** starts the same countdown again. Full-screen hiding also hides the card. Exiting the app ends the timer.

[Glass WAV](Sounds/Glass.wav) · [Glass MP3](Sounds/Glass.mp3) · [Wood WAV](Sounds/Wood.wav) · [Wood MP3](Sounds/Wood.mp3)

## Controls

**Display** and **Sound** open separate panels on the monitor you clicked. Each can stay pinned while the other is open.

| Display | Sound |
| --- | --- |
| Adjust brightness and contrast for each monitor. **Monitor input** and **Projection mode** ask for confirmation before switching. | Choose the output device, set volume and mute, or use **App mixer** for individual apps. Choose **Microphone** for input devices. Input volume, mute and the peak meter are on the main Sound panel. |

- Monitor adjustments require DDC/CI support. Opening Display only reads values. Switching input may require the monitor’s physical controls to switch back.
- **Right-click the speaker** to switch between the two saved outputs. To change the pair, left-click the speaker, open **Quick switch**, choose two devices and select **Save pair**. Choose **Turn off** to disable switching.
- Scroll over the speaker for volume or middle-click it to mute. Inside Sound, click the small speaker or microphone icon next to its slider to mute that device. The input meter reads the device level without recording audio.
- **Wi-Fi** and **Bluetooth** show the available connections and paired devices. Windows handles credentials and pairing. **Remove hardware** asks for confirmation before ejecting a supported drive.
- **Keyboard layouts** switches the language for the previously active app. The clock opens the calendar. **Controls → Show seconds** changes the clock format.

### Game + video

Open **Display → Game + video** before entering fullscreen. The panel shows each screen’s name and current refresh rate. Use an extended desktop with League of Legends on the primary screen and Chrome fullscreen on the second. Keep **Hide over full-screen apps** enabled. The toolbar detects fullscreen separately on each display, even when the other screen has focus.

| Mode | What happens during play |
| --- | --- |
| **Off** | Keeps the usual hardware sampling. The fullscreen visibility preference still applies. |
| **Quiet** (default) | Pauses the hardware sampler when the game has focus and all bars are hidden. Pinned panels return when their screen is available. A running countdown still expires on time. |
| **Inset** | Adds a two-pixel trim at the bottom of fullscreen Chrome while League has focus. The app restores the original size on leaving the game if the window still has the adjusted bounds. If Chrome refuses the change, the bar falls back to Quiet. |

Inset is an experiment. [Windows presentation behavior](https://learn.microsoft.com/en-us/windows/desktop/direct3ddxgi/for-best-performance--use-dxgi-flip-model) can depend on the window size and the graphics hardware. A smoother game is possible, but results vary. Hardware Bar leaves the game window, driver settings and display modes alone.

#### Compare the modes

1. In a practice session, choose **Compare modes → Start**. Enter fullscreen in Chrome on the second screen, then return to the game. The test waits up to 15 minutes for this combination.
2. Keep League in focus and move through a similar scene for about 35 seconds. After a short settling period, the tool samples 12 seconds per mode. Leaving the game or closing fullscreen video stops the test. **Cancel** clears a pending test.
3. Leave fullscreen and open **Display → Game + video** again. The table shows median and P99 frame times in milliseconds. P99 is the time at or below which 99% of frames fell. A lower value usually means shorter delays. Repeat a close result before switching modes. The test keeps your previous selection.

The comparison uses the [PresentMon console tool](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) bundled with compatible AMD drivers. It requests frame intervals for the game process only, with input tracking off. Where available it measures displayed frames. If display timing is unavailable it labels the results as submitted frames. Results stay in memory until exit. You can use the modes without PresentMon.

### Panels and layout

Click the pin next to **×** to keep a panel open. Drag its title to move it on the same monitor. **Close pinned panels** is in the toolbar settings menu. Click outside or press Esc to close a regular panel. Use the back arrow or Alt + Left to return from a device list. F5 refreshes supported device panels. Links with an external-window icon open separate Windows pages whose placement is managed by Windows.

- **Show on** selects one or all displays. **Position** switches between the full-width top bar, the left or right edge, and a floating toolbar. Drag the dots to move the floating strip. Docked bars reserve space so maximized windows can use the rest of the desktop.
- **Appearance & effects → Colors** selects the Windows accent or one of five presets. You can also open this panel with `Windual.exe --colors`. Under **Also match colors in**, choose **Neither**, **Sable**, **Flow** or **Both**. The local [appearance file](../docs/appearance-v1.md) contains only style and sync settings.
- Under **Desktop wallpaper**, **Preview** opens Afterglow in your image viewer. Choose **Use on all displays → Apply** to save the current background and set Afterglow across monitors. **Previous background → Restore** brings the saved background back.
- **Glass** offers **Clear**, **Regular**, **Frosted** and **Solid**. The [Rust renderer](../Luma/src/liquid.rs) in `Luma\windual_glass.dll` draws a transparent layer over the Windows backdrop. The toolbar stays image-free with every desktop widget background. **Light tint** changes the tint and **Refraction** adjusts the rim. Widgets can also bend detail in their wallpaper. Choose **Windows glass** for the simpler rendering path. The toolbar still runs without the DLL and uses an opaque finish when Windows disables transparency. See [Liquid Glass](../docs/liquid-glass.md).
- **Layout** lets you combine a saved background and accent under **Custom colors**. It also controls glass tint, toolbar opacity, icon size and corners. **Size** in the main menu scales the entire toolbar. **Top bar alignment** moves the groups to the left, right or across the width.
- **Effects** under **Appearance & effects** offers **Off**, **Fade** and **Full**. Switch off **Pointer light** to remove the reflection that follows the pointer. Preview, adjust or mute interface taps here. Timer volume is independent.
- **Start with Windows** restores the toolbar and widgets together through one shortcut in the current user's Startup folder. The same switch is available in Windual's **Settings**. Right-click the tray icon and select **Hide toolbar** or **Show toolbar** to change the bar alone. **Exit Windual** closes both components.
- Preferences and shortcuts live in `%LOCALAPPDATA%\HardwareBar`. **Reset layout** keeps saved shortcuts and the startup setting.

### Interface sounds

These taps were trimmed, pitch-adjusted and layered from an original Sound recording.

| Action | WAV | MP3 |
| --- | --- | --- |
| Open a panel | [Open](Sounds/Open.wav) | [Open](Sounds/Open.mp3) |
| Go back | [Back](Sounds/Back.wav) | [Back](Sounds/Back.mp3) |
| Pin or confirm | [Pin](Sounds/Pin.wav) | [Pin](Sounds/Pin.mp3) |

## Build and test

Use the [root build](../README.md#build-and-run) to create **Windual.exe**. For standalone toolbar development, **Build.cmd** in this folder creates **HardwareBar.exe** and places **WindualRecovery.exe** in the parent folder. If a full build is present, older shortcuts to HardwareBar.exe forward to Windual. The C# build uses the Windows 11 x64 .NET Framework compiler, Windows media sessions and WPF for local playback. The WAVs and icon are embedded in the host executable.

**Build.cmd test** runs counter and rendering tests, including capture, GIF, grouping and layout checks. These use local hardware counters, network and audio devices. Results and example renders go to `%TEMP%\Windual\HardwareBar-Checks`.

For the extended live desktop tests, exit Windual first and use `./Build.ps1 -Test` in PowerShell if script execution is enabled. These checks briefly reserve the top and side edges and release the space on exit. They leave device settings alone.
