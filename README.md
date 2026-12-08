# OpenNVRAM Editor

A free, open-source, lightweight native Windows WPF editor for AMI **SCEWIN** (`SCEWIN_64.exe`) BIOS NVRAM configuration files.

## Features
- **Direct BIOS Integration**:
  - **Read from BIOS**: Extracts your live BIOS settings directly into the editor (automatically requests Administrator permission via UAC).
  - **Apply to BIOS**: Saves an automatic backup copy first, then writes your edited settings back to the BIOS.
  - Auto-detects `SCEWIN_64.exe` / `SCEWIN.exe` placed next to `OpenNvramEditor.exe` (or inside a `scewin\` subfolder), or lets you browse for it once via the status bar.
- **Lossless Round-Trip Editing**: Preserves original headers (`HIICrc32`, comments), line endings (`CRLF`/`LF`), tabs, `Token`, `Offset`, `Width`, and inline comments (`// Do NOT change this line`, `// Move "*" to the desired Option`) byte-for-byte on untouched lines.
- **Fast Filtering & Search**: Filter by `Modified`, `Options`, `Values`, or `Duplicate Names` (distinguished by `Token` and `Offset`), and search across setting names, `Token`, `Offset`, `Description`, and option labels (`Ctrl+F`).
- **Live Raw Block Preview**: Inspect and copy the exact SCEWIN block that will be written before saving or applying.
- **Modern Pure-Black UI**: Custom flush titlebar, `#000000` translucent surfaces with Windows DWM Acrylic blur, and smooth animations.

## Usage
1. Place `SCEWIN_64.exe` (and `amifldrv64.sys`) next to `OpenNvramEditor.exe` or in a `scewin\` subfolder — or click the status bar button in the bottom-right to locate it.
2. Click **Read from BIOS** (or **Open File** / drag-and-drop an existing `nvram.txt`).
3. Edit the desired settings.
4. Click **Apply to BIOS** (or **Save File** to export `nvram.txt` without flashing immediately).

## Building from Source
Requires the .NET SDK on Windows:
```powershell
dotnet run --project tests/NvramEditor.Tests/NvramEditor.Tests.csproj
.\publish-single-exe.ps1
```

## License
MIT — see [LICENSE](LICENSE).
