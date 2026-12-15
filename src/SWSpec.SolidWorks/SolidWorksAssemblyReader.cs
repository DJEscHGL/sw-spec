using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Models;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Читатель активной сборки SolidWorks (.SLDASM) строго 1-го (верхнего) уровня вложенности.
/// Не раскрывает вложенные подсборки, пропускает конверты (<c>Envelope</c>), погашенные (<c>Suppressed</c>)
/// и исключенные из спецификации (<c>ExcludeFromBOM</c>) компоненты.
/// Возвращает неклассифицированные компоненты (с пустым <c>Раздел</c>) в снимке, чтобы ядро и UI
/// могли отобразить их красным индикатором в дереве документа.
/// Работает строго в режиме чтения (Read-Only) относительно файлов моделей SolidWorks.
/// </summary>
public sealed class SolidWorksAssemblyReader
{
    private readonly ISolidWorksConnector _connector;
    private readonly SwTemplatePropertyReader _propertyReader;

    public SolidWorksAssemblyReader(
        ISolidWorksConnector connector,
        SwTemplatePropertyReader? propertyReader = null)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _propertyReader = propertyReader ?? new SwTemplatePropertyReader();
    }

    /// <summary>
    /// Подключается к запущенному экземпляру SolidWorks (при необходимости) и считывает
    /// активную сборку (.SLDASM). Возвращает <c>null</c> и текст причины, если SW не запущен
    /// или активный документ не является сборкой.
    /// </summary>
    public CadMetadataResult? TryGetMetadataForActiveOrPreferred(string? preferredPath = null)
    {
        var pipeClient = new CadPipeClient();
        var pipeMeta = pipeClient.TryGetMetadata(preferredPath, 1500);
        if (pipeMeta != null)
        {
            return pipeMeta;
        }

        if (!_connector.IsConnected && !_connector.TryConnect(out _))
        {
            return null;
        }

        var assemblyModel = ResolveAssemblyDocument(preferredPath);
        if (assemblyModel == null)
        {
            return new CadMetadataResult
            {
                Ok = false,
                ErrorCode = "NO_ACTIVE_ASSEMBLY",
                ErrorMessage = "В SolidWorks не открыта активная сборка (.SLDASM).",
                SolidWorksVersion = _connector.SolidWorksVersion
            };
        }

        var activeConfig = GetActiveConfigurationName(assemblyModel);
        var allConfigs = GetAllConfigurationNames(assemblyModel, activeConfig);
        return new CadMetadataResult
        {
            Ok = true,
            FilePath = SafeGetPathName(assemblyModel),
            ActiveConfiguration = activeConfig,
            SolidWorksVersion = _connector.SolidWorksVersion,
            Configurations = allConfigs
        };
    }

    public SwAssemblySnapshot? TryReadActiveAssembly(out string? errorMessage)
    {
        return TryReadActiveAssembly(preferredPath: null, progress: null, out errorMessage);
    }

    /// <summary>
    /// Подключается к запущенному экземпляру SolidWorks (при необходимости) и считывает
    /// активную сборку (.SLDASM) с отчётом о прогрессе.
    /// </summary>
    public SwAssemblySnapshot? TryReadActiveAssembly(
        string? preferredPath,
        IProgress<(int Current, int Total, string Name)>? progress,
        out string? errorMessage)
    {
        errorMessage = null;

        if (!_connector.IsConnected && !_connector.TryConnect(out errorMessage))
        {
            return null;
        }

        var assemblyModel = ResolveAssemblyDocument(preferredPath);
        if (assemblyModel is null)
        {
            errorMessage = "В SolidWorks не открыта активная сборка (.SLDASM).";
            return null;
        }

        try
        {
            return ReadAssembly(assemblyModel, _connector.SolidWorksVersion, progress);
        }
        catch (COMException ex)
        {
            DiagnosticLog.Error("SolidWorksAssemblyReader", $"Ошибка COM при чтении сборки '{preferredPath ?? "<active>"}'.", ex);
            errorMessage = $"Ошибка COM при чтении сборки SolidWorks: {ex.Message}";
            return null;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SolidWorksAssemblyReader", $"Не удалось считать сборку '{preferredPath ?? "<active>"}'.", ex);
            errorMessage = $"Не удалось считать сборку SolidWorks: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// Считывает сборку для указанных конфигураций: сначала через быстрый Named Pipe Add-In,
    /// при недоступности — через прямой COM API с прогрессом.
    /// </summary>
    public CadSnapshotResult? TryReadActiveAssemblyForConfigs(
        string? preferredPath,
        IReadOnlyList<string>? selectedConfigs,
        IProgress<(int Current, int Total, string Name)>? progress,
        out string? errorMessage)
    {
        errorMessage = null;

        var pipeClient = new CadPipeClient();
        var pipeResult = pipeClient.TryGetSnapshot(preferredPath, selectedConfigs);
        if (pipeResult != null)
        {
            if (pipeResult.Ok && pipeResult.PrimarySnapshot != null)
            {
                return pipeResult;
            }
            if (!string.IsNullOrWhiteSpace(pipeResult.ErrorMessage))
            {
                errorMessage = pipeResult.ErrorMessage;
                if (string.Equals(pipeResult.ErrorCode, "NO_ACTIVE_ASSEMBLY", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }
            }
        }

        if (!_connector.IsConnected && !_connector.TryConnect(out errorMessage))
        {
            return null;
        }

        var assemblyModel = ResolveAssemblyDocument(preferredPath);
        if (assemblyModel is null)
        {
            errorMessage = "В SolidWorks не открыта активная сборка (.SLDASM).";
            return null;
        }

        try
        {
            var primary = ReadAssembly(assemblyModel, _connector.SolidWorksVersion, progress);
            var targetList = (selectedConfigs != null && selectedConfigs.Count > 0)
                ? selectedConfigs
                : new[] { primary.ActiveConfiguration };

            var byConfig = new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(primary.ActiveConfiguration))
            {
                byConfig[primary.ActiveConfiguration] = primary;
            }

            foreach (var cfg in targetList)
            {
                var trimmed = (cfg ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(trimmed) || byConfig.ContainsKey(trimmed)) continue;

                var components = ReadConfigurationComponentsViaCom((IAssemblyDoc)assemblyModel, trimmed, progress);
                var header = _propertyReader.ReadRootAssemblyHeader(assemblyModel, trimmed);
                var (cfgDesig, cfgName) = FileNamePropertyParser.ResolveRootAssemblyIdentity(header.Designation, header.Name, primary.FilePath);
                var format = !string.IsNullOrWhiteSpace(header.Format) ? header.Format : primary.Format;

                byConfig[trimmed] = new SwAssemblySnapshot
                {
                    FilePath = primary.FilePath,
                    ActiveConfiguration = trimmed,
                    Configurations = primary.Configurations,
                    SolidWorksVersion = primary.SolidWorksVersion,
                    Designation = !string.IsNullOrWhiteSpace(cfgDesig) ? cfgDesig : primary.Designation,
                    Name = !string.IsNullOrWhiteSpace(cfgName) ? cfgName : primary.Name,
                    Format = format,
                    Components = components
                };
            }

            var resolvedPrimary = targetList.Count > 0 && byConfig.TryGetValue(targetList[0], out var firstSnap)
                ? firstSnap
                : primary;

            return new CadSnapshotResult
            {
                Ok = true,
                PrimarySnapshot = resolvedPrimary,
                SnapshotsByConfig = byConfig,
                SelectedConfigurations = targetList
            };
        }
        catch (COMException ex)
        {
            DiagnosticLog.Error("SolidWorksAssemblyReader", $"Ошибка COM при чтении сборки '{preferredPath ?? "<active>"}'.", ex);
            errorMessage = $"Ошибка COM при чтении сборки SolidWorks: {ex.Message}";
            return null;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SolidWorksAssemblyReader", $"Не удалось считать сборку '{preferredPath ?? "<active>"}'.", ex);
            errorMessage = $"Не удалось считать сборку SolidWorks: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// Считывает указанный документ сборки (.SLDASM) в неизменяемый снимок <see cref="SwAssemblySnapshot"/>.
    /// Обходит строго 1-й уровень дерева (<c>GetComponents(true)</c>).
    /// </summary>
    public SwAssemblySnapshot ReadAssembly(
        IModelDoc2 assemblyModel,
        string? solidWorksVersion = null,
        IProgress<(int Current, int Total, string Name)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(assemblyModel);

        if (assemblyModel.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            throw new InvalidOperationException("Переданный документ SolidWorks не является сборкой (.SLDASM).");
        }

        var assemblyDoc = (IAssemblyDoc)assemblyModel;
        var rootPath = SafeGetPathName(assemblyModel);
        var activeConfig = GetActiveConfigurationName(assemblyModel);
        var allConfigs = GetAllConfigurationNames(assemblyModel, activeConfig);
        var header = _propertyReader.ReadRootAssemblyHeader(assemblyModel, activeConfig);
        var docTitle = string.Empty;
        try { docTitle = assemblyModel.GetTitle() ?? string.Empty; } catch { }
        var (resolvedDesig, resolvedName) = FileNamePropertyParser.ResolveRootAssemblyIdentity(
            header.Designation,
            header.Name,
            !string.IsNullOrWhiteSpace(rootPath) ? rootPath : docTitle);
        var effectiveFormat = !string.IsNullOrWhiteSpace(header.Format)
            ? header.Format
            : ResolveDrawingFormatForAssembly(rootPath);

        var components = ReadTopLevelComponents(assemblyDoc, progress);

        return new SwAssemblySnapshot
        {
            FilePath = rootPath,
            ActiveConfiguration = activeConfig,
            Configurations = allConfigs,
            SolidWorksVersion = !string.IsNullOrWhiteSpace(solidWorksVersion)
                ? solidWorksVersion.Trim()
                : _connector.SolidWorksVersion,
            Designation = resolvedDesig,
            Name = resolvedName,
            Format = effectiveFormat,
            Components = components
        };
    }

    private IModelDoc2? ResolveAssemblyDocument(string? preferredPath)
    {
        if (!string.IsNullOrWhiteSpace(preferredPath) && _connector.Application != null)
        {
            try
            {
                if (_connector.Application.GetOpenDocumentByName(preferredPath) is IModelDoc2 byName &&
                    byName.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
                {
                    return byName;
                }
            }
            catch { }
        }

        return _connector.GetActiveAssemblyDocument();
    }

    private IReadOnlyList<SwComponentSnapshot> ReadConfigurationComponentsViaCom(
        IAssemblyDoc assemblyDoc,
        string targetConfig,
        IProgress<(int Current, int Total, string Name)>? progress)
    {
        try
        {
            var model = (IModelDoc2)assemblyDoc;
            if (model.GetConfigurationByName(targetConfig) is IConfiguration cfg &&
                cfg.GetRootComponent3(true) is IComponent2 rootComp &&
                rootComp.GetChildren() is Array children &&
                children.Length > 0)
            {
                return AggregateRawComponents(children, progress);
            }
        }
        catch { }

        return ReadTopLevelComponents(assemblyDoc, progress);
    }

    private string ResolveDrawingFormatForAssembly(string assemblyPath)
    {
        var app = _connector.Application;
        if (app == null || string.IsNullOrWhiteSpace(assemblyPath))
        {
            return string.Empty;
        }

        try
        {
            var siblingDrw = Path.ChangeExtension(assemblyPath, ".SLDDRW");
            IModelDoc2? drwModel = null;
            if (!string.IsNullOrWhiteSpace(siblingDrw))
            {
                try { drwModel = app.GetOpenDocumentByName(siblingDrw) as IModelDoc2; } catch { }
            }

            if (drwModel == null || drwModel.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
            {
                if (app.GetDocuments() is Array docs)
                {
                    foreach (var d in docs)
                    {
                        if (d is IModelDoc2 candidate &&
                            candidate.GetType() == (int)swDocumentTypes_e.swDocDRAWING &&
                            string.Equals(Path.GetFileNameWithoutExtension(SafeGetPathName(candidate)),
                                Path.GetFileNameWithoutExtension(assemblyPath),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            drwModel = candidate;
                            break;
                        }
                    }
                }
            }

            if (drwModel is IDrawingDoc drwDoc && drwDoc.GetCurrentSheet() is ISheet sheet &&
                sheet.GetProperties2() is double[] props && props.Length >= 7)
            {
                return MapPaperSizeToGostFormat((int)props[0], props[5], props[6]);
            }
        }
        catch { }

        return string.Empty;
    }

    private static string MapPaperSizeToGostFormat(int paperSize, double widthMeters, double heightMeters)
    {
        switch (paperSize)
        {
            case (int)swDwgPaperSizes_e.swDwgPaperA4size:
            case (int)swDwgPaperSizes_e.swDwgPaperA4sizeVertical:
                return "A4";
            case (int)swDwgPaperSizes_e.swDwgPaperA3size:
                return "A3";
            case (int)swDwgPaperSizes_e.swDwgPaperA2size:
                return "A2";
            case (int)swDwgPaperSizes_e.swDwgPaperA1size:
                return "A1";
            case (int)swDwgPaperSizes_e.swDwgPaperA0size:
                return "A0";
        }

        var wMm = Math.Round(widthMeters * 1000.0);
        var hMm = Math.Round(heightMeters * 1000.0);
        var maxSide = Math.Max(wMm, hMm);
        var minSide = Math.Min(wMm, hMm);
        if (maxSide is >= 290 and <= 305 && minSide is >= 205 and <= 215) return "A4";
        if (maxSide is >= 415 and <= 425 && minSide is >= 290 and <= 305) return "A3";
        if (maxSide is >= 590 and <= 600 && minSide is >= 415 and <= 425) return "A2";
        if (maxSide is >= 835 and <= 848 && minSide is >= 590 and <= 600) return "A1";
        if (maxSide is >= 1180 and <= 1196 && minSide is >= 835 and <= 848) return "A0";
        return string.Empty;
    }

    private IReadOnlyList<SwComponentSnapshot> ReadTopLevelComponents(
        IAssemblyDoc assemblyDoc,
        IProgress<(int Current, int Total, string Name)>? progress = null)
    {
        // СТРОГО 1-й (верхний) уровень сборки — TopLevelOnly = true!
        // Вложенные подсборки никогда не раскрываются.
        if (assemblyDoc.GetComponents(true) is not Array rawComponents || rawComponents.Length == 0)
        {
            return Array.Empty<SwComponentSnapshot>();
        }

        return AggregateRawComponents(rawComponents, progress);
    }

    private IReadOnlyList<SwComponentSnapshot> AggregateRawComponents(
        Array rawComponents,
        IProgress<(int Current, int Total, string Name)>? progress)
    {
        var orderedEntries = new List<AggregatedComponentEntry>(rawComponents.Length);
        var entryIndexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var propertyCache = new Dictionary<string, SwTemplateProperties>(StringComparer.OrdinalIgnoreCase);
        int total = rawComponents.Length;
        int idx = 0;

        foreach (var rawObj in rawComponents)
        {
            idx++;
            if (rawObj is not IComponent2 comp)
            {
                continue;
            }

            // 1. Пропускаем конверты (Envelope).
            if (SafeIsEnvelope(comp))
            {
                continue;
            }

            // 2. Пропускаем погашенные (Suppressed) компоненты.
            if (SafeIsSuppressed(comp))
            {
                continue;
            }

            // 3. Пропускаем компоненты с флагом Exclude from BOM.
            if (SafeIsExcludedFromBom(comp))
            {
                continue;
            }

            var compModel = SafeGetModelDoc(comp);
            var filePath = ResolveComponentFilePath(comp, compModel);
            var configName = ResolveComponentConfiguration(comp, compModel);
            var fileNameWithoutExt = ResolveFileNameWithoutExtension(filePath, comp, compModel);

            if (progress != null && (idx == 1 || idx == total || idx % 5 == 0))
            {
                progress.Report((idx, total, fileNameWithoutExt));
            }

            var cacheKey = BuildAggregationKey(filePath, fileNameWithoutExt, configName);

            if (entryIndexByKey.TryGetValue(cacheKey, out var existingIndex))
            {
                orderedEntries[existingIndex].Quantity++;
                continue;
            }

            if (!propertyCache.TryGetValue(cacheKey, out var props))
            {
                props = _propertyReader.ReadComponentProperties(compModel, configName, filePath);
                propertyCache[cacheKey] = props;
            }

            entryIndexByKey[cacheKey] = orderedEntries.Count;
            orderedEntries.Add(new AggregatedComponentEntry
            {
                FilePath = filePath,
                FileNameWithoutExt = fileNameWithoutExt,
                Configuration = configName,
                Properties = props,
                Quantity = 1
            });
        }

        var snapshots = new List<SwComponentSnapshot>(orderedEntries.Count);
        foreach (var entry in orderedEntries)
        {
            snapshots.Add(new SwComponentSnapshot
            {
                FilePath = entry.FilePath,
                FileNameWithoutExt = entry.FileNameWithoutExt,
                Configuration = entry.Configuration,
                Format = entry.Properties.Format,
                Designation = entry.Properties.Designation,
                Name = entry.Properties.Name,
                Note = entry.Properties.Note,
                SectionRaw = entry.Properties.SectionRaw,
                Quantity = entry.Quantity,
                IsEnvelope = false,
                IsSuppressed = false,
                IsExcludedFromBom = false,
                IsToolbox = entry.Properties.IsToolbox,
                FileNameAsProductName = entry.Properties.FileNameAsProductName
            });
        }

        return snapshots;
    }

    private static string GetActiveConfigurationName(IModelDoc2 modelDoc)
    {
        try
        {
            var cfgManager = modelDoc.ConfigurationManager;
            var activeName = cfgManager?.ActiveConfiguration?.Name;
            if (!string.IsNullOrWhiteSpace(activeName))
            {
                return activeName.Trim();
            }
        }
        catch (COMException)
        {
            // Fallback на GetActiveConfiguration ниже.
        }

        try
        {
            if (modelDoc.GetActiveConfiguration() is IConfiguration activeCfg &&
                !string.IsNullOrWhiteSpace(activeCfg.Name))
            {
                return activeCfg.Name.Trim();
            }
        }
        catch (COMException)
        {
            // Конфигурация недоступна.
        }

        return string.Empty;
    }

    private static IReadOnlyList<string> GetAllConfigurationNames(IModelDoc2 modelDoc, string activeConfiguration)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (modelDoc.GetConfigurationNames() is Array rawNames)
            {
                foreach (var item in rawNames)
                {
                    if (item is string name && !string.IsNullOrWhiteSpace(name))
                    {
                        var trimmed = name.Trim();
                        if (seen.Add(trimmed))
                        {
                            result.Add(trimmed);
                        }
                    }
                }
            }
        }
        catch (COMException)
        {
            // Если не удалось получить полный список конфигураций, добавим активную ниже.
        }

        if (result.Count == 0 && !string.IsNullOrWhiteSpace(activeConfiguration))
        {
            result.Add(activeConfiguration);
        }

        return result;
    }

    private static bool SafeIsEnvelope(IComponent2 comp)
    {
        try
        {
            return comp.IsEnvelope();
        }
        catch
        {
            return false;
        }
    }

    private static bool SafeIsSuppressed(IComponent2 comp)
    {
        try
        {
            return comp.GetSuppression2() == (int)swComponentSuppressionState_e.swComponentSuppressed;
        }
        catch
        {
            return false;
        }
    }

    private static bool SafeIsExcludedFromBom(IComponent2 comp)
    {
        try
        {
            return comp.ExcludeFromBOM;
        }
        catch
        {
            return false;
        }
    }

    private static IModelDoc2? SafeGetModelDoc(IComponent2 comp)
    {
        try
        {
            return comp.GetModelDoc2() as IModelDoc2;
        }
        catch
        {
            return null;
        }
    }

    private static string SafeGetPathName(IModelDoc2 modelDoc)
    {
        try
        {
            return (modelDoc.GetPathName() ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ResolveComponentFilePath(IComponent2 comp, IModelDoc2? compModel)
    {
        try
        {
            var path = comp.GetPathName();
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path.Trim();
            }
        }
        catch
        {
            // Fallback на путь открытой модели компонента.
        }

        return compModel is not null ? SafeGetPathName(compModel) : string.Empty;
    }

    private static string ResolveComponentConfiguration(IComponent2 comp, IModelDoc2? compModel)
    {
        try
        {
            var cfg = comp.ReferencedConfiguration;
            if (!string.IsNullOrWhiteSpace(cfg))
            {
                return cfg.Trim();
            }
        }
        catch
        {
            // Fallback на активную конфигурацию модели.
        }

        return compModel is not null ? GetActiveConfigurationName(compModel) : string.Empty;
    }

    private static string ResolveFileNameWithoutExtension(string filePath, IComponent2 comp, IModelDoc2? compModel)
    {
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            try
            {
                var nameFromPath = Path.GetFileNameWithoutExtension(filePath);
                if (!string.IsNullOrWhiteSpace(nameFromPath))
                {
                    return nameFromPath.Trim();
                }
            }
            catch
            {
                // Некорректные символы пути для виртуальных компонентов.
            }
        }

        if (compModel is not null)
        {
            try
            {
                var title = compModel.GetTitle();
                if (!string.IsNullOrWhiteSpace(title))
                {
                    return Path.GetFileNameWithoutExtension(title.Trim());
                }
            }
            catch
            {
                // Fallback на Name2 ниже.
            }
        }

        try
        {
            var compName = comp.Name2 ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(compName))
            {
                var trimmed = compName.Trim();
                var lastDash = trimmed.LastIndexOf('-');
                if (lastDash > 0 && int.TryParse(trimmed[(lastDash + 1)..], out _))
                {
                    return trimmed[..lastDash];
                }

                return trimmed;
            }
        }
        catch
        {
            // Безопасный fallback.
        }

        return string.Empty;
    }

    private static string BuildAggregationKey(string filePath, string fileNameWithoutExt, string configuration)
    {
        var identity = !string.IsNullOrWhiteSpace(filePath)
            ? filePath.Trim()
            : fileNameWithoutExt.Trim();
        return $"{identity}||{configuration.Trim()}";
    }

    private sealed class AggregatedComponentEntry
    {
        public string FilePath { get; init; } = string.Empty;
        public string FileNameWithoutExt { get; init; } = string.Empty;
        public string Configuration { get; init; } = string.Empty;
        public SwTemplateProperties Properties { get; init; } = new();
        public int Quantity { get; set; } = 1;
    }
}
