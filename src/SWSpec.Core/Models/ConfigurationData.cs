using System;
using System.Collections.Generic;

namespace SWSpec.Core.Models;

/// <summary>
/// Данные об исполнении (конфигурации) сборки для групповых спецификаций по ГОСТ 2.106 (Варианты А, Б, В, Г).
/// </summary>
public sealed class ConfigurationData
{
    /// <summary>Имя конфигурации в SolidWorks (например, «По умолчанию», «-01», «02»).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Двузначный суффикс исполнения по ГОСТ 2.113 («00», «01», «02», ...).</summary>
    public string Suffix { get; set; } = "00";

    /// <summary>Полное обозначение исполнения (например, «АБВГ.301182.001-01»).</summary>
    public string Designation { get; set; } = string.Empty;

    /// <summary>Является ли данная конфигурация базовым (основным) исполнением (-00).</summary>
    public bool IsBase { get; set; }

    /// <summary>Включать ли данное исполнение в формируемую групповую спецификацию.</summary>
    public bool IncludeInSpecification { get; set; } = true;

    /// <summary>Таблица количеств компонентов в данном исполнении (ключ — GroupKey или ComponentId).</summary>
    public Dictionary<string, double> ComponentQuantities { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Возвращает отображаемый заголовок колонки исполнения для таблицы Варианта Б (например, «-», «01», «02»).
    /// </summary>
    public string GetColumnHeader() =>
        IsBase || Suffix == "00" || string.IsNullOrWhiteSpace(Suffix) ? "00" : Suffix.TrimStart('-');
}
