using System;
using System.Collections.Generic;
using System.Globalization;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Models;

/// <summary>
/// Строка таблицы спецификации (основная, заголовок раздела, пустая, резервная или перенесенная).
/// </summary>
public sealed class SpecificationRow
{
    /// <summary>Уникальный идентификатор строки.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Сквозной индекс строки (1..N) в плоской таблице или на листе.</summary>
    public int RowIndex { get; set; }

    /// <summary>Тип строки спецификации.</summary>
    public RowKind Kind { get; set; } = RowKind.Component;

    /// <summary>Раздел спецификации, к которому принадлежит строка.</summary>
    public SectionType Section { get; set; } = SectionType.Parts;

    /// <summary>Графа «Формат».</summary>
    public string Format { get; set; } = string.Empty;

    /// <summary>Графа «Зона».</summary>
    public string Zone { get; set; } = string.Empty;

    /// <summary>Графа «Поз.» (текстовое представление номера позиции).</summary>
    public string Position { get; set; } = string.Empty;

    /// <summary>Числовой номер позиции (null для заголовков, пустых строк и раздела «Документация»).</summary>
    public int? PositionNumber { get; set; }

    /// <summary>Управляющая директива позиции («#», «|N»).</summary>
    public string PositionDirective { get; set; } = string.Empty;

    /// <summary>Если true, автоматическая нумерация не перезаписывает <see cref="PositionNumber"/>.</summary>
    public bool IsPositionLocked { get; set; }

    /// <summary>Если true, строка защищена замком от автоудаления при оформлении спецификации (например, вручную добавленная пустая строка).</summary>
    public bool IsRowLocked { get; set; }

    /// <summary>Если true, перенос строки создан пользователем вручную и сохраняется при переформировании спецификации.</summary>
    public bool IsManualWrap { get; set; }

    /// <summary>Если true, раздел принудительно начинается с новой страницы спецификации.</summary>
    public bool PageBreakBefore { get; set; }

    /// <summary>Графа «Обозначение».</summary>
    public string Designation { get; set; } = string.Empty;

    /// <summary>Графа «Наименование».</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Графа «Кол.» (строковое представление, например «4» или пусто для материалов с массой в Примечании).</summary>
    public string Quantity { get; set; } = string.Empty;

    /// <summary>Числовое количество (для агрегации и расчетов).</summary>
    public double? NumericQuantity { get; set; }

    /// <summary>Единица измерения (пусто для штучных, «кг», «м», «л» для материалов).</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>Графа «Примечание».</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Количества по исполнениям для групповых спецификаций (Варианты Б и Г).</summary>
    public Dictionary<string, string> ConfigurationQuantities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Идентификатор связанного исходного компонента (<see cref="ComponentItem.Id"/>).</summary>
    public string? SourceComponentId { get; set; }

    /// <summary>Путь к файлу модели SolidWorks, связанной с этой строкой.</summary>
    public string CadFilePath { get; set; } = string.Empty;

    /// <summary>Имя конфигурации связанной модели SolidWorks.</summary>
    public string CadConfiguration { get; set; } = string.Empty;

    /// <summary>Исходная строка атрибута «Переносы» формата SWR ($N$Значение).</summary>
    public string WrapBreaksRaw { get; set; } = string.Empty;

    /// <summary>Ключ группировки одинаковых компонентов (для присвоения единой позиции).</summary>
    public string GroupKey { get; set; } = string.Empty;

    /// <summary>Имя/суффикс исполнения для строк блока переменных данных (Вариант А).</summary>
    public string? ExecutionSuffix { get; set; }

    /// <summary>Признак ручной модификации пользователем.</summary>
    public bool IsModified { get; set; }

    /// <summary>Признак связи с активной моделью SolidWorks.</summary>
    public bool IsSolidWorksLinked { get; set; }

    /// <summary>Словарь форматированных ячеек строки.</summary>
    public Dictionary<string, SpecificationCell> Cells { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static SpecificationRow CreateSectionHeader(SectionType section, string? customTitle = null, string? languageCode = "ru-RU") => new()
    {
        Kind    = RowKind.SectionHeader,
        Section = section,
        Name    = string.IsNullOrWhiteSpace(customTitle) ? section.GetTitle(languageCode) : customTitle.Trim()
    };

    public static SpecificationRow CreateBlank(SectionType section) => new()
    {
        Kind    = RowKind.Blank,
        Section = section
    };

    public static SpecificationRow CreateReserve(SectionType section, int? reservedPosition = null) => new()
    {
        Kind           = RowKind.Reserve,
        Section        = section,
        PositionNumber = reservedPosition,
        Position       = string.Empty
    };

    public static SpecificationRow CreateVariableDataHeader(string title = "Переменные данные для исполнений") => new()
    {
        Kind    = RowKind.VariableDataHeader,
        Section = SectionType.Parts,
        Name    = title
    };

    public static SpecificationRow CreateConfigurationHeader(string executionTitle, string? executionSuffix = null) => new()
    {
        Kind            = RowKind.ConfigurationHeader,
        Section         = SectionType.Parts,
        Name            = executionTitle,
        ExecutionSuffix = executionSuffix
    };

    public static SpecificationRow CreateComponent(
        SectionType section,
        string format = "",
        string zone = "",
        string position = "",
        string designation = "",
        string name = "",
        string quantity = "",
        string note = "",
        string? sourceComponentId = null)
    {
        int? posNum = int.TryParse(position, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : null;
        double? numQty = double.TryParse(quantity.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var q) ? q : null;

        return new SpecificationRow
        {
            Kind              = RowKind.Component,
            Section           = section,
            Format            = format ?? string.Empty,
            Zone              = zone ?? string.Empty,
            Position          = position ?? string.Empty,
            PositionNumber    = posNum,
            Designation       = designation ?? string.Empty,
            Name              = name ?? string.Empty,
            Quantity          = quantity ?? string.Empty,
            NumericQuantity   = numQty,
            Note              = note ?? string.Empty,
            SourceComponentId = sourceComponentId
        };
    }

    public static SpecificationRow CreateContinuation(
        SectionType section,
        string designation = "",
        string name = "",
        string note = "",
        string? sourceComponentId = null,
        bool isManualWrap = false) => new()
    {
        Kind              = RowKind.WrappedContinuation,
        Section           = section,
        Designation       = designation ?? string.Empty,
        Name              = name ?? string.Empty,
        Note              = note ?? string.Empty,
        SourceComponentId = sourceComponentId,
        IsManualWrap      = isManualWrap
    };

    /// <summary>
    /// Создает копию строки спецификации.
    /// </summary>
    public SpecificationRow Clone() => new()
    {
        Id                      = Id,
        RowIndex                = RowIndex,
        Kind                    = Kind,
        Section                 = Section,
        Format                  = Format,
        Zone                    = Zone,
        Position                = Position,
        PositionNumber          = PositionNumber,
        PositionDirective       = PositionDirective,
        IsPositionLocked        = IsPositionLocked,
        IsRowLocked             = IsRowLocked,
        IsManualWrap            = IsManualWrap,
        PageBreakBefore         = PageBreakBefore,
        Designation             = Designation,
        Name                    = Name,
        Quantity                = Quantity,
        NumericQuantity         = NumericQuantity,
        Unit                    = Unit,
        Note                    = Note,
        ConfigurationQuantities = new Dictionary<string, string>(ConfigurationQuantities, StringComparer.OrdinalIgnoreCase),
        SourceComponentId       = SourceComponentId,
        CadFilePath             = CadFilePath,
        CadConfiguration        = CadConfiguration,
        WrapBreaksRaw           = WrapBreaksRaw,
        GroupKey                = GroupKey,
        ExecutionSuffix         = ExecutionSuffix,
        IsModified              = IsModified,
        IsSolidWorksLinked      = IsSolidWorksLinked
    };
}
