using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Параметры построения спецификации в конвейере <see cref="SpecificationBuilderService"/>.
/// </summary>
public sealed class SpecificationBuildOptions
{
    public string Language { get; set; } = "ru-RU";
    public SpecificationFormType FormType { get; set; } = SpecificationFormType.Single;
    public StampData? Stamp { get; set; }
    public StampProfile? Profile { get; set; }
    public List<ConfigurationData>? Configurations { get; set; }
    public bool AutoWrapText { get; set; } = true;
    public bool MergeDuplicateComponents { get; set; } = true;
    public bool ApplySectionReserves { get; set; } = true;
    public double FontHeightMm { get; set; } = 3.5;
    public string SourceAssemblyPath { get; set; } = string.Empty;
    public string ActiveConfiguration { get; set; } = string.Empty;
}

/// <summary>
/// Высокоуровневый конвейер построения спецификации ЕСКД (ГОСТ 2.106-96):
/// Маппинг свойств -> Классификация -> Агрегация/Исполнения -> Сортировка -> Нумерация -> Перенос строк -> Пагинация.
/// </summary>
public sealed class SpecificationBuilderService
{
    private readonly AppSettings _settings;
    private readonly BlankDimensionsConfig _blankDimensions;
    private readonly EskdClassifier _classifier;
    private readonly SortEngine _sortEngine;
    private readonly PositionNumberingService _numbering;
    private readonly TextWrappingService _wrapping;
    private readonly PaginationEngine _pagination;
    private readonly ConfigurationProcessor _configProcessor;

    public SpecificationBuilderService(
        AppSettings? settings = null,
        GroupsConfig? groups = null,
        PropertyMappingConfig? propertyMappings = null,
        MaterialsDatabase? materials = null,
        BlankDimensionsConfig? blankDimensions = null)
    {
        _settings        = settings ?? new AppSettings();
        _blankDimensions = blankDimensions ?? BlankDimensionsConfig.CreateDefault();

        var grp = groups ?? GroupsConfig.CreateDefault();
        var map = propertyMappings ?? PropertyMappingConfig.CreateDefault();
        var mat = materials ?? new MaterialsDatabase();

        _classifier      = new EskdClassifier(grp, map, mat);
        _sortEngine      = new SortEngine(grp, mat);
        _numbering       = new PositionNumberingService();
        _wrapping        = new TextWrappingService();
        _pagination      = new PaginationEngine(_settings.Pagination);
        _configProcessor = new ConfigurationProcessor(_classifier, _sortEngine);
    }

    /// <summary>
    /// Строит полностью оформленный и разбитый на листы документ <see cref="SpecificationDocument"/>
    /// из списка компонентов сборки SolidWorks или ручного ввода.
    /// </summary>
    public SpecificationDocument Build(
        IEnumerable<ComponentItem> components,
        SpecificationBuildOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(components);
        var opts = options ?? new SpecificationBuildOptions();

        var doc = new SpecificationDocument
        {
            Language            = string.IsNullOrWhiteSpace(opts.Language) ? _settings.General.Language : opts.Language,
            FormType            = opts.FormType,
            SourceAssemblyPath  = opts.SourceAssemblyPath ?? string.Empty,
            ActiveConfiguration = opts.ActiveConfiguration ?? string.Empty,
            Stamp               = opts.Stamp?.Clone() ?? new StampData()
        };

        // 1. Применяем White-Label профиль (только для пустых граф штампа)
        opts.Profile?.ApplyTo(doc.Stamp, overwriteExisting: false);

        // Заполняем резервы по разделам из настроек
        var reserveMap = new Dictionary<SectionType, int>();
        foreach (SectionType secType in Enum.GetValues(typeof(SectionType)))
        {
            var reserve = opts.ApplySectionReserves ? _settings.Pagination.GetReservePositions(secType) : 0;
            reserveMap[secType] = reserve;
            doc.ReservePositionsBySection[secType] = reserve;
        }

        // 2. Ветвление: групповая спецификация (Варианты А, Б, В, Г) vs единичная спецификация
        if (opts.FormType != SpecificationFormType.Single &&
            opts.Configurations != null &&
            opts.Configurations.Count > 0)
        {
            var groupResult = _configProcessor.Process(
                components,
                opts.Configurations,
                opts.FormType,
                doc.Stamp.Designation);

            _configProcessor.ApplyToDocument(doc, groupResult, reserveMap);
        }
        else
        {
            BuildSingleSpecificationSections(doc, components, opts, reserveMap);
        }

        // 3. Сквозная нумерация позиций (с пропуском «Документации», резервами и директивами # / |N)
        _numbering.NumberDocument(doc, new PositionNumberingOptions
        {
            StartPosition              = 1,
            Step                       = 1,
            SharePositionForSameGroupKey = true,
            RespectLockedPositions     = true,
            ApplySectionReserves       = opts.ApplySectionReserves
        });

        // 4. Интеллектуальный перенос длинных строк (если включен)
        if (opts.AutoWrapText && _settings.Formatting.AutoWrapText)
        {
            foreach (var section in doc.Sections)
            {
                section.Rows = _wrapping.ExpandWrappedRows(section.Rows, _blankDimensions, opts.FontHeightMm);
            }
        }

        // 5. Постраничная пагинация (Лист 1 = 26 строк, Листы 2+ = 30 строк)
        _pagination.Paginate(doc);

        return doc;
    }

    private void BuildSingleSpecificationSections(
        SpecificationDocument doc,
        IEnumerable<ComponentItem> components,
        SpecificationBuildOptions opts,
        Dictionary<SectionType, int> reserveMap)
    {
        var classified = _classifier.ClassifyAll(components, applyPropertyMappings: true);

        foreach (SectionType secType in Enum.GetValues(typeof(SectionType)))
        {
            var entries = classified[secType];
            if (entries.Count == 0)
            {
                continue;
            }

            var section = doc.GetOrCreateSection(secType);
            section.ReservePositions = reserveMap[secType];
            section.EmptyLinesAfterHeader = _settings.Pagination.EmptyLinesAfterHeader;
            section.EmptyLinesAfterSection = _settings.Pagination.EmptyLinesBetweenSections;

            var sectionRows = new List<SpecificationRow>();

            if (opts.MergeDuplicateComponents)
            {
                var merged = new Dictionary<string, (ComponentItem Item, ClassificationResult Cls, double Qty)>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();

                foreach (var (item, cls) in entries)
                {
                    var key = item.GetGroupingKey(secType);
                    if (merged.TryGetValue(key, out var existing))
                    {
                        merged[key] = (existing.Item, existing.Cls, existing.Qty + Math.Max(0.0, item.Quantity));
                    }
                    else
                    {
                        merged[key] = (item, cls, Math.Max(0.0, item.Quantity));
                        order.Add(key);
                    }
                }

                foreach (var key in order)
                {
                    var (item, cls, totalQty) = merged[key];
                    sectionRows.Add(CreateRowFromComponent(secType, item, cls, totalQty, key));
                }
            }
            else
            {
                foreach (var (item, cls) in entries)
                {
                    sectionRows.Add(CreateRowFromComponent(secType, item, cls, item.Quantity, item.GetGroupingKey(secType)));
                }
            }

            // Сортировка по ГОСТ 2.106-96
            section.Rows = _sortEngine.SortSectionRows(secType, sectionRows);
        }
    }

    private static SpecificationRow CreateRowFromComponent(
        SectionType section,
        ComponentItem item,
        ClassificationResult cls,
        double quantity,
        string groupKey)
    {
        var qtyText = string.Empty;
        var noteText = item.Note ?? string.Empty;

        if (section == SectionType.Materials && !string.IsNullOrWhiteSpace(item.Unit) && quantity > 0)
        {
            var qtyWithUnit = $"{FormatNumber(quantity)} {item.Unit.Trim()}";
            noteText = string.IsNullOrWhiteSpace(noteText) ? qtyWithUnit : $"{qtyWithUnit}; {noteText.Trim()}";
        }
        else if (section != SectionType.Documentation && quantity > 0)
        {
            qtyText = FormatNumber(quantity);
        }

        var row = SpecificationRow.CreateComponent(
            section: section,
            format: cls.ResolvedFormat,
            zone: item.Zone,
            position: item.Position?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            designation: item.Designation,
            name: item.Name,
            quantity: qtyText,
            note: noteText,
            sourceComponentId: item.Id);

        row.NumericQuantity   = quantity > 0 ? quantity : null;
        row.GroupKey          = groupKey;
        row.PositionDirective = item.PositionDirective;
        row.IsPositionLocked  = item.IsPositionLocked;
        return row;
    }

    private static string FormatNumber(double value) =>
        Math.Abs(value - Math.Round(value)) < 1e-9
            ? ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.###", CultureInfo.InvariantCulture);
}
