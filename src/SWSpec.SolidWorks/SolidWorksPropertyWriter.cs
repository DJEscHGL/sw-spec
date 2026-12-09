using System;
using System.Collections.Generic;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Результат пакетной записи свойств «Наименование» и «Обозначение» из имён файлов (FileNameAsProp).
/// </summary>
public sealed record FileNameAsPropBatchResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public IReadOnlyList<string> UpdatedFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> SkippedNoUnderscore { get; init; } = Array.Empty<string>();
    public IReadOnlyList<(string FilePath, string Error)> FailedFiles { get; init; } = Array.Empty<(string, string)>();
}

/// <summary>
/// Быстрый сервис пакетной записи свойств SolidWorks («Наименование» и «Обозначение» по всем конфигурациям)
/// на основе имени файла формата «Обозначение_Наименование».
/// </summary>
public sealed class SolidWorksPropertyWriter
{
    private readonly ISolidWorksConnector _connector;

    public SolidWorksPropertyWriter(ISolidWorksConnector connector)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
    }

    public FileNameAsPropBatchResult ApplyFileNameAsProperties(IEnumerable<string> filePaths)
    {
        ArgumentNullException.ThrowIfNull(filePaths);

        var uniquePaths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in filePaths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            var trimmed = path.Trim();
            if (seen.Add(trimmed))
            {
                uniquePaths.Add(trimmed);
            }
        }

        var updated = new List<string>();
        var skippedNoUnderscore = new List<string>();
        var failed = new List<(string FilePath, string Error)>();
        var toProcess = new List<(string FilePath, FileNamePropertyParseResult Parsed)>();

        foreach (var path in uniquePaths)
        {
            var parsed = FileNamePropertyParser.Parse(path);
            if (parsed == null)
            {
                skippedNoUnderscore.Add(path);
                continue;
            }

            if (!File.Exists(path))
            {
                failed.Add((path, "Файл не найден на диске."));
                continue;
            }

            toProcess.Add((path, parsed));
        }

        if (toProcess.Count == 0)
        {
            return new FileNameAsPropBatchResult
            {
                Success = failed.Count == 0,
                UpdatedFiles = updated,
                SkippedNoUnderscore = skippedNoUnderscore,
                FailedFiles = failed
            };
        }

        if (!_connector.IsConnected && !_connector.TryConnect(out var connectErr))
        {
            return new FileNameAsPropBatchResult
            {
                Success = false,
                ErrorMessage = connectErr ?? "SolidWorks не запущен. Откройте SolidWorks для записи свойств.",
                UpdatedFiles = updated,
                SkippedNoUnderscore = skippedNoUnderscore,
                FailedFiles = failed
            };
        }

        var swApp = _connector.Application!;
        foreach (var (filePath, parsed) in toProcess)
        {
            var wasAlreadyOpen = false;
            IModelDoc2? model = null;
            try
            {
                model = swApp.GetOpenDocumentByName(filePath) as IModelDoc2;
                if (model != null)
                {
                    wasAlreadyOpen = true;
                }
                else
                {
                    var docType = ResolveDocumentType(filePath);
                    if (docType == 0)
                    {
                        failed.Add((filePath, "Неподдерживаемый тип файла (ожидается .SLDPRT или .SLDASM)."));
                        continue;
                    }

                    int errors = 0;
                    int warnings = 0;
                    model = swApp.OpenDoc6(
                        filePath,
                        docType,
                        (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                        string.Empty,
                        ref errors,
                        ref warnings);

                    if (model == null)
                    {
                        failed.Add((filePath, $"Не удалось открыть документ в SolidWorks (код: {errors})."));
                        continue;
                    }
                }

                var ext = model.Extension;
                if (ext == null)
                {
                    failed.Add((filePath, "Не удалось получить ModelDocExtension."));
                    continue;
                }

                // 1. Глобальное свойство «Наименование»
                var globalMgr = ext.get_CustomPropertyManager(string.Empty);
                globalMgr.Add3(
                    "Наименование",
                    (int)swCustomInfoType_e.swCustomInfoText,
                    parsed.BaseName,
                    (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);

                // 2. Свойство «Обозначение» для каждой конфигурации
                if (model.GetConfigurationNames() is object[] confNames && confNames.Length > 0)
                {
                    foreach (var rawConf in confNames)
                    {
                        var confName = rawConf?.ToString();
                        if (string.IsNullOrWhiteSpace(confName)) continue;

                        var fullDesignation = FileNamePropertyParser.FormatDesignationForConfiguration(parsed.BaseDesignation, confName);
                        var confMgr = ext.get_CustomPropertyManager(confName);
                        confMgr.Add3(
                            "Обозначение",
                            (int)swCustomInfoType_e.swCustomInfoText,
                            fullDesignation,
                            (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);
                    }
                }
                else
                {
                    globalMgr.Add3(
                        "Обозначение",
                        (int)swCustomInfoType_e.swCustomInfoText,
                        parsed.BaseDesignation,
                        (int)swCustomPropertyAddOption_e.swCustomPropertyReplaceValue);
                }

                int saveErrors = 0;
                int saveWarnings = 0;
                var saved = model.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref saveErrors, ref saveWarnings);
                if (!saved)
                {
                    failed.Add((filePath, $"Не удалось сохранить документ (код: {saveErrors})."));
                    continue;
                }

                updated.Add(filePath);
            }
            catch (Exception ex)
            {
                failed.Add((filePath, ex.Message));
            }
            finally
            {
                if (!wasAlreadyOpen && model != null)
                {
                    try
                    {
                        swApp.CloseDoc(model.GetTitle());
                    }
                    catch
                    {
                        // Игнорируем ошибку закрытия фонового документа
                    }
                }
            }
        }

        return new FileNameAsPropBatchResult
        {
            Success = failed.Count == 0,
            UpdatedFiles = updated,
            SkippedNoUnderscore = skippedNoUnderscore,
            FailedFiles = failed
        };
    }

    private static int ResolveDocumentType(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".SLDPRT", StringComparison.OrdinalIgnoreCase))
        {
            return (int)swDocumentTypes_e.swDocPART;
        }

        if (string.Equals(ext, ".SLDASM", StringComparison.OrdinalIgnoreCase))
        {
            return (int)swDocumentTypes_e.swDocASSEMBLY;
        }

        return 0;
    }
}
