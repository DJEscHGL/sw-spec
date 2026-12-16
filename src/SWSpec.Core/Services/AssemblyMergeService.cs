using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Сервис классификации, группировки и интеллектуального слияния (Smart Merge) снимка сборки SolidWorks
/// в документ или таблицу спецификации с соблюдением правил встроенных шаблонов <c>swTemplates</c>,
/// распознавания SolidWorks Toolbox и полной защиты заблокированных строк (<see cref="SpecificationRow.IsRowLocked"/>).
/// </summary>
public sealed class AssemblyMergeService
{
    private const string AssemblyDrawingSuffix = "СБ";
    private const string AssemblyDrawingDefaultName = "Сборочный чертеж";

    private GroupsConfig _groups;
    private PropertyMappingConfig _propertyMappings;
    private MaterialsDatabase _materials;

    /// <summary>
    /// Создаёт сервис слияния сборки с конфигурацией по умолчанию или загруженными справочниками из <c>config/</c>.
    /// </summary>
    public AssemblyMergeService(
        GroupsConfig? groups = null,
        PropertyMappingConfig? propertyMappings = null,
        MaterialsDatabase? materials = null)
    {
        _groups           = groups ?? GroupsConfig.CreateDefault();
        _propertyMappings = propertyMappings ?? PropertyMappingConfig.CreateDefault();
        _materials        = materials ?? new MaterialsDatabase();
    }

    /// <summary>Активные правила классификации разделов (<c>groups.json</c>).</summary>
    public GroupsConfig Groups => _groups;

    /// <summary>Активная карта свойств SolidWorks (<c>property_mappings.json</c>).</summary>
    public PropertyMappingConfig PropertyMappings => _propertyMappings;

    /// <summary>Активный справочник материалов (<c>materials.json</c>).</summary>
    public MaterialsDatabase Materials => _materials;

    /// <summary>Обновляет подключенные в runtime справочники конфигурации.</summary>
    public void Configure(
        GroupsConfig? groups,
        PropertyMappingConfig? propertyMappings,
        MaterialsDatabase? materials)
    {
        _groups           = groups ?? GroupsConfig.CreateDefault();
        _propertyMappings = propertyMappings ?? PropertyMappingConfig.CreateDefault();
        _materials        = materials ?? new MaterialsDatabase();
    }

    private sealed class IncomingRowSpec
    {
        public SectionType Section { get; init; }
        public string Format { get; init; } = string.Empty;
        public string Designation { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public int Quantity { get; set; }
        public string Note { get; init; } = string.Empty;
        public string CadFilePath { get; init; } = string.Empty;
        public string CadConfiguration { get; init; } = string.Empty;
        public bool IsAssemblyDrawingDoc { get; init; }
    }

    /// <summary>
    /// Выполняет Smart Merge снимка сборки <paramref name="snapshot"/> в корневой документ <see cref="SpecificationDocument"/>.
    /// Обновляет основную надпись (штамп), строку «Сборочный чертеж», разделы и пересчитывает страницы.
    /// </summary>
    public AssemblyMergeResult MergeIntoDocument(
        SpecificationDocument document,
        SwAssemblySnapshot snapshot,
        StampProfile? activeStampProfile = null,
        bool removeAllMissingCadComponents = true)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(snapshot);

        var flatRows = document.GetAllFlatRows();
        var (mergedRows, result) = MergeFlatRows(
            flatRows,
            document.Stamp,
            snapshot,
            activeStampProfile,
            removeAllMissingCadComponents,
            document.ManualSectionOverrides);

        document.SourceAssemblyPath  = snapshot.FilePath ?? string.Empty;
        document.ActiveConfiguration = snapshot.ActiveConfiguration ?? string.Empty;
        document.SolidWorksVersion   = snapshot.SolidWorksVersion ?? string.Empty;
        document.LastSyncedAt        = DateTime.Now;
        if (activeStampProfile != null && !string.IsNullOrWhiteSpace(activeStampProfile.ProfileName))
        {
            document.ProfileName = activeStampProfile.ProfileName;
        }

        RebuildDocumentSectionsFromFlatRows(document, mergedRows);

        var pagination = new PaginationEngine(document.Pagination);
        document.Pages = pagination.PaginateFlatRows(mergedRows, document.Stamp);
        document.Stamp.SheetNumber = 1;
        document.Stamp.TotalSheets = document.Pages.Count;

        return result;
    }

    /// <summary>
    /// Выполняет Smart Merge снимка сборки <paramref name="snapshot"/> в плоский список строк таблицы
    /// (сохраняя все ручные, пустые, резервные и заблокированные строки) и обновляет <paramref name="stamp"/>.
    /// </summary>
    public (List<SpecificationRow> MergedRows, AssemblyMergeResult Result) MergeFlatRows(
        IEnumerable<SpecificationRow> existingFlatRows,
        StampData stamp,
        SwAssemblySnapshot snapshot,
        StampProfile? activeStampProfile = null,
        bool removeAllMissingCadComponents = true,
        IReadOnlyDictionary<string, SectionType>? manualSectionOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(existingFlatRows);
        ArgumentNullException.ThrowIfNull(stamp);
        ArgumentNullException.ThrowIfNull(snapshot);

        // 1. Обновление штампа (обозначение и наименование — из корневой сборки; подписанты/организация/литеры — из активного профиля)
        ApplyRootStamp(stamp, snapshot, activeStampProfile);

        // 2. Классификация и группировка компонентов 1-го уровня + формирование авто-строки «Сборочный чертеж»
        var (incomingItems, unclassified) = BuildIncomingItems(snapshot, manualSectionOverrides);

        // 3. Smart Merge с защитой ручных строк и автоудалением удаленных из 3D деталей.
        // Предварительно сворачиваем WrappedContinuation у разблокированных CAD-строк, чтобы при повторном чтении
        // перенесённые хвосты не оставались сиротами и не дублировались после следующего «Оформить».
        var working = PrepareRowsForMerge(existingFlatRows);
        var consumedIncoming = new HashSet<int>();

        int addedCount = 0;
        int updatedCount = 0;
        int removedCount = 0;
        int skippedLockedCount = 0;

        // Проход A: Отмечаем сматченные заблокированные строки (IsRowLocked == true).
        foreach (var row in working)
        {
            if (!row.IsRowLocked || row.Kind != RowKind.Component)
            {
                continue;
            }

            var matchIdx = FindMatchingIncomingIndex(row, incomingItems, consumedIncoming);
            if (matchIdx >= 0)
            {
                consumedIncoming.Add(matchIdx);
                skippedLockedCount++;
            }
        }

        // Проход B: Обновляем строки на месте (или переносим при смене раздела) или удаляем отсутствующие в 3D-сборке детали.
        var afterUpdates = new List<SpecificationRow>(working.Count + incomingItems.Count);
        var movedSectionRows = new List<SpecificationRow>();
        foreach (var row in working)
        {
            if (row.Kind != RowKind.Component || !IsCadBoundRow(row))
            {
                // Заголовки разделов, пустые, резервные и чисто ручные (не-CAD) строки сохраняются
                afterUpdates.Add(row);
                continue;
            }

            if (row.IsRowLocked)
            {
                // Заблокированные замком строки защищены и сохраняются без изменений
                afterUpdates.Add(row);
                continue;
            }

            var matchIdx = FindMatchingIncomingIndex(row, incomingItems, consumedIncoming);
            if (matchIdx >= 0)
            {
                consumedIncoming.Add(matchIdx);
                var incoming = incomingItems[matchIdx];
                var sectionChanged = row.Section != incoming.Section;
                ApplyIncomingToRow(row, incoming);

                if (sectionChanged)
                {
                    if (!row.IsPositionLocked)
                    {
                        row.Position = string.Empty;
                        row.PositionNumber = null;
                    }
                    movedSectionRows.Add(row);
                }
                else
                {
                    afterUpdates.Add(row);
                }
                updatedCount++;
            }
            else
            {
                // Деталь удалена из CAD
                removedCount++;
            }
        }

        // Вставляем строки, у которых изменился «Раздел» в SolidWorks, под заголовок нового раздела
        foreach (var moved in movedSectionRows)
        {
            InsertRowIntoSection(afterUpdates, moved);
        }

        // Проход C: Вставляем новые (не сматченные) входящие компоненты в их разделы по порядку ГОСТ 2.106 (1..8).
        for (int i = 0; i < incomingItems.Count; i++)
        {
            if (consumedIncoming.Contains(i))
            {
                continue;
            }

            var spec = incomingItems[i];
            var createdRow = CreateCoreRowFromIncoming(spec);
            InsertRowIntoSection(afterUpdates, createdRow);
            addedCount++;
        }

        // Пересчет сквозных индексов строк
        for (int i = 0; i < afterUpdates.Count; i++)
        {
            afterUpdates[i].RowIndex = i + 1;
        }

        var result = new AssemblyMergeResult
        {
            AddedCount             = addedCount,
            UpdatedCount           = updatedCount,
            RemovedCount           = removedCount,
            SkippedLockedCount     = skippedLockedCount,
            UnclassifiedComponents = unclassified
        };

        return (afterUpdates, result);
    }

    private static void ApplyRootStamp(StampData stamp, SwAssemblySnapshot snapshot, StampProfile? activeStampProfile)
    {
        if (!string.IsNullOrWhiteSpace(snapshot.Designation))
        {
            stamp.Designation = snapshot.Designation.Trim();
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Name))
        {
            stamp.Name = snapshot.Name.Trim();
        }

        activeStampProfile?.ApplyTo(stamp, overwriteExisting: true);
    }

    private (List<IncomingRowSpec> Incoming, List<UnclassifiedComponentInfo> Unclassified) BuildIncomingItems(
        SwAssemblySnapshot snapshot,
        IReadOnlyDictionary<string, SectionType>? manualSectionOverrides)
    {
        var grouped = new Dictionary<string, IncomingRowSpec>(StringComparer.OrdinalIgnoreCase);
        var orderedKeys = new List<string>();
        var unclassifiedMap = new Dictionary<string, UnclassifiedAccumulator>(StringComparer.OrdinalIgnoreCase);
        var unclassifiedOrder = new List<string>();

        // Авто-строка в разделе «Документация»: Обозначение + "СБ" / "Сборочный чертеж"
        var rootDesig = (snapshot.Designation ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(rootDesig))
        {
            var sbDesig = rootDesig.EndsWith(AssemblyDrawingSuffix, StringComparison.OrdinalIgnoreCase)
                ? rootDesig
                : rootDesig + AssemblyDrawingSuffix;

            var docItem = new IncomingRowSpec
            {
                Section              = SectionType.Documentation,
                Format               = (snapshot.Format ?? string.Empty).Trim(),
                Designation          = sbDesig,
                Name                 = AssemblyDrawingDefaultName,
                Quantity             = 0,
                Note                 = string.Empty,
                CadFilePath          = (snapshot.FilePath ?? string.Empty).Trim(),
                CadConfiguration     = (snapshot.ActiveConfiguration ?? string.Empty).Trim(),
                IsAssemblyDrawingDoc = true
            };

            var docKey = BuildGroupKey(docItem.Section, docItem.Designation, docItem.Name, docItem.Format, docItem.Note);
            grouped[docKey] = docItem;
            orderedKeys.Add(docKey);
        }

        if (snapshot.Components != null)
        {
            foreach (var comp in snapshot.Components)
            {
                if (comp == null || comp.IsEnvelope || comp.IsSuppressed || comp.IsExcludedFromBom)
                {
                    continue;
                }

                var qty = Math.Max(1, comp.Quantity);
                var rawSection = (comp.SectionRaw ?? string.Empty).Trim();
                var hasValidSection = SectionTypeExtensions.TryParseSection(rawSection, out var parsedSection);
                var isToolboxItem = comp.IsToolbox || comp.FileNameAsProductName;

                if (!hasValidSection &&
                    !isToolboxItem &&
                    TryResolveManualOverride(comp.FilePath, manualSectionOverrides, out var overrideSection))
                {
                    hasValidSection = true;
                    parsedSection = overrideSection;
                }

                if (!hasValidSection && !isToolboxItem)
                {
                    var displayName = ResolveUnclassifiedDisplayName(comp);
                    var reason = string.IsNullOrWhiteSpace(rawSection)
                        ? "Отсутствует свойство «Раздел»"
                        : $"Неизвестное значение свойства «Раздел»: «{rawSection}»";

                    var uKey = $"{(comp.FilePath ?? string.Empty).Trim()}|{(comp.Configuration ?? string.Empty).Trim()}|{displayName}";
                    if (!unclassifiedMap.TryGetValue(uKey, out var acc))
                    {
                        acc = new UnclassifiedAccumulator
                        {
                            FilePath      = (comp.FilePath ?? string.Empty).Trim(),
                            DisplayName   = displayName,
                            Configuration = (comp.Configuration ?? string.Empty).Trim(),
                            Reason        = reason
                        };
                        unclassifiedMap[uKey] = acc;
                        unclassifiedOrder.Add(uKey);
                    }

                    acc.Quantity += qty;
                    continue;
                }

                var targetSection = hasValidSection ? parsedSection : SectionType.StandardProducts;
                var resolvedName = ResolveComponentName(comp, isToolboxItem);
                var resolvedFormat = (comp.Format ?? string.Empty).Trim();
                var resolvedDesig = (comp.Designation ?? string.Empty).Trim();
                var resolvedNote = (comp.Note ?? string.Empty).Trim();

                var key = BuildGroupKey(targetSection, resolvedDesig, resolvedName, resolvedFormat, resolvedNote);
                if (grouped.TryGetValue(key, out var existing))
                {
                    existing.Quantity += qty;
                }
                else
                {
                    grouped[key] = new IncomingRowSpec
                    {
                        Section          = targetSection,
                        Format           = resolvedFormat,
                        Designation      = resolvedDesig,
                        Name             = resolvedName,
                        Quantity         = qty,
                        Note             = resolvedNote,
                        CadFilePath      = (comp.FilePath ?? string.Empty).Trim(),
                        CadConfiguration = (comp.Configuration ?? string.Empty).Trim()
                    };
                    orderedKeys.Add(key);
                }
            }
        }

        var incomingList = orderedKeys
            .Select(k => grouped[k])
            .OrderBy(x => (int)x.Section)
            .ToList();

        var unclassifiedList = unclassifiedOrder
            .Select(k => unclassifiedMap[k])
            .Select(a => new UnclassifiedComponentInfo
            {
                FilePath      = a.FilePath,
                DisplayName   = a.DisplayName,
                Configuration = a.Configuration,
                Quantity      = a.Quantity,
                Reason        = a.Reason
            })
            .ToList();

        return (incomingList, unclassifiedList);
    }

    private sealed class UnclassifiedAccumulator
    {
        public string FilePath { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Configuration { get; init; } = string.Empty;
        public int Quantity { get; set; }
        public string Reason { get; init; } = string.Empty;
    }

    private static List<SpecificationRow> PrepareRowsForMerge(IEnumerable<SpecificationRow> existingFlatRows)
    {
        var working = new List<SpecificationRow>();
        foreach (var source in existingFlatRows)
        {
            var row = source.Clone();
            if (row.Kind == RowKind.WrappedContinuation &&
                working.Count > 0 &&
                working[^1].Kind == RowKind.Component &&
                IsCadBoundRow(working[^1]) &&
                !working[^1].IsRowLocked)
            {
                var parent = working[^1];
                parent.Designation = AppendWrappedPart(parent.Designation, row.Designation);
                parent.Name        = AppendWrappedPart(parent.Name, row.Name);
                parent.Note        = AppendWrappedPart(parent.Note, row.Note);
                continue;
            }

            working.Add(row);
        }

        return working;
    }

    private static string AppendWrappedPart(string current, string continuation)
    {
        var part = (continuation ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(part))
        {
            return current;
        }

        var head = (current ?? string.Empty).Trim();
        return string.IsNullOrEmpty(head) ? part : $"{head} {part}";
    }

    private static string ResolveComponentName(SwComponentSnapshot comp, bool isToolboxItem)
    {
        if (isToolboxItem &&
            !string.IsNullOrWhiteSpace(comp.Configuration) &&
            !IsDefaultConfigurationName(comp.Configuration) &&
            ContainsCyrillic(comp.Configuration) &&
            (!ContainsCyrillic(comp.Name) || comp.FileNameAsProductName && !ContainsCyrillic(comp.FileNameWithoutExt)))
        {
            return comp.Configuration.Trim();
        }

        if (comp.FileNameAsProductName && !string.IsNullOrWhiteSpace(comp.FileNameWithoutExt))
        {
            return comp.FileNameWithoutExt.Trim();
        }

        if (!string.IsNullOrWhiteSpace(comp.Name))
        {
            return comp.Name.Trim();
        }

        if (isToolboxItem &&
            !string.IsNullOrWhiteSpace(comp.Configuration) &&
            !IsDefaultConfigurationName(comp.Configuration))
        {
            return comp.Configuration.Trim();
        }

        return (comp.FileNameWithoutExt ?? string.Empty).Trim();
    }

    private static bool ContainsCyrillic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if ((ch >= '\u0410' && ch <= '\u044F') || ch == '\u0401' || ch == '\u0451')
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDefaultConfigurationName(string configuration)
    {
        var trimmed = configuration.Trim();
        return string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "По умолчанию", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveUnclassifiedDisplayName(SwComponentSnapshot comp)
    {
        if (!string.IsNullOrWhiteSpace(comp.Name))
        {
            return comp.Name.Trim();
        }

        if (!string.IsNullOrWhiteSpace(comp.FileNameWithoutExt))
        {
            return comp.FileNameWithoutExt.Trim();
        }

        if (!string.IsNullOrWhiteSpace(comp.Designation))
        {
            return comp.Designation.Trim();
        }

        return (comp.FilePath ?? string.Empty).Trim();
    }

    private static string BuildGroupKey(
        SectionType section,
        string designation,
        string name,
        string format,
        string note) =>
        $"{(int)section}|{designation.Trim()}|{name.Trim()}|{format.Trim()}|{note.Trim()}";

    private static int FindMatchingIncomingIndex(
        SpecificationRow row,
        List<IncomingRowSpec> incoming,
        HashSet<int> consumed)
    {
        // 1. Точное совпадение авто-строки «Сборочный чертеж» в разделе «Документация»
        if (row.Section == SectionType.Documentation)
        {
            for (int i = 0; i < incoming.Count; i++)
            {
                if (consumed.Contains(i) || !incoming[i].IsAssemblyDrawingDoc) continue;
                var inc = incoming[i];
                if (string.Equals(row.Designation.Trim(), inc.Designation, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(row.Name.Trim(), AssemblyDrawingDefaultName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(row.CadFilePath) &&
                     string.Equals(row.CadFilePath.Trim(), inc.CadFilePath, StringComparison.OrdinalIgnoreCase)))
                {
                    return i;
                }
            }
        }

        // 2. Совпадение по (CadFilePath, CadConfiguration) с нормализацией пути, затем по одному CadFilePath
        if (!string.IsNullOrWhiteSpace(row.CadFilePath))
        {
            var rowPath = NormalizePathForCompare(row.CadFilePath);
            var rowCfg = (row.CadConfiguration ?? string.Empty).Trim();
            for (int i = 0; i < incoming.Count; i++)
            {
                if (consumed.Contains(i)) continue;
                var inc = incoming[i];
                if (!string.IsNullOrWhiteSpace(inc.CadFilePath) &&
                    string.Equals(rowPath, NormalizePathForCompare(inc.CadFilePath), StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(rowCfg, inc.CadConfiguration, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            // Fallback: совпадает файл, но конфигурация изменилась или ранее была пустой
            for (int i = 0; i < incoming.Count; i++)
            {
                if (consumed.Contains(i)) continue;
                var inc = incoming[i];
                if (!string.IsNullOrWhiteSpace(inc.CadFilePath) &&
                    string.Equals(rowPath, NormalizePathForCompare(inc.CadFilePath), StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        // 3. Совпадение по логическому ключу (Section, Designation, Name)
        var rDesig = (row.Designation ?? string.Empty).Trim();
        var rName = (row.Name ?? string.Empty).Trim();
        for (int i = 0; i < incoming.Count; i++)
        {
            if (consumed.Contains(i)) continue;
            var inc = incoming[i];
            if (row.Section == inc.Section &&
                string.Equals(rDesig, inc.Designation, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(rName, inc.Name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsCadBoundRow(SpecificationRow row) =>
        row.IsSolidWorksLinked || !string.IsNullOrWhiteSpace(row.CadFilePath);

    private static bool TryResolveManualOverride(
        string? filePath,
        IReadOnlyDictionary<string, SectionType>? manualSectionOverrides,
        out SectionType section)
    {
        section = SectionType.Parts;
        if (manualSectionOverrides == null || manualSectionOverrides.Count == 0 || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = NormalizePathForCompare(filePath);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        if (manualSectionOverrides.TryGetValue(normalized, out section))
        {
            return true;
        }

        foreach (var pair in manualSectionOverrides)
        {
            if (string.Equals(NormalizePathForCompare(pair.Key), normalized, StringComparison.OrdinalIgnoreCase))
            {
                section = pair.Value;
                return true;
            }
        }

        return false;
    }

    private static string NormalizePathForCompare(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        var trimmed = path.Trim().Replace('/', '\\');
        try
        {
            if (System.IO.Path.IsPathRooted(trimmed))
            {
                trimmed = System.IO.Path.GetFullPath(trimmed);
            }
        }
        catch
        {
            // Сохраняем нормализованную строку при нестандартном формате пути.
        }

        return trimmed.TrimEnd('\\');
    }

    private static void ApplyIncomingToRow(SpecificationRow row, IncomingRowSpec spec)
    {
        row.Section            = spec.Section;
        row.Format             = spec.Format;
        row.Designation        = spec.Designation;
        row.Name               = spec.Name;
        row.Note               = spec.Note;
        row.CadFilePath        = spec.CadFilePath;
        row.CadConfiguration   = spec.CadConfiguration;
        row.IsSolidWorksLinked = true;
        row.GroupKey           = BuildGroupKey(spec.Section, spec.Designation, spec.Name, spec.Format, spec.Note);

        if (spec.Section == SectionType.Documentation)
        {
            row.Position        = string.Empty;
            row.PositionNumber  = null;
            row.Quantity        = string.Empty;
            row.NumericQuantity = null;
        }
        else
        {
            row.Quantity        = spec.Quantity.ToString(CultureInfo.InvariantCulture);
            row.NumericQuantity = spec.Quantity;
        }
    }

    private static SpecificationRow CreateCoreRowFromIncoming(IncomingRowSpec spec)
    {
        var qtyStr = spec.Section == SectionType.Documentation
            ? string.Empty
            : spec.Quantity.ToString(CultureInfo.InvariantCulture);

        var row = SpecificationRow.CreateComponent(
            section: spec.Section,
            format: spec.Format,
            designation: spec.Designation,
            name: spec.Name,
            quantity: qtyStr,
            note: spec.Note);

        row.CadFilePath        = spec.CadFilePath;
        row.CadConfiguration   = spec.CadConfiguration;
        row.IsSolidWorksLinked = true;
        row.GroupKey           = BuildGroupKey(spec.Section, spec.Designation, spec.Name, spec.Format, spec.Note);
        return row;
    }

    private static void InsertRowIntoSection(List<SpecificationRow> rows, SpecificationRow newRow)
    {
        // Ищем существующий заголовок целевого раздела
        int headerIdx = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == RowKind.SectionHeader && rows[i].Section == newRow.Section)
            {
                headerIdx = i;
                break;
            }
        }

        if (headerIdx >= 0)
        {
            // Находим конец этого раздела (до следующего заголовка раздела)
            int endIdx = rows.Count;
            for (int i = headerIdx + 1; i < rows.Count; i++)
            {
                if (rows[i].Kind == RowKind.SectionHeader)
                {
                    endIdx = i;
                    break;
                }
            }

            // Вставляем перед замыкающей пустой строкой-отступом (если раздел не последний)
            int insertAt = endIdx;
            if (endIdx < rows.Count && insertAt > headerIdx + 1 && rows[insertAt - 1].Kind == RowKind.Blank && !rows[insertAt - 1].IsRowLocked)
            {
                insertAt--;
            }

            rows.Insert(insertAt, newRow);
            return;
        }

        // Раздела еще нет — определяем позицию вставки по каноническому порядку ГОСТ 2.106 (1..8)
        int sectionInsertAt = rows.Count;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == RowKind.SectionHeader && (int)rows[i].Section > (int)newRow.Section)
            {
                sectionInsertAt = i;
                break;
            }
        }

        var block = new List<SpecificationRow>();
        if (sectionInsertAt > 0 && rows[sectionInsertAt - 1].Kind is not (RowKind.Blank or RowKind.Reserve))
        {
            block.Add(SpecificationRow.CreateBlank(rows[sectionInsertAt - 1].Section));
        }

        block.Add(SpecificationRow.CreateSectionHeader(newRow.Section));
        block.Add(SpecificationRow.CreateBlank(newRow.Section));
        block.Add(newRow);

        if (sectionInsertAt < rows.Count)
        {
            block.Add(SpecificationRow.CreateBlank(newRow.Section));
        }

        rows.InsertRange(sectionInsertAt, block);
    }

    private static void RebuildDocumentSectionsFromFlatRows(SpecificationDocument document, List<SpecificationRow> flatRows)
    {
        document.Sections.Clear();
        SpecificationSection? activeSection = null;
        foreach (var row in flatRows)
        {
            if (row.Kind == RowKind.SectionHeader)
            {
                activeSection = document.GetOrCreateSection(row.Section);
                if (!string.IsNullOrWhiteSpace(row.Name))
                {
                    activeSection.Title = row.Name;
                }
            }
            else if (row.Kind is RowKind.Component or RowKind.WrappedContinuation or RowKind.ConfigurationHeader or RowKind.VariableDataHeader)
            {
                activeSection ??= document.GetOrCreateSection(row.Section);
                activeSection.Rows.Add(row);
            }
        }
    }
}
