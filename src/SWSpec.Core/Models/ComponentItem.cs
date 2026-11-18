using System;
using System.Collections.Generic;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Models;

/// <summary>
/// Структура компонента изделия (детали, подсборки, документа, стандартного или прочего изделия, материала).
/// Соответствует структуре TComponent из схемы specification.xsd и свойствам SolidWorks.
/// </summary>
public sealed class ComponentItem
{
    /// <summary>Уникальный идентификатор компонента.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Полный путь к файлу компонента (.sldprt, .sldasm, .slddrw) или пусто для ручной записи.</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>Имя используемой конфигурации компонента в SolidWorks.</summary>
    public string ConfigurationName { get; set; } = string.Empty;

    /// <summary>Идентификатор родительской сборки (null для корневого уровня).</summary>
    public string? ParentId { get; set; }

    /// <summary>Тип компонента.</summary>
    public ComponentKind Kind { get; set; } = ComponentKind.Unknown;

    /// <summary>Явно заданный раздел спецификации (имеет наивысший приоритет при классификации).</summary>
    public SectionType? ExplicitSection { get; set; }

    /// <summary>Графа «Формат» (А1..А4, БЧ, *).</summary>
    public string Format { get; set; } = string.Empty;

    /// <summary>Графа «Зона».</summary>
    public string Zone { get; set; } = string.Empty;

    /// <summary>Заданный или рассчитанный номер позиции.</summary>
    public int? Position { get; set; }

    /// <summary>Управляющая директива позиции (например, «#» — без номера, «|10» — начать с 10).</summary>
    public string PositionDirective { get; set; } = string.Empty;

    /// <summary>Если true, автоматическая перенумерация сохраняет текущую позицию неизменной.</summary>
    public bool IsPositionLocked { get; set; }

    /// <summary>Графа «Обозначение» (децимальный номер).</summary>
    public string Designation { get; set; } = string.Empty;

    /// <summary>Графа «Наименование».</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Количество единиц компонента в базовой/активной конфигурации.</summary>
    public double Quantity { get; set; } = 1.0;

    /// <summary>Единица измерения (пусто для штучных, «кг», «м», «л» для материалов).</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>Графа «Примечание».</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Свойство «Материал» (из SW-Material / Материал).</summary>
    public string Material { get; set; } = string.Empty;

    /// <summary>Масса детали/сборки (кг).</summary>
    public double? Mass { get; set; }

    /// <summary>Вид заготовки (из шаблона SolidWorks: Лист, Труба, Круг, Пруток).</summary>
    public string BlankType { get; set; } = string.Empty;

    /// <summary>Типоразмер заготовки / сортамента (из шаблона SolidWorks).</summary>
    public string ProfileSize { get; set; } = string.Empty;

    /// <summary>Значение атрибута «Переносы» в формате SWR ($N$Значение).</summary>
    public string WrapBreaksRaw { get; set; } = string.Empty;

    /// <summary>Наличие оформленного чертежа (.slddrw). Если false для детали — проставляется формат «БЧ».</summary>
    public bool HasDrawing { get; set; } = true;

    /// <summary>Исключить компонент из спецификации (Exclude from BOM в SolidWorks).</summary>
    public bool IsExcludedFromBom { get; set; }

    /// <summary>Компонент является виртуальным (сохранен внутри сборки).</summary>
    public bool IsVirtual { get; set; }

    /// <summary>Компонент является конвертом (Envelope) и не включается в спецификацию.</summary>
    public bool IsEnvelope { get; set; }

    /// <summary>Компонент погашен (Suppressed) в активной конфигурации.</summary>
    public bool IsSuppressed { get; set; }

    /// <summary>Словарь пользовательских и конфигурационных свойств SolidWorks.</summary>
    public Dictionary<string, string> CustomProperties { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Количество компонента по исполнениям (ключ — имя/суффикс конфигурации, например «00», «01», «02»).</summary>
    public Dictionary<string, double> ConfigurationQuantities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Дочерние компоненты (для подсборок).</summary>
    public List<ComponentItem> Children { get; set; } = new();

    /// <summary>
    /// Возвращает первое непустое значение свойства из словаря <see cref="CustomProperties"/> по списку кандидатов.
    /// </summary>
    public string? GetProperty(IEnumerable<string> candidateNames)
    {
        if (candidateNames == null || CustomProperties.Count == 0)
        {
            return null;
        }

        foreach (var candidate in candidateNames)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (CustomProperties.TryGetValue(candidate.Trim(), out var value) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// Формирует ключ группировки идентичных компонентов (для объединения одинаковых позиций).
    /// </summary>
    public string GetGroupingKey(SectionType section)
    {
        var desig = (Designation ?? string.Empty).Trim().ToUpperInvariant();
        var name = (Name ?? string.Empty).Trim().ToUpperInvariant();
        var fmt = (Format ?? string.Empty).Trim().ToUpperInvariant();
        var note = (Note ?? string.Empty).Trim().ToUpperInvariant();
        return $"{(int)section}|{desig}|{name}|{fmt}|{note}";
    }
}
