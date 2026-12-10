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

    public static bool IsChecked(string? raw)
    {
        var n = NormalizeText(raw);
        return n is "1" or "true" or "yes" or "x" or "выбран" or "да" or "х";
    }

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
