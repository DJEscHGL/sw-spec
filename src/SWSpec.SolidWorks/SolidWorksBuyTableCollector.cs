using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Services;
using static SWSpec.SolidWorks.SolidWorksComponentHelper;

namespace SWSpec.SolidWorks;

/// <summary>
/// Результат сбора покупных или заказных изделий из активной сборки SolidWorks.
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
/// Рекурсивный сборщик покупных («Стандартные изделия», «Материалы», «Прочие изделия»)
/// и заказных изделий («Детали» и сварные «Сборочные единицы») по активной сборке SolidWorks
/// с кэшированием COM-свойств на уровне пары (файл, конфигурация).
/// </summary>
public sealed class SolidWorksBuyTableCollector
{
    private readonly ISolidWorksConnector _connector;

    private sealed record CachedComponentMeta(string NormalizedSection, string DisplayName, bool IsWelded);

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
        var cache = new Dictionary<(string Path, string Config), CachedComponentMeta>();

        if (rootComp.GetChildren() is object[] children)
        {
            foreach (var rawChild in children)
            {
                if (rawChild is IComponent2 child)
                {
                    if (productionOnly)
                        TraverseProductionComponent(child, counts, cache);
                    else
                        TraversePurchasedComponent(child, counts, cache);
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

    private static void TraversePurchasedComponent(
        IComponent2 comp,
        Dictionary<string, int> counts,
        Dictionary<(string Path, string Config), CachedComponentMeta> cache)
    {
        if (comp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed) return;
        if (IsEnvelopeComponent(comp)) return;

        var model = TryResolveModel(comp);
        if (model == null) return;

        var docType = DetectDocType(comp, model);
        var cfgName = comp.ReferencedConfiguration ?? string.Empty;
        var meta = GetOrReadMeta(comp, model, cfgName, allowToolboxShortcut: true, checkWeld: false, cache);

        if (meta.NormalizedSection is "стандартные изделия" or "материалы" or "прочие изделия")
        {
            IncrementCount(counts, meta.DisplayName);
            return;
        }

        if (meta.NormalizedSection == "комплекты")
        {
            if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
                TraverseChildren(comp, counts, cache, productionOnly: false);
            else
                IncrementCount(counts, meta.DisplayName);
            return;
        }

        if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            TraverseChildren(comp, counts, cache, productionOnly: false);
        }
    }

    private static void TraverseProductionComponent(
        IComponent2 comp,
        Dictionary<string, int> counts,
        Dictionary<(string Path, string Config), CachedComponentMeta> cache)
    {
        if (comp.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed) return;
        if (IsEnvelopeComponent(comp)) return;

        var model = TryResolveModel(comp);
        if (model == null) return;

        var docType = DetectDocType(comp, model);
        var cfgName = comp.ReferencedConfiguration ?? string.Empty;
        var meta = GetOrReadMeta(comp, model, cfgName, allowToolboxShortcut: false, checkWeld: docType == (int)swDocumentTypes_e.swDocASSEMBLY, cache);

        if (docType == (int)swDocumentTypes_e.swDocPART)
        {
            if (meta.NormalizedSection == "детали")
            {
                IncrementCount(counts, meta.DisplayName);
            }

            return;
        }

        if (docType == (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            if (meta.NormalizedSection == "прочие изделия") return;

            if ((meta.NormalizedSection is "сборочные единицы" or "сборочные еденицы") && meta.IsWelded)
            {
                IncrementCount(counts, meta.DisplayName);
                return;
            }

            TraverseChildren(comp, counts, cache, productionOnly: true);
        }
    }

    private static void TraverseChildren(
        IComponent2 comp,
        Dictionary<string, int> counts,
        Dictionary<(string Path, string Config), CachedComponentMeta> cache,
        bool productionOnly)
    {
        if (comp.GetChildren() is not object[] children) return;
        foreach (var rawChild in children)
        {
            if (rawChild is IComponent2 child)
            {
                if (productionOnly)
                    TraverseProductionComponent(child, counts, cache);
                else
                    TraversePurchasedComponent(child, counts, cache);
            }
        }
    }

    private static CachedComponentMeta GetOrReadMeta(
        IComponent2 comp,
        IModelDoc2 model,
        string cfgName,
        bool allowToolboxShortcut,
        bool checkWeld,
        Dictionary<(string Path, string Config), CachedComponentMeta> cache)
    {
        var pathKey = model.GetPathName() ?? model.GetTitle() ?? string.Empty;
        var cacheKey = (pathKey.ToUpperInvariant(), cfgName.ToUpperInvariant());
        if (cache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var normalizedSection = NormalizeText(GetPropertyByApply(model, cfgName, "Раздел", configFirst: true));
        var displayName = BuildDisplayName(comp, model, cfgName, allowToolboxShortcut);
        var isWelded = checkWeld && NormalizeText(GetPropertyByApply(model, cfgName, "Сварка", configFirst: true)) == "выбран";

        var result = new CachedComponentMeta(normalizedSection, displayName, isWelded);
        cache[cacheKey] = result;
        return result;
    }

    private static string BuildDisplayName(IComponent2 comp, IModelDoc2 model, string cfgName, bool allowToolboxShortcut)
    {
        if (allowToolboxShortcut && IsToolboxPart(model) && !string.IsNullOrWhiteSpace(cfgName))
        {
            return cfgName.Trim();
        }

        var partName = GetPropertyByApply(model, cfgName, "Наименование", configFirst: true);
        var designation = GetPropertyByApply(model, cfgName, "обозначение", configFirst: true);
        if (string.IsNullOrWhiteSpace(designation))
        {
            designation = GetPropertyByApply(model, cfgName, "Обозначение", configFirst: true);
        }

        if (string.IsNullOrWhiteSpace(partName))
        {
            partName = GetFallbackName(comp, model);
        }

        partName = partName.Trim();
        designation = designation.Trim();

        if (partName.Length > 0 && designation.Length > 0) return $"{designation}_{partName}";
        if (partName.Length > 0) return partName;
        return designation;
    }

    private static void IncrementCount(Dictionary<string, int> counts, string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return;
        counts[displayName] = counts.TryGetValue(displayName, out var existing) ? existing + 1 : 1;
    }
}
