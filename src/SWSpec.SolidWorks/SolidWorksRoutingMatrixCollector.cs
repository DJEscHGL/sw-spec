using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Services;
using static SWSpec.SolidWorks.SolidWorksComponentHelper;

namespace SWSpec.SolidWorks;

/// <summary>
/// Результат сбора производственной таблицы («Шахматка») по активной сборке SolidWorks.
/// </summary>
public sealed record RoutingMatrixCollectResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string AssemblyPath { get; init; } = string.Empty;
    public IReadOnlyList<RoutingMatrixRow> Rows { get; init; } = Array.Empty<RoutingMatrixRow>();
}

/// <summary>
/// Рекурсивный сборщик производственной таблицы («Шахматка») из активной сборки SolidWorks
/// с кэшированием COM-свойств на уровне пары (файл, конфигурация).
/// </summary>
public sealed class SolidWorksRoutingMatrixCollector
{
    private readonly ISolidWorksConnector _connector;

    public SolidWorksRoutingMatrixCollector(ISolidWorksConnector connector)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
    }

    public RoutingMatrixCollectResult CollectFromActiveAssembly()
    {
        if (!_connector.IsConnected && !_connector.TryConnect(out var connectErr))
        {
            return new RoutingMatrixCollectResult
            {
                Success = false,
                ErrorMessage = connectErr ?? "SolidWorks не запущен. Откройте сборку в SolidWorks."
            };
        }

        var swModel = _connector.GetActiveAssemblyDocument();
        if (swModel == null)
        {
            return new RoutingMatrixCollectResult
            {
                Success = false,
                ErrorMessage = "Активный документ в SolidWorks должен быть сборкой (.SLDASM)."
            };
        }

        var asmPath = swModel.GetPathName() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(asmPath))
        {
            return new RoutingMatrixCollectResult
            {
                Success = false,
                ErrorMessage = "Сначала сохраните сборку на диск."
            };
        }

        if (swModel is IAssemblyDoc swAsm)
        {
            try
            {
                swAsm.ResolveAllLightWeightComponents(true);
            }
            catch
            {
                // Best-effort resolve
            }
        }

        var activeCfg = swModel.ConfigurationManager?.ActiveConfiguration;
        var activeCfgName = activeCfg?.Name ?? string.Empty;

        if (IsEnvelopeModel(swModel, activeCfgName))
        {
            return new RoutingMatrixCollectResult
            {
                Success = false,
                ErrorMessage = $"Активная конфигурация «{activeCfgName}» отмечена как конверт (Envelope)."
            };
        }

        if (!IsAllowedSection(swModel, activeCfgName))
        {
            return new RoutingMatrixCollectResult
            {
                Success = false,
                ErrorMessage = $"Корневая сборка («{activeCfgName}») не относится к разделам «Детали» или «Сборочные единицы»."
            };
        }

        var rowTemplateCache = new Dictionary<(string Path, string Config, bool IsAsm), RoutingMatrixRow>();
        var filterCache = new Dictionary<(string Path, string Config), bool>();

        var rows = new List<RoutingMatrixRow>
        {
            BuildOrGetCachedRow(swModel, activeCfgName, level: 0, quantity: 1, isAssembly: true, rowTemplateCache)
        };

        var rootComp = activeCfg?.GetRootComponent3(true);
        if (rootComp != null)
        {
            TraverseChildren(rootComp, level: 1, rows, rowTemplateCache, filterCache);
        }

        return new RoutingMatrixCollectResult
        {
            Success = true,
            AssemblyPath = asmPath,
            Rows = rows
        };
    }

    private sealed class ChildGroup
    {
        public required IComponent2 Component { get; init; }
        public required IModelDoc2 Model { get; init; }
        public required string ConfigName { get; init; }
        public required bool IsAssembly { get; init; }
        public required string SortKey { get; init; }
        public int Quantity { get; set; }
    }

    private static void TraverseChildren(
        IComponent2 parentComp,
        int level,
        List<RoutingMatrixRow> rows,
        Dictionary<(string Path, string Config, bool IsAsm), RoutingMatrixRow> rowTemplateCache,
        Dictionary<(string Path, string Config), bool> filterCache)
    {
        if (parentComp.GetChildren() is not object[] rawChildren || rawChildren.Length == 0)
        {
            return;
        }

        var grouped = new Dictionary<string, ChildGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in rawChildren)
        {
            if (raw is not IComponent2 childComp) continue;
            if (childComp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed) continue;

            var childModel = TryResolveModel(childComp);
            if (childModel == null) continue;

            var docType = childModel.GetType();
            if (docType != (int)swDocumentTypes_e.swDocPART && docType != (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                continue;
            }

            var cfgName = childComp.ReferencedConfiguration;
            if (string.IsNullOrWhiteSpace(cfgName))
            {
                cfgName = childModel.ConfigurationManager?.ActiveConfiguration?.Name ?? string.Empty;
            }

            if (!ShouldIncludeComponent(childComp, childModel, cfgName, filterCache)) continue;

            var isAsm = docType == (int)swDocumentTypes_e.swDocASSEMBLY;
            var pathKey = childModel.GetPathName() ?? childModel.GetTitle() ?? string.Empty;
            var groupKey = $"{(isAsm ? "A" : "P")}|{pathKey}|{cfgName}";

            if (grouped.TryGetValue(groupKey, out var agg))
            {
                agg.Quantity++;
            }
            else
            {
                var rowTemplate = BuildOrGetCachedRow(childModel, cfgName, 0, 1, isAsm, rowTemplateCache);
                grouped[groupKey] = new ChildGroup
                {
                    Component = childComp,
                    Model = childModel,
                    ConfigName = cfgName,
                    IsAssembly = isAsm,
                    SortKey = rowTemplate.DisplayName.ToUpperInvariant(),
                    Quantity = 1
                };
            }
        }

        foreach (var agg in grouped.Values.Where(g => g.IsAssembly).OrderBy(g => g.SortKey, StringComparer.OrdinalIgnoreCase))
        {
            var row = BuildOrGetCachedRow(agg.Model, agg.ConfigName, level, agg.Quantity, isAssembly: true, rowTemplateCache);
            rows.Add(row);

            if (!string.Equals(row.Note, "Плата", StringComparison.Ordinal))
            {
                TraverseChildren(agg.Component, level + 1, rows, rowTemplateCache, filterCache);
            }
        }

        foreach (var agg in grouped.Values.Where(g => !g.IsAssembly).OrderBy(g => g.SortKey, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(BuildOrGetCachedRow(agg.Model, agg.ConfigName, level, agg.Quantity, isAssembly: false, rowTemplateCache));
        }
    }

    private static RoutingMatrixRow BuildOrGetCachedRow(
        IModelDoc2 model,
        string cfgName,
        int level,
        int quantity,
        bool isAssembly,
        Dictionary<(string Path, string Config, bool IsAsm), RoutingMatrixRow> cache)
    {
        var pathKey = (model.GetPathName() ?? model.GetTitle() ?? string.Empty).ToUpperInvariant();
        var key = (pathKey, cfgName.ToUpperInvariant(), isAssembly);
        if (cache.TryGetValue(key, out var cached))
        {
            return cached with { Level = level, Quantity = quantity };
        }

        var displayName = BuildDisplayName(model, cfgName);
        var material = isAssembly ? string.Empty : GetMaterialValue(model, cfgName);
        var coatingType = GetPropertyByApply(model, cfgName, "Тип покрытия", configFirst: true);
        if (string.IsNullOrWhiteSpace(coatingType))
        {
            coatingType = GetPropertyByApply(model, cfgName, "Тип покртытия", configFirst: true);
        }

        var isBoard = IsChecked(GetPropertyByApply(model, cfgName, "Плата", configFirst: true));
        var coatingChecked = IsChecked(GetPropertyByApply(model, cfgName, "Покрытие", configFirst: true))
                             || !string.IsNullOrWhiteSpace(coatingType);

        var template = new RoutingMatrixRow
        {
            Level = level,
            Quantity = quantity,
            IsAssembly = isAssembly,
            DisplayName = displayName,
            Material = material,
            Cutting = !isAssembly && IsChecked(GetPropertyByApply(model, cfgName, "Резка", configFirst: true)),
            Bending = !isAssembly && IsChecked(GetPropertyByApply(model, cfgName, "Гибка", configFirst: true)),
            Locksmith = IsChecked(GetPropertyByApply(model, cfgName, "Слесар.", configFirst: true)),
            Turning = !isAssembly && IsChecked(GetPropertyByApply(model, cfgName, "Токар.", configFirst: true)),
            Milling = !isAssembly && IsChecked(GetPropertyByApply(model, cfgName, "Фрез.", configFirst: true)),
            Welding = IsChecked(GetPropertyByApply(model, cfgName, "Сварка", configFirst: true)),
            Print3D = !isAssembly && IsChecked(GetPropertyByApply(model, cfgName, "На 3D", configFirst: true)),
            AssemblyOp = isAssembly || IsChecked(GetPropertyByApply(model, cfgName, "Сборка", configFirst: true)),
            Coating = coatingChecked,
            CoatingType = coatingType.Trim(),
            Engraving = IsChecked(GetPropertyByApply(model, cfgName, "Надпись", configFirst: true)),
            Note = isBoard ? "Плата" : string.Empty
        };

        cache[key] = template;
        return template;
    }

    private static bool ShouldIncludeComponent(
        IComponent2 comp,
        IModelDoc2 model,
        string cfgName,
        Dictionary<(string Path, string Config), bool> filterCache)
    {
        if (IsEnvelopeComponent(comp)) return false;

        var pathKey = (model.GetPathName() ?? model.GetTitle() ?? string.Empty).ToUpperInvariant();
        var cacheKey = (pathKey, cfgName.ToUpperInvariant());
        if (filterCache.TryGetValue(cacheKey, out var allowed))
        {
            return allowed;
        }

        allowed = !IsEnvelopeModel(model, cfgName) && IsAllowedSection(model, cfgName);
        filterCache[cacheKey] = allowed;
        return allowed;
    }

    private static bool IsEnvelopeModel(IModelDoc2 model, string cfgName) =>
        IsChecked(GetPropertyByApply(model, cfgName, "Envelope", configFirst: true));

    private static bool IsAllowedSection(IModelDoc2 model, string cfgName)
    {
        var sec = NormalizeText(GetPropertyByApply(model, cfgName, "Раздел", configFirst: true));
        return sec is "детали" or "сборочные единицы" or "сборочные еденицы";
    }

    private static string BuildDisplayName(IModelDoc2 model, string cfgName)
    {
        var designation = GetPropertyByApply(model, cfgName, "Обозначение", configFirst: true).Trim();
        var name = GetPropertyByApply(model, cfgName, "Наименование", configFirst: false).Trim();
        if (string.IsNullOrWhiteSpace(designation))
        {
            designation = Path.GetFileNameWithoutExtension(model.GetTitle() ?? string.Empty);
        }

        if (designation.Length > 0 && name.Length > 0) return $"{designation}_{name}";
        return designation.Length > 0 ? designation : name;
    }

    private static string GetMaterialValue(IModelDoc2 model, string cfgName)
    {
        if (model.GetType() != (int)swDocumentTypes_e.swDocPART) return string.Empty;

        var mat = GetPropertyByApply(model, cfgName, "Материал", configFirst: true);
        if (string.IsNullOrWhiteSpace(mat))
        {
            mat = GetPropertyByApply(model, cfgName, "SW-Material", configFirst: true);
        }

        if (string.IsNullOrWhiteSpace(mat) && model is IPartDoc partDoc)
        {
            try
            {
                mat = partDoc.GetMaterialPropertyName2(cfgName, out _);
            }
            catch
            {
                // Ignore material read error
            }
        }

        mat = (mat ?? string.Empty).Trim();
        var thicknessMm = GetSheetMetalThicknessMm(model, cfgName);
        if (thicknessMm > 0.0001)
        {
            var thickStr = Math.Abs(thicknessMm - Math.Truncate(thicknessMm)) < 0.0001
                ? ((int)Math.Truncate(thicknessMm)).ToString(CultureInfo.InvariantCulture)
                : thicknessMm.ToString("0.##", CultureInfo.InvariantCulture);
            mat = mat.Length > 0 ? $"{mat}, S={thickStr} мм" : $", S={thickStr} мм";
        }

        return mat;
    }

    private static double GetSheetMetalThicknessMm(IModelDoc2 model, string cfgName)
    {
        var raw = GetPropertyByApply(model, cfgName, "Толщина", configFirst: true);
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = GetPropertyByApply(model, cfgName, "Thickness", configFirst: true);
        }

        if (double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
        {
            return parsed;
        }

        return 0;
    }
}
