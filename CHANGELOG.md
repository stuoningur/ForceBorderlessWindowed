# Changelog

Every release gets a section here before its tag is pushed: the release workflow takes the release notes from it
and stops if the section is missing. Newest first; the heading is `## [version] - date`, with the version exactly as
in `<Version>` of `ForceBorderlessWindowed.csproj`.

## [1.0.0] - 2026-12-08

First stable release. It collects the fixes and text changes since 0.12.2-beta.

### Added

- A line under "With administrator rights" says why it can't be turned on in portable mode (the copy in Program Files wouldn't see the portable data folder). It can still be turned off if it was on.
- A game's audio is muted on every active sound output, not only the default one.
- The settings window says when an import of games changed nothing, instead of pointing at "Save & apply".
- "Choose program file..." and "Enter manually" in the Add dialog have access keys.

### Changed

- "Inspect windows" opens one window inspector; clicking it again brings the open one forward. Its Refresh button uses the games list as it is now, including edits you haven't saved.
- The list in the Add dialog gets shorter on a small or strongly scaled screen, so its buttons stay on screen.
- The texts of "Reset to defaults" mention the effects for windows made borderless with the hotkey, which the reset also puts back. German says "Tastenkürzel" everywhere and "Bildschirm" for displays.
- The third-party notices match the packages in the exe.
- The README says that `--open-settings` starts the app when nothing is running and so never returns 1, and how to uninstall with "Save & apply". The release notes explain how to check the download with PowerShell and `gh attestation verify`.
- Explorer shows the plain version (1.0.0) without a commit suffix.

### Fixed

- After a crash, the app takes back "always on top" it had set, if the option is off at the next start.
- A failed settings write as administrator no longer leaves a temporary file next to the settings.
- A slow start of the black backdrop can no longer end the app.
- An invalid startup delay ("abc", more than 30) blocks "Save & apply" and takes you to the field, instead of being saved as 0.
- A games file that holds only empty entries is reported as not a games file.
- A language written in capitals in the settings file ("DE") is read instead of being reset.
- A folder given with `--data-dir` that ends in a backslash no longer breaks the autostart entry, and an entry that carries another folder is rewritten.
- An empty last section in CHANGELOG.md stops the release workflow instead of becoming the release notes.

## [0.12.2-beta] - 2026-12-02

### Added

- A message in the settings window when saving fails (a locked or unwritable folder, a full disk). It says why, keeps your changes and changes nothing else, instead of the "unexpected error" dialog.
- The window inspector opens on the display of the settings window and is never wider or taller than that display, also on a 4K display with 300% scaling. Its list sits in a card like the rest of the window.
- A screen reader announces when a hotkey field starts recording and which keys were recorded, and when "Copy summary" has copied.

### Changed

- The tray menu updates a game's status in place instead of rebuilding the list, so an open Games menu no longer flickers or loses its place.
- Long game names in the tray menu are shortened with a tooltip, and the "Game settings" entries show the same window class and title filter as the Games menu. A `_` in a game or window name stays a `_` and no longer turns into an access key. The Games menu scrolls when it has many games, follows the Windows setting for menu animations and has no shadow in a contrast theme.
- The settings window can be made lower (minimum height 440 instead of 560).
- Disabled buttons are shown in the disabled text color in every window and dialog, and the label of a disabled "Save & apply" or "Add" button is readable in High Contrast themes.
- The window title icon follows the colors of a contrast theme, and a switch between contrast themes with the same window colors is noticed too.
- The ring around a game's status badge in the Games list is opaque, so the icon no longer shines through.
- "Open file location" tells you to pick the file with "Browse..." when the path is unknown. The Export and Import dialogs have their own titles, and the Add dialog says so when every running program is in the list already.

### Fixed

- A settings file that starts with a UTF-8 byte order mark (saved by older Notepad or by Windows PowerShell) is read instead of being reported as unreadable and moved aside.
- A hidden menu bar and a forced popup style are kept in the recovery file, so they are put back after the app crashed or was closed while a game ran.
- With "Give the window the popup style", a window that was maximized keeps the popup style.
- Autostart keeps the folder given with `--data-dir`, and the app keeps it when it restarts itself. A helper that can't be started (administrator rights declined) is reported instead of failing the restart.
- In the placement editor, the vertical position, the locked width-to-height ratio, the work area option and the preview of a window below the display's top edge are right after a change, after "Fit to display", "Fill" and "Use the game's size" and when the editor opens.
- Changing the title or class skip lists of a game updates the duplicate warning and the running status at once, and games that only skip windows by title are watched for title changes.
- Loading settings corrects a startup delay outside 0 to 30 seconds, exclude lists with blanks, an offset that doesn't match the vertical position and a language the app doesn't offer.
- The audio session name of the "mute in background" option is released after use.
- "Copy summary" no longer stays on "Copied" when clicked twice.

## [0.12.1-beta] - 2026-12-02

### Fixed

- The log folder and settings folder buttons on the General tab open the folders again.
- The Close button of the window inspector closes it.
- Turning off "Keep the window on top", "Hide the menu bar" or "Give the window the popup style" for a game takes the effect back as soon as the settings are saved, without capturing the window again. A window that was on top or had the popup style before the app touched it keeps it.

## [0.12.0-beta] - 2026-12-02

### Added

- Command line control of the running app, for launchers and scripts: `--pause`, `--resume`, `--toggle-pause`, `--reapply`, `--open-settings` and `--exit`. The exit code says whether it was sent (0), nothing is running (1) or the running copy can't be reached (2).
- Portable mode: start with `--data-dir <folder>` or put a file called `portable.flag` next to the exe, and settings, window positions, the recovery file and logs go into one folder instead of your profile.
- Per game: mute the game while another window is in the foreground (its entry in the Windows volume mixer, given back on return, on pause, on exit and after a crash), keep the window on top, wait a number of seconds before changing a new window, keep the display awake, take the menu bar off, give the window the popup style, make the black background lighter or cover the other displays too, skip windows by title or class, and handle every window of the game instead of the largest one.
- Games tab: search and filter above the list, a right-click menu (turn on or off, duplicate, open file location, use the default placement, remove), export and import of the games list with or without exe paths, a "Reapply now" and "Restore window" button for a running game, and a button that goes to the problem named in the error bar. The Add game dialog can hide programs already in the list, shows window classes, and adds a program again with a window class or title filter when a game takes it already. "Use current title" and "Use current class" offer a choice when the program has several windows.
- Placement: aspect ratios 32:9, 3:2 and 9:16, and "Fill the display" that follows the display. A vertical offset, an option to stay out of the taskbar, "Use the game's current size", a lock for the width-to-height ratio, "Identify displays", a link from "Use default" to the default placement, and clicking the drawing of the display to pick a side.
- Hotkeys for the previous display, for opening the settings, and for turning the mouse lock, the taskbar hiding and the black background on or off for now.
- Tray menu: running games come first, a "Reapply now" item, and a "Game settings" submenu that opens the settings on a game.
- Settings window: "Discard changes" (puts every tab back to what is saved without closing the window), "Try the feedback" on the Hotkeys tab, and on the General tab troubleshooting buttons (log and settings folders, a summary to copy for a bug report, a window inspector that shows the open windows and which game takes each or why none does) and effects for windows made borderless with the one-off hotkey.
- Microsoft Store apps are found and placed through their frame window. Their own title strip stays inside the window.
- Borderless windows get square corners on Windows 11; the corners come back with the window.

### Changed

- "Next display" goes through the displays from left to right, not by Windows' display number, and forgets a display that was unplugged.
- A game that keeps undoing the change and then resizes itself to the whole monitor is left in its own mode instead of being fought every 30 seconds.
- The black background is a plain Windows window and is put back below the game when another window slips in between.
- Settings are saved one at a time, small changes from the tray and hotkeys no longer overwrite each other, and a copy of the last settings file that loaded cleanly is kept as `settings.last-good.json`. As administrator the file is written to a new file and renamed, so a crash never leaves a broken one.
- Title changes are only watched while a game with a title filter exists, and the poll asks for the displays once a minute.
- A hotkey that finds no usable program says why (administrator, own window, Windows program). A game that is turned off says so when added again. A silenced Windows notification sound stays silent.
- A task switched off in Task Scheduler no longer counts as registered for "With administrator rights", and the error text of `schtasks` goes to the log.
- Names from engines such as "UnityPlayer" no longer replace the window title as the game's name, and icons are looked up by file and tried again after a failure.

### Fixed

- The horizontal and vertical position choices in the placement editor line up in their columns, also with the longer German texts.
- A display change in progress no longer makes placing a window fail when Windows can't tell its monitor for a moment.

## [0.11.5-beta] - 2026-12-01

### Added

- The tray's Games menu shows a game's window class next to its title filter, in the same form as the games list, so games that only differ by window class can be told apart. A screen reader reads it too.
- A hotkey box that stopped recording with Esc starts again with Space or Enter.
- The disabled "Restart now" button has a tooltip that says why (unsaved changes), and both restart buttons give it as help text to screen readers.

### Changed

- When the app already runs as administrator and Windows still refuses to change a game window, the status and the hotkey message now say the game may be protected instead of guessing that it runs as administrator.
- Wording in English and German: "restored" is used for putting a window back, "program file" replaces "executable" and "exe", and "system tray", "log file", "games list" and "full screen" are used consistently. German hotkey and error texts address you directly, and "zentriert", "Registerkarte" and "Benutzerkontensteuerung" replace looser terms.
- The tray menu entries "Settings" and "Show details" no longer end with an ellipsis, since they open a window directly.
- The preview and message windows are titled "Force Borderless Windowed – Preview" and "– Message" (German "Vorschau" and "Meldung"). English texts use typographic apostrophes and quotes.
- The games list takes a bit more of the Games tab (3 of 8 parts, up to 280), so its three buttons stay on one row in German at the default window width.
- The keep-aspect-ratio checkbox wraps instead of being cut off in a narrow window. The error texts under the custom width, height and offset fields have more room. The Add game dialog is wider and its list sits inside the card border; three-button message dialogs are wider.
- A single bar in the footer of the settings window is vertically centered with the buttons.
- An unset hotkey is shown in the secondary text color, and the cut-out ring of a game's status badge matches the card color.
- In a Windows contrast theme, the hover outline of cards and menu items no longer makes the content move, and a selected game in the list has a thin outline.
- The greyed title and class suggestions in the Games tab are hidden from screen readers. Save & apply announces its shortcut, the games list scrolls to a game that is selected from the tray or an error, and the Add game dialog announces when the search finds no window.

### Fixed

- Switching from one Windows contrast theme to another while the app runs now updates the card colors and Fluent's own colors, instead of leaving text and fills from the old theme.
- A disabled game that runs while detection is paused shows the neutral badge next to "Off" in the tray menu instead of the pause bars.
- The warning that another game wins a window no longer marks the window title field; it can come from the program file or the window class too.
- The overlay's outline, when Windows draws no acrylic behind it, is no longer black on dark grey in dark mode.

## [0.11.4-beta] - 2026-12-01

### Changed

- The minimize button state of a borderless window is kept, so a click on its taskbar button can minimize it again. The maximize box and the system menu are still removed.
- Changing a window now only writes the style values that actually change and recalculates the frame only when a style changed, so a game is sent fewer messages.
- A game window that is closed before our first change is read no longer gets a snapshot with empty styles.

### Fixed

- "Game size" no longer shrinks a window that keeps a menu bar (for example an emulator or an older program) a little more on every check until the app gives up on it.
- A game that runs as administrator is no longer written to the recovery file and removed from it again on every check.
- A game that was loading or minimized when first seen, and then switched to its own fullscreen mode, is left alone instead of being resized. If it changed its size in the meantime, the window is restored to that size, not the one from its start-up.
- Closing the app no longer lets a check that was already queued make a game borderless again or switch the mouse lock and taskbar hiding back on after the windows were put back. Hotkey commands during exit are ignored.
- Closing a splash screen or launcher makes the game's real window borderless right away instead of at the next 5 second check.
- When no window is in the foreground (a UAC prompt, the secure desktop), the mouse lock and taskbar hiding are released at once.
- A window that closes in the middle of a check can no longer make the app watch the moves of every program. The app also skips its own windows when looking for games.
- Window events are ignored without any lookup while the app is paused or no game is enabled. A problem inside an event handler is logged instead of reaching Windows.
- No extra move for a display that was unplugged since the displays were last read.
- Recording a hotkey no longer writes to the log file inside the keyboard hook, which Windows drops when it answers too slowly.

## [0.11.3-beta] - 2026-12-01

### Changed

- Placement previews draw with fewer allocations while they glide, and the idle check of the mouse lock and taskbar effects does no work when nothing is applied. A game window that reaches past the screen edge no longer has its mouse lock set again on every check.
- Changing a game's mouse, taskbar or background option, or its placement numbers, no longer re-runs the matching and exe name checks of the Games tab.

### Fixed

- "Show on display" no longer asks Windows about the game's window on the settings window's own thread, so a game that doesn't respond can't freeze the window. If the question fails, the preview uses the settings window's display.
- Esc in a hotkey field clears the selection, and clicking the field again after Esc starts recording again. A save that stops on an invalid hotkey puts that field back into recording, and a combination another program took is only recorded while the field is recording.
- Changing "Start with Windows" no longer stops with an error when the Run key can't be written (blocked by policy or security software). The change is reported as not made. A failure while the helper writes the task file for the admin autostart is reported instead of ending the helper, and security software holding that temporary file no longer matters.
- Closing the settings window while the "Add a game" list is still loading no longer causes an error.
- The saved window positions are only read after the same link check as the other files when running as administrator, and a missing file on the first start is not logged as a problem.
- A refused access to a game window (for example a game running as administrator) now names the Windows error in the log.
- A failed start of the game watcher no longer leaves its listeners attached, and the app no longer keeps a second handle to a running copy of itself while it looks for it.
- The overlay message over a game has a visible outline in High Contrast and whenever Windows can't draw its acrylic background. High Contrast also outlines the highlighted tray menu entry, a clickable setting row you hover, and the status badges in the Games list and the tray menu.
- A temporary file left behind by a failed save is removed, and the black background behind a game can't end the app if its window fails.
- German: "abgelehnt" for the declined administrator permission, like the other message about it.

## [0.11.2-beta] - 2026-11-30

### Changed

- Esc in a hotkey field ends recording but keeps the focus on the field, so Tab goes on from there instead of starting again at the top of the window.
- Plain messages over the game (for example "Detection paused") use a neutral gray icon instead of your accent color, which could be red or green.
- The settings file, the recovery journal and the saved window positions are written the same safe way: a temporary file first, then a rename. The window positions were written in place before.
- The tray tooltip is never longer than Windows shows (127 characters); when several statuses are active, the first lines are dropped, not the end.

### Fixed

- A game that runs as administrator is reported as "Windows denied access" instead of "not responding" when the app runs without administrator rights.
- A first start no longer shows "unsaved changes" right after the settings window opens.
- The mouse lock is released again when the game window reaches past the edge of the screen.
- As administrator, the settings file, the recovery journal and the window positions are only read after checking that they are not a link to somewhere else. The log file is closed when the app exits, so a restart as administrator can open it.
- A `null` for the theme or another option in `settings.json` is repaired with the default instead of being treated as a damaged file.
- After saving with the settings window still open, the saved custom sizes and the display name count as saved.
- The pause hotkey plays its sound like the other hotkeys.
- A failure while the theme is set up at start is reported like any other startup failure. Exiting always closes the log file and releases the mouse, and a restart that fails writes a crash file.
- The "Open settings folder" button in the error bar no longer shares Alt+F with the "Only this exe file" option. The duplicate-filter hint mentions the window class. The tray tooltip, German wording ("randlos") and several texts were corrected.
- Screen readers: the "Turn off" and "Reset to default" buttons of a hotkey name that hotkey, the position groups in the placement editor are labelled, and an info bar announces a change once.
- Settings window: the two option cards on the Hotkeys tab no longer touch, a card only toggles when the click started on it, the "more actions" button is off while the list is empty, the "Add a game" dialog can't open twice, the "Saved" note respects the Windows animation setting, and message dialogs fit small screens.
- High Contrast: the warning icon shows its exclamation mark, the placement preview draws its monitor, tabs and list items show an outline on hover, and the message over the game has no acrylic and a visible icon.

## [0.11.1-beta] - 2026-11-30

### Fixed

- A settings file or recovery journal that Windows briefly denies access to is no longer taken for a fresh install, so the next save can't replace your games with the defaults.
- A damaged `settings.json` is backed up by streaming, so a huge file can't stop the app from starting.
- After a restart with fewer rights, a changed game window whose exe path can't be read yet keeps its restore record instead of losing it.
- A game with a title filter keeps its placement enforced after its title changes (for example to "Loading world").
- The "add game" hotkey names the profile the watcher actually applies when several profiles match.
- Settings reopens maximized after exiting while minimized from maximized.
- A taskbar that Windows refused to show again when you leave a game is retried.

## [0.11.0-beta] - 2026-11-30

### Added

- Games can be told apart by their window class (for example `UnityWndClass`), next to the exe, the exe file and the window title. The class is a technical name the game gives its window: it stays the same while the game runs and in every language, so it also separates a launcher from the real window. There is a new optional "Window class" field in the Games tab with a "Use current class" button. Settings of older versions work as before.
- Three global hotkeys, off until you set them on the Hotkeys tab. "Apply to all game windows now" checks every window at once and ends a pause after a game kept resetting its window. "Put the game window back or make it borderless again" works on the game in the foreground until you press it again, pause detection or the window closes. "Move the game window to the next display" moves one window for now and saves nothing. Each plays a sound and shows a message over the game.
- Releases have a build provenance attestation: `gh attestation verify ForceBorderlessWindowed.exe --repo stuoningur/ForceBorderlessWindowed` shows that the exe was built by this repository's workflow. The repository has a security policy with private vulnerability reporting, a bug report template and a weekly CodeQL scan.

### Changed

- Esc in a hotkey field stops recording and leaves the hotkey as it was.
- The hint for a game without a frame now says to look for the display mode in the game's settings and choose "Windowed", and that a game that only offers fullscreen can't be changed. The tray menu and the message of the "make the window in the foreground borderless" hotkey say to use the windowed mode too.
- The README says that the app never connects to the internet.
- Under the hood: the watcher, the mouse lock and taskbar hiding, and the hotkey actions can be tested without Windows, and the Games tab and the placement editor hand logic to smaller classes. The tests grew from 171 to 308.

### Fixed

- A game whose window title changes while it runs (for example to "Loading...") no longer gets its frame back and loses it again when a title filter is set.
- A hidden taskbar that Explorer shows again while the game is in front is hidden again.
- Pausing shows the taskbar again before the windows are put back, because their saved position depends on it.
- A game whose window stalls for a moment while the app changes it is tried again later instead of making the app wait. Other games and the mouse lock no longer wait for it.
- A message or screen preview that is replaced within a few seconds no longer leaves a timer behind that closes a window that is already closed.
- If "Restart as administrator" fails for another reason than a cancelled UAC prompt, the app comes back without administrator rights and writes a crash file, instead of disappearing without a word.
- A steady stream of window events, for example a game that keeps moving its window, can postpone the check for 2 seconds at most.
- Old `crash-....txt` files in the log folder are cleaned up; the newest 10 stay.

## [0.10.2-beta] - 2026-11-27

### Changed

- Games tab: the game's name, its status and the checkbox that turns it on, now called "Make borderless", stay at the top of the details while you scroll. A game that is turned off says "Off" first, before why it isn't running or matched.
- General tab: "Default window placement" now comes right after Detection.
- The "Add a game" dialog no longer selects the first running program for you: Add stays disabled until you pick one. After typing a search, the best match is selected, so Enter still adds it.
- "Remove all" moved into a "⋯" menu next to Remove, as "Remove all games…".
- Shorter descriptions on the Hotkeys tab. The details of the temporary borderless hotkey are in its tooltip.
- Clearer wording: the message when another game takes a running window no longer claims its filters are always more specific, the duplicate-game error says which filter to change, and "Keep the shape" is now "Keep the aspect ratio". German texts say "Tastenkürzel" throughout.

### Fixed

- In a narrow window, the text on the Hotkeys tab sat at the top of its row instead of being centered with the icon and the field.

## [0.10.1-beta] - 2026-11-27

### Changed

- More useful logs: when a window can't be changed or restored, the log names the Windows function that refused and its error code. Each start records the Windows version, whether the app runs as administrator and whether it started at sign-in. Lines show the time zone and a shorter source name, and "made borderless" lines give the exact position and display.
- If the app fails while starting, before its log is set up, it now shows a message and writes a `crash-....txt` file to the log folder instead of closing silently.
- The error message no longer says details are in the log file when no log file could be written.
- If the Pause or "add the game in the foreground" hotkey can't save the settings, you now hear the failure sound and see a message over the game instead of an error dialog that takes the focus from the game.
- Switching from a game to the settings window releases the mouse lock, the hidden taskbar and the black background right away.
- Windows made borderless with the one-off hotkey are noticed right away when they put their frame back, like game windows.

### Fixed

- Games and programs whose main window belongs to a hidden helper window (some older engines and Delphi programs) can now be found as games and used with the hotkeys.
- Updating while the old version asks "Save your changes?": if the new version stopped waiting before you answered, the old one now stays open instead of exiting and leaving neither running. This takes effect for updates from this version on.
- A power cut right after saving could leave an empty settings file, and the next start used the defaults.
- A failure while the app starts watching for game windows now shows the error message instead of closing the app silently.
- Unplugging a monitor while the settings window is open no longer shows an error message.
- With a renamed exe, starting it again now brings up the window of the "Start with Windows" (as administrator) copy.
- Games installed in folders with very long paths (over 1024 characters) are now recognized.

## [0.10.0-beta] - 2026-11-27

### Added

- Window position as a setting: left, center or right, and top, center or bottom of the display, for every placement mode. It follows the display, so "16:9 on the left" works on any monitor. Custom sizes can still use an exact offset; settings from 0.9.0 keep working as before.
- Presets in the placement editor: the whole display, 16:9 centered, on the left or on the right, and the left or right half.
- "Add" opens a dialog with the running windows and a search box. It shows the display each window is on and which game already takes it.
- "Reset to defaults" on the General tab (language, theme, default placement and hotkeys; your games and "Start with Windows" stay) and "Remove all" on the Games tab. Both take effect when you save.
- "Fit to display" shrinks custom values that are too large for the selected display.

### Fixed

- Picking another display no longer overwrites your custom width, height and offset.
- With "Use default" and "the display the game is on", the summary showed a different size than the preview.
- When two games match the same window, the winner no longer depends on the games' names. The Games tab now says when another game takes a game's window.

## [0.9.0-beta] - 2026-11-26

First public beta.

- Removes the frame of the games you add and places their window: at full height in an aspect ratio, at a custom size, or at the game's own size, on any display.
- Optional while a game is in the foreground: keep the mouse in the window, hide the taskbar, black background.
- Pause from the tray or a hotkey; windows get their frame back on pause, exit and after a crash.
- Hotkeys to add the game in the foreground, or to make any window borderless once.
- English and German, light and dark theme.
