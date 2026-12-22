<div align="center">

<img src="docs/icon.png" width="96" height="96" alt="OpenNVRAM Editor icon">

# OpenNVRAM Editor

**Edit the BIOS settings files of AMI SCEWIN on Windows, with a review and a backup before every write.**

[![Latest release](https://img.shields.io/github/v/release/neonekki/OpenNvramEditor?style=flat-square&labelColor=444444&color=000000&label=release)](https://github.com/neonekki/OpenNvramEditor/releases/latest)
[![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-000000?style=flat-square&labelColor=444444&color=000000)](#needs)
[![License: MIT](https://img.shields.io/badge/license-MIT-000000?style=flat-square&labelColor=444444&color=000000)](LICENSE)

[Download](#download) · [Features](#features) · [Build](#build-from-source) · [Report a problem](https://github.com/neonekki/OpenNvramEditor/issues)

<img src="docs/screenshot.png" width="900" alt="OpenNVRAM Editor with a sample file in the OLED theme">

</div>

## Download

1. Get **`OpenNvramEditor.exe`** from the [latest release](https://github.com/neonekki/OpenNvramEditor/releases/latest).
2. Run it. It is one file of about 0.4 MB. There is nothing to extract or install.

To read from and write to the BIOS you also need SCEWIN, see [Needs](#needs).

## Needs

| What | Why | Link |
|---|---|---|
| Windows 10 or 11, x64 | The app is 64-bit | |
| .NET 11 Desktop Runtime x64 | Runs the app | [Download from Microsoft](https://aka.ms/dotnet/11.0/windowsdesktop-runtime-win-x64.exe) |
| SCEWIN: `SCEWIN_64.exe` and `amifldrv64.sys` | Reads and writes the BIOS settings. Not needed to edit a file | Separate third-party tool, not included |

If the .NET runtime is missing, Windows shows a popup that says so, with the download link. The app tells you when it cannot find SCEWIN.

## Features

- **Read from BIOS**: exports your live settings with SCEWIN and opens them. Windows asks for administrator permission once.
- **Apply to BIOS**: shows every change first. It then backs up the live BIOS, checks that the file belongs to this BIOS (`HIICrc32`), and imports.
- **Backups**: open an earlier backup from the sidebar, review it, and apply it to go back.
- **Lossless editing**: untouched lines keep their exact bytes, including mixed line endings, tabs, comments and legacy encodings.
- **Validation**: values that are too large for their width or not a number are marked, and block an apply.
- **Search and filters**: All, Modified, Non-default, Pinned, Options, Values and Duplicate names. Search covers names, tokens, offsets, descriptions and option labels.
- **Undo and redo** that survive a save, a review window for all changes, and comparison with another file.
- **Tweak profiles** (`.json`): export your changes and apply them to another dump. Entries that do not match clearly are skipped and listed.
- **Themes**: Light, Dark and OLED. The app follows Windows and picks OLED when the taskbar is black.

## How to use

1. Put `SCEWIN_64.exe` and `amifldrv64.sys` next to `OpenNvramEditor.exe` or in a `scewin\` subfolder. You can also point to the exe with **Locate SCEWIN**.
2. Click **Read from BIOS**, or open or drop an existing `nvram.txt`. Reading does not change the BIOS.
3. Edit the settings and check them with **Review changes** (`Ctrl+D`).
4. Click **Apply to BIOS**, confirm, then restart the PC.

**Save** only writes the file. It does not touch the BIOS.

## Good to know

> [!WARNING]
> **A wrong BIOS setting can stop a PC from starting.** Know how to clear CMOS or reflash your board before you apply changes.

- **Backup first**: if the backup of the live BIOS or the `HIICrc32` check fails, nothing is written.
- **Files from another BIOS**: when `HIICrc32` differs, the file comes from another BIOS version or another board. Its offsets can point at different settings. The app stops and warns you. **Apply anyway** skips that protection and can stop the PC from booting.
- **SCEWIN writes all settings in the file**, not only the ones you changed.
- **Do not turn off the PC** while the BIOS is being written.
- Read the SCEWIN log when the app reports warnings. Some settings may not have been written.
- Your own file is never changed by an apply.
- **To undo**: open a backup from the sidebar and apply it, then restart. If the PC does not start, clear CMOS or reflash the board.
- **To remove**: delete `OpenNvramEditor.exe` and `%LOCALAPPDATA%\OpenNvramEditor`. That folder holds your BIOS backups, so keep a copy. BIOS settings you applied stay as they are.

<details>
<summary>Files and administrator rights</summary>

<br>

Everything lives in `%LOCALAPPDATA%\OpenNvramEditor`:

| Path | Contents |
|---|---|
| `settings.json` | SCEWIN location, recent files, pinned settings |
| `backups\` | Backup of the live BIOS from before each apply |
| `extracts\` | Files read from the BIOS, and the exact files that were imported |
| `crash.log` | Written only when something goes wrong |

The app runs without administrator rights. It asks for them when it reads or writes the BIOS.

</details>

## Keyboard and command line

| Key | Action |
|---|---|
| `Ctrl+F` | Search |
| `Ctrl+O` | Open a file |
| `Ctrl+S`, `Ctrl+Shift+S` | Save, save as |
| `Ctrl+D` | Review changes |
| `Ctrl+Z`, `Ctrl+Y` or `Ctrl+Shift+Z` | Undo, redo |

| Command | Action |
|---|---|
| `OpenNvramEditor.exe <file>` | Open a SCEWIN file at start |

## Build from source

Needs the .NET 11 SDK on Windows.

```powershell
.\publish-single-exe.ps1
dotnet run --project tests/NvramEditor.Tests/NvramEditor.Tests.csproj
```

Output: `dist-single\OpenNvramEditor.exe`. The second command runs the tests.

## Credits and license

OpenNVRAM Editor edits the files of AMI SCEWIN. SCEWIN is a separate program. It is not part of this project and is not included.

MIT License. See [LICENSE](LICENSE).

---

More by neonekki: [FlipModel](https://github.com/neonekki/FlipModelSwitcher) · [SwiftRes](https://github.com/neonekki/SwiftRes) · [ResolutionHub](https://github.com/neonekki/ResolutionHub)
