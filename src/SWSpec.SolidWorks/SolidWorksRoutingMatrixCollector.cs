using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Результат сбора маршрутной ведомости («Шахматка») по активной сборке SolidWorks.
/// </summary>
public sealed record RoutingMatrixCollectResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string AssemblyPath { get; init; } = string.Empty;
    public IReadOnlyList<RoutingMatrixRow> Rows { get; init; } = Array.Empty<RoutingMatrixRow>();
}

/// <summary>
/// Рекурсивный сборщик маршрутной ведомости («Шахматка») из активной сборки SolidWorks:
/// строит иерархию узлов и деталей, подсчитывает вхождения, считывает материал (включая толщину листового металла)
/// и отметки технологических операций.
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

        var rows = new List<RoutingMatrixRow>();
        rows.Add(BuildRow(swModel, activeCfgName, level: 0, quantity: 1, isAssembly: true));

        var rootComp = activeCfg?.GetRootComponent3(true);
        if (rootComp != null)
        {
            TraverseChildren(rootComp, level: 1, rows);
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

    private static void TraverseChildren(IComponent2 parentComp, int level, List<RoutingMatrixRow> rows)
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

            var childModel = childComp.GetModelDoc2() as IModelDoc2;
            if (childModel == null)
            {
                try
                {
                    childComp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved);
                    childModel = childComp.GetModelDoc2() as IModelDoc2;
                }
                catch
                {
                    // Ignore resolve error
                }

                if (childModel == null) continue;
            }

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

            if (!ShouldIncludeComponent(childComp, childModel, cfgName)) continue;

            var isAsm = docType == (int)swDocumentTypes_e.swDocASSEMBLY;
            var pathKey = childModel.GetPathName() ?? childModel.GetTitle() ?? string.Empty;
            var groupKey = $"{(isAsm ? "A" : "P")}|{pathKey}|{cfgName}";

            if (grouped.TryGetValue(groupKey, out var agg))
            {
                agg.Quantity++;
            }
            else
            {
                grouped[groupKey] = new ChildGroup
                {
                    Component = childComp,
                    Model = childModel,
                    ConfigName = cfgName,
                    IsAssembly = isAsm,
                    SortKey = BuildDisplayName(childModel, cfgName).ToUpperInvariant(),
                    Quantity = 1
                };
            }
        }

        var assemblies = grouped.Values
            .Where(g => g.IsAssembly)
            .OrderBy(g => g.SortKey, StringComparer.OrdinalIgnoreCase);

        foreach (var agg in assemblies)
        {
            rows.Add(BuildRow(agg.Model, agg.ConfigName, level, agg.Quantity, isAssembly: true));

            var isBoard = IsChecked(GetPropertyByApply(agg.Model, agg.ConfigName, "Плата", configFirst: true));
            if (!isBoard)
            {
                TraverseChildren(agg.Component, level + 1, rows);
            }
        }

        var parts = grouped.Values
            .Where(g => !g.IsAssembly)
            .OrderBy(g => g.SortKey, StringComparer.OrdinalIgnoreCase);

        foreach (var agg in parts)
        {
            rows.Add(BuildRow(agg.Model, agg.ConfigName, level, agg.Quantity, isAssembly: false));
        }
    }

    private static RoutingMatrixRow BuildRow(
        IModelDoc2 model,
        string cfgName,
        int level,
        int quantity,
        bool isAssembly)
    {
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

        return new RoutingMatrixRow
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
    }

    private static bool ShouldIncludeComponent(IComponent2 comp, IModelDoc2 model, string cfgName)
    {
        try
        {
            if (comp.IsEnvelope()) return false;
        }
        catch
        {
            // Ignore IsEnvelope errors
        }

        if (IsEnvelopeModel(model, cfgName)) return false;
        return IsAllowedSection(model, cfgName);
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

    private static string GetPropertyByApply(IModelDoc2 model, string cfgName, string propName, bool configFirst)
    {
        var ext = model.Extension;
        if (ext == null) return string.Empty;

        if (configFirst)
        {
            if (!string.IsNullOrWhiteSpace(cfgName))
            {
                var cfgVal = ReadProp(ext.get_CustomPropertyManager(cfgName), propName);
                if (!string.IsNullOrWhiteSpace(cfgVal)) return cfgVal;
            }

            return ReadProp(ext.get_CustomPropertyManager(string.Empty), propName);
        }

        var globalVal = ReadProp(ext.get_CustomPropertyManager(string.Empty), propName);
        if (!string.IsNullOrWhiteSpace(globalVal)) return globalVal;
        return string.IsNullOrWhiteSpace(cfgName)
            ? string.Empty
            : ReadProp(ext.get_CustomPropertyManager(cfgName), propName);
    }

    private static string ReadProp(CustomPropertyManager? mgr, string propName)
    {
        if (mgr == null) return string.Empty;
        try
        {
            mgr.Get5(propName, false, out var valOut, out var resolvedVal, out _);
            if (!string.IsNullOrWhiteSpace(resolvedVal)) return resolvedVal.Trim();
            if (!string.IsNullOrWhiteSpace(valOut)) return valOut.Trim();
        }
        catch
        {
            // Ignore property read errors
        }

        return string.Empty;
    }

    private static bool IsChecked(string? raw)
    {
        var n = NormalizeText(raw);
        return n is "1" or "true" or "yes" or "x" or "выбран" or "да" or "х";
    }

    private static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var t = input.Trim().Replace('\t', ' ').Replace('\u00A0', ' ').Replace('Ё', 'Е').Replace('ё', 'е');
        while (t.Contains("  ", StringComparison.Ordinal))
        {
            t = t.Replace("  ", " ", StringComparison.Ordinal);
        }

        return t.ToLowerInvariant();
    }
}
