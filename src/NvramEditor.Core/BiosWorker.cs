using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NvramEditor.Core;

/// <summary>
/// The part that runs elevated. ScewinRunner restarts the app with these arguments:
///   --bios-worker export [scewin] [target] [result.json]
///   --bios-worker apply [scewin] [import file] [its SHA-256] [backup target] [ignore-crc or check-crc] [result.json]
/// </summary>
public static partial class BiosWorker
{
    public const string Flag = "--bios-worker";

    // A result file with missing fields must fail to load: the default BiosApplyStatus is Applied.
    internal static readonly JsonSerializerOptions ResultJson = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    [GeneratedRegex("error|warning|fail", RegexOptions.IgnoreCase)]
    private static partial Regex ProblemRegex();

    /// <summary>Exit code 0 means only that the result file was written. The outcome is in that file.</summary>
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 1;
        if (args.Length == 0 || args[0] != Flag)
            return false;

        try
        {
            switch (args)
            {
                case [_, "export", var scewin, var target, var resultPath]:
                    WriteResult(resultPath, Export(scewin, target, resultPath));
                    exitCode = 0;
                    break;
                case [_, "apply", var scewin, var importPath, var sha256, var backupPath, var crcMode, var resultPath]:
                    WriteResult(resultPath, Apply(scewin, importPath, sha256, backupPath, crcMode == "ignore-crc", resultPath));
                    exitCode = 0;
                    break;
            }
        }
        catch
        {
            // The parent treats a missing result as a failure.
        }
        return true;
    }

    private static void WriteResult<T>(string path, T result)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, result, ResultJson);
    }

    private static ScewinRunResult Export(string scewin, string target, string resultPath)
    {
        // SCEWIN writes to a fresh path, so an old file can never pass as this run's export.
        var freshPath = Path.Combine(Path.GetDirectoryName(resultPath)!, "export.txt");
        var exitCode = -1;
        var log = string.Empty;
        try
        {
            File.Delete(freshPath);
            (exitCode, log) = RunScewin(scewin, "/o", freshPath);
            if (exitCode != 0)
                return new ScewinRunResult(false, exitCode, log, null);
            if (!File.Exists(freshPath))
                return new ScewinRunResult(false, exitCode, Join(log, "SCEWIN reported success but wrote no file."), null);
            if (ScewinParser.ParseFile(freshPath).Questions.Count == 0)
                return new ScewinRunResult(false, exitCode, Join(log, "The exported file contains no BIOS settings."), null);

            File.Move(freshPath, target, overwrite: true);
            return new ScewinRunResult(true, exitCode, log, target);
        }
        catch (Exception ex)
        {
            return new ScewinRunResult(false, exitCode, Join(log, ex.Message), null);
        }
    }

    private static BiosApplyResult Apply(string scewin, string importPath, string sha256, string backupPath, bool ignoreCrc, string resultPath)
    {
        var export = Export(scewin, backupPath, resultPath);
        var log = Join("Backup of the live BIOS:", export.OutputLog);
        if (!export.Success)
            return new BiosApplyResult(BiosApplyStatus.BackupFailed, export.ExitCode, log, null, false);

        var importStarted = false;
        try
        {
            // Held open without write sharing until SCEWIN is done, so the checked bytes are the imported bytes.
            using var importFile = new FileStream(importPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(SHA256.HashData(importFile)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                return new BiosApplyResult(BiosApplyStatus.NotStarted, -1,
                    Join(log, "The file to import changed after it was approved. Nothing was written."), backupPath, false);

            var liveCrc = NormalizeCrc(ScewinParser.ParseFile(backupPath).HiiCrc32);
            var fileCrc = NormalizeCrc(ScewinParser.ParseFile(importPath).HiiCrc32);
            var crcUnknown = liveCrc.Length == 0 && fileCrc.Length == 0;
            if (crcUnknown)
                log = Join(log, "Neither file has a HIICrc32 line, so it could not be checked that the settings belong to this BIOS.");
            else if (liveCrc != fileCrc)
            {
                log = Join(log, $"HIICrc32 differs: this BIOS has '{liveCrc}', the file has '{fileCrc}'.");
                if (!ignoreCrc)
                    return new BiosApplyResult(BiosApplyStatus.CrcMismatch, -1, Join(log, "Nothing was written."), backupPath, false);
            }

            importStarted = true;
            var (exitCode, importLog) = RunScewin(scewin, "/i", importPath);
            return new BiosApplyResult(
                exitCode == 0 ? BiosApplyStatus.Applied : BiosApplyStatus.ImportFailed,
                exitCode,
                Join(log, "Import:", importLog),
                backupPath,
                crcUnknown || ProblemRegex().IsMatch(importLog));
        }
        catch (Exception ex)
        {
            return new BiosApplyResult(importStarted ? BiosApplyStatus.ImportFailed : BiosApplyStatus.NotStarted,
                -1, Join(log, ex.Message), backupPath, false);
        }
    }

    private static (int ExitCode, string Log) RunScewin(string scewin, string mode, string file)
    {
        var psi = new ProcessStartInfo(scewin)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // SCEWIN loads its driver (amifldrv64.sys) from the working directory.
            WorkingDirectory = Path.GetDirectoryName(scewin)!,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(mode);
        psi.ArgumentList.Add("/s");
        psi.ArgumentList.Add(file);

        using var process = Process.Start(psi)!;
        // A "press any key" prompt gets end of input instead of hanging in a hidden window.
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        // No timeout and no kill: an interrupted BIOS write is worse than waiting.
        process.WaitForExit();
        return (process.ExitCode, Join(stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult()));
    }

    private static string NormalizeCrc(string? crc) =>
        string.Concat((crc ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    internal static string Join(params string[] parts) =>
        string.Join(Environment.NewLine, parts.Select(p => p.Trim()).Where(p => p.Length > 0));
}
