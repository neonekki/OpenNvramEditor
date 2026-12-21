using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NvramEditor.Core;

public sealed record ScewinRunResult(bool Success, int ExitCode, string OutputLog, string? OutputFilePath);

public enum BiosApplyStatus { Applied, BackupFailed, CrcMismatch, ImportFailed, Cancelled, NotStarted }

public sealed record BiosApplyResult(BiosApplyStatus Status, int ExitCode, string OutputLog, string? BackupPath, bool HasWarnings);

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

    public static string DataDir { get; set; } =
        Environment.GetEnvironmentVariable("OPENNVRAM_DATA_DIR") is { Length: > 0 } dir
            ? Path.GetFullPath(dir)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenNvramEditor");

    private static string SettingsPath => Path.Combine(DataDir, "settings.json");

    public static string BackupsDir => Path.Combine(DataDir, "backups");
    public static string ExtractsDir => Path.Combine(DataDir, "extracts");

    public static string? FindScewinExecutable()
    {
        var saved = LoadSettings().ScewinPath;
        if (Path.IsPathFullyQualified(saved ?? string.Empty) && File.Exists(saved))
            return saved;

        // Never the current directory: SCEWIN runs as admin, and an exe next to an opened file could be planted.
        var baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "SCEWIN_64.exe"),
            Path.Combine(baseDir, "SCEWIN.exe"),
            Path.Combine(baseDir, "scewin", "SCEWIN_64.exe"),
            Path.Combine(baseDir, "scewin", "SCEWIN.exe")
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
            Directory.CreateDirectory(DataDir);
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = SettingsPath + ".tmp";
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, SettingsPath, overwrite: true);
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
            if (!File.Exists(SettingsPath))
                return new AppSettings();

            var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath, Encoding.UTF8))
                ?? throw new JsonException("Settings file is empty.");
            loaded.RecentFiles ??= [];
            loaded.PinnedKeys ??= [];
            return loaded;
        }
        catch (JsonException)
        {
            try { File.Move(SettingsPath, SettingsPath + ".bad", overwrite: true); } catch { }
        }
        catch
        {
            // Unreadable right now, for example locked: use defaults and leave the file alone
        }
        return new AppSettings();
    }

    public static IReadOnlyList<string> ListBackups()
    {
        if (!Directory.Exists(BackupsDir))
            return [];

        return Directory.EnumerateFiles(BackupsDir, "*.txt")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    public static async Task<ScewinRunResult> ExportFromBiosAsync(string scewinExe, string targetPath)
    {
        try
        {
            if (!File.Exists(scewinExe))
                return new ScewinRunResult(false, -1, $"SCEWIN executable not found at: {scewinExe}", null);

            scewinExe = Path.GetFullPath(scewinExe);
            targetPath = Path.GetFullPath(targetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);

            var result = await RunWorkerAsync<ScewinRunResult>("export", scewinExe, targetPath);
            if (result is null)
                return new ScewinRunResult(false, -1, "The elevated helper returned no valid result. The export cannot be trusted.", null);
            return result.Success ? result : result with { OutputLog = AddDriverHint(result.OutputLog, scewinExe) };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == UacDeclined)
        {
            return new ScewinRunResult(false, UacDeclined, UacDeclinedText, null);
        }
        catch (Exception ex)
        {
            return new ScewinRunResult(false, -1, ex.Message, null);
        }
    }

    /// <summary>One elevated run: back up the live BIOS, check that the document belongs to it, then import.</summary>
    public static async Task<BiosApplyResult> ApplyToBiosAsync(string scewinExe, NvramDocument doc, bool ignoreCrcMismatch = false)
    {
        try
        {
            if (!File.Exists(scewinExe))
                return NotStarted($"SCEWIN executable not found at: {scewinExe}");

            var invalid = doc.InvalidQuestions.Select(q => q.SetupQuestion).ToList();
            if (invalid.Count > 0)
                return NotStarted($"These settings have invalid values: {string.Join(", ", invalid)}");

            scewinExe = Path.GetFullPath(scewinExe);
            Directory.CreateDirectory(ExtractsDir);
            Directory.CreateDirectory(BackupsDir);
            var importPath = NewStampedPath(ExtractsDir, "apply");
            var backupPath = NewStampedPath(BackupsDir, "bios_backup");
            ScewinWriter.SaveFile(doc, importPath);
            var sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(importPath)));

            var result = await RunWorkerAsync<BiosApplyResult>("apply", scewinExe, importPath, sha256, backupPath,
                ignoreCrcMismatch ? "ignore-crc" : "check-crc");
            if (result is null)
            {
                return new BiosApplyResult(BiosApplyStatus.ImportFailed, -1,
                    "The elevated helper returned no valid result. It is unknown whether the BIOS was written. Export the BIOS again to check before you restart.",
                    File.Exists(backupPath) ? backupPath : null, false);
            }

            return result.Status is BiosApplyStatus.BackupFailed or BiosApplyStatus.ImportFailed
                ? result with { OutputLog = AddDriverHint(result.OutputLog, scewinExe) }
                : result;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == UacDeclined)
        {
            return new BiosApplyResult(BiosApplyStatus.Cancelled, UacDeclined, UacDeclinedText, null, false);
        }
        catch (Exception ex)
        {
            return NotStarted(ex.Message);
        }

        static BiosApplyResult NotStarted(string log) => new(BiosApplyStatus.NotStarted, -1, log, null, false);
    }

    private const int UacDeclined = 1223;
    private const string UacDeclinedText = "Administrator permission was cancelled (UAC prompt declined).";

    /// <summary>Throws only when the worker did not start. Null when it started but left no valid result.</summary>
    private static async Task<T?> RunWorkerAsync<T>(string command, params string[] args) where T : class
    {
        var workDir = Directory.CreateTempSubdirectory("NvramEditor_").FullName;
        try
        {
            var resultPath = Path.Combine(workDir, "result.json");
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            foreach (var arg in (string[])[BiosWorker.Flag, command, .. args, resultPath])
                psi.ArgumentList.Add(arg);

            using var worker = Process.Start(psi) ?? throw new Win32Exception("The elevated helper did not start.");
            try
            {
                await worker.WaitForExitAsync();
                return worker.ExitCode == 0
                    ? JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(resultPath), BiosWorker.ResultJson)
                    : null;
            }
            catch
            {
                return null;
            }
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch { }
        }
    }

    private static string NewStampedPath(string dir, string prefix)
    {
        var stem = Path.Combine(dir, $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss}");
        var path = stem + ".txt";
        for (var n = 1; File.Exists(path); n++)
            path = $"{stem}_{n}.txt";
        return path;
    }

    private static string AddDriverHint(string log, string scewinExe) => HasAmiDriver(scewinExe)
        ? log
        : BiosWorker.Join(log, $"Hint: amifldrv64.sys was not found next to {Path.GetFileName(scewinExe)}. Make sure the AMI driver file is in the same folder.");
}
