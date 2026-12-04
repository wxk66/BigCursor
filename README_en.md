[简体中文](README.md) · English

# CursorLens · Cursor Lens

Shake the mouse quickly left–right or up–down and the Windows cursor temporarily grows, making it easy to find on large or multi-monitor desktops. It shrinks back automatically once you stop. It can also enable itself only while one or more chosen applications are running.

## Getting started

Build it with the command below, then double-click `dist/ShakeCursor.exe`. No installer, no administrator rights. The executable keeps its legacy filename so existing startup entries and settings still work; the visible window and tray titles are branded as CursorLens.

1. Click **Preview enlargement** first to check the effect, then shake the mouse back and forth quickly.
2. Under **When active**, choose **Follow selected apps**. Add targets with **Choose EXE…**, **Add from running apps…**, or **Add manually…**.
3. The effect turns on when any target is running and turns off when all of them exit, usually within about one second. Apps already running when CursorLens starts are detected too.
4. To exit the program once every target has closed, tick **Exit when all targets close**. CursorLens first waits for at least one target to run, then exits when all of them quit. Off by default.
5. To keep following targets after a reboot, tick **Run at Windows sign-in**. Off by default. After moving the EXE, untick and tick it again to refresh the stored path.

Settings save automatically. Closing the window minimizes to the notification area; double-click the tray icon to reopen it, or right-click to pause, resume, or exit. The tray **Exit** item and the window's **Exit program** button shut it down completely.

**Background behavior in follow mode**: by default CursorLens stays in the tray after all targets close so it can detect the next launch. With **Exit when all targets close** enabled, it exits only after it has seen at least one target and then observed all targets gone; you will need to start it again to resume monitoring.

## Settings

| Setting | Range | Default |
| --- | --- | --- |
| Magnification | 1.5–4× | 2.5× |
| Hold after stop | 0.5–4 s | 1.2 s |
| Sensitivity | Low / Normal / High | Normal |
| Activation mode | Always / Follow selected apps | Always |
| Exit when all targets close | On / Off | Off |

If it is hard to trigger, raise the sensitivity and shake 4–6 times quickly; if it triggers too easily, lower it.

**Restore timing**: the hold time starts from the *last fast movement*, not from the triggering shake. Continuing to move keeps renewing it, so the cursor never shrinks mid-shake; it restores only after you stop for the configured duration. Slow motion below roughly 120 px/s does not renew, so hand tremor cannot keep the cursor enlarged indefinitely.

Targets match by **EXE process name**, case-insensitively, in the current Windows session only. When several processes share a name, the cursor returns only after the last one exits. An app minimized to the tray still counts as running. Some launchers exit immediately; add the actual main process from the running-apps list instead.

## Cursor restoration and compatibility

- The *system* cursor is enlarged, keeping its position and click hotspot. Cursor sizes are restored when the hold expires, the effect is disabled, or the program exits.
- On lock, user switch, suspend, display/DPI change, or when another program changes the cursor scheme, enlargement ends immediately and the mouse hook is removed; it re-arms when you return. This avoids slowing input on the secure desktop and avoids leaving a stuck enlarged cursor.
- For sharper results, CursorLens prefers high-resolution images from the current cursor scheme and scales them down; built-in cursors let Windows pick a larger resource size. Custom cursors that only contain small bitmaps are limited by their source artwork.
- Enlarged images are cached for about one minute, so repeated triggers only copy a bitmap instead of re-parsing cursor files. The cache is discarded when the scale, display settings, or cursor scheme changes.
- On first enlargement the program starts a recovery guard process from the same EXE. You may see two processes in Task Manager; the guard exits with the main process.
- If the main process is force-killed, the guard restores the cursor. If both processes are killed together, recovery cannot run: start the program again and use the tray's **Restore system cursor** item, or run `ShakeCursor.exe --restore-cursors`.
- Standard arrows, text-selection, link, resize and similar cursors are supported. **Cursors drawn by applications themselves, some game cursors, and exclusive fullscreen environments are not guaranteed to work.** Animation frames are not guaranteed to be preserved while enlarged.
- Restoration reloads the cursor scheme saved by Windows. Another tool changing system cursors at the same time may conflict; avoid running two cursor-modifying tools together.
- Integration tests pass on Windows 11; other Windows versions and unusual custom cursor schemes have not been verified on real hardware. Requires .NET Framework 4.x, no .NET SDK.

## Resource usage

- Sampling is driven by a low-level mouse hook rather than polling. With a still mouse there are no timers and no periodic wakeups: measured idle CPU over 30 seconds was about 31 ms (≈1 ms/s) in always-on mode, and 0 in follow mode with no targets configured.
- Follow mode checks once per second whether a target is running, measured at roughly 7–9 ms/s — the cost of one process snapshot per second, in exchange for enabling/disabling within one second.
- The hook callback only records coordinates and a timestamp; replacing system cursors is posted to a message queue so mouse input is never blocked.
- In follow mode with no target running, the hook is not installed at all; with no targets configured, even the scan timer is off.
- Resident memory is dominated by the .NET Framework WinForms baseline (≈51 MB working set measured). CursorLens itself adds only a ring buffer (≈2 KB) and a dozen or so cursor template handles.

## Settings file and uninstall

Settings live in `%LOCALAPPDATA%\ShakeCursor\settings.xml`, error logs in `error.log` beside it. Logs are cleared on the next write after exceeding 1 MiB; mouse movement is never logged. The folder keeps its legacy name so upgrades do not lose existing settings.

To uninstall, untick **Run at Windows sign-in**, exit the program, and delete the EXE. To remove personal settings as well, delete the `ShakeCursor` folder mentioned above. CursorLens makes no network requests, does not listen to the keyboard, and never launches, terminates, or injects into target software.

## Building from source

Uses the .NET Framework C# compiler and system assemblies shipped with Windows; no third-party dependencies, and the build script downloads nothing. Use PowerShell 7 (`pwsh`): Windows PowerShell 5.1 misreads the UTF-8-without-BOM script as ANSI and fails to parse it.

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

The real-desktop integration test briefly moves and enlarges the mouse, then restores the cursor and the original pointer position. Run it while no other cursor helper is active:

```powershell
$taskExe = Join-Path $PWD 'dist\ShakeCursor.exe'
$taskReport = Join-Path $PWD 'dist\integration-results.txt'
$taskProcess = Start-Process -FilePath $taskExe -ArgumentList @('--integration-test', "`"$taskReport`"") -WindowStyle Hidden -Wait -PassThru
Get-Content -LiteralPath $taskReport -Encoding UTF8
$taskProcess.ExitCode
```

The build produces `dist/ShakeCursor.exe` with the icon embedded; the adjacent `.ico` does not need to be distributed. `dist/` contains build artifacts and is not tracked in Git.
