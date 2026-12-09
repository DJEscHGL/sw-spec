using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Результат сбора покупных изделий из активной сборки SolidWorks.
/// </summary>
public sealed record BuyTableCollectResult
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string AssemblyPath { get; init; } = string.Empty;
    public string AssemblyTitle { get; init; } = string.Empty;
    public IReadOnlyList<BuyTableItem> Items { get; init; } = Array.Empty<BuyTableItem>();
}

/// <summary>
/// Рекурсивный сборщик покупных изделий («Стандартные изделия», «Материалы», «Прочие изделия»)
/// по активной сборке SolidWorks (логика макроса BuyTable).
/// </summary>
public sealed class SolidWorksBuyTableCollector
{
    private readonly ISolidWorksConnector _connector;

    public SolidWorksBuyTableCollector(ISolidWorksConnector connector)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
    }

    public BuyTableCollectResult CollectFromActiveAssembly(bool productionOnly = false)
    {
        if (!_connector.IsConnected && !_connector.TryConnect(out var connectErr))
        {
            return new BuyTableCollectResult
            {
                Success = false,
                ErrorMessage = connectErr ?? "SolidWorks не запущен. Откройте сборку в SolidWorks."
            };
        }

        var swModel = _connector.GetActiveAssemblyDocument();
        if (swModel == null)
        {
            return new BuyTableCollectResult
            {
                Success = false,
                ErrorMessage = "Активный документ в SolidWorks должен быть сборкой (.SLDASM)."
            };
        }

        var asmPath = swModel.GetPathName() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(asmPath))
        {
            return new BuyTableCollectResult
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
        var rootComp = activeCfg?.GetRootComponent3(true);
        if (rootComp == null)
        {
            return new BuyTableCollectResult
            {
                Success = false,
                ErrorMessage = "Не удалось получить корневой компонент активной конфигурации сборки."
            };
        }

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (rootComp.GetChildren() is object[] children)
        {
            foreach (var rawChild in children)
            {
                if (rawChild is IComponent2 child)
                {
                    if (productionOnly)
                        TraverseProductionComponent(child, counts);
                    else
                        TraverseComponent(child, counts);
                }
            }
        }

        var items = counts
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new BuyTableItem(kv.Key, kv.Value))
            .ToList();

        var asmTitle = Path.GetFileNameWithoutExtension(swModel.GetTitle() ?? string.Empty);
        if (string.IsNullOrWhiteSpace(asmTitle))
        {
            asmTitle = Path.GetFileNameWithoutExtension(asmPath);
        }

        return new BuyTableCollectResult
        {
            Success = true,
            AssemblyPath = asmPath,
            AssemblyTitle = asmTitle,
            Items = items
        };
    }

    private static void TraverseProductionComponent(IComponent2 comp, Dictionary<string, int> counts)
    {
        if (comp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed)
        {
            return;
        }

        try
        {
            if (comp.IsEnvelope()) return;
        }
        catch
        {
            // Ignore IsEnvelope errors on older interfaces
        }

        var model = comp.GetModelDoc2() as IModelDoc2;
        if (model == null)
        {
            try
            {
                comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved);
                model = comp.GetModelDoc2() as IModelDoc2;
            }
            catch
            {
                // Ignore resolve failure
            }

            if (model == null) return;
        }

        var docType = DetectDocType(comp, model);
        var cfgName = comp.ReferencedConfiguration ?? string.Empty;
        var normalizedSection = NormalizeText(GetPropertyValue(model, cfgName, "Раздел"));

        if (docType == (int)swDocumentTypes_e.swDocPART)
        {
            if (normalizedSection == "детали")
            {
                var displayName = BuildDisplayName(comp, model, cfgName, allowToolboxShortcut: false);
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    counts[displayName] = counts.TryGetValue(displayName, out var existing) ? existing + 1 : 1;
                }
            }

            return;
        }

        if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            if (normalizedSection == "прочие изделия")
            {
                return;
            }

            if (normalizedSection is "сборочные единицы" or "сборочные еденицы")
            {
                var weldVal = NormalizeText(GetPropertyValue(model, cfgName, "Сварка"));
                if (weldVal == "выбран")
                {
                    var displayName = BuildDisplayName(comp, model, cfgName, allowToolboxShortcut: false);
                    if (!string.IsNullOrWhiteSpace(displayName))
                    {
                        counts[displayName] = counts.TryGetValue(displayName, out var existing) ? existing + 1 : 1;
                    }

                    return;
                }
            }

            if (comp.GetChildren() is object[] children)
            {
                foreach (var rawChild in children)
                {
                    if (rawChild is IComponent2 child)
                    {
                        TraverseProductionComponent(child, counts);
                    }
                }
            }
        }
    }

    private static void TraverseComponent(IComponent2 comp, Dictionary<string, int> counts)
    {
        if (comp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed)
        {
            return;
        }

        try
        {
            if (comp.IsEnvelope()) return;
        }
        catch
        {
            // Ignore IsEnvelope errors on older interfaces
        }

        var model = comp.GetModelDoc2() as IModelDoc2;
        if (model == null)
        {
            try
            {
                comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved);
                model = comp.GetModelDoc2() as IModelDoc2;
            }
            catch
            {
                // Ignore resolve failure
            }

            if (model == null) return;
        }

        var docType = DetectDocType(comp, model);
        var cfgName = comp.ReferencedConfiguration ?? string.Empty;
        var sectionRaw = GetPropertyValue(model, cfgName, "Раздел");
        var normalizedSection = NormalizeText(sectionRaw);

        if (IsPurchasedSection(normalizedSection))
        {
            var displayName = BuildDisplayName(comp, model, cfgName);
            if (!string.IsNullOrWhiteSpace(displayName))
            {
                counts[displayName] = counts.TryGetValue(displayName, out var existing) ? existing + 1 : 1;
            }

            return;
        }

        if (IsKitSection(normalizedSection))
        {
            if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                TraverseChildren(comp, counts);
            }
            else
            {
                var displayName = BuildDisplayName(comp, model, cfgName);
                if (!string.IsNullOrWhiteSpace(displayName))
                {
                    counts[displayName] = counts.TryGetValue(displayName, out var existing) ? existing + 1 : 1;
                }
            }

            return;
        }

        if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            TraverseChildren(comp, counts);
        }
    }

    private static void TraverseChildren(IComponent2 comp, Dictionary<string, int> counts)
    {
        if (comp.GetChildren() is not object[] children) return;
        foreach (var rawChild in children)
        {
            if (rawChild is IComponent2 child)
            {
                TraverseComponent(child, counts);
            }
        }
    }

    private static bool IsPurchasedSection(string normalized) =>
        normalized is "стандартные изделия" or "материалы" or "прочие изделия";

    private static bool IsKitSection(string normalized) =>
        normalized == "комплекты";

    private static int DetectDocType(IComponent2 comp, IModelDoc2? model)
    {
        if (model != null) return model.GetType();
        var ext = Path.GetExtension(comp.GetPathName() ?? string.Empty);
        if (string.Equals(ext, ".SLDPRT", StringComparison.OrdinalIgnoreCase)) return (int)swDocumentTypes_e.swDocPART;
        if (string.Equals(ext, ".SLDASM", StringComparison.OrdinalIgnoreCase)) return (int)swDocumentTypes_e.swDocASSEMBLY;
        return 0;
    }

    private static bool IsToolboxPart(IModelDoc2 model)
    {
        if (model.GetType() != (int)swDocumentTypes_e.swDocPART) return false;
        try
        {
            var ext = model.Extension;
            return ext != null && ext.ToolboxPartType > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildDisplayName(IComponent2 comp, IModelDoc2 model, string cfgName, bool allowToolboxShortcut = true)
    {
        if (allowToolboxShortcut && IsToolboxPart(model) && !string.IsNullOrWhiteSpace(cfgName))
        {
            return cfgName.Trim();
        }

        var partName = GetPropertyValue(model, cfgName, "Наименование");
        var designation = GetPropertyValue(model, cfgName, "обозначение");
        if (string.IsNullOrWhiteSpace(designation))
        {
            designation = GetPropertyValue(model, cfgName, "Обозначение");
        }

        if (string.IsNullOrWhiteSpace(partName))
        {
            partName = GetFallbackName(comp, model);
        }

        partName = partName.Trim();
        designation = designation.Trim();

        if (partName.Length > 0 && designation.Length > 0) return $"{designation}_{partName}";
        if (partName.Length > 0) return partName;
        if (designation.Length > 0) return designation;
        return string.Empty;
    }

    private static string GetPropertyValue(IModelDoc2 model, string cfgName, string propName)
    {
        var ext = model.Extension;
        if (ext == null) return string.Empty;

        if (!string.IsNullOrWhiteSpace(cfgName))
        {
            var cfgVal = ReadFromPropertyManager(ext.get_CustomPropertyManager(cfgName), propName);
            if (!string.IsNullOrWhiteSpace(cfgVal)) return cfgVal;
        }

        return ReadFromPropertyManager(ext.get_CustomPropertyManager(string.Empty), propName);
    }

    private static string ReadFromPropertyManager(CustomPropertyManager? mgr, string propName)
    {
        if (mgr == null) return string.Empty;
        try
        {
            string valOut = string.Empty;
            string resolvedVal = string.Empty;
            bool wasResolved = false;
            mgr.Get5(propName, false, out valOut, out resolvedVal, out wasResolved);
            if (!string.IsNullOrWhiteSpace(resolvedVal)) return resolvedVal.Trim();
            if (!string.IsNullOrWhiteSpace(valOut)) return valOut.Trim();
        }
        catch
        {
            // Ignore property read errors
        }

        return string.Empty;
    }

    private static string GetFallbackName(IComponent2 comp, IModelDoc2 model)
    {
        var title = Path.GetFileNameWithoutExtension(model.GetTitle() ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(title)) return title;

        var path = Path.GetFileNameWithoutExtension(comp.GetPathName() ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(path)) return path;

        var compName = comp.Name2 ?? string.Empty;
        var dashIdx = compName.LastIndexOf('-');
        if (dashIdx > 0 && int.TryParse(compName[(dashIdx + 1)..], out _))
        {
            return compName[..dashIdx];
        }

        return compName;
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
