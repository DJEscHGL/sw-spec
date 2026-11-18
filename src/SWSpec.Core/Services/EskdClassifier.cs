using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Результат классификации компонента по ГОСТ 2.106-96.
/// </summary>
public sealed record ClassificationResult(
    SectionType Section,
    string ResolvedFormat,
    bool IsWithoutDrawing,
    string Reason);

/// <summary>
/// Классификатор компонентов по 8 разделам ЕСКД (ГОСТ 2.106-96),
/// определение формата БЧ (без чертежа) и маппинг пользовательских свойств SolidWorks.
/// </summary>
public sealed class EskdClassifier
{
    private static readonly string[] DocumentDesignationSuffixes =
    {
        "СБ", "ВО", "ТЧ", "ГЧ", "МЧ", "УЧ", "ЭМ",
        "Э1", "Э2", "Э3", "Э4", "Э5", "Э6", "ПЭ3", "ПЭ4",
        "ТУ", "РЭ", "ПС", "ФО", "ВП", "ВЭ", "ВД", "ПМ", "РР"
    };

    private static readonly string[] DocumentNameKeywords =
    {
        "сборочный чертеж", "сборочный чертёж", "чертеж общего вида", "чертёж общего вида",
        "габаритный чертеж", "монтажный чертеж", "схема электрическая", "схема гидравлическая",
        "схема пневматическая", "схема кинематическая", "технические условия",
        "руководство по эксплуатации", "паспорт", "формуляр", "ведомость покупных",
        "ведомость эксплуатационных", "перечень элементов", "инструкция", "assembly drawing", "schematic"
    };

    private static readonly string[] KitKeywords =
    {
        "комплект", "зип", "упаковка", "тара", "монтажный комплект", "эксплуатационный комплект"
    };

    private static readonly string[] MaterialKeywords =
    {
        "сталь ", "алюминий", "медь ", "латунь ", "бронза ", "титан ",
        "проволока ", "лента ", "припой ", "клей ", "смазка ", "масло ",
        "грунтовка ", "эмаль ", "лак ", "краска ", "герметик ", "растворитель ",
        "флюс ", "резина ", "фторопласт", "полиамид", "текстолит", "гетинакс",
        "кабель ", "провод ", "трубка пвх", "термоусадка", "изолента", "спирт "
    };

    private static readonly string[] MaterialUnits =
    {
        "кг", "г", "мг", "т", "м", "мм", "см", "л", "мл", "м2", "м²", "м3", "м³", "kg", "m", "l"
    };

    private static readonly Regex StandardDesignatorRegex = new(
        @"\b(ГОСТ(\s+Р|\s+ИСО|\s+МЭК)?|ОСТ|DIN|ISO|EN)\s*[\d\.\-]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TuDesignatorRegex = new(
        @"\bТУ\s*[\d\.\-]+",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly GroupsConfig _groups;
    private readonly PropertyMappingConfig _propertyMappings;
    private readonly MaterialsDatabase _materials;

    public EskdClassifier(
        GroupsConfig? groups = null,
        PropertyMappingConfig? propertyMappings = null,
        MaterialsDatabase? materials = null)
    {
        _groups           = groups ?? GroupsConfig.CreateDefault();
        _propertyMappings = propertyMappings ?? PropertyMappingConfig.CreateDefault();
        _materials        = materials ?? new MaterialsDatabase();
    }

    /// <summary>
    /// Проверяет, должен ли компонент быть включен в спецификацию (исключает ExcludeFromBom, Envelope и погашенные компоненты).
    /// </summary>
    public bool ShouldIncludeInSpecification(ComponentItem item, bool includeSuppressed = false)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.IsExcludedFromBom || item.IsEnvelope)
        {
            return false;
        }

        if (item.IsSuppressed && !includeSuppressed)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Заполняет пустые атрибуты компонента значениями из <see cref="ComponentItem.CustomProperties"/>
    /// согласно активной таблице сопоставления <see cref="PropertyMappingConfig"/>.
    /// </summary>
    public void ApplyPropertyMappings(ComponentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.CustomProperties.Count == 0)
        {
            return;
        }

        item.Format        = FillIfEmpty(item.Format, _propertyMappings.ResolveValue("Format", item.CustomProperties));
        item.Zone          = FillIfEmpty(item.Zone, _propertyMappings.ResolveValue("Zone", item.CustomProperties));
        item.Designation   = FillIfEmpty(item.Designation, _propertyMappings.ResolveValue("Designation", item.CustomProperties));
        item.Name          = FillIfEmpty(item.Name, _propertyMappings.ResolveValue("Name", item.CustomProperties));
        item.Note          = FillIfEmpty(item.Note, _propertyMappings.ResolveValue("Note", item.CustomProperties));
        item.Material      = FillIfEmpty(item.Material, _propertyMappings.ResolveValue("Material", item.CustomProperties));
        item.BlankType     = FillIfEmpty(item.BlankType, _propertyMappings.ResolveValue("BlankType", item.CustomProperties));
        item.ProfileSize   = FillIfEmpty(item.ProfileSize, _propertyMappings.ResolveValue("ProfileSize", item.CustomProperties));
        item.WrapBreaksRaw = FillIfEmpty(item.WrapBreaksRaw, _propertyMappings.ResolveValue("WrapBreaks", item.CustomProperties));

        if (item.Position == null)
        {
            var rawPos = _propertyMappings.ResolveValue("Position", item.CustomProperties);
            if (!string.IsNullOrWhiteSpace(rawPos))
            {
                if (rawPos.StartsWith('#') || rawPos.StartsWith('|'))
                {
                    item.PositionDirective = rawPos.Trim();
                }
                else if (int.TryParse(rawPos, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pos))
                {
                    item.Position = pos;
                }
            }
        }

        if (item.Mass == null)
        {
            var rawMass = _propertyMappings.ResolveValue("Mass", item.CustomProperties);
            if (!string.IsNullOrWhiteSpace(rawMass))
            {
                var numericPart = new string(rawMass.Replace(',', '.').TakeWhile(c => char.IsDigit(c) || c == '.' || c == '-').ToArray());
                if (double.TryParse(numericPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedMass))
                {
                    item.Mass = parsedMass;
                }
            }
        }

        if (item.ExplicitSection == null)
        {
            var rawSection = _propertyMappings.ResolveValue("Section", item.CustomProperties);
            if (SectionTypeExtensions.TryParseSection(rawSection, out var parsedSection))
            {
                item.ExplicitSection = parsedSection;
            }
        }
    }

    /// <summary>
    /// Классифицирует компонент в один из 8 разделов ГОСТ 2.106-96 и определяет формат (включая БЧ).
    /// </summary>
    public ClassificationResult Classify(ComponentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // 1. Явно указанный раздел (или свойство «Раздел» из SolidWorks)
        if (item.ExplicitSection.HasValue)
        {
            return BuildResult(item, item.ExplicitSection.Value, "Явно заданный раздел");
        }

        var mappedSection = _propertyMappings.ResolveValue("Section", item.CustomProperties);
        if (SectionTypeExtensions.TryParseSection(mappedSection, out var parsedSection))
        {
            return BuildResult(item, parsedSection, "Свойство «Раздел»");
        }

        // 2. Явный ComponentKind
        switch (item.Kind)
        {
            case ComponentKind.Document:
                return BuildResult(item, SectionType.Documentation, "Тип компонента: Document");
            case ComponentKind.Complex:
                return BuildResult(item, SectionType.Complexes, "Тип компонента: Complex");
            case ComponentKind.Assembly:
                return BuildResult(item, SectionType.AssemblyUnits, "Тип компонента: Assembly");
            case ComponentKind.Part:
            case ComponentKind.PartWithoutDrawing:
                return BuildResult(item, SectionType.Parts, "Тип компонента: Part");
            case ComponentKind.StandardProduct:
                return BuildResult(item, SectionType.StandardProducts, "Тип компонента: StandardProduct");
            case ComponentKind.OtherProduct:
                return BuildResult(item, SectionType.OtherProducts, "Тип компонента: OtherProduct");
            case ComponentKind.Material:
                return BuildResult(item, SectionType.Materials, "Тип компонента: Material");
            case ComponentKind.Kit:
                return BuildResult(item, SectionType.Kits, "Тип компонента: Kit");
        }

        var desig = (item.Designation ?? string.Empty).Trim();
        var name = (item.Name ?? string.Empty).Trim();
        var ext = Path.GetExtension(item.FilePath ?? string.Empty).ToLowerInvariant();

        // 3. Документация (по суффиксу обозначения, наименованию или расширению .slddrw)
        if (ext == ".slddrw" || HasDocumentSuffix(desig) || ContainsAnyKeyword(name, DocumentNameKeywords))
        {
            return BuildResult(item, SectionType.Documentation, "Признак конструкторского документа");
        }

        // 4. Комплекты
        if (ContainsAnyKeyword(name, KitKeywords) && !desig.EndsWith("СБ", StringComparison.OrdinalIgnoreCase))
        {
            return BuildResult(item, SectionType.Kits, "Ключевое слово раздела «Комплекты»");
        }

        // 5. Материалы (по справочнику materials.json, ключевым словам или единицам измерения без обозначения)
        if (string.IsNullOrWhiteSpace(desig))
        {
            if (_materials.Contains(name))
            {
                return BuildResult(item, SectionType.Materials, "Совпадение со справочником материалов");
            }

            if (ContainsAnyKeyword(name, MaterialKeywords) || HasMaterialUnit(item.Unit) || HasMaterialUnit(item.Note))
            {
                // Убеждаемся, что это не стандартное крепежное изделие
                if (_groups.FindStandardCategory(name) == null)
                {
                    return BuildResult(item, SectionType.Materials, "Признак материала (ключевое слово/единица измерения)");
                }
            }
        }

        // 6. Стандартные изделия (по groups.json или ГОСТ/ОСТ/DIN/ISO в наименовании при пустом обозначении)
        if (string.IsNullOrWhiteSpace(desig))
        {
            if (_groups.FindStandardCategory(name) != null)
            {
                return BuildResult(item, SectionType.StandardProducts, "Категория стандартных изделий из groups.json");
            }

            if (StandardDesignatorRegex.IsMatch(name))
            {
                return BuildResult(item, SectionType.StandardProducts, "Стандарт ГОСТ/ОСТ/DIN/ISO в наименовании");
            }
        }

        // 7. Прочие изделия (по groups.json или ТУ в наименовании при пустом обозначении)
        if (string.IsNullOrWhiteSpace(desig))
        {
            if (_groups.FindOtherProductGroup(name) != null)
            {
                return BuildResult(item, SectionType.OtherProducts, "Группа прочих изделий из groups.json");
            }

            if (TuDesignatorRegex.IsMatch(name))
            {
                return BuildResult(item, SectionType.OtherProducts, "Технические условия (ТУ) в наименовании");
            }
        }

        // 8. Определение по расширению файла SolidWorks
        if (ext == ".sldasm")
        {
            return BuildResult(item, SectionType.AssemblyUnits, "Файл сборки SolidWorks (.sldasm)");
        }

        if (ext == ".sldprt")
        {
            return BuildResult(item, SectionType.Parts, "Файл детали SolidWorks (.sldprt)");
        }

        // 9. Если есть обозначение — деталь, иначе прочее изделие
        return !string.IsNullOrWhiteSpace(desig)
            ? BuildResult(item, SectionType.Parts, "Компонент с децимальным обозначением")
            : BuildResult(item, SectionType.OtherProducts, "Компонент без обозначения и стандарта");
    }

    /// <summary>
    /// Классифицирует коллекцию компонентов и распределяет их по 8 разделам ГОСТ 2.106-96.
    /// </summary>
    public Dictionary<SectionType, List<(ComponentItem Item, ClassificationResult Classification)>> ClassifyAll(
        IEnumerable<ComponentItem> items,
        bool applyPropertyMappings = true,
        bool includeSuppressed = false)
    {
        ArgumentNullException.ThrowIfNull(items);

        var grouped = new Dictionary<SectionType, List<(ComponentItem, ClassificationResult)>>();
        foreach (SectionType section in Enum.GetValues(typeof(SectionType)))
        {
            grouped[section] = new List<(ComponentItem, ClassificationResult)>();
        }

        foreach (var item in items)
        {
            if (item == null || !ShouldIncludeInSpecification(item, includeSuppressed))
            {
                continue;
            }

            if (applyPropertyMappings)
            {
                ApplyPropertyMappings(item);
            }

            var result = Classify(item);
            grouped[result.Section].Add((item, result));
        }

        return grouped;
    }

    private static ClassificationResult BuildResult(ComponentItem item, SectionType section, string reason)
    {
        var rawFormat = (item.Format ?? string.Empty).Trim();
        var isExplicitBch = string.Equals(rawFormat, "БЧ", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(rawFormat, "Б/Ч", StringComparison.OrdinalIgnoreCase);

        var isWithoutDrawing = false;
        var resolvedFormat = rawFormat;

        if (section == SectionType.Parts)
        {
            if (item.Kind == ComponentKind.PartWithoutDrawing || !item.HasDrawing || isExplicitBch)
            {
                isWithoutDrawing = true;
                resolvedFormat = "БЧ";
            }
        }
        else if (section is SectionType.StandardProducts or SectionType.OtherProducts or SectionType.Materials)
        {
            // По ГОСТ 2.106 графа «Формат» для стандартных, прочих изделий и материалов не заполняется
            resolvedFormat = string.Empty;
        }
        else if (isExplicitBch)
        {
            isWithoutDrawing = true;
            resolvedFormat = "БЧ";
        }

        return new ClassificationResult(section, resolvedFormat, isWithoutDrawing, reason);
    }

    private static bool HasDocumentSuffix(string designation)
    {
        if (string.IsNullOrWhiteSpace(designation))
        {
            return false;
        }

        var normalized = designation.Trim().ToUpperInvariant();
        foreach (var suffix in DocumentDesignationSuffixes)
        {
            if (normalized.EndsWith(suffix, StringComparison.Ordinal) &&
                normalized.Length > suffix.Length)
            {
                var prevChar = normalized[normalized.Length - suffix.Length - 1];
                if (char.IsDigit(prevChar) || prevChar == ' ' || prevChar == '-' || prevChar == '.')
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool ContainsAnyKeyword(string text, IEnumerable<string> keywords)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var keyword in keywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasMaterialUnit(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var tokens = text.Trim().Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            if (MaterialUnits.Contains(token.ToLowerInvariant()))
            {
                return true;
            }
        }

        return false;
    }

    private static string FillIfEmpty(string current, string? mapped) =>
        string.IsNullOrWhiteSpace(current) && !string.IsNullOrWhiteSpace(mapped) ? mapped : current;
}
