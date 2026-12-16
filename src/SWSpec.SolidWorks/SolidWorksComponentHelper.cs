using System;
using System.IO;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SWSpec.SolidWorks;

/// <summary>
/// Общие COM-утилиты для чтения свойств, типов и состояния компонентов SolidWorks.
/// </summary>
internal static class SolidWorksComponentHelper
{
    /// <summary>
    /// Подключается к активному сеансу SolidWorks, проверяет открытую и сохранённую сборку,
    /// переводит лёгкие (Lightweight) компоненты в полное разрешение и извлекает корневую конфигурацию.
    /// </summary>
    public static bool TryPrepareActiveAssembly(
        ISolidWorksConnector connector,
        out IModelDoc2? assemblyDoc,
        out string assemblyPath,
        out IConfiguration? activeConfig,
        out string activeConfigName,
        out IComponent2? rootComponent,
        out string errorMessage)
    {
        assemblyDoc = null;
        assemblyPath = string.Empty;
        activeConfig = null;
        activeConfigName = string.Empty;
        rootComponent = null;
        errorMessage = string.Empty;

        if (!connector.IsConnected && !connector.TryConnect(out var connectErr))
        {
            errorMessage = connectErr ?? "SolidWorks не запущен. Откройте сборку в SolidWorks.";
            return false;
        }

        assemblyDoc = connector.GetActiveAssemblyDocument();
        if (assemblyDoc == null)
        {
            errorMessage = "Активный документ в SolidWorks должен быть сборкой (.SLDASM).";
            return false;
        }

        assemblyPath = assemblyDoc.GetPathName() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            errorMessage = "Сначала сохраните сборку на диск.";
            return false;
        }

        if (assemblyDoc is IAssemblyDoc swAsm)
        {
            try
            {
                swAsm.ResolveAllLightWeightComponents(true);
            }
            catch
            {
                // Нефатально: неразрешённые компоненты доразрешаются точечно через TryResolveModel.
            }
        }

        activeConfig = assemblyDoc.ConfigurationManager?.ActiveConfiguration;
        activeConfigName = activeConfig?.Name ?? string.Empty;
        rootComponent = activeConfig?.GetRootComponent3(true);
        return true;
    }

    /// <summary>
    /// Возвращает нормализованный ключ кэша метаданных (верхний регистр пути файла и конфигурации).
    /// </summary>
    public static (string PathKey, string ConfigKey) BuildModelCacheKey(IModelDoc2 model, string cfgName) =>
        ((model.GetPathName() ?? model.GetTitle() ?? string.Empty).ToUpperInvariant(),
         (cfgName ?? string.Empty).ToUpperInvariant());

    /// <summary>Пытается получить модель документа SolidWorks, при необходимости переводя компонент из Lightweight.</summary>
    public static IModelDoc2? TryResolveModel(IComponent2 comp)
    {
        var model = comp.GetModelDoc2() as IModelDoc2;
        if (model != null) return model;

        try
        {
            comp.SetSuppression2((int)swComponentSuppressionState_e.swComponentFullyResolved);
            model = comp.GetModelDoc2() as IModelDoc2;
        }
        catch
        {
            // Ignore resolve failure
        }

        return model;
    }

    public static int DetectDocType(IComponent2 comp, IModelDoc2? model)
    {
        if (model != null) return model.GetType();
        var ext = Path.GetExtension(comp.GetPathName() ?? string.Empty);
        if (string.Equals(ext, ".SLDPRT", StringComparison.OrdinalIgnoreCase)) return (int)swDocumentTypes_e.swDocPART;
        if (string.Equals(ext, ".SLDASM", StringComparison.OrdinalIgnoreCase)) return (int)swDocumentTypes_e.swDocASSEMBLY;
        return 0;
    }

    public static bool IsEnvelopeComponent(IComponent2 comp)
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

    public static bool IsToolboxPart(IModelDoc2 model)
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

    /// <summary>Читает пользовательское свойство из конфигурации и глобальных свойств в заданном приоритете.</summary>
    public static string GetPropertyByApply(IModelDoc2 model, string cfgName, string propName, bool configFirst)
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

    /// <summary>Считывает единичное свойство из указанного менеджера свойств SolidWorks с trim-очисткой.</summary>
    public static string ReadProp(CustomPropertyManager? mgr, string propName)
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

    public static string GetFallbackName(IComponent2 comp, IModelDoc2 model)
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

    /// <summary>Проверяет текстовый или флажковый признак включения («1», «true», «Выбран», «Да», «X»).</summary>
    public static bool IsChecked(string? raw)
    {
        var n = NormalizeText(raw);
        return n is "1" or "true" or "yes" or "x" or "выбран" or "да" or "х";
    }

    /// <summary>Проверяет, относится ли компонент к производимым разделам («Детали» или «Сборочные единицы»),
    /// с проверкой конфликта вкладок конфигурации и общих свойств (если на одной вкладке указано «Прочие/Стандартные/Материалы/Комплекты», компонент исключается).</summary>
    public static bool IsAllowedProductionSection(IModelDoc2 model, string cfgName, out string resolvedNormalizedSection)
    {
        var cfgSec = !string.IsNullOrWhiteSpace(cfgName)
            ? NormalizeText(ReadSectionFromScope(model, cfgName))
            : string.Empty;
        var globalSec = NormalizeText(ReadSectionFromScope(model, string.Empty));

        if (IsExplicitlyExcludedFromProduction(cfgSec))
        {
            resolvedNormalizedSection = cfgSec;
            return false;
        }

        if (IsExplicitlyExcludedFromProduction(globalSec))
        {
            resolvedNormalizedSection = globalSec;
            return false;
        }

        resolvedNormalizedSection = !string.IsNullOrEmpty(cfgSec) ? cfgSec : globalSec;
        return resolvedNormalizedSection is "детали" or "сборочные единицы" or "сборочные еденицы" or "parts" or "assembly units";
    }

    private static string ReadSectionFromScope(IModelDoc2 model, string scopeName)
    {
        var ext = model.Extension;
        if (ext == null) return string.Empty;

        var mgr = ext.get_CustomPropertyManager(scopeName);
        var val = ReadProp(mgr, "Раздел");
        return !string.IsNullOrWhiteSpace(val) ? val : ReadProp(mgr, "Section");
    }

    private static bool IsExplicitlyExcludedFromProduction(string normalizedSection) =>
        normalizedSection is
            "прочие изделия" or "прочие" or "other products" or
            "стандартные изделия" or "стандартные" or "standard products" or
            "материалы" or "materials" or
            "комплекты" or "kits" or
            "документация" or "documentation" or
            "комплексы" or "complexes";

    /// <summary>Приводит строку к единому формату сравнения: trim, замена неразрывных пробелов, ё -> е и нижний регистр.</summary>
    public static string NormalizeText(string? input)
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
