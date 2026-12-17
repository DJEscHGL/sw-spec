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
    /// Строки под замком (<see cref="SpecificationRow.IsRowLocked"/> или <see cref="SpecificationRow.IsPositionLocked"/>)
    /// сохраняют свои номера и размещаются с учетом зафиксированной позиции.
    /// </summary>
    public List<SpecificationRow> SortSectionRows(SectionType section, IEnumerable<SpecificationRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return SortWithLockedPositions(section, rows.ToList(), r => r);
    }

    /// <summary>
    /// Сортирует элементы внутри раздела, сохраняя строки с зафиксированной позицией или под замком
    /// на их зафиксированных местах, а остальные строки сортируя по правилам ГОСТ 2.106-96.
    /// </summary>
    public List<T> SortWithLockedPositions<T>(
        SectionType section,
        IReadOnlyList<T> items,
        Func<T, SpecificationRow> rowSelector)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(rowSelector);

        if (items.Count <= 1)
        {
            return items.ToList();
        }

        var comparer = CreateRowComparer(section);
        var locked = new List<(T Item, int Position, int OriginalIndex)>();
        var unlocked = new List<(T Item, SpecificationRow Core)>();
        int? minPosition = null;

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var core = rowSelector(item);
            if (core.PositionNumber.HasValue && (!minPosition.HasValue || core.PositionNumber.Value < minPosition.Value))
            {
                minPosition = core.PositionNumber.Value;
            }

            if ((core.IsRowLocked || core.IsPositionLocked) && core.PositionNumber.HasValue)
            {
                locked.Add((item, core.PositionNumber.Value, i));
            }
            else
            {
                unlocked.Add((item, core));
            }
        }

        unlocked.Sort((a, b) => comparer.Compare(a.Core, b.Core));

        if (locked.Count == 0)
        {
            return unlocked.Select(x => x.Item).ToList();
        }

        locked.Sort((a, b) =>
        {
            var cmp = a.Position.CompareTo(b.Position);
            return cmp != 0 ? cmp : a.OriginalIndex.CompareTo(b.OriginalIndex);
        });

        var result = new List<T>(items.Count);
        var currentPos = minPosition ?? 1;
        var lockedIdx = 0;
        var unlockedIdx = 0;

        while (lockedIdx < locked.Count || unlockedIdx < unlocked.Count)
        {
            if (lockedIdx < locked.Count && (locked[lockedIdx].Position <= currentPos || unlockedIdx >= unlocked.Count))
            {
                var fixedPos = locked[lockedIdx].Position;
                while (lockedIdx < locked.Count && locked[lockedIdx].Position == fixedPos)
                {
                    result.Add(locked[lockedIdx].Item);
                    lockedIdx++;
                }

                currentPos = Math.Max(currentPos + 1, fixedPos + 1);
            }
            else
            {
                result.Add(unlocked[unlockedIdx].Item);
                unlockedIdx++;
                currentPos++;
            }
        }

        return result;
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
    public static int CompareNatural(string? x, string? y) =>
        CompareNatural(x, y, underscoreAsSeparator: false);

    public static int CompareNatural(string? x, string? y, bool underscoreAsSeparator)
    {
        var a = (x ?? string.Empty).Trim();
        var b = (y ?? string.Empty).Trim();

        if (a.Length == 0 && b.Length == 0)
        {
            return 0;
        }

        bool IsSeparator(char ch) => char.IsWhiteSpace(ch) || (underscoreAsSeparator && ch == '_');

        int GetTokenRank(char ch) =>
            IsSeparator(ch) ? 0 : (char.IsDigit(ch) ? 1 : 2);

        var ia = 0;
        var ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            var rankA = GetTokenRank(a[ia]);
            var rankB = GetTokenRank(b[ib]);
            if (rankA != rankB)
            {
                return rankA.CompareTo(rankB);
            }

            if (rankA == 0)
            {
                while (ia < a.Length && IsSeparator(a[ia])) ia++;
                while (ib < b.Length && IsSeparator(b[ib])) ib++;
                continue;
            }

            if (rankA == 1)
            {
                var startA = ia;
                while (ia < a.Length && char.IsDigit(a[ia])) ia++;

                var startB = ib;
                while (ib < b.Length && char.IsDigit(b[ib])) ib++;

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
                while (ia < a.Length && !char.IsDigit(a[ia]) && !IsSeparator(a[ia])) ia++;

                var startB = ib;
                while (ib < b.Length && !char.IsDigit(b[ib]) && !IsSeparator(b[ib])) ib++;

                var textA = a.Substring(startA, ia - startA);
                var textB = b.Substring(startB, ib - startB);

                var cmp = CompareTextTokens(textA, textB);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
        }

        if (ia < a.Length) return 1;
        if (ib < b.Length) return -1;
        return 0;
    }

    private static int GetCharScriptRank(char ch)
    {
        if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) return 1;
        if ((ch >= 'А' && ch <= 'я') || ch == 'Ё' || ch == 'ё') return 2;
        return char.IsLetter(ch) ? 3 : 0;
    }

    private static int CompareTextTokens(string textA, string textB)
    {
        var len = Math.Min(textA.Length, textB.Length);
        for (var i = 0; i < len; i++)
        {
            var scriptA = GetCharScriptRank(textA[i]);
            var scriptB = GetCharScriptRank(textB[i]);
            if (scriptA != scriptB)
            {
                return scriptA.CompareTo(scriptB);
            }

            var cmp = string.Compare(textA, i, textB, i, 1, RussianCulture, CompareOptions.IgnoreCase);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return textA.Length.CompareTo(textB.Length);
    }

    /// <summary>
    /// Сравнивает отображаемые ключи вида <c>Обозначение_Наименование</c> или <c>Наименование</c> естественным порядком,
    /// трактуя <c>_</c> как разделитель уровня пробела, чтобы позиции без обозначения не уступали строкам с <c>_</c>,
    /// а базовое обозначение (<c>..._Якорь</c>) по-прежнему шло перед исполнениями (<c>...-01_Адаптер</c>).
    /// </summary>
    public static int CompareCompositeDisplayKey(string? x, string? y) =>
        CompareNatural(x, y, underscoreAsSeparator: true);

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

    public static int CompareByDesignationThenName(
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
