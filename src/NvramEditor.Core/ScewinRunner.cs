using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace NvramEditor.Core;

public sealed record ScewinRunResult(bool Success, int ExitCode, string OutputLog, string? OutputFilePath);

public sealed class AppSettings
{
    public string? ScewinPath { get; set; }
    public List<string> RecentFiles { get; set; } = [];
    public List<string> PinnedKeys { get; set; } = [];
}

public static class ScewinRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenNvramEditor");

    private static string SettingsPath => Path.Combine(AppDataDir, "settings.json");

    public static string BackupsDir => Path.Combine(AppDataDir, "backups");
    public static string ExtractsDir => Path.Combine(AppDataDir, "extracts");

    public static string? FindScewinExecutable()
    {
        var saved = LoadSettings().ScewinPath;
        if (!string.IsNullOrWhiteSpace(saved) && File.Exists(saved))
            return saved;

        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "SCEWIN_64.exe"),
            Path.Combine(baseDir, "SCEWIN.exe"),
            Path.Combine(baseDir, "scewin", "SCEWIN_64.exe"),
            Path.Combine(baseDir, "scewin", "SCEWIN.exe"),
            Path.Combine(Environment.CurrentDirectory, "SCEWIN_64.exe"),
            Path.Combine(Environment.CurrentDirectory, "SCEWIN.exe")
        ];

        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool HasAmiDriver(string? scewinExePath)
    {
        if (string.IsNullOrWhiteSpace(scewinExePath) || !File.Exists(scewinExePath))
            return false;

        var dir = Path.GetDirectoryName(scewinExePath);
        if (string.IsNullOrWhiteSpace(dir))
            return false;

        return File.Exists(Path.Combine(dir, "amifldrv64.sys"))
            || File.Exists(Path.Combine(dir, "amifldrv32.sys"));
    }

    public static void SaveScewinPath(string path)
    {
        var settings = LoadSettings();
        settings.ScewinPath = path;
        SaveSettings(settings);
    }

    public static void AddRecentFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        var settings = LoadSettings();
        settings.RecentFiles.RemoveAll(f => string.Equals(f, filePath, StringComparison.OrdinalIgnoreCase));
        settings.RecentFiles.Insert(0, filePath);
        if (settings.RecentFiles.Count > 10)
            settings.RecentFiles.RemoveRange(10, settings.RecentFiles.Count - 10);
        SaveSettings(settings);
    }

    public static void SavePinnedKeys(IEnumerable<string> pinnedKeys)
    {
        var settings = LoadSettings();
        settings.PinnedKeys = pinnedKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SaveSettings(settings);
    }

    public static void SaveSettings(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json, Encoding.UTF8);
        }
        catch
        {
            // Ignore settings write errors so editor operations aren't blocked
        }
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    loaded.RecentFiles ??= [];
                    loaded.PinnedKeys ??= [];
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore malformed settings file and return defaults
        }
        return new AppSettings();
    }

    public static string CreateBackup(string sourceNvramPath)
    {
        Directory.CreateDirectory(BackupsDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var backupPath = Path.Combine(BackupsDir, $"nvram_backup_{stamp}.txt");
        var suffix = 1;
        while (File.Exists(backupPath))
        {
            backupPath = Path.Combine(BackupsDir, $"nvram_backup_{stamp}_{suffix++}.txt");
        }
        File.Copy(sourceNvramPath, backupPath, overwrite: false);
        return backupPath;
    }

    public static IReadOnlyList<string> ListBackups()
    {
        if (!Directory.Exists(BackupsDir))
            return [];

        return Directory.EnumerateFiles(BackupsDir, "*.txt")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    public static Task<ScewinRunResult> ExportFromBiosAsync(string scewinExePath, string targetNvramPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetNvramPath)!);
        var args = $"/o /s \"{targetNvramPath}\"";
        return RunElevatedAsync(scewinExePath, args, targetNvramPath);
    }

    public static Task<ScewinRunResult> ImportToBiosAsync(string scewinExePath, string nvramPath)
    {
        var args = $"/i /s \"{nvramPath}\"";
        return RunElevatedAsync(scewinExePath, args, nvramPath);
    }

    public static string BuildWrapperScript(string scewinExePath, string scewinArgs, string logPath)
    {
        var scewinDir = Path.GetDirectoryName(scewinExePath) ?? Environment.CurrentDirectory;
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("chcp 65001 >nul");
        sb.AppendLine($"cd /d \"{scewinDir}\"");
        sb.AppendLine($"\"{scewinExePath}\" {scewinArgs} > \"{logPath}\" 2>&1");
        sb.AppendLine("exit /b %errorlevel%");
        return sb.ToString();
    }

    private static async Task<ScewinRunResult> RunElevatedAsync(string scewinExePath, string scewinArgs, string targetFile)
    {
        if (!File.Exists(scewinExePath))
        {
            return new ScewinRunResult(false, -1, $"SCEWIN executable not found at: {scewinExePath}", null);
        }

        var workDir = Path.Combine(Path.GetTempPath(), $"NvramEditor_{Guid.NewGuid():N}");
        Directory.CreateDirectory(workDir);
        var scriptPath = Path.Combine(workDir, "run_scewin.cmd");
        var logPath = Path.Combine(workDir, "scewin.log");

        try
        {
            var script = BuildWrapperScript(scewinExePath, scewinArgs, logPath);
            await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new ScewinRunResult(false, -1, "Failed to launch SCEWIN process.", null);
            }

            await proc.WaitForExitAsync();

            var logText = File.Exists(logPath)
                ? await File.ReadAllTextAsync(logPath, Encoding.UTF8)
                : string.Empty;

            var ok = proc.ExitCode == 0;
            if (!ok && !HasAmiDriver(scewinExePath))
            {
                logText = $"{logText.Trim()}\n\nHint: amifldrv64.sys was not found next to {Path.GetFileName(scewinExePath)}. Make sure the AMI driver file is in the same folder.".Trim();
            }

            return new ScewinRunResult(ok, proc.ExitCode, logText.Trim(), targetFile);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ScewinRunResult(false, 1223, "Administrator permission was cancelled (UAC prompt declined).", null);
        }
        catch (Exception ex)
        {
            return new ScewinRunResult(false, -1, ex.Message, null);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch { }
        }
    }
}
