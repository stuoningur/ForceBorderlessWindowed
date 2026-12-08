# Force Borderless Windowed

[![CI](https://github.com/stuoningur/ForceBorderlessWindowed/actions/workflows/ci.yml/badge.svg)](https://github.com/stuoningur/ForceBorderlessWindowed/actions/workflows/ci.yml)
[![CodeQL](https://github.com/stuoningur/ForceBorderlessWindowed/actions/workflows/codeql.yml/badge.svg)](https://github.com/stuoningur/ForceBorderlessWindowed/actions/workflows/codeql.yml)

A small Windows tray app that makes games run in a borderless window, for games that only offer fullscreen or a normal window with a frame.

You add a game once. From then on, whenever it runs, the app removes the window frame and puts the window where you want it: at full height in the aspect ratio you pick, at a size you choose, or at the game's own size, on the left, in the center or on the right of the display. When you close the app or pause it, the windows get their frame back.

It works with any program that has a normal window. It can't do anything for games that only run in exclusive fullscreen; start those in windowed mode first.

![The settings window: the General tab (left) and the Games tab (right), each split diagonally between light and dark mode](docs/settings-window.png)

## Download

Get `ForceBorderlessWindowed.exe` from the [releases page](https://github.com/stuoningur/ForceBorderlessWindowed/releases). There is no installer: put the exe in a folder you keep it in and start it.

Requirements:

- Windows 10 or 11, 64-bit
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64). If it's missing, Windows tells you when you start the app and links to the download.

The exe isn't code-signed yet, so Windows SmartScreen will probably warn you the first time ("Windows protected your PC"). Click "More info", then "Run anyway". Each release lists the SHA-256 checksum of the exe if you want to check your download, and has a build provenance attestation that shows the exe was built by this repository's workflow: `gh attestation verify ForceBorderlessWindowed.exe --repo stuoningur/ForceBorderlessWindowed`.

The app never connects to the internet: no update check, no telemetry. Look at the releases page now and then for new versions.

## Getting started

1. Start the game in windowed mode.
2. Open Force Borderless Windowed (it lives in the notification area) and go to the Games tab.
3. Click Add and pick the game's window from the running programs (there is a search box), or choose its exe file.
4. Choose where the window should go and select Save & apply.

There is also a global hotkey that adds whatever program you're using to the list right away. It's off until you set it on the Hotkeys tab.

## What it can do

- Placement per game: full height in an aspect ratio (optionally keeping it on narrower displays), a custom size, or the game's own size. Left, center or right and top, center or bottom of the display, or an exact offset for custom sizes. Works on any display, including "the display the game is on".
- Optional, while the game is in the foreground: keep the mouse inside the game window, hide the taskbar, cover the rest of the display in black.
- Several games sharing one exe (`javaw.exe`, emulators): match by window class, window title or full path.
- Pause from the tray menu or a hotkey; windows get their frame back until you resume.
- A one-off hotkey that makes the current window borderless without adding it to the list.
- Per game: mute the game while another window is in the foreground (its entry in the Windows volume mixer, given back on return, on pause and exit, and after a crash at the next start), keep the window on top, take its menu bar off (emulators), give it the popup style, wait a few seconds before changing a new window, keep the display awake, make the black background lighter or cover the other displays too, skip windows (a launcher) by title or window class, or handle every window of the game.
- Windows made borderless with the one-off hotkey can get the mouse lock, taskbar hiding and black background too (General tab).
- Microsoft Store apps are found and placed through their frame window. Their own title strip stays inside the window, so they are not fully borderless.
- Window inspector (General tab): every open window with its class, size and frame, and which game takes it or why none does.
- Export the games list to a file and import it again (with or without the exe paths).
- Hotkeys for the next and previous display, for turning the mouse lock, the taskbar hiding and the black background on or off for now, for opening the settings and for applying everything now.
- Light and dark theme, English and German.

## Command line

A second start of the exe can control the running one, for a launcher, a script or a Stream Deck: `--pause`, `--resume`, `--toggle-pause`, `--reapply` and `--exit`. The exit code says what happened: 0 sent, 1 nothing is running, 2 the running copy can't be reached (an older version, or one running as administrator while this one doesn't). `--open-settings` is the exception: it opens the settings window of the running copy, or starts the app if none is running, so it never returns 1.

## Games that run as administrator

Windows doesn't let a normal program change the window of a program that runs as administrator. For those games, Force Borderless Windowed has to run as administrator too. You can restart it that way from the Games tab, or turn on "With administrator rights" under Start with Windows.

That option copies the app to `C:\Program Files\ForceBorderlessWindowed` (only administrators can change files there) and creates a scheduled task that starts the copy when you sign in, without a UAC prompt. Turning the option off removes the task and the copy.

## Anti-cheat

The app only changes the window's style, size and position through normal Windows functions. It doesn't read or write game memory or inject anything. Some anti-cheat software still blocks changes to the game's window; in that case the Games tab tells you it couldn't be changed. Whether a game's anti-cheat is fine with tools like this is up to the game, so check before you use it in online games.

## Where it keeps its files

- Settings: `%APPDATA%\ForceBorderlessWindowed\settings.json`
- Logs (the last 14 log files) and the list of windows it changed: `%LOCALAPPDATA%\ForceBorderlessWindowed`
- The tray menu has Troubleshooting → Open log folder; the General tab has the same and a summary to copy for a bug report.
- Portable: start the exe with `--data-dir <folder>`, or put a file called `portable.flag` next to it (the folder `data` next to the exe is then used). Everything above goes into that one folder and nothing is written to your profile. Not meant to be combined with "With administrator rights", whose copy in Program Files doesn't see the flag.

If the app is closed unexpectedly while a game is borderless, it puts that window back the next time it starts.

## Uninstalling

1. On the General tab, turn off "Start with Windows" and click **Save & apply**. This also removes the administrator copy and its scheduled task if you used that.
2. Exit the app from the tray menu and delete the exe.
3. Delete `%APPDATA%\ForceBorderlessWindowed` and `%LOCALAPPDATA%\ForceBorderlessWindowed` if you don't want to keep your settings.

## Building

You need the .NET SDK version from `global.json` (currently 11.0.100) and Windows.

```
dotnet build
dotnet test
dotnet publish ForceBorderlessWindowed -p:PublishProfile=Portable
```

The last command builds the release exe into `ForceBorderlessWindowed\bin\Publish\`.

The app and its tests target .NET 10, so `dotnet test` also needs the .NET 10 Desktop Runtime next to the SDK.

Releases are built by GitHub Actions: add the version's section to [CHANGELOG.md](CHANGELOG.md), then push a tag like `v1.0.0` that matches `<Version>` in `ForceBorderlessWindowed.csproj`. That creates a draft release with the exe, its checksum and the changelog section as release notes.

## License

MIT, see [LICENSE](LICENSE). The licenses of the libraries included in the exe are in `ForceBorderlessWindowed/Resources/ThirdPartyNotices.txt` and in the app under General → About.
