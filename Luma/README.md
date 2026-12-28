# Luma

Luma is the Rust desktop component of [Windual](../README.md). Open **Windual.exe** or click its tray icon. Choose **Widgets** to manage the desktop, **Device** for activity and **Settings** for the toolbar, appearance and sign-in.

## Desktop widgets

Each panel sits on the Windows desktop behind application windows. The first group uses a narrow column, with more groups and device panels alongside it. Luma keeps its own shortcuts and leaves your Windows desktop icons in place.

If switching to a smaller screen makes the panels overlap, Luma tries a more compact layout. This leaves the saved positions intact when the original display returns.

| Action | How |
| --- | --- |
| Manage the panels | Hover a title and select **…**, or open **Widgets** in Windual |
| Add a panel | Choose **+ Add** on the **Tools**, **Hardware** or **Groups** tab. **Remove** hides it and keeps the saved data. |
| Move, resize or fold | Drag a title, drag the lower-right grip or double-click the title |
| Prevent accidental moves | Choose **Lock layout**. Use **Unlock layout** to move panels again. |
| Restore the default arrangement | Select **Reset positions** and confirm |
| Add or rearrange shortcuts | Use **+** on the group, drop files on it or drag an icon between groups |
| Close the editor | Select **Done** or **×**. Visible desktop widgets keep running. |
| Quit the app | Use **Settings → Exit Windual** to close the toolbar and desktop together |
| Change toolbar preferences | Select **Settings → Toolbar settings** |

Luma saves widget positions in physical screen coordinates, including negative positions on stacked displays. When a monitor goes away, Windual fits the widgets to an available display and keeps their saved locations for reconnection. It also accounts for different display scaling. If Explorer restarts, Windual looks for the desktop view again. The launcher remains available if desktop attachment fails.

**Settings → Appearance** offers the Windows accent and five color presets. Select Clear, Regular, Frosted or Solid independently. **Glass & sync** opens the toolbar panel to choose which apps follow your colors, edit custom colors under **Layout**, or preview, apply and restore a desktop background under **Colors**.

**Glass → Desktop widget background** selects the source for [Liquid Glass](../docs/liquid-glass.md). **Auto** uses each display's local wallpaper when available and falls back to Afterglow. **Wallpaper** skips the bundled image. The [Rust rendering worker](src/surface.rs) prepares full-resolution surfaces in the background and reuses them when graphs change. Text, icons and charts are drawn separately. **Settings → Start with Windows** restores the bar and widgets at sign-in. The default is off on new installations.

## Performance and activity

Click **Performance** on the desktop or open **Device** in Luma.

- **Overview** shows 60-second graphs for CPU, memory, the busiest GPU engine, network transfers and disk activity. Available desktop panels also include graphics temperature, dedicated memory, fan and clock readings, CPU threads and free drive space. A dash means a counter is unavailable or warming up.
- **Top apps** lets you rank 3, 5 or 8 apps by CPU use, private working set or busiest GPU engine. The Top apps list size of 3, 5 or 8 is shared with the toolbar. The number beside an app is its process count. The bars are relative to the largest reading in the selected column. **Add to desktop** shows the same view on the desktop. The desktop and toolbar share one process sampler while Top apps is open. The extra process counters stop when no Top apps view is visible. The Windual row includes the host, desktop and Capture.
- **Most used** is optional. Choose **Start counting** to count foreground visits of at least two seconds while the desktop component is running. A minute without input pauses counting. The list can show today's visits or the last seven days, sorted by visits or active time. **Pause counting** stops new observations. Select **Clear history** and confirm to remove the totals.
- Click a **Most used** row on the desktop or in the manager to restore its window or ask Windual to open the app. The desktop shows up to five quick launches and uses the toolbar's availability list when connected. The manager keeps the full ranking. If a name cannot be resolved safely, the [toolbar search](../HardwareBar/README.md#searching-for-apps) lets you choose. Only app names pass to the toolbar for these actions. The [toolbar](../HardwareBar/README.md#switching-apps) can also suggest up to three frequently visited apps from the past seven days while counting is enabled.

![Example of the Top apps view with synthetic data](../docs/top-apps.png)

## Clipboard

Choose **Widgets → Tools → Clipboard → + Add**, or open **Tools** on the bar, right-click **Clipboard** and choose **Show Clipboard on desktop**. Pinning alone never enables collection. Enable text or text and pictures in the widget. Future copies appear on both surfaces.

![Sample Clipboard widget with text, a picture and masked text](../docs/clipboard.png)

- **Pause 10m** hides earlier text and pictures on both surfaces and stops adding copies for ten minutes. Choose **Resume now** to end early or **Restart 10 min** for a fresh countdown. Windual remembers only the end time across launches. Locking Windows or quitting still clears the entries. The last copy made during the pause stays out of Windual after resuming. Windows and other clipboard apps keep their own behavior.

![Clipboard history temporarily paused on the desktop](../docs/clipboard-paused.png)

- Filter by **All**, **Text** or **Pictures**. Click an entry to put the original back on the Windows clipboard, then paste it in another app. Use the toolbar Clipboard panel to search visible text.
- Select the gear for **Hide text**, **Keep pictures** or **Turn off history**. Disabling pictures removes saved pictures. Hiding the widget leaves history running. Clearing the history does not empty the Windows clipboard.
- Windual keeps at most 20 entries and 48 MiB of retained data in memory. It skips oversized entries. History clears on Windows lock, when disabled or when the host exits. The desktop receives previews and item IDs. Hidden text stays out of the previews and search.
- Windual skips copies it can identify as coming from Bitwarden Desktop and honors [Windows clipboard exclusion flags](https://learn.microsoft.com/en-us/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats). It masks likely passwords and codes as `*** ***`. An extension may look like a regular browser copy. Detection can miss secrets. Use **Hide text** to mask every text preview, or turn history off to stop collection. [Bitwarden autofill](https://bitwarden.com/help/keyboard-shortcuts/) can fill credentials without manually copying a password.

## Notifications

In **Widgets → Tools**, choose **+ Add** beside **Notifications**. Click **Apps** in the desktop widget. You can also open **Apps** from its card in Widgets.

1. Choose **Allow access** if prompted. Windows may require you to enable notification access in Settings.
2. Search for an app and turn it on. Use **Selected only** to review the list. Windual Capture and Windual timer alerts have separate switches and work locally.
3. Leave **Text previews** off to see only Windows app names and times. Enable previews to include available message text on your desktop.
4. Scroll the widget to see older alerts. **Clear** hides the current items in Luma for this session and leaves the original Windows notifications in place.

Windows grants [notification listener access](https://learn.microsoft.com/en-us/windows/uwp/design/shell/tiles-and-notifications/notification-listener) across apps. Luma checks the sender against your choices before requesting text. The list uses Windows app identities, so a browser may group several sites under one name. Only notifications available through Windows can appear. The widget checks while visible, stores your choices locally and keeps notification content in memory. Deselect all Windows apps to stop checking.

![Choosing Windows and local senders in Luma using sample app names](../docs/notifications.png)

## Music

The **Now playing** widget uses the Music panel in Hardware Bar. Click the cover or title to pick a player or open local files. Previous, play or pause, and next use the selected source. The shared playback data stays in memory in the current Windows session.

## Capture

Open **Widgets** and select **+ Add** next to **Capture** under **Tools**. The panel fits under **Now playing**, beside **Top apps**. You can move it independently.

- **Screenshot** opens a selector on both displays. Drag a region or select **Full screen** on one display.
- **Record GIF** starts at **High · 1080p**. Choose 720p, 480p or **WhatsApp sticker** on the bar for a smaller file. The sticker option exports WebP.
- **Record video** opens the MP4 selector at **Original** and **30 fps**. After you select an area, choose **Silent**, **System audio**, **Microphone** or **Both**. Click **Record** for a two-second countdown. You can pause, resume and stop the video.

For either recording mode, select a region, check its format on the bar and click **Record**. **Stop** sends the preview to this widget. Press **Esc** to cancel during selection or countdown.

For stills and animations, choose **Copy**, **Edit**, [**Redact**](../Capture/README.md#redact-before-sharing), **Save as** or **Clear**. Redact opens the editor ready to cover sensitive details. Click the picture to open [Windual Capture](../Capture/README.md) on the display you selected. Closing the editor returns to the thumbnail. If the widget is unavailable, Capture opens its own window. Keep a permanent copy with **Save as**.

![The desktop capture widget with a sample image](../docs/capture-widget.png)

MP4 previews are temporary until you choose **Save as**. **Play video** uses your default player. **Copy file** lets you paste the video while it is available. After saving, **Folder** shows the file in Explorer. Completing a new capture or pressing **Clear** discards the previous unsaved video without prompting. Cancelling a selection keeps the old preview. Restarting Windual can restore the preview while Capture is still running.

![The desktop widget showing a recorded video](../docs/video-widget.png)

The three widget buttons always open Windual Capture. To open a chooser by keyboard, open **Tools** on the bar, right-click **Capture**, select Windual as the default camera and choose **Capture shortcut → Print Screen**.

## Organize shortcuts

| To do this | Use |
| --- | --- |
| Create a group | **+** next to **Groups**, or **Ctrl+N** |
| Rename, recolor or reorder a group | Its **…** menu |
| Add an app, file, website, folder or script | **+ Add**, the group’s **+**, or drag files onto a group |
| Search the library and Start menu | **Ctrl+K** or **Ctrl+F** while Luma has focus. Use arrows and **Enter** to launch. |
| Move a shortcut | Drag its icon to another group or change **Group** in its editor. |
| Edit or remove a shortcut | Right-click it. Removing a shortcut keeps the original file. |
| Favorite a shortcut | Hover and click the star. Find it in **Starred**. |
| Undo the last library change | Click **Undo** in the message or press **Ctrl+Z** outside a text box. |

## Scripts

Use **+ Add → Script** for a trusted local script. Luma asks before running a script file. A Windows shortcut can point to any program, so only add shortcuts you trust. PowerShell scripts use Windows PowerShell with the existing execution policy. Other files use their Windows file association.

[Watch-Usage.cmd](Examples/Watch-Usage.cmd) is an optional local example. It prints CPU load, available memory and disk traffic every two seconds. Use **Ctrl+C** to stop it. Run `Examples\Watch-Usage.cmd --once` for a single sample. The graphs in **Device** run independently.

## Files and builds

Luma saves shortcuts, groups, favorites and layout in `%LOCALAPPDATA%\Luma\library.json`. The optional `library.activity.json` contains daily totals by app name. Its records contain no document titles, browsing history or typed text. Choose **Settings → Exit Windual** before restoring a backup. Turn off automatic startup before moving the executable.

Use **Build.cmd test** to run tests, **Build.cmd build-only** to compile while Luma stays open, or **Build.cmd** with Luma closed to update this folder. PowerShell users can also use `Build.ps1 -Test` or `Build.ps1 -BuildOnly` where scripts are permitted.

See [Windual build instructions](../README.md#build-and-run) for the standard Windows toolchain. A portable Rust GNU toolchain can also be supplied through `WINDUAL_TOOLCHAIN` with Rust under `rust\bin` and LLVM-MinGW under `llvm\bin`. The launcher runs without a compiler or browser runtime once built.
