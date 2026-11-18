using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Models;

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
    public SwAssemblySnapshot? TryReadActiveAssembly(out string? errorMessage)
    {
        errorMessage = null;

        if (!_connector.IsConnected && !_connector.TryConnect(out errorMessage))
        {
            return null;
        }

        var assemblyModel = _connector.GetActiveAssemblyDocument();
        if (assemblyModel is null)
        {
            errorMessage = "В SolidWorks не открыта активная сборка (.SLDASM).";
            return null;
        }

        try
        {
            return ReadAssembly(assemblyModel, _connector.SolidWorksVersion);
        }
        catch (COMException ex)
        {
            errorMessage = $"Ошибка COM при чтении сборки SolidWorks: {ex.Message}";
            return null;
        }
        catch (Exception ex)
        {
            errorMessage = $"Не удалось считать сборку SolidWorks: {ex.Message}";
            return null;
        }
    }

    /// <summary>
    /// Считывает указанный документ сборки (.SLDASM) в неизменяемый снимок <see cref="SwAssemblySnapshot"/>.
    /// Обходит строго 1-й уровень дерева (<c>GetComponents(true)</c>).
    /// </summary>
    public SwAssemblySnapshot ReadAssembly(IModelDoc2 assemblyModel, string? solidWorksVersion = null)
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

        var components = ReadTopLevelComponents(assemblyDoc);

        return new SwAssemblySnapshot
        {
            FilePath = rootPath,
            ActiveConfiguration = activeConfig,
            Configurations = allConfigs,
            SolidWorksVersion = !string.IsNullOrWhiteSpace(solidWorksVersion)
                ? solidWorksVersion.Trim()
                : _connector.SolidWorksVersion,
            Designation = header.Designation,
            Name = header.Name,
            Format = header.Format,
            Components = components
        };
    }

    private IReadOnlyList<SwComponentSnapshot> ReadTopLevelComponents(IAssemblyDoc assemblyDoc)
    {
        // СТРОГО 1-й (верхний) уровень сборки — TopLevelOnly = true!
        // Вложенные подсборки никогда не раскрываются.
        if (assemblyDoc.GetComponents(true) is not Array rawComponents || rawComponents.Length == 0)
        {
            return Array.Empty<SwComponentSnapshot>();
        }

        var orderedEntries = new List<AggregatedComponentEntry>(rawComponents.Length);
        var entryIndexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var propertyCache = new Dictionary<string, SwTemplateProperties>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawObj in rawComponents)
        {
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
