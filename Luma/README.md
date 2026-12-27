# Luma

Luma is the Rust launcher and desktop widget host in [Windual](../README.md). Open **Luma.exe** to manage it, or select **Desktop widgets…** in Hardware Bar. **Windual.cmd** starts the widgets with the editor hidden.

## Desktop widgets

Each panel sits on the Windows desktop behind application windows. The first group uses a narrow column, with more groups and device panels alongside it. Luma keeps its own shortcuts and leaves your Windows desktop icons in place.

| Action | How |
| --- | --- |
| Manage the panels | Hover a title and select **…**, or open **Widgets** in Luma |
| Add a panel | Choose **+ Add** beside an item in **Widgets**. **Remove** hides it and keeps the saved data. |
| Move, resize or fold | Drag a title, drag the lower-right grip or double-click the title |
| Prevent accidental moves | Choose **Lock layout**. Use **Unlock layout** to move panels again. |
| Restore the default arrangement | Select **Reset positions** |
| Add or rearrange shortcuts | Use **+** on the group, drop files on it or drag an icon between groups |
| Close the editor | Select **Done** or **×**. Visible desktop widgets keep running. |
| Quit the app | Use **Widgets → Exit Luma** |
| Change toolbar preferences | Select **Hardware Bar** at the bottom of **Widgets** |

Luma saves widget positions in physical screen coordinates, including negative positions on stacked displays. If Explorer restarts, Luma looks for the desktop view again. The launcher remains available if desktop attachment fails.

**Appearance → Glass** follows Windows accent and transparency preferences. **Solid** uses an opaque background. Neither changes your wallpaper. Turn on **Appearance → Start with Windows** to run the desktop widgets at sign-in. The default is off.

## Performance and activity

Click **Performance** on the desktop or open **Device** in Luma.

- **Overview** shows 60-second graphs for CPU, memory, the busiest GPU engine, network transfers and disk activity. Available desktop panels also include graphics temperature, dedicated memory, fan and clock readings, CPU threads and free drive space. A dash means a counter is unavailable or warming up.
- **Top apps** lets you rank 3, 5 or 8 apps by CPU use, private working set or busiest GPU engine. The number beside an app is its process count. The bars are relative to the largest reading in the selected column. **Add to desktop** shows the same view on the desktop. The extra process counters run only while this view or its widget is visible.
- **Most used** is optional. Choose **Start counting** to count foreground visits of at least two seconds while Luma is running. A minute without input pauses counting. The list can show today's visits or the last seven days, sorted by visits or active time. A row with an arrow brings its running window forward. **Pause counting** stops new observations. Select **Clear history** and confirm to remove the totals.

![Example of the Top apps view with synthetic data](../docs/top-apps.png)

## Notifications

In **Widgets → Tools**, choose **+ Add** beside **Notifications**. Click **Apps** in the desktop widget. You can also open **Apps** from its card in Widgets.

1. Choose **Allow access** if prompted. Windows may require you to enable notification access in Settings.
2. Search for an app and turn it on. Use **Selected only** to review the list. Windual Capture and Hardware Bar timer alerts have separate switches and work locally.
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

For stills and animations, choose **Copy**, **Edit**, **Save as** or **Clear**. Click the picture to open [Windual Capture](../Capture/README.md) on the display you selected. Closing the editor returns to the thumbnail. If the widget is unavailable, Capture opens its own window. Keep a permanent copy with **Save as**.

![The desktop capture widget with a sample image](../docs/capture-widget.png)

MP4 previews are temporary until you choose **Save as**. **Play video** uses your default player. **Copy file** lets you paste the video while it is available. After saving, **Folder** shows the file in Explorer. Completing a new capture or pressing **Clear** discards the previous unsaved video without prompting. Cancelling a selection keeps the old preview. Restarting Luma can restore the preview while Capture is still running.

![The desktop widget showing a recorded video](../docs/video-widget.png)

The three widget buttons always open Windual Capture. To open a chooser by keyboard, right-click the Hardware Bar camera, select Windual as the default camera and choose **Capture shortcut → Print Screen**.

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

Luma saves shortcuts, groups, favorites and layout in `%LOCALAPPDATA%\Luma\library.json`. The optional `library.activity.json` contains daily totals by app name. Its records contain no document titles, browsing history or typed text. Exit Luma before restoring a backup. Turn off automatic startup before moving the executable.

Use **Build.cmd test** to run tests, **Build.cmd build-only** to compile while Luma stays open, or **Build.cmd** with Luma closed to update this folder. PowerShell users can also use `Build.ps1 -Test` or `Build.ps1 -BuildOnly` where scripts are permitted.

See [Windual build instructions](../README.md#build-and-run) for the standard Windows toolchain. A portable Rust GNU toolchain can also be supplied through `WINDUAL_TOOLCHAIN` with Rust under `rust\bin` and LLVM-MinGW under `llvm\bin`. The launcher runs without a compiler or browser runtime once built.
