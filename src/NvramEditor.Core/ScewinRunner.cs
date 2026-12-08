using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace NvramEditor.Core;

public sealed record ScewinRunResult(bool Success, int ExitCode, string OutputLog, string? OutputFilePath);

public sealed class AppSettings
{
    public string? ScewinPath { get; set; }
}

public static class ScewinRunner
{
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

    public static void SaveScewinPath(string path)
    {
        Directory.CreateDirectory(AppDataDir);
        var settings = new AppSettings { ScewinPath = path };
        var json = JsonSerializer.Serialize(settings);
        File.WriteAllText(SettingsPath, json, Encoding.UTF8);
    }

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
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
        File.Copy(sourceNvramPath, backupPath, overwrite: true);
        return backupPath;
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
            await File.WriteAllTextAsync(scriptPath, script, Encoding.ASCII);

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
