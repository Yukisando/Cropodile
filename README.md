<img src="Assets/icon.png" width="96" alt="" align="right">

# Cropodile

A tiny tray app for screenshots and short clips on Windows. Press a hotkey, drag a rectangle anywhere
(across screens too) or click a window, and it snaps: the image goes to the clipboard and into a PNG.
Another hotkey records the area as a short MP4 to send to a friend.
No install, no account, no upload: one `.exe`.

Made for setups with **monitors at different scaling**, for example a 4K screen at 150% next to a
1440p screen at 100%. Cropodile works in real screen pixels everywhere, so what you select is
exactly what you get, on every monitor and across them.

## Download

Get `Cropodile.exe` from the [latest release](https://github.com/Yukisando/Cropodile/releases/latest).
It is a single self-contained file (no .NET install needed). Put it in a folder you own, for
example `Documents\Apps`, so it can update itself.

The exe is not code-signed, so Windows SmartScreen may say "Windows protected your PC" the first
time: click **More info**, then **Run anyway**. The source is all in this repo if you prefer to
build it yourself (see below).

## Setup

1. Run `Cropodile.exe`. It lives in the tray (a green tile with a croc peeking out of the water).
2. If you used ShareX (or another screenshot tool) with the same hotkeys, close it or turn its
   hotkeys off: only one app can own a hotkey. Cropodile tells you when a hotkey is taken.
3. Double-click the tray icon to open **Settings**, and turn on **Start with Windows** if you
   want it there after every sign-in.

## Use

| Hotkey (default) | What it does |
|---|---|
| **Shift+Alt+S** | Region: drag a rectangle, or click a window |
| **Ctrl+Print Screen** | All screens, as one image |
| **Shift+Alt+R** | Record a clip (press again to stop) |
| **Shift+Alt+T** | Grab text: the text in an area, copied to the clipboard |
| **Shift+Alt+C** | Grab color: click a pixel, its hex (#RRGGBB) is copied (drag its preview to drop the hex) |

Change any of them in Settings: press **Record**, then the keys you want (Print Screen and Win
combinations work). Esc cancels, Backspace turns that hotkey off.

**Region capture** freezes every screen and dims it:

- drag a rectangle anywhere, also from one monitor onto another;
- or click a window to take just that window (it is highlighted under the pointer), or the
  desktop to take that whole screen;
- the magnifier shows the pixels under the pointer, their colour and position; arrow keys move
  the pointer by one pixel (Shift: ten), Enter takes what is highlighted;
- Esc or a right-click cancels.

**After a capture** (each one can be turned off in Settings):

- the image is copied to the clipboard (as PNG, so transparency survives, and as a plain bitmap);
- it is saved as a PNG in your folder (default `Pictures\Screenshots`). File names start with the
  app you captured, like ShareX: `firefox_65t96uufnH.png` (or just `65t96uufnH.png`);
- a small preview pops up in the corner of that screen. **Click** it to open the image, **middle-click**
  to show it in its folder, **right-click** to delete the file at once (what you copied stays on the
  clipboard). **Drag** it out to drop the file itself (a copy) into Explorer, Discord, a mail or any app
  that takes files or images. What you drag is a little object that follows the pointer (a photo print, a paper note
  for text, a blob of paint for a colour) and gets a green **+** over a place that takes it; a drop that takes it
  closes the preview, otherwise it flies back into it. It waits while the pointer is on it;
- a short snap sound plays.

**Clips** (Shift+Alt+R):

- pick the area exactly like a region capture (drag, or click a window or a screen);
- a ring fills for one second, then recording starts the moment it ends (the encoder gets ready while
  the ring fills, so nothing is lost at the start). A green frame shows what is recorded, and a
  small pill under it shows the time, **Stop** and **Cancel**. None of them appear in the video;
- press the hotkey again or **Stop** to keep the clip, **Esc** or **Cancel** to throw it away. There
  is no length limit: the video goes straight to disk, so memory use stays flat however long you
  record. It stops by itself only when the disk gets nearly full (under 1 GB free), and keeps what
  was recorded;
- the clip is handled like a screenshot: saved as an MP4 in your folder (`firefox_65t96uufnH.mp4`),
  copied to the clipboard as a file (paste it straight into Discord or a chat), with the preview and
  the sound;
- MP4 (H.264, 30 fps, the pointer included), made with Windows' own encoder. Big areas are scaled
  down to about 1080p, so 15 seconds is around 10 MB and a minute around 38 MB. The MP4 is written
  in small self-contained pieces (fragmented MP4), so a recording cut short by a crash or a power cut
  still plays up to its last seconds;
- **Record system audio** (Settings > Clips, off by default) adds what your PC plays: game, video,
  call. Never the microphone.

**Grab text** (Shift+Alt+T):

- pick the area like a region capture; the text in it is copied to the clipboard as plain text;
- the text is read by Windows' own text recognition, on your PC (nothing is uploaded), in the
  languages installed in Windows (Settings > Time & language > Language & region);
- small text is enlarged before reading, and apostrophes that OCR reads as a dot or with a space
  (`d'aujourd•hui`, `L' homme`, `it 's`) are put back;
- the preview shows what was read. **Click** it to open the text in your default text editor,
  **right-click** to take the text back off the clipboard, **drag** it into a text field or an editor to drop
  the text there, as if pasted. Middle-click does nothing.

Window captures cut out just the window (no shadow), with transparent rounded corners on
Windows 11. When another window covers part of it, Cropodile asks the window to draw itself, so you
get that window alone, nothing in front (if an app cannot draw itself, the screen crop is used). In a capture across monitors of different heights, the corners that belong to no
screen are transparent.

The tray menu has the captures, the clip and Grab text, **Open screenshots folder**, **Settings**, **Start with
Windows** and **Exit**. The Settings window follows the Windows light or dark theme and your accent
colour, and uses Cooldown Sans, ColdSnap's own typeface. The small (i) next to a hotkey or an option explains it (hover or click it).

### Updates

Settings > Advanced settings > Updates shows your version. Cropodile checks GitHub for a newer
release a few seconds after it starts, once a day and each time Settings opens. A new version shows
a notification and an **Update available** badge next to Advanced settings. **Update to x.y.z**
downloads `Cropodile.exe` from the latest release, checks its SHA-256 against the digest GitHub
publishes, replaces the exe in place and restarts. The previous exe is kept as `Cropodile.exe.old`
until the next start. A new version also shows an **Update available!** card: click it to update right away, right-click it to open Settings. The first start after an update shows a **Cropodile updated!** card (click: release notes, right-click: Settings); the very first start shows **Cropodile installed!** (click: Settings).

The only thing Cropodile sends anywhere is that request for the latest release (with a
`Cropodile/x.y.z` user agent). Screenshots never leave your PC.

## Move or uninstall

**Moving `Cropodile.exe`** is fine: quit it from the tray first, move it, start it from its new place.
Your settings stay (they live in `%APPDATA%`, not next to the exe). If **Start with Windows** was on,
the new copy points it at its new place by itself the first time it runs.

**Uninstall**: Settings > Advanced settings > Uninstall > **Uninstall...**, then **Remove Cropodile**.
It removes the Start with Windows entry, `%APPDATA%\Cropodile` (settings), `%TEMP%\Cropodile`, and
`Cropodile.exe` itself (with any `.new` / `.old` update leftovers), then closes. Your screenshots and
clips stay where they are. Cropodile writes nothing else to your PC.

## Config

`%APPDATA%\Cropodile\config.json`, created on first run:

```json
{
  "RegionHotkey": "Shift+Alt+S", "FullscreenHotkey": "Ctrl+PrintScreen",
  "CopyToClipboard": true, "SaveToFile": true, "Folder": "C:\\Users\\you\\Pictures\\Screenshots", "AppNamePrefix": true,
  "ShowToast": true, "PlaySound": true, "Magnifier": true, "Crosshair": true, "DetectWindows": true,
  "RecordHotkey": "Shift+Alt+R", "RecordAudio": false, "TextHotkey": "Shift+Alt+T", "ColorHotkey": "Shift+Alt+C"
}
```

Hotkeys are written like `Ctrl+Shift+4` (ShareX's `S, Shift, Alt` is understood too); an empty
string turns one off. A missing or invalid value falls back to its default. Restart Cropodile
after editing the file by hand.

## How it gets mixed scaling right

- The process is Per-Monitor V2 DPI aware, so Windows reports every monitor in physical pixels,
  including negative coordinates for a screen on the left of the main one.
- A capture is one `BitBlt` of the whole desktop in those pixels, then a crop: nothing is ever
  scaled.
- The region picker opens **one overlay per monitor**, each exactly covering its monitor, instead
  of one window stretched across monitors (which Windows gives a single scaling). The pointer is
  read in desktop pixels, so a drag from one screen to another needs no conversion.
- Tests in `tests/` check the crops pixel by pixel for a 4K-at-150% plus 1440p-at-100% layout, and
  compare live crops with direct screen grabs on whatever monitors the PC has.

## HDR screens

With Windows HDR on, the usual way of grabbing the screen returns washed-out colours (greys too light,
saturated colours shifted). On a monitor with HDR on, Cropodile instead grabs the frame Windows actually
sends to the screen (DXGI Desktop Duplication, 16-bit float) and tone-maps it on the GPU to normal colours:
your "SDR content brightness" setting is the white point, so windows look as they do on screen, and HDR
highlights (games, videos) roll off softly instead of clipping. Screenshots and clips both use it, and a
capture across an HDR and an SDR monitor gets each one right. Images and clips stay standard SDR, so they
look right everywhere you send them. SDR-only setups keep the plain screen grab.

## Coming later

Quick annotation (arrows, boxes, text, blur) and pinning a capture on screen.

## Build from source

Needs the [.NET SDK](https://dotnet.microsoft.com/download) (10.0 or newer).

```
dotnet publish -c Release -r win-x64 -o publish
```

The result is `publish\Cropodile.exe`. `dotnet test tests/Cropodile.Tests` runs the tests.
`dotnet run --project tools/Probe -- <folder>` renders the region picker, Settings and the preview
to PNGs without taking over the screens.

## License

[PolyForm Noncommercial 1.0.0](LICENSE): you may use, copy and modify Cropodile for any
non-commercial purpose, but you may not sell it or use it commercially. This is a
source-available license, not an OSI-approved open-source one. The embedded Cooldown Sans font
files are under the SIL Open Font License 1.1 (see the license text inside the font files).

Copyright Nathan de Castro.
