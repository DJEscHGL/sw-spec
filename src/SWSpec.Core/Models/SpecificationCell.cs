using System.Collections.Generic;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Models;

/// <summary>
/// Ячейка таблицы спецификации с поддержкой многострочного текста, ширины графы и параметров оформления.
/// </summary>
public sealed class SpecificationCell
{
    /// <summary>Идентификатор графы («Format», «Zone», «Position», «Designation», «Name», «Quantity», «Note»).</summary>
    public string ColumnKey { get; set; } = string.Empty;

    /// <summary>Исходный текст ячейки (может содержать управляющие символы переноса |, # или \n).</summary>
    public string RawText { get; set; } = string.Empty;

    /// <summary>Разбитые строки ячейки после обработки TextWrappingService.</summary>
    public List<string> Lines { get; set; } = new();

    /// <summary>Физическая ширина графы в миллиметрах (по ГОСТ 2.106).</summary>
    public double WidthMm { get; set; }

    /// <summary>Горизонтальное выравнивание текста внутри ячейки.</summary>
    public TextHorizontalAlignment Alignment { get; set; } = TextHorizontalAlignment.Left;

    /// <summary>Признак наклонного чертежного начертания (75° по ГОСТ 2.304).</summary>
    public bool IsItalic { get; set; } = true;

    /// <summary>Признак подчеркивания (заголовки разделов и переменных данных).</summary>
    public bool IsUnderlined { get; set; }

    /// <summary>Признак полужирного начертания.</summary>
    public bool IsBold { get; set; }

    /// <summary>Размер шрифта в пунктах (канонический для строк таблицы — 13.52 pt).</summary>
    public double FontSizePt { get; set; } = 13.52;

    /// <summary>Указывает, содержит ли исходный текст явные управляющие символы переноса.</summary>
    public bool HasExplicitWrap =>
        RawText.Contains('|') || RawText.Contains('#') || RawText.Contains('\n');

    /// <summary>Количество строк, занимаемых данной ячейкой после автопереноса.</summary>
    public int LineCount => Lines.Count > 0 ? Lines.Count : (string.IsNullOrEmpty(RawText) ? 1 : 1);

    /// <summary>
    /// Создает ячейку с заданными параметрами.
    /// </summary>
    public static SpecificationCell Create(
        string columnKey,
        string? text,
        double widthMm,
        TextHorizontalAlignment alignment = TextHorizontalAlignment.Left,
        bool isUnderlined = false,
        double fontSizePt = 13.52,
        IEnumerable<string>? lines = null)
    {
        var value = text ?? string.Empty;
        var resolvedLines = lines != null
            ? new List<string>(lines)
            : (string.IsNullOrEmpty(value) ? new List<string>() : new List<string> { value });
        return new SpecificationCell
        {
            ColumnKey    = columnKey,
            RawText      = value,
            Lines        = resolvedLines,
            WidthMm      = widthMm,
            Alignment    = alignment,
            IsItalic     = true,
            IsUnderlined = isUnderlined,
            FontSizePt   = fontSizePt
        };
    }
}
