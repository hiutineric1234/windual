# Windual Capture

Open **Tools → Capture** on the bar, choose a mode in the desktop **Capture** widget, or run `Capture\WindualCapture.exe` directly. Right-click the **Capture** tile to show or remove the widget. Capture opens on demand. Closing the Windual manager leaves the current preview available. The selector appears on each display. The default mode is **Record video**. Use **Screenshot** for a still or **Record GIF** for an animation. Drag a rectangle on one display or click **Full screen** on that display. Press **Space** to move the controls out of the way. **Esc** or right-click cancels the selection.

![Capture bar on a sample chart with Record video, Screenshot and Record GIF](../docs/capture-modes.png)

The selector, recording controls and editor follow Windual's [local appearance settings](../docs/appearance-v1.md). Capture checks the theme when opening a selection or activating the editor. The selector uses [Liquid Glass](../docs/liquid-glass.md) on a full-resolution crop of the existing frozen selection image. The glass and labels are drawn separately from the captured pixels. Your exported screenshot, GIF, sticker or MP4 keeps its own colors and chosen resolution.

## Keyboard and desktop access

- **Keyboard** — In [Hardware Bar](../HardwareBar/README.md#capture-and-print-screen), open **Tools**, right-click **Capture**, choose Windual under **Default camera action**, then open **Capture shortcut**. Choose **Print Screen**, **Ctrl + Print Screen** or **Off**. New installations start with this shortcut off. Hardware Bar must be running to receive it. If Windows or another app owns a shortcut, try the other combination.
- **Desktop** — In [Luma](../Luma/README.md#capture), open **Widgets → Tools → Capture → + Add**. The three buttons open **Screenshot**, **Record GIF** or **Record video** directly. This works independently of the toolbar camera provider.

The desktop shows your latest result. If the widget is unavailable, Capture opens its own window on the selected display. Before a recording starts, the bar lets you change between MP4 and GIF without having to redraw the area.

## Record MP4

1. Select **Record video** and choose an area. **Original** keeps the selected size up to 3840 × 2160, with the axes reversed for portrait video. **1080p** and **720p** limit output size. Width and height are even numbers and must each be at least 64 pixels. Frame rate options are 15, 30 and 60 fps. The default target is 30 fps.
2. Choose **Silent**, **System audio**, **Microphone** or **Both**. **Silent** is selected for every new recording. System audio includes other apps playing through the default output. Microphone uses the default input. **Both** mixes them into one stereo track. Toggle **Pointer** to include the cursor.
3. Click **Record**. You have two seconds to cancel before recording starts. Choose **Pause** and **Resume** as needed. **Stop** prepares a temporary MP4 preview. Choose **Save as** in the widget or preview window to select a permanent file name and folder.

![MP4 settings with a pointer toggle and all four sound choices](../docs/record-video.png)

**Play video** opens your default Windows player. **Copy file** places the video file on the clipboard. Paste a temporary video before you clear, save or replace it. **Save as** keeps an MP4 in the folder you choose. After a successful save, **Folder** selects the file in Explorer. The annotation and trim tools are for still images and GIFs.

The widget holds one preview. Completing a new capture or choosing **Clear** discards the previous unsaved video without asking. If you cancel a new selection, cancel the save dialog or encounter a save error, the preview stays available. Previously saved files are independent of the preview.

![MP4 preview in the desktop widget](../docs/video-widget.png)

Use **Save as** before closing Capture to keep a recording. Video is streamed to `%TEMP%\Windual\Video cache` to keep memory use low. Exiting Capture releases an unsaved recording. If a player keeps the file locked or Capture exits unexpectedly, the next recording retries cleanup.

If you press **Esc** in the recorder, close its controls, lock Windows or change displays during a live video, Capture finishes the recorded portion as a temporary preview. Leave at least 256 MB free before starting. Capture checks remaining space during recording and stops at low space or 24 hours. Video uses Windows Media Foundation for H.264 and optional AAC. Windows N editions may need the Media Feature Pack. Actual frame rate depends on the area, encoder and system load. For choppy video, try 1080p or a lower frame rate. Some protected content may be blank.

## Screenshots and GIFs

**Screenshot** keeps the selected pixels at native resolution. The picture appears in the desktop widget as soon as you release the mouse. Click the image to edit, or choose **Copy**, **Edit**, **Save as** or **Clear**.

![A generated chart in the desktop Capture widget](../docs/capture-widget.png)

**Record GIF** starts at **High · 1080p**. You can choose 720p or 480p to reduce size. Choose whether to include the pointer and click **Record**. After a two-second countdown, click **Stop** to finish or **×** to discard. Locking Windows or changing displays cancels an active GIF. GIFs are silent and target 10 fps. Identical frames are merged. Recording stops after 15 seconds or 64 MB of compressed frames.

### WhatsApp stickers

Select **Record GIF → WhatsApp sticker**. The recorder limits the clip to ten seconds. Click **Stop**, then **Save as** or **Copy WebP**. You can also trim an ordinary GIF to ten seconds or less and switch on **WhatsApp sticker** in the editor.

![Sticker export selected with its canvas size and limits](../docs/record-sticker.png)

The preset fits your selection into a transparent 512 × 512 canvas with a margin. It checks the encoded WebP against the [WhatsApp sticker requirements](https://github.com/WhatsApp/stickers/blob/main/Android/README.md). Animated files are limited to 500 KB. A motionless recording may become a static WebP limited to 100 KB. Detailed clips may use fewer frames or lower image quality to fit. Use a compatible sticker tool to import the file into a pack. Windual only exports the file.

## Edit and share

![Windual Capture editing a generated chart](../docs/capture.png)

Use **Crop**, **Pen**, **Arrow**, **Box**, **Text** or **Redact**. For GIFs, drag the ends of the timeline to trim. Annotations and crops apply to every retained frame.

### Redact before sharing

1. On the desktop preview, click **Redact**. Compact panels may show a lock icon. You can also choose **Redact** in the editor or press **R** while the canvas has focus.
2. Drag over each detail to hide. **Exact**, **+4 px** and **+8 px** set the margin around the next box, in original image pixels. The default is **+4 px**. Check the edges at **1:1** and use **Ctrl + Z** to undo.
3. Choose **Copy** or **Save as**. The output contains solid pixels in each marked region. The desktop thumbnail uses the covered image. Finish dragging before exporting. If you undo every redaction while Redact is selected, switch tools before exporting an unmarked image.

![Redact with two areas selected on a sample support request](../docs/redact.png)

Redactions stay in one position across every retained GIF or WebP frame. Review moving details through the full animation. MP4 video has no redaction editor. The original image stays available to Undo in the current Capture session. Earlier copies and saved files remain unchanged.

### Keyboard controls

| Where | Control | Action |
| --- | --- | --- |
| Selector | **V**, **S**, **G** | Select video, screenshot or GIF |
| Selector | **Tab**, **Space**, **Enter** | Cycle modes, move the bar or select the focused display |
| Recorder | **Enter** | Start the countdown or stop a live recording |
| MP4 recorder | **Space** | Pause or resume |
| Image or GIF editor | **R** | Select Redact |
| Editor | Scroll or middle-drag | Zoom or pan |
| Editor | **Ctrl+0** or **Ctrl+1** | Fit or show one image pixel per screen pixel |
| Text | **Enter** or **Esc** | Commit or cancel the text |
| Editor | **Ctrl+Z** or **Ctrl+Y** | Undo or redo |
| GIF editor | **Space** | Play or pause |
| Editor | **Ctrl+C** or **Ctrl+S** | Copy or save |
| Editor | **Ctrl+N**, **Ctrl+Shift+N**, **Ctrl+Shift+V** | Start a screenshot, GIF or video |

Except for the optional Hardware Bar shortcut, these keys apply only while the relevant window has focus.

**Copy** puts an edited still on the clipboard. **Copy frame** copies the displayed frame as a still. **Copy GIF** and **Copy WebP** include a temporary file for apps that accept attachments. If an app cannot paste the animation, use **Save as** and attach the file.

Stills and animations stay in memory. Luma receives a smaller preview. Closing the editor returns to the pinned preview, and reopening Luma can restore it while Capture is still running. Save stills and animations to keep them. Temporary copies go under `%TEMP%\Windual\Copied GIFs` or `%TEMP%\Windual\Copied Stickers`. Later copies of the same type clean up temporary files older than one day. Capture has no upload step.

## Build and launch

Use the [Windual build instructions](../README.md#build-and-run). Keep both Rust source folders together. They share the drawing code in `Luma/src/paint.rs` and the preview protocol in `Capture/src/link.rs`. The WebP encoder builds from source with a C compiler. See the [third-party notices](../ThirdPartyNotices.txt). Inside this folder, **Build.cmd test** runs tests, **Build.cmd build-only** builds without replacing a running app and **Build.cmd** installs the executable here.

- `WindualCapture.exe` or `WindualCapture.exe --video` opens the selector with MP4 first.
- `WindualCapture.exe --capture` starts a screenshot.
- `WindualCapture.exe --gif` starts GIF selection.
- `WindualCapture.exe --edit` reopens the current result or opens the selector if Capture is closed.

The command-line modes open a selector. Video and GIF recording always require a separate confirmation.
