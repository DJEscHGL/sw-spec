using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Результат обработки групповой спецификации по ГОСТ 2.106-96 (Варианты А, Б, В, Г).
/// </summary>
public sealed class GroupSpecificationResult
{
    public SpecificationFormType FormType { get; init; }

    /// <summary>Включенные в спецификацию исполнения в порядке возрастания суффикса (00, 01, 02...).</summary>
    public List<ConfigurationData> ActiveConfigurations { get; init; } = new();

    /// <summary>Постоянные данные (одинаковы во всех исполнениях), сгруппированные по разделам.</summary>
    public Dictionary<SectionType, List<SpecificationRow>> CommonSections { get; init; } = new();

    /// <summary>Переменные данные по исполнениям (для Вариантов А и В): ключ — заголовок исполнения.</summary>
    public List<ConfigurationVariableBlock> VariableBlocks { get; init; } = new();

    /// <summary>Сводные табличные разделы с колонками количеств по исполнениям (для Вариантов Б и Г).</summary>
    public Dictionary<SectionType, List<SpecificationRow>> MatrixSections { get; init; } = new();

    /// <summary>Разбиение списка исполнений на блоки по 10 колонок (требование ГОСТ 2.106 для Варианта Б).</summary>
    public List<List<ConfigurationData>> ConfigurationColumnBlocks { get; init; } = new();
}

/// <summary>
/// Блок переменных данных для одного конкретного исполнения (используется в Вариантах А и В).
/// </summary>
public sealed class ConfigurationVariableBlock
{
    public ConfigurationData Configuration { get; init; } = new();
    public string HeaderTitle { get; init; } = string.Empty;
    public Dictionary<SectionType, List<SpecificationRow>> Sections { get; init; } = new();
}

/// <summary>
/// Процессор групповых спецификаций по ГОСТ 2.106-96 (Варианты А, Б, В, Г).
/// Разделяет компоненты на постоянные и переменные данные, вычисляет матрицу количеств по исполнениям.
/// </summary>
public sealed class ConfigurationProcessor
{
    /// <summary>Максимальное число граф «Кол. на исполнение» на одном листе Варианта Б по ГОСТ 2.106-96.</summary>
    public const int MaxColumnsPerVariantBBlock = 10;

    private readonly EskdClassifier _classifier;
    private readonly SortEngine _sortEngine;

    public ConfigurationProcessor(EskdClassifier? classifier = null, SortEngine? sortEngine = null)
    {
        _classifier = classifier ?? new EskdClassifier();
        _sortEngine = sortEngine ?? new SortEngine();
    }

    /// <summary>
    /// Формирует структуру групповой спецификации (постоянные и переменные данные, матрица количеств)
    /// по выбранному варианту бланка (А, Б, В, Г).
    /// </summary>
    public GroupSpecificationResult Process(
        IEnumerable<ComponentItem> components,
        IEnumerable<ConfigurationData> configurations,
        SpecificationFormType formType,
        string baseDesignation = "")
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(configurations);

        var activeConfigs = configurations
            .Where(c => c != null && c.IncludeInSpecification)
            .OrderBy(c => c.IsBase ? 0 : 1)
            .ThenBy(c => c.Suffix, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (activeConfigs.Count == 0)
        {
            activeConfigs.Add(new ConfigurationData
            {
                Name        = "По умолчанию",
                Suffix      = "00",
                Designation = baseDesignation,
                IsBase      = true
            });
        }

        // Агрегируем компоненты по (Section, GroupKey) и собираем количества по каждой конфигурации
        var aggregated = new Dictionary<string, AggregatedComponent>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in components)
        {
            if (item == null || !_classifier.ShouldIncludeInSpecification(item))
            {
                continue;
            }

            _classifier.ApplyPropertyMappings(item);
            var cls = _classifier.Classify(item);
            var key = item.GetGroupingKey(cls.Section);

            if (!aggregated.TryGetValue(key, out var agg))
            {
                agg = new AggregatedComponent(item, cls.Section, cls.ResolvedFormat, key);
                aggregated[key] = agg;
            }

            // Извлекаем количество для каждого активного исполнения
            foreach (var cfg in activeConfigs)
            {
                var qty = ResolveQuantityForConfig(item, cfg, key);
                var colKey = cfg.GetColumnHeader();
                if (agg.QuantitiesByConfig.TryGetValue(colKey, out var existing))
                {
                    agg.QuantitiesByConfig[colKey] = existing + qty;
                }
                else
                {
                    agg.QuantitiesByConfig[colKey] = qty;
                }
            }
        }

        var commonSections = CreateEmptySectionMap();
        var matrixSections = CreateEmptySectionMap();
        var variableBlocks = activeConfigs.Select(cfg => new ConfigurationVariableBlock
        {
            Configuration = cfg,
            HeaderTitle   = BuildExecutionHeaderTitle(baseDesignation, cfg),
            Sections      = CreateEmptySectionMap()
        }).ToList();

        // Разделяем на постоянные и переменные данные
        foreach (var agg in aggregated.Values)
        {
            var values = activeConfigs
                .Select(c => agg.QuantitiesByConfig.TryGetValue(c.GetColumnHeader(), out var q) ? q : 0.0)
                .ToList();

            var presentAnywhere = values.Any(v => v > 0.0) || agg.Section == SectionType.Documentation;
            if (!presentAnywhere)
            {
                continue;
            }

            var isCommon = agg.Section == SectionType.Documentation
                ? values.All(v => v > 0.0) || values.All(v => v == 0.0)
                : values.All(v => v > 0.0 && Math.Abs(v - values[0]) < 1e-9);

            if (formType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG)
            {
                // В Вариантах Б и Г каждая позиция представлена одной строкой с матрицей количеств по исполнениям
                var row = BuildMatrixRow(agg, activeConfigs);
                matrixSections[agg.Section].Add(row);

                if (isCommon)
                {
                    commonSections[agg.Section].Add(BuildSingleRow(agg, values[0]));
                }
            }
            else
            {
                // Варианты А и В: постоянные данные — в основную часть, переменные — по блокам исполнений
                if (isCommon)
                {
                    commonSections[agg.Section].Add(BuildSingleRow(agg, values[0]));
                }
                else
                {
                    for (var i = 0; i < activeConfigs.Count; i++)
                    {
                        var qty = values[i];
                        if (qty <= 0.0)
                        {
                            continue;
                        }

                        var varRow = BuildSingleRow(agg, qty);
                        varRow.ExecutionSuffix = activeConfigs[i].GetColumnHeader();
                        variableBlocks[i].Sections[agg.Section].Add(varRow);
                    }
                }
            }
        }

        // Сортируем все разделы по правилам ГОСТ 2.106
        SortSectionMap(commonSections);
        SortSectionMap(matrixSections);
        foreach (var block in variableBlocks)
        {
            SortSectionMap(block.Sections);
        }

        // Разбиение исполнений на блоки по 10 колонок (для Варианта Б)
        var columnBlocks = new List<List<ConfigurationData>>();
        for (var i = 0; i < activeConfigs.Count; i += MaxColumnsPerVariantBBlock)
        {
            columnBlocks.Add(activeConfigs.Skip(i).Take(MaxColumnsPerVariantBBlock).ToList());
        }

        return new GroupSpecificationResult
        {
            FormType                  = formType,
            ActiveConfigurations      = activeConfigs,
            CommonSections            = commonSections,
            VariableBlocks            = variableBlocks,
            MatrixSections            = matrixSections,
            ConfigurationColumnBlocks = columnBlocks
        };
    }

    /// <summary>
    /// Переносит результат групповой обработки в разделы <see cref="SpecificationDocument"/>.
    /// </summary>
    public void ApplyToDocument(
        SpecificationDocument document,
        GroupSpecificationResult result,
        Dictionary<SectionType, int>? reserveBySection = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(result);

        document.FormType       = result.FormType;
        document.Configurations = result.ActiveConfigurations;
        document.Sections.Clear();

        if (result.FormType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG)
        {
            foreach (SectionType secType in Enum.GetValues(typeof(SectionType)))
            {
                var rows = result.MatrixSections[secType];
                if (rows.Count == 0)
                {
                    continue;
                }

                var section = document.GetOrCreateSection(secType);
                if (reserveBySection != null && reserveBySection.TryGetValue(secType, out var res))
                {
                    section.ReservePositions = res;
                }

                section.Rows.AddRange(rows);
            }

            return;
        }

        // Варианты А и В: сначала постоянные данные по разделам
        foreach (SectionType secType in Enum.GetValues(typeof(SectionType)))
        {
            var rows = result.CommonSections[secType];
            if (rows.Count == 0)
            {
                continue;
            }

            var section = document.GetOrCreateSection(secType);
            if (reserveBySection != null && reserveBySection.TryGetValue(secType, out var res))
            {
                section.ReservePositions = res;
            }

            section.Rows.AddRange(rows);
        }

        // Затем переменные данные для исполнений
        var hasAnyVariable = result.VariableBlocks.Any(b => b.Sections.Values.Any(list => list.Count > 0));
        if (!hasAnyVariable)
        {
            return;
        }

        var variableContainer = new SpecificationSection
        {
            SectionType            = SectionType.Kits,
            IsVariableDataSection  = true,
            Title                  = document.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                ? "Variable data for configurations"
                : "Переменные данные для исполнений",
            EmptyLinesAfterHeader  = 1,
            EmptyLinesAfterSection = 1,
            ReservePositions       = 0
        };

        foreach (var block in result.VariableBlocks)
        {
            var blockHasRows = block.Sections.Values.Any(list => list.Count > 0);
            if (!blockHasRows)
            {
                continue;
            }

            variableContainer.Rows.Add(SpecificationRow.CreateConfigurationHeader(
                block.HeaderTitle,
                block.Configuration.GetColumnHeader()));

            foreach (SectionType secType in Enum.GetValues(typeof(SectionType)))
            {
                var secRows = block.Sections[secType];
                if (secRows.Count == 0)
                {
                    continue;
                }

                variableContainer.Rows.Add(SpecificationRow.CreateSectionHeader(secType, languageCode: document.Language));
                variableContainer.Rows.AddRange(secRows);
            }
        }

        document.Sections.Add(variableContainer);
    }

    private static double ResolveQuantityForConfig(ComponentItem item, ConfigurationData cfg, string groupKey)
    {
        // 1. Проверяем словарь количеств в самой конфигурации (по Id или GroupKey)
        if (cfg.ComponentQuantities.TryGetValue(item.Id, out var fromCfgById))
        {
            return Math.Max(0.0, fromCfgById);
        }

        if (cfg.ComponentQuantities.TryGetValue(groupKey, out var fromCfgByKey))
        {
            return Math.Max(0.0, fromCfgByKey);
        }

        // 2. Проверяем словарь ConfigurationQuantities на компоненте (по Name или Suffix)
        if (item.ConfigurationQuantities.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(cfg.Name) &&
                item.ConfigurationQuantities.TryGetValue(cfg.Name, out var byName))
            {
                return Math.Max(0.0, byName);
            }

            var header = cfg.GetColumnHeader();
            if (item.ConfigurationQuantities.TryGetValue(header, out var byHeader))
            {
                return Math.Max(0.0, byHeader);
            }

            if (!string.IsNullOrWhiteSpace(cfg.Suffix) &&
                item.ConfigurationQuantities.TryGetValue(cfg.Suffix, out var bySuffix))
            {
                return Math.Max(0.0, bySuffix);
            }

            if (!string.IsNullOrWhiteSpace(cfg.Suffix) &&
                item.ConfigurationQuantities.TryGetValue("-" + cfg.Suffix.TrimStart('-'), out var byDashSuffix))
            {
                return Math.Max(0.0, byDashSuffix);
            }

            // Если у компонента явно задана карта конфигураций, но текущей в ней нет — значит в этом исполнении компонент отсутствует
            return 0.0;
        }

        // 3. Fallback: используется одинаковое базовое количество во всех исполнениях
        return Math.Max(0.0, item.Quantity);
    }

    private static SpecificationRow BuildSingleRow(AggregatedComponent agg, double qty)
    {
        var qtyText = FormatQuantity(agg.Section, qty, agg.Item.Unit);
        var noteText = BuildNote(agg.Section, agg.Item.Note, qty, agg.Item.Unit);

        var row = SpecificationRow.CreateComponent(
            section: agg.Section,
            format: agg.ResolvedFormat,
            zone: agg.Item.Zone,
            position: agg.Item.Position?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            designation: agg.Item.Designation,
            name: agg.Item.Name,
            quantity: qtyText,
            note: noteText,
            sourceComponentId: agg.Item.Id);

        row.NumericQuantity    = qty > 0 ? qty : null;
        row.GroupKey           = agg.GroupKey;
        row.PositionDirective  = agg.Item.PositionDirective;
        row.IsPositionLocked   = agg.Item.IsPositionLocked;
        row.CadFilePath        = agg.Item.FilePath;
        row.CadConfiguration   = agg.Item.ConfigurationName;
        row.IsSolidWorksLinked = !string.IsNullOrWhiteSpace(agg.Item.FilePath);
        return row;
    }

    private static SpecificationRow BuildMatrixRow(AggregatedComponent agg, List<ConfigurationData> configs)
    {
        var baseQty = agg.QuantitiesByConfig.TryGetValue(configs[0].GetColumnHeader(), out var q0) ? q0 : 0.0;
        var row = BuildSingleRow(agg, baseQty);

        foreach (var cfg in configs)
        {
            var colKey = cfg.GetColumnHeader();
            var qty = agg.QuantitiesByConfig.TryGetValue(colKey, out var q) ? q : 0.0;
            if (agg.Section == SectionType.Documentation)
            {
                row.ConfigurationQuantities[colKey] = string.Empty;
            }
            else
            {
                row.ConfigurationQuantities[colKey] = qty > 0.0
                    ? FormatNumeric(qty)
                    : "-";
            }
        }

        return row;
    }

    private static string BuildExecutionHeaderTitle(string baseDesignation, ConfigurationData cfg)
    {
        if (!string.IsNullOrWhiteSpace(cfg.Designation))
        {
            return cfg.Designation.Trim();
        }

        var suffix = cfg.GetColumnHeader();
        if (string.IsNullOrWhiteSpace(baseDesignation))
        {
            return cfg.IsBase || suffix == "00" ? "Основное исполнение" : $"-{suffix}";
        }

        return cfg.IsBase || suffix == "00"
            ? baseDesignation.Trim()
            : $"{baseDesignation.Trim()}-{suffix}";
    }

    private static string FormatQuantity(SectionType section, double qty, string unit)
    {
        if (section == SectionType.Documentation)
        {
            return string.Empty;
        }

        if (section == SectionType.Materials && !string.IsNullOrWhiteSpace(unit))
        {
            // Для материалов с массой/длиной по ГОСТ 2.106 количество указывается в графе «Примечание» (например «1.2 кг»)
            return string.Empty;
        }

        return qty > 0 ? FormatNumeric(qty) : string.Empty;
    }

    private static string BuildNote(SectionType section, string existingNote, double qty, string unit)
    {
        if (section == SectionType.Materials && !string.IsNullOrWhiteSpace(unit) && qty > 0)
        {
            var formatted = $"{FormatNumeric(qty)} {unit.Trim()}";
            return string.IsNullOrWhiteSpace(existingNote)
                ? formatted
                : $"{formatted}; {existingNote.Trim()}";
        }

        return existingNote ?? string.Empty;
    }

    private static string FormatNumeric(double value)
    {
        if (Math.Abs(value - Math.Round(value)) < 1e-9)
        {
            return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static Dictionary<SectionType, List<SpecificationRow>> CreateEmptySectionMap()
    {
        var map = new Dictionary<SectionType, List<SpecificationRow>>();
        foreach (SectionType sec in Enum.GetValues(typeof(SectionType)))
        {
            map[sec] = new List<SpecificationRow>();
        }

        return map;
    }

    private void SortSectionMap(Dictionary<SectionType, List<SpecificationRow>> map)
    {
        foreach (SectionType sec in Enum.GetValues(typeof(SectionType)))
        {
            if (map[sec].Count > 1)
            {
                map[sec] = _sortEngine.SortSectionRows(sec, map[sec]);
            }
        }
    }

    private sealed class AggregatedComponent
    {
        public ComponentItem Item { get; }
        public SectionType Section { get; }
        public string ResolvedFormat { get; }
        public string GroupKey { get; }
        public Dictionary<string, double> QuantitiesByConfig { get; } = new(StringComparer.OrdinalIgnoreCase);

        public AggregatedComponent(ComponentItem item, SectionType section, string resolvedFormat, string groupKey)
        {
            Item           = item;
            Section        = section;
            ResolvedFormat = resolvedFormat;
            GroupKey       = groupKey;
        }
    }
}
