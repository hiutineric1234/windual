# Hardware Bar

Hardware Bar is the toolbar in [Windual](../README.md). Run **Windual.cmd** from the parent folder to start it with [Luma](../Luma/README.md). The **Desktop widgets…** menu opens Luma's editor.

Click the **sliders** near the clock for settings. You can also right-click an empty part of the toolbar or its tray icon. The first three menu entries match the three sections of the bar.

| Section | What belongs there |
| --- | --- |
| **Hardware** | Live readings and performance graphs |
| **Shortcuts** | Screenshot, Timer, Clipboard, Find an app, Music, Calculator and your own apps, files, folders and websites |
| **Controls** | Bluetooth, Wi-Fi, Display, Sound, safe removal, keyboard layout, toolbar settings and clock |

## Hardware

Click a reading for its 60-second graph. **RAM** shows memory use across the whole PC. To check the toolbar itself, find **HardwareBar.exe** in Task Manager and look at its working set. The bar tracks CPU and memory use, GPU load, video memory, GPU temperature, fan speed, network traffic and disk activity. A dash means a reading is unavailable or still loading. Choose which readings appear under **Hardware**. **Hardware → Refresh interval** controls how often they update.

Click CPU, RAM or GPU and select **Top apps** to compare 3, 5 or 8 applications. The panel groups processes by app name. Choose CPU, private memory or GPU usage. Hover over a row to see all three metrics. Back closes the extra counters. **Most used apps** opens Luma's optional local visit history.

GPU readings depend on the driver. Load represents the busiest engine on the selected GPU. Hardware Bar does not collect CPU temperature.

## Shortcuts

Use **+** beside the camera. Select a tool to add it, then click its icon to open it. Select **Added** to remove it. The tool stays removed when you restart. Adding Clipboard never starts clipboard collection.

- **Screenshot** opens the [Windual capture tool](#screenshots-and-gifs). Right-click the camera for quick access to recording, the open preview and alternate capture tools.
- **Clipboard history** is off until you enable it. It remembers up to 20 new text copies in memory. Type to filter, click an entry to copy, and paste with Ctrl + V. The × removes an entry. The list clears on lock, exit or disabling history. Windows clipboard history is independent. Sensitive text may appear if the copying app does not mark it for exclusion.
- **Find an app** searches app and file shortcuts, including the Start menu and desktop. Enter launches the first result.
- To pin your own shortcut, use **+ → App, file, folder or website**. You can also drag files or folders onto the bar. Right-click a shortcut to edit, move or unpin it. Unpinning leaves the original file intact.
- **Position shortcut** moves an icon to a different spot. Pick **Shortcuts** to return it beside the camera. It appears in only one place. Extra icons go into **…** when space runs out.
- If the camera or **+** is hidden, open the **Shortcuts** menu to restore it. **Manage shortcuts** opens the same picker as **+**.

### Screenshots and GIFs

1. Click the camera. Drag a rectangle on either display or click **Full screen** on that display. **S** chooses a screenshot, **G** chooses a GIF, **Tab** switches modes and **Space** moves the selection bar. **Esc** or a right-click cancels.
2. For a GIF, select the area and check the output size. The pointer button includes or hides the cursor. Click **Record** for a two-second countdown. **Stop** opens the editor. **×** discards the recording. Clips are silent and limited to 15 seconds or 64 MB of compressed frames. Large regions scale down to a maximum of 1,280 pixels on the long side and about 0.92 megapixels. The recorder targets 10 frames per second and merges identical frames.
3. Use **Crop**, **Pen**, **Arrow**, **Box**, **Text** or **Cover**. A solid cover hides the original pixels in the exported image. **Ctrl+Z** and **Ctrl+Y** undo and redo. Use the mouse wheel to zoom and the middle button to pan. On a GIF, drag the ends of the timeline to trim. All image edits apply to every remaining frame.
4. Use **Copy** or **Ctrl+C** to paste an image into another app. **Copy GIF** puts the animation on the clipboard as a file. **Copy frame** copies a still. If the receiving app accepts only still images, use **Save as** and attach the GIF. **Ctrl+S** opens Save as.

![Windual capture editor with a generated sample](../docs/capture.png)

Still images use native pixels and save as PNG. The editor does not upload captures. Copying a GIF writes a temporary file to `%TEMP%\Windual\Copied GIFs` so pasted attachments continue working after the editor closes. The next GIF copy removes files created by Windual in this location that are more than a day old. Recording stops on display changes or session lock.

**Shortcuts → Screenshot tool** or **right-click camera → Default camera action** lets you choose Windual, PicPick or Windows Snipping Tool. PicPick uses its own Region shortcut under **Options → Hotkeys**. Choose a Print Screen combination. If PicPick is closed, the first capture can take a few seconds.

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

Click the **stopwatch** beside the camera. If it is missing, select **+ → Countdown timer**.

1. Pick a preset or use the arrows for hours, minutes and seconds.
2. Select **Visual**, **Sound** or **Both**. For sound, choose **Glass** or **Wood** and select **Play once**, **Play twice** or **Play 3 times**. **Alert volume** adjusts this timer independently of Windows volume. **Preview** lets you try the alert without starting or changing a countdown.
3. Click **Start countdown**. The shortcut shows the remaining time and progress. Close the panel to keep working. Click the time to pause, resume or reset.
4. At zero, the shortcut displays **Done**. In visual mode the open timer turns into a completion card. With the panel closed, a small card appears next to the bar for ten seconds without taking keyboard focus. **Dismiss** stops the sound immediately. **Repeat** starts the same countdown again. Full-screen hiding also hides the card. Exiting the app ends the timer.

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
- **Appearance & effects → Style → Windows glass** follows the Windows accent color and transparency preference, matching [Luma](../Luma/README.md). **Glass tint** adjusts the bar background while keeping the controls legible. Windows with transparency disabled use an opaque background.
- **Custom** restores your saved background, accent and toolbar opacity. Either style lets you change icon size and corners. **Size** changes the entire toolbar. **Top bar alignment** moves the groups to the left, right or across the width.
- **Motion & sound** under **Appearance & effects** offers **Off**, **Fade** and **Full**. Preview, adjust or mute interface taps here. Timer volume is independent.
- **Start with Windows** manages the current user’s Startup shortcut. Keep the executable in place while enabled. Click the tray icon to hide or show the bar. Launching HardwareBar.exe a second time shows the existing bar.
- Preferences and shortcuts live in `%LOCALAPPDATA%\HardwareBar`. **Reset layout** keeps saved shortcuts and the startup setting.

### Interface sounds

These taps were trimmed, pitch-adjusted and layered from an original Sound recording.

| Action | WAV | MP3 |
| --- | --- | --- |
| Open a panel | [Open](Sounds/Open.wav) | [Open](Sounds/Open.mp3) |
| Go back | [Back](Sounds/Back.wav) | [Back](Sounds/Back.mp3) |
| Pin or confirm | [Pin](Sounds/Pin.wav) | [Pin](Sounds/Pin.mp3) |

## Build and test

Use **Build.cmd** inside this folder with Hardware Bar closed, or build [both programs](../README.md#build-and-run). The C# build uses the Windows 11 x64 .NET Framework compiler, Windows media sessions and WPF for local playback. The WAVs and icon are embedded in HardwareBar.exe.

**Build.cmd test** runs counter and rendering tests, including capture, GIF, grouping and layout checks. These use local hardware counters, network and audio devices. Results and example renders go to `%TEMP%\Windual\HardwareBar-Checks`.

For the extended live desktop tests, exit Hardware Bar first and use `./Build.ps1 -Test` in PowerShell if script execution is enabled. These checks briefly reserve the top and side edges and release the space on exit. They leave device settings alone.
