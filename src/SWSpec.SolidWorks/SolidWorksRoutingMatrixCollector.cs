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

    /// <summary>
    /// Рекурсивно считывает активную сборку SolidWorks и формирует строки производственной таблицы («Шахматка»).
    /// </summary>
    public RoutingMatrixCollectResult CollectFromActiveAssembly()
    {
        if (!TryPrepareActiveAssembly(_connector, out var swModel, out var asmPath, out _, out var activeCfgName, out var rootComp, out var prepError) ||
            swModel == null)
        {
            return new RoutingMatrixCollectResult { Success = false, ErrorMessage = prepError };
        }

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
        public required string Designation { get; init; }
        public required string Name { get; init; }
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
                var (desig, itemName) = ExtractDesignationAndName(childModel, cfgName);
                grouped[groupKey] = new ChildGroup
                {
                    Component = childComp,
                    Model = childModel,
                    ConfigName = cfgName,
                    IsAssembly = isAsm,
                    Designation = desig,
                    Name = itemName,
                    Quantity = 1
                };
            }
        }

        var groupComparer = Comparer<ChildGroup>.Create((a, b) =>
            SortEngine.CompareByDesignationThenName(a.Designation, a.Name, string.Empty, b.Designation, b.Name, string.Empty));

        foreach (var agg in grouped.Values.Where(g => g.IsAssembly).OrderBy(g => g, groupComparer))
        {
            var row = BuildOrGetCachedRow(agg.Model, agg.ConfigName, level, agg.Quantity, isAssembly: true, rowTemplateCache);
            rows.Add(row);

            if (!string.Equals(row.Note, "Плата", StringComparison.OrdinalIgnoreCase))
            {
                TraverseChildren(agg.Component, level + 1, rows, rowTemplateCache, filterCache);
            }
        }

        foreach (var agg in grouped.Values.Where(g => !g.IsAssembly).OrderBy(g => g, groupComparer))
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
        var (pathKey, cfgKey) = BuildModelCacheKey(model, cfgName);
        var key = (pathKey, cfgKey, isAssembly);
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

        var weldingRaw = GetPropertyByApply(model, cfgName, "Сварка", configFirst: true);
        if (string.IsNullOrWhiteSpace(weldingRaw))
        {
            weldingRaw = GetPropertyByApply(model, cfgName, "Welding", configFirst: true);
        }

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
            Welding = IsChecked(weldingRaw),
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

        var cacheKey = BuildModelCacheKey(model, cfgName);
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

    private static bool IsAllowedSection(IModelDoc2 model, string cfgName) =>
        IsAllowedProductionSection(model, cfgName, out _);

    private static (string Designation, string Name) ExtractDesignationAndName(IModelDoc2 model, string cfgName)
    {
        var designation = GetPropertyByApply(model, cfgName, "Обозначение", configFirst: true).Trim();
        var name = GetPropertyByApply(model, cfgName, "Наименование", configFirst: false).Trim();
        if (string.IsNullOrWhiteSpace(designation) && string.IsNullOrWhiteSpace(name))
        {
            designation = Path.GetFileNameWithoutExtension(model.GetTitle() ?? string.Empty);
        }

        return (designation, name);
    }

    private static string BuildDisplayName(IModelDoc2 model, string cfgName)
    {
        var (designation, name) = ExtractDesignationAndName(model, cfgName);
        if (designation.Length > 0 && name.Length > 0) return $"{designation}_{name}";
        return designation.Length > 0 ? designation : name;
    }

    private static string GetMaterialValue(IModelDoc2 model, string cfgName)
    {
        if (model.GetType() != (int)swDocumentTypes_e.swDocPART) return string.Empty;

        var mat = ResolvePartMaterial(model, cfgName);
        var thicknessMm = GetSheetMetalThicknessMm(model, cfgName);
        return RoutingMatrixExcelWriter.FormatMaterialWithThickness(mat, thicknessMm);
    }

    private static string ResolvePartMaterial(IModelDoc2 model, string cfgName)
    {
        var ext = model.Extension;
        CustomPropertyManager? cfgMgr = null;
        CustomPropertyManager? globalMgr = null;
        try
        {
            if (ext != null)
            {
                if (!string.IsNullOrWhiteSpace(cfgName)) cfgMgr = ext.get_CustomPropertyManager(cfgName);
                globalMgr = ext.get_CustomPropertyManager(string.Empty);
            }
        }
        catch
        {
            // Ignore property manager access errors
        }

        // 1. Сначала явные свойства конфигурации ("Материал" / "Material" / "SW-Material")
        var cfgMat = ReadCleanProp(cfgMgr, "Материал", out _)
                  ?? ReadCleanProp(cfgMgr, "Material", out _)
                  ?? ReadCleanProp(cfgMgr, "SW-Material", out _);
        if (!string.IsNullOrEmpty(cfgMat))
        {
            return cfgMat;
        }

        // 2. Общее свойство "Материал", если оно задано вручную (а не ссылкой на SW-Material,
        // которая для многоконфигурационной детали может вычисляться по неверной конфигурации)
        var globalMat = ReadCleanProp(globalMgr, "Материал", out var isGlobalMatExpr)
                     ?? ReadCleanProp(globalMgr, "Material", out _);
        if (!string.IsNullOrEmpty(globalMat) && !isGlobalMatExpr)
        {
            return globalMat;
        }

        // 3. Назначенный материал конкретной конфигурации детали (IPartDoc.GetMaterialPropertyName2)
        if (model is IPartDoc partDoc)
        {
            try
            {
                var swMat = RoutingMatrixExcelWriter.CleanMaterialName(partDoc.GetMaterialPropertyName2(cfgName, out _));
                if (!string.IsNullOrEmpty(swMat))
                {
                    return swMat;
                }
            }
            catch
            {
                // Ignore material read error
            }
        }

        // 4. Резервный вариант: SW-Material или глобальное свойство
        if (!string.IsNullOrEmpty(globalMat))
        {
            return globalMat;
        }

        return ReadCleanProp(globalMgr, "SW-Material", out _) ?? string.Empty;
    }

    private static string? ReadCleanProp(CustomPropertyManager? mgr, string propName, out bool isSwMaterialExpression)
    {
        isSwMaterialExpression = false;
        if (mgr == null) return null;

        try
        {
            mgr.Get5(propName, false, out var rawVal, out var resolvedVal, out _);
            isSwMaterialExpression = RoutingMatrixExcelWriter.IsUnresolvedMaterialExpression(rawVal);

            var cleanResolved = RoutingMatrixExcelWriter.CleanMaterialName(resolvedVal);
            if (!string.IsNullOrEmpty(cleanResolved)) return cleanResolved;

            if (!isSwMaterialExpression)
            {
                var cleanRaw = RoutingMatrixExcelWriter.CleanMaterialName(rawVal);
                if (!string.IsNullOrEmpty(cleanRaw)) return cleanRaw;
            }
        }
        catch
        {
            // Ignore property read error
        }

        return null;
    }

    private static double GetSheetMetalThicknessMm(IModelDoc2 model, string cfgName)
    {
        if (model.GetType() != (int)swDocumentTypes_e.swDocPART) return 0;

        // 1. Приоритет: реальный конструктивный элемент «Листовой металл» (SheetMetal / BaseFlange)
        var featureThickness = TryReadSheetMetalFeatureThicknessMm(model, cfgName);
        if (featureThickness > 0.0001)
        {
            return featureThickness;
        }

        // 2. Fallback: пользовательские свойства толщины
        string[] propNames =
        {
            "Толщина листового металла",
            "Толщина",
            "SW-Sheet Metal Thickness",
            "Sheet Metal Thickness",
            "Thickness"
        };

        foreach (var propName in propNames)
        {
            var raw = GetPropertyByApply(model, cfgName, propName, configFirst: true);
            if (RoutingMatrixExcelWriter.TryParseThicknessMm(raw, out var parsed))
            {
                return parsed;
            }
        }

        return 0;
    }

    private static double TryReadSheetMetalFeatureThicknessMm(IModelDoc2 model, string cfgName)
    {
        double fallbackThickness = 0;
        try
        {
            var feat = model.FirstFeature() as IFeature;
            while (feat != null)
            {
                var typeName = feat.GetTypeName2() ?? string.Empty;
                if (string.Equals(typeName, "SheetMetal", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(typeName, "BaseFlange", StringComparison.OrdinalIgnoreCase))
                {
                    var thickness = ExtractFeatureThicknessMm(feat, typeName);
                    if (thickness > 0.0001)
                    {
                        if (!IsFeatureSuppressedInConfig(feat, cfgName))
                        {
                            return thickness;
                        }

                        if (fallbackThickness <= 0.0001)
                        {
                            fallbackThickness = thickness;
                        }
                    }
                }

                feat = feat.GetNextFeature() as IFeature;
            }
        }
        catch
        {
            // Ignore feature tree iteration errors
        }

        return fallbackThickness;
    }

    private static double ExtractFeatureThicknessMm(IFeature feat, string typeName)
    {
        try
        {
            var def = feat.GetDefinition();
            if (string.Equals(typeName, "SheetMetal", StringComparison.OrdinalIgnoreCase) &&
                def is ISheetMetalFeatureData sm &&
                sm.Thickness > 0)
            {
                return sm.Thickness * 1000.0;
            }

            if (string.Equals(typeName, "BaseFlange", StringComparison.OrdinalIgnoreCase) &&
                def is IBaseFlangeFeatureData bf &&
                bf.Thickness > 0)
            {
                return bf.Thickness * 1000.0;
            }
        }
        catch
        {
            // Ignore feature definition errors
        }

        return 0;
    }

    private static bool IsFeatureSuppressedInConfig(IFeature feat, string cfgName)
    {
        if (string.IsNullOrWhiteSpace(cfgName)) return false;
        try
        {
            if (feat.IsSuppressed2((int)swInConfigurationOpts_e.swSpecifyConfiguration, new[] { cfgName }) is bool[] flags &&
                flags.Length > 0)
            {
                return flags[0];
            }
        }
        catch
        {
            // Ignore suppression check errors
        }

        return false;
    }
}
