# Windual Capture

Windual Capture is a native Rust screenshot and GIF editor for Windows. Run `Capture\WindualCapture.exe` directly or choose **Screenshot** on the desktop. It starts on demand.

## Capture to the desktop

1. In [Luma](../Luma/README.md), open **Widgets → Tools → Capture → + Add**.
2. Click **Screenshot**. Drag a rectangle within either display, or choose **Full screen** for that display. Press **Esc** or right-click to cancel.
3. The picture appears in the widget. Pick **Copy**, **Save as**, **Edit** or **Clear**. Click the image itself to edit. If the widget is unavailable, the editor opens on the selected screen.

![A generated chart in the desktop Capture widget](../docs/capture-widget.png)

The editor keeps one result in memory. Luma receives a smaller preview. Closing the editor returns to the pinned preview, and reopening Luma restores it while Capture is still running. Save a file to keep a permanent copy. **Clear** releases the current result.

## GIF recording

Choose **Record GIF**, select an area, then choose whether to include the pointer. Click **Record** for a two-second countdown. Click **Stop** to finish early or **×** to discard. Selecting a region alone never starts recording. A display change or session lock cancels recording.

Clips are silent. The recorder targets 10 frames per second and merges identical frames. It stops after 15 seconds or 64 MB of compressed frames. It scales large regions down to at most 1,280 pixels along the long edge and 921,600 pixels in total. Still screenshots keep their native resolution. Windows may hide protected content.

## Edit and share

![Windual Capture editing a generated chart](../docs/capture.png)

Use **Crop**, **Pen**, **Arrow**, **Box**, **Text** or **Cover**. A solid cover replaces pixels in the exported picture. The in-memory original is still available to Undo. For GIFs, drag the ends of the timeline to trim. Annotations and crops apply to every retained frame.

| Action | Control |
| --- | --- |
| Switch selection mode | **S** for screenshot, **G** for GIF or **Tab** to toggle |
| Move the selection controls | **Space** |
| Zoom or pan in the editor | Scroll or drag with the middle mouse button |
| Fit or show one image pixel per screen pixel | **Ctrl+0** or **Ctrl+1** |
| Confirm or cancel text | **Enter** or **Esc** |
| Undo or redo | **Ctrl+Z** or **Ctrl+Y** |
| Play or pause a GIF | **Space** in the editor |
| Copy or save | **Ctrl+C** or **Ctrl+S** |
| Start a new screenshot or GIF | **Ctrl+N** or **Ctrl+Shift+N** |

**Copy** puts a full-resolution edited still on the clipboard. **Copy GIF** supplies the animation and a temporary file for apps that accept attachments. **Copy frame** copies the displayed still. If the receiving app cannot paste a GIF, use **Save as** and attach the file.

The app has no upload step. Copying a GIF creates a file under `%TEMP%\Windual\Copied GIFs`. A later GIF copy cleans up Windual's temporary GIFs older than one day.

## Build and launch

Use the [Windual build instructions](../README.md#build-and-run). The Rust crates share the drawing code in `Luma/src/paint.rs` and the preview format in `Capture/src/link.rs`. Keep both source folders together. Inside this folder, **Build.cmd test** runs the tests, **Build.cmd build-only** builds without replacing a running app and **Build.cmd** installs the executable here.

- `WindualCapture.exe --capture` starts a screenshot.
- `WindualCapture.exe --gif` starts GIF selection.
- `WindualCapture.exe --edit` reopens the current result, or starts a screenshot if Capture is closed.

[Hardware Bar](../HardwareBar/README.md#screenshots-and-gifs) can launch the same app through the camera menu. Its optional PicPick and Snipping Tool choices are independent of Luma's buttons.
