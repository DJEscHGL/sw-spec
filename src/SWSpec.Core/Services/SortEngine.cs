using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Движок сортировки строк спецификации по правилам ЕСКД (ГОСТ 2.106-96):
/// естественная сортировка обозначений, приоритет кодов документов, сортировка стандартных и прочих изделий по groups.json,
/// иерархическая сортировка материалов по materials.json.
/// </summary>
public sealed class SortEngine
{
    private static readonly string[] DocumentCodeOrder =
    {
        "СБ", "ВО", "ТЧ", "ГЧ", "МЧ", "УЧ", "ЭМ",
        "Э1", "Э2", "Э3", "Э4", "Э5", "Э6", "ПЭ3", "ПЭ4",
        "ТУ", "ПМ", "РР", "РЭ", "ПС", "ФО", "ВП", "ВЭ", "ВД"
    };

    private static readonly Regex StandardExtractRegex = new(
        @"\b(?<std>(ГОСТ(\s+Р|\s+ИСО|\s+МЭК)?|ОСТ|DIN|ISO|EN)\s*[\d\.\-]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly CultureInfo RussianCulture = CultureInfo.GetCultureInfo("ru-RU");

    private readonly GroupsConfig _groups;
    private readonly MaterialsDatabase _materials;

    public SortEngine(GroupsConfig? groups = null, MaterialsDatabase? materials = null)
    {
        _groups    = groups ?? GroupsConfig.CreateDefault();
        _materials = materials ?? new MaterialsDatabase();
    }

    /// <summary>
    /// Сортирует строки одного раздела спецификации согласно правилам ГОСТ 2.106-96.
    /// Некомпонентные строки сохраняются на своих позициях, если не указано иное.
    /// </summary>
    public List<SpecificationRow> SortSectionRows(SectionType section, IEnumerable<SpecificationRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var list = rows.ToList();
        var comparer = CreateRowComparer(section);
        list.Sort(comparer);
        return list;
    }

    /// <summary>
    /// Сортирует исходные компоненты внутри раздела перед формированием строк спецификации.
    /// </summary>
    public List<ComponentItem> SortComponents(SectionType section, IEnumerable<ComponentItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var list = items.ToList();
        list.Sort((a, b) => CompareItems(section, a.Designation, a.Name, a.Format, b.Designation, b.Name, b.Format));
        return list;
    }

    /// <summary>
    /// Создает компаратор строк для указанного раздела.
    /// </summary>
    public IComparer<SpecificationRow> CreateRowComparer(SectionType section) =>
        Comparer<SpecificationRow>.Create((a, b) =>
        {
            if (ReferenceEquals(a, b))
            {
                return 0;
            }

            if (a is null)
            {
                return -1;
            }

            if (b is null)
            {
                return 1;
            }

            return CompareItems(section, a.Designation, a.Name, a.Format, b.Designation, b.Name, b.Format);
        });

    /// <summary>
    /// Естественное (natural) сравнение строк с корректным числовым упорядочиванием
    /// (например, «АБВГ.002» &lt; «АБВГ.010», «Болт М6х20» &lt; «Болт М10х20»).
    /// </summary>
    public static int CompareNatural(string? x, string? y)
    {
        var a = (x ?? string.Empty).Trim();
        var b = (y ?? string.Empty).Trim();

        if (a.Length == 0 && b.Length == 0)
        {
            return 0;
        }

        var ia = 0;
        var ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            if (char.IsDigit(a[ia]) && char.IsDigit(b[ib]))
            {
                var startA = ia;
                while (ia < a.Length && char.IsDigit(a[ia]))
                {
                    ia++;
                }

                var startB = ib;
                while (ib < b.Length && char.IsDigit(b[ib]))
                {
                    ib++;
                }

                var numA = a.AsSpan(startA, ia - startA);
                var numB = b.AsSpan(startB, ib - startB);

                // Сравниваем числовое значение без ведущих нулей
                var trimA = numA.TrimStart('0');
                var trimB = numB.TrimStart('0');

                var lenCmp = trimA.Length.CompareTo(trimB.Length);
                if (lenCmp != 0)
                {
                    return lenCmp;
                }

                var valCmp = trimA.CompareTo(trimB, StringComparison.Ordinal);
                if (valCmp != 0)
                {
                    return valCmp;
                }

                // При равенстве числового значения: «01» идет перед «001» (меньше ведущих нулей -> первым, либо короче)
                if (numA.Length != numB.Length)
                {
                    return numA.Length.CompareTo(numB.Length);
                }
            }
            else
            {
                var startA = ia;
                while (ia < a.Length && !char.IsDigit(a[ia]))
                {
                    ia++;
                }

                var startB = ib;
                while (ib < b.Length && !char.IsDigit(b[ib]))
                {
                    ib++;
                }

                var textA = a.Substring(startA, ia - startA);
                var textB = b.Substring(startB, ib - startB);

                var cmp = string.Compare(textA, textB, RussianCulture, CompareOptions.IgnoreCase);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    private int CompareItems(
        SectionType section,
        string desigA, string nameA, string formatA,
        string desigB, string nameB, string formatB)
    {
        return section switch
        {
            SectionType.Documentation    => CompareDocumentation(desigA, nameA, desigB, nameB),
            SectionType.StandardProducts => CompareStandardProducts(nameA, desigA, nameB, desigB),
            SectionType.OtherProducts    => CompareOtherProducts(nameA, desigA, nameB, desigB),
            SectionType.Materials        => CompareMaterials(nameA, desigA, nameB, desigB),
            _                            => CompareByDesignationThenName(desigA, nameA, formatA, desigB, nameB, formatB)
        };
    }

    private static int CompareDocumentation(string desigA, string nameA, string desigB, string nameB)
    {
        var rankA = GetDocumentCodeRank(desigA);
        var rankB = GetDocumentCodeRank(desigB);
        var cmp = rankA.CompareTo(rankB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(desigA, desigB);
        return cmp != 0 ? cmp : CompareNatural(nameA, nameB);
    }

    private int CompareStandardProducts(string nameA, string desigA, string nameB, string desigB)
    {
        var sortBy = _groups.StandardProducts.SortBy ?? "NameThenStandard";
        if (string.Equals(sortBy, "CategoryThenName", StringComparison.OrdinalIgnoreCase))
        {
            var catA = _groups.FindStandardCategory(nameA)?.Id ?? int.MaxValue;
            var catB = _groups.FindStandardCategory(nameB)?.Id ?? int.MaxValue;
            var catCmp = catA.CompareTo(catB);
            if (catCmp != 0)
            {
                return catCmp;
            }
        }

        // ГОСТ 2.106: однородные группы по наименованию (Болт, Винт, Гайка, Шайба), затем по возрастанию номера стандарта, затем по параметрам (M6 < M8 < M10)
        var (baseA, stdA, paramsA) = ParseStandardProductName(nameA);
        var (baseB, stdB, paramsB) = ParseStandardProductName(nameB);

        var cmp = CompareNatural(baseA, baseB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(stdA, stdB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(paramsA, paramsB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(nameA, nameB);
        return cmp != 0 ? cmp : CompareNatural(desigA, desigB);
    }

    private int CompareOtherProducts(string nameA, string desigA, string nameB, string desigB)
    {
        var defaultNum = _groups.OtherProducts.DefaultGroupNumber;
        var grpA = _groups.FindOtherProductGroup(nameA)?.Number ?? defaultNum;
        var grpB = _groups.FindOtherProductGroup(nameB)?.Number ?? defaultNum;

        var cmp = grpA.CompareTo(grpB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(nameA, nameB);
        return cmp != 0 ? cmp : CompareNatural(desigA, desigB);
    }

    private int CompareMaterials(string nameA, string desigA, string nameB, string desigB)
    {
        var rankA = _materials.GetSortRank(nameA);
        var rankB = _materials.GetSortRank(nameB);

        var cmp = rankA.CategoryIndex.CompareTo(rankB.CategoryIndex);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = rankA.SubcategoryIndex.CompareTo(rankB.SubcategoryIndex);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = rankA.MaterialIndex.CompareTo(rankB.MaterialIndex);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(nameA, nameB);
        return cmp != 0 ? cmp : CompareNatural(desigA, desigB);
    }

    private static int CompareByDesignationThenName(
        string desigA, string nameA, string formatA,
        string desigB, string nameB, string formatB)
    {
        var emptyA = string.IsNullOrWhiteSpace(desigA);
        var emptyB = string.IsNullOrWhiteSpace(desigB);
        if (emptyA != emptyB)
        {
            return emptyA ? 1 : -1;
        }

        var cmp = CompareNatural(desigA, desigB);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = CompareNatural(nameA, nameB);
        return cmp != 0 ? cmp : CompareNatural(formatA, formatB);
    }

    private static int GetDocumentCodeRank(string? designation)
    {
        if (string.IsNullOrWhiteSpace(designation))
        {
            return int.MaxValue;
        }

        var upper = designation.Trim().ToUpperInvariant();
        for (var i = 0; i < DocumentCodeOrder.Length; i++)
        {
            if (upper.EndsWith(DocumentCodeOrder[i], StringComparison.Ordinal))
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    private static (string BaseType, string Standard, string Parameters) ParseStandardProductName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        var trimmed = fullName.Trim();
        var stdMatch = StandardExtractRegex.Match(trimmed);
        var standard = stdMatch.Success ? stdMatch.Groups["std"].Value.Trim() : string.Empty;
        var beforeStandard = stdMatch.Success ? trimmed[..stdMatch.Index].Trim() : trimmed;

        var firstSpace = beforeStandard.IndexOf(' ');
        if (firstSpace < 0)
        {
            return (beforeStandard, standard, string.Empty);
        }

        var baseType = beforeStandard[..firstSpace].Trim();
        var parameters = beforeStandard[(firstSpace + 1)..].Trim();
        return (baseType, standard, parameters);
    }
}
