# OpenNVRAM Editor

A free, open-source, lightweight native Windows WPF editor for AMI **SCEWIN** (`SCEWIN_64.exe`) BIOS NVRAM configuration files.

## Features
- **Read from BIOS**: exports your live settings with SCEWIN and opens them. Windows asks for administrator permission once.
- **Apply to BIOS**: shows every change first. It then backs up the live BIOS, checks that the file belongs to this BIOS (`HIICrc32`), and imports. If the backup or the check fails, nothing is written. Your own file is never changed by an apply.
- **Backups**: open an earlier backup from the sidebar, review it, and apply it to go back.
- **Lossless editing**: untouched lines keep their exact bytes, including mixed line endings, tabs, comments and legacy encodings.
- **Validation**: values that are too large for their width or not a number are marked, and block an apply.
- **Search and filters**: All, Modified, Non-default, Pinned, Options, Values and Duplicate names. Search covers names, tokens, offsets, descriptions and option labels.
- **Undo and redo** that survive a save, a review window for all changes, and comparison with another file.
- **Light, dark and OLED look**: follows Windows. A black taskbar gives the OLED look.
- **Tweak profiles** (`.json`): export your changes and apply them to another dump. Entries that do not match clearly are skipped and listed.

## Warning
A wrong BIOS setting can stop a PC from starting. Know how to clear CMOS or reflash your board before you apply changes.

## Download
Get `OpenNvramEditor.exe` from the [latest release](https://github.com/neonekki/OpenNvramEditor/releases/latest). It is one file, there is no installer.

**Needs:** Windows x64, the [.NET 11 Desktop Runtime (x64)](https://aka.ms/dotnet/11.0/windowsdesktop-runtime-win-x64.exe) and SCEWIN (see Usage).

## Usage
1. Put `SCEWIN_64.exe` and `amifldrv64.sys` next to `OpenNvramEditor.exe` or in a `scewin\` subfolder, or locate the exe in the app. SCEWIN is not included.
2. Click **Read from BIOS**, or open or drop an existing `nvram.txt`.
3. Edit the settings and check them with **Review changes** (`Ctrl+D`).
4. Click **Apply to BIOS**, then restart the PC. **Save** only writes the file.

Settings, backups and logs are in `%LOCALAPPDATA%\OpenNvramEditor`.

## Building from Source
Requires the .NET 11 SDK on Windows:
```powershell
.\publish-single-exe.ps1
dotnet run --project tests/NvramEditor.Tests/NvramEditor.Tests.csproj
```

## License
MIT — see [LICENSE](LICENSE).
