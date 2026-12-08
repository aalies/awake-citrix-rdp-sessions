# CaffeineCitrix64 (awake-citrix-rdp-sessions)

**Languages: [Deutsch](README.md) | English**

[![GitHub Release](https://img.shields.io/github/v/release/aalies/awake-citrix-rdp-sessions?display_name=tag&cacheSeconds=300)](https://github.com/aalies/awake-citrix-rdp-sessions/releases/latest)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://github.com/aalies/awake-citrix-rdp-sessions/blob/master/LICENSE.md)

64-bit keep-awake utility (`.NET 8` / Windows Forms) for the **Citrix Workspace app** (`wfica32` / `CDViewer`) and **Windows App / RDP** using a system tray, activity/foreground checks, and live debug logging.

## Download & Binaries

Ready-to-use release binaries (`win-x64`) are available in the [GitHub Releases](https://github.com/aalies/awake-citrix-rdp-sessions/releases/latest) area (`awake-citrix-rdp-sessions-win-x64.zip`).

## Why This Tool?

- **64-bit instead of obsolete 32-bit COM:** Classic `WFICALib` approaches often fail in modern 64-bit environments (`REGDB_E_CLASSNOTREG` / `0x80040154`) or require registry/COM changes. It supports Citrix Workspace as well as **Microsoft Windows App / Remote Desktop** (`msrdc`, `remotedesktop`, `desktopviewer`).
- **Does not disturb active work in Citrix (per-session check):** If a Citrix or remote session is in the foreground and local user input (`GetLastInputInfo`) is detected, the refresh is skipped **only for that active session**. Parallel background sessions continue to receive keep-awake pulses, and chat inputs (for example in Microsoft Teams) do not lose focus.
- **No `WM_ACTIVATE` focus theft:** Pulses are sent directly with `PostMessage` to the main window (and visible child windows for Citrix). For Windows App / RDP (`msrdc`, `remotedesktop`, `desktopviewer`), child windows are skipped to prevent audio beeps in input-capture windows.
- **No registry entries:** The tool requires no registry entries and runs without installation or administrator privileges.

## Features

- **System tray icon** with status indication (active / paused) and left-click to toggle.
- **Single-instance protection:** A global `Mutex` ensures that only one copy of the program runs at a time.
- **Three selectable pulse modes** in the tray menu (click cycle: F15 -> Control -> Mouse -> F15):
  - **F15 key (`Mode=F15`, no `WM_ACTIVATE`):** Sends `WM_KEYDOWN` / `WM_KEYUP` using the scan code obtained through `MapVirtualKey` instead of the former Escape scan code.
  - **Control key (`Mode=Control`, no `WM_ACTIVATE`):** Standard mode and compatibility attempt when Citrix ignores F15. Presses Control briefly (20 ms) and releases it, without writing characters or changing the local keyboard state through `SendInput`. For each target process, only the first visible Citrix input window `CtxICADisp` receives the pulse; if it is missing, only the main window is addressed. It is not distributed to additional windows. The target and fallback main window are recorded in the log. This mode may still trigger remote shortcuts or the Windows pointer search. The supplied configuration selects this mode by default.
  - **Mouse pulse (`Mode=MouseMove`, `WM_MOUSEMOVE` at `(1,1)`):** Sends a single message to coordinate `(1, 1)` in the window without moving the physical mouse pointer; some sessions ignore these messages.
  - `Mode` in [`caffeine.properties`](caffeine.properties) takes precedence over the legacy `UseMouseMoveOnly`, independently of line order. The selection is saved when changed in the tray menu.
  - **Shift removed:** Repeated Shift pulses also triggered the Sticky Keys dialog at single-pulse delivery every 30 seconds. Therefore, the legacy setting `Mode=Shift` logs a warning and changes to F15, never automatically to Control. Control must be selected in the tray menu or with `Mode=Control`; Windows accessibility settings remain unchanged.
  - **No guaranteed success:** `GESENDET` in the log confirms only message queueing, not delivery or resetting the remote idle timer. The active mode is shown for each target in the log. Test the keep-awake behavior beyond the remote session's lock interval after changing modes. For Control mode, also check for application reactions.
- **Configurable target keywords (`TargetKeywords`)** in [`caffeine.properties`](caffeine.properties) (defaults: `wfica,cdviewer,citrix,msrdc,remotedesktop,desktopviewer`) with automatic exclusion of the tool's own process (`Environment.ProcessId`) to prevent it from targeting its debug-log window.
- **Live debug log window** (`Debug-Log anzeigen`) and persistent log file `caffeine_debug.log` in the output directory.
- **Immediate test** (`Jetzt sofort testen`) to inspect detected windows and message dispatch.

## Requirements & Build (VS Code)

1. Install the **.NET 8 SDK** (`winget install Microsoft.DotNet.SDK.8`) and restart VS Code.
2. Build in the project folder ([`Main.cs`](Main.cs:1) and [`CaffeineCitrix64.csproj`](CaffeineCitrix64.csproj:1)) using the VS Code terminal:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false
```

## Set Up Autostart

To start **CaffeineCitrix64** automatically in the system tray after Windows sign-in:

1. Compile the project or download the latest release (`awake-citrix-rdp-sessions-win-x64.zip`).
2. Press `Win + R`, enter `shell:startup`, and press **Enter**. This opens the startup folder for the current user.
3. Create a shortcut in that folder to `CaffeineCitrix64.exe`, for example from `bin/Release/net8.0-windows/win-x64/publish/`.
4. At the next Windows start, the tool runs automatically in the background and in the system tray.

## License & Open Source

This project is published as open-source software under the **GNU General Public License v3.0 (GNU GPLv3)**.
See [`LICENSE.md`](LICENSE.md:1) for details.

**Disclaimer (As-Is):**
The software is provided "as is" without any express or implied warranties.
