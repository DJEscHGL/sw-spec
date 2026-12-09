using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.SolidWorks;
using SWSpec.UI.Services;

namespace SWSpec.App.Services;

/// <summary>
/// Реализация <see cref="ICadBridgeService"/> для нативного приложения:
/// объединяет быстрый Named Pipe IPC с Add-In, прямой SolidWorks COM API fallback и экспорт PDF.
/// </summary>
public sealed class SolidWorksCadBridgeService : ICadBridgeService
{
    private readonly CadPipeClient _pipeClient = new();
    private readonly SwSpecFileSerializer _serializer = new();

    public CadConnectionStatus CheckStatus()
    {
        var (swOpen, addinActive, _) = _pipeClient.CheckConnectionStatus();
        return new CadConnectionStatus(swOpen, addinActive);
    }

    public CadMetadataResponse? TryGetMetadata(string? preferredPath = null)
    {
        try
        {
            using var connector = new SolidWorksConnector();
            var reader = new SolidWorksAssemblyReader(connector);
            var meta = reader.TryGetMetadataForActiveOrPreferred(preferredPath);
            if (meta == null) return null;

            return new CadMetadataResponse(
                meta.Ok,
                meta.ErrorCode,
                meta.ErrorMessage,
                meta.FilePath,
                meta.ActiveConfiguration,
                meta.SolidWorksVersion,
                meta.Configurations);
        }
        catch (Exception ex)
        {
            return new CadMetadataResponse(false, "COM_ERROR", ex.Message, string.Empty, string.Empty, string.Empty, Array.Empty<string>());
        }
    }

    public Task<CadReadAssemblyResponse> ReadAssemblyAsync(
        string? preferredPath,
        IReadOnlyList<string>? selectedConfigs,
        IProgress<(int Current, int Total, string Name)>? progress)
    {
        return Task.Run(() =>
        {
            using var connector = new SolidWorksConnector();
            var reader = new SolidWorksAssemblyReader(connector);
            var res = reader.TryReadActiveAssemblyForConfigs(preferredPath, selectedConfigs, progress, out var err);
            if (res == null || !res.Ok || res.PrimarySnapshot == null)
            {
                return new CadReadAssemblyResponse(
                    false,
                    res?.ErrorCode ?? "READ_FAILED",
                    !string.IsNullOrWhiteSpace(err) ? err : (res?.ErrorMessage ?? "Не удалось считать сборку из SolidWorks."),
                    null,
                    new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase),
                    Array.Empty<string>());
            }

            return new CadReadAssemblyResponse(
                true,
                string.Empty,
                string.Empty,
                res.PrimarySnapshot,
                res.SnapshotsByConfig,
                res.SelectedConfigurations);
        });
    }

    public CadReadAssemblyResponse LoadTransferFile(string transferFilePath)
    {
        var parsed = _pipeClient.ParseTransferFile(transferFilePath);
        if (parsed == null || !parsed.Ok || parsed.PrimarySnapshot == null)
        {
            return new CadReadAssemblyResponse(
                false,
                parsed?.ErrorCode ?? "INVALID_TRANSFER",
                parsed?.ErrorMessage ?? "Не удалось прочитать файл передачи данных из SolidWorks.",
                null,
                new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase),
                Array.Empty<string>());
        }

        return new CadReadAssemblyResponse(
            true,
            string.Empty,
            string.Empty,
            parsed.PrimarySnapshot,
            parsed.SnapshotsByConfig,
            parsed.SelectedConfigurations);
    }

    public Task<CadBalloonSyncResponse> UpdateDrawingBalloonsAsync(
        SpecificationDocument document,
        string? targetDrawingPath,
        bool fromApp)
    {
        return Task.Run(() =>
        {
            using var connector = new SolidWorksConnector();
            var updater = new SolidWorksDrawingUpdater(connector);
            var res = updater.UpdateBalloonsViaPipeOrCom(document, targetDrawingPath, fromApp, bringToFront: true);

            var missing = res.MissingItems
                .Select(m => new CadBalloonMissingItem(m.Pos, m.Designation, m.Name))
                .ToList();

            return new CadBalloonSyncResponse(
                res.Success,
                res.DrawingFilePath,
                res.TotalBalloonsInspected,
                res.UpdatedCount,
                res.UnchangedCount,
                res.UnmatchedCount,
                res.Message,
                missing);
        });
    }

    public (bool Success, string? ErrorMessage) ExportPdf(
        SpecificationDocument document,
        string outputPdfPath,
        string languageCode)
    {
        var exportScript = ResolveExportPdfScriptPath();
        if (string.IsNullOrWhiteSpace(exportScript) || !File.Exists(exportScript))
        {
            return (false, "Не найден скрипт генерации PDF (tools/export_pdf.py).");
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "swspec_preview_render");
        Directory.CreateDirectory(tempDir);
        var liveJson = Path.Combine(tempDir, "export_live.json");
        var tmpPdf = Path.Combine(tempDir, "export_out.pdf");
        try { if (File.Exists(tmpPdf)) File.Delete(tmpPdf); } catch { }

        try
        {
            _serializer.SaveToFile(document, liveJson, createBackup: false);

            var pyExe = FindPythonExecutable();
            var lang = string.IsNullOrWhiteSpace(languageCode) ? "ru-RU" : languageCode;
            var psi = new ProcessStartInfo
            {
                FileName = pyExe,
                Arguments = $"\"{exportScript}\" --out \"{tmpPdf}\" --lang {lang} --data \"{liveJson}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
            {
                return (false, "Не удалось запустить процесс Python для экспорта PDF.");
            }

            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(30000);

            if (!File.Exists(tmpPdf))
            {
                return (false, string.IsNullOrWhiteSpace(stderr) ? "Генерация PDF не создала выходной файл." : stderr.Trim());
            }

            File.Copy(tmpPdf, outputPdfPath, overwrite: true);
            return (true, null);
        }
        catch (IOException ex)
        {
            return (false, $"Не удалось перезаписать файл PDF (возможно, он открыт в другой программе): {ex.Message}");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public bool ActivateSolidWorksWindow() => _pipeClient.ActivateSolidWorksWindow();

    private static string? ResolveExportPdfScriptPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var cand1 = Path.Combine(dir.FullName, "tools", "export_pdf.py");
            if (File.Exists(cand1)) return cand1;

            var cand2 = Path.Combine(dir.FullName, "export_pdf.py");
            if (File.Exists(cand2)) return cand2;

            dir = dir.Parent;
        }
        return null;
    }

    private static string FindPythonExecutable()
    {
        var candidates = new List<string>();
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        foreach (var ver in new[] { "Python313", "Python312", "Python311", "Python310", "Python39" })
        {
            candidates.Add(Path.Combine(localApp, "Programs", "Python", ver, "python.exe"));
            candidates.Add(Path.Combine(pf, ver, "python.exe"));
            candidates.Add(Path.Combine(@"C:\", ver, "python.exe"));
        }

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        return "python.exe";
    }

    public Task<CadFileNameAsPropResponse> ApplyFileNameAsPropertiesAsync(IReadOnlyList<string> filePaths)
    {
        return Task.Run(() =>
        {
            using var connector = new SolidWorksConnector();
            var writer = new SolidWorksPropertyWriter(connector);
            var res = writer.ApplyFileNameAsProperties(filePaths);
            return new CadFileNameAsPropResponse(
                res.Success,
                res.ErrorMessage,
                res.UpdatedFiles,
                res.SkippedNoUnderscore,
                res.FailedFiles);
        });
    }

    public Task<CadBuyTableResponse> GenerateBuyTableAsync()
    {
        return Task.Run(() =>
        {
            var templatePath = ResolveTemplatePath("buy_table_template.xltx");
            if (templatePath == null)
            {
                return new CadBuyTableResponse(
                    false,
                    "Не найден шаблон templates\\buy_table_template.xltx.",
                    string.Empty,
                    0);
            }

            using var connector = new SolidWorksConnector();
            var collector = new SolidWorksBuyTableCollector(connector);
            var collected = collector.CollectFromActiveAssembly();
            if (!collected.Success)
            {
                return new CadBuyTableResponse(false, collected.ErrorMessage, string.Empty, 0);
            }

            if (collected.Items.Count == 0)
            {
                return new CadBuyTableResponse(
                    false,
                    "В активной сборке не найдены покупные изделия (Стандартные изделия, Материалы, Прочие изделия).",
                    string.Empty,
                    0);
            }

            var outputPath = BuyTableExcelWriter.BuildOutputPath(collected.AssemblyPath);
            BuyTableExcelWriter.WriteFromTemplate(templatePath, outputPath, collected.AssemblyTitle, collected.Items);

            return new CadBuyTableResponse(true, string.Empty, outputPath, collected.Items.Count);
        });
    }

    private static string? ResolveTemplatePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "templates", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        return null;
    }
}
