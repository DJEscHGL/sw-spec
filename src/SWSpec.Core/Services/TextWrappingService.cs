using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Сервис интеллектуального переноса длинных строк по ширине граф спецификации (ГОСТ 2.304 тип А)
/// без разрыва слов, с поддержкой управляющих символов SWR (<c>|</c> — принудительный перенос,
/// <c>#</c> — неразрывный пробел) и формата атрибута «Переносы» (<c>$N$Значение</c>).
/// </summary>
public sealed class TextWrappingService
{
    private const char HardBreakChar = '|';
    private const char NonBreakingMarker = '#';
    private const char InternalNbsp = '\u00A0';

    // Запас справа (~1 символ ГОСТ тип А) сверх горизонтального отступа и наклона 15°,
    // чтобы последний символ гарантированно переносился до касания вертикальной линии графы.
    private const double CharSafetyMarginRatio = 0.615;

    private static readonly Regex SwrWrapTokenRegex = new(
        @"\$(?<idx>\d+)\$(?<val>[^$]*)",
        RegexOptions.Compiled);

    /// <summary>
    /// Оценивает ширину строки в миллиметрах для чертежного шрифта ГОСТ 2.304-81 тип А
    /// (откалибровано по метрикам GOST-TypeA.ttf при высоте прописных h = 3.5 мм / 13.52 pt).
    /// </summary>
    public double MeasureTextWidthMm(string? text, double fontHeightMm = 3.5)
    {
        if (string.IsNullOrEmpty(text) || fontHeightMm <= 0)
        {
            return 0.0;
        }

        var total = 0.0;
        foreach (var ch in text)
        {
            total += GetCharWidthRatio(ch) * fontHeightMm;
        }

        // Наклон 75° (italic overhang ≈ 0.25 * h) на крайний правый символ
        return total + (fontHeightMm * 0.25);
    }

    /// <summary>
    /// Разбивает текст на строки, умещающиеся в заданную ширину графы (в мм), не разрывая слова.
    /// Поддерживает:
    /// <list type="bullet">
    /// <item><c>|</c> и <c>\n</c> — принудительный перенос строки;</item>
    /// <item><c>#</c> — неразрывная связка (преобразуется в пробел, запрещающий разрыв строки в этом месте);</item>
    /// <item><c>##</c> — экранированный буквальный символ <c>#</c>.</item>
    /// </list>
    /// </summary>
    public IReadOnlyList<string> WrapText(
        string? text,
        double columnWidthMm,
        double fontHeightMm = 3.5,
        double horizontalPaddingMm = 2.0) =>
        WrapTextWithBreakFlags(text, columnWidthMm, fontHeightMm, horizontalPaddingMm, manualBreaksOnly: false)
            .Select(x => x.Line)
            .ToList();

    /// <summary>
    /// Разбивает текст на строки, возвращая признак принудительного (ручного) переноса (<c>|</c> или <c>\n</c>).
    /// </summary>
    public IReadOnlyList<(string Line, bool IsManualBreakStart)> WrapTextWithBreakFlags(
        string? text,
        double columnWidthMm,
        double fontHeightMm = 3.5,
        double horizontalPaddingMm = 2.0,
        bool manualBreaksOnly = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new[] { (string.Empty, false) };
        }

        var safetyMarginMm = fontHeightMm > 0 ? fontHeightMm * CharSafetyMarginRatio : 0.0;
        var availableWidth = manualBreaksOnly
            ? double.PositiveInfinity
            : Math.Max(4.0, columnWidthMm - horizontalPaddingMm - safetyMarginMm);
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');

        // Преобразуем ## -> временный маркер, одиночный # -> неразрывный пробел
        const char literalHashToken = '\uE001';
        var processed = normalized
            .Replace("##", literalHashToken.ToString(), StringComparison.Ordinal)
            .Replace(NonBreakingMarker, InternalNbsp);

        var forcedSegments = processed.Split(new[] { HardBreakChar, '\n' }, StringSplitOptions.None);
        var resultLines = new List<(string Line, bool IsManualBreakStart)>();

        for (var segIdx = 0; segIdx < forcedSegments.Length; segIdx++)
        {
            var segment = forcedSegments[segIdx];
            var isManualSegment = segIdx > 0;
            var trimmedSegment = segment.Trim();
            if (trimmedSegment.Length == 0)
            {
                // Если пользователь явно задал перенос «|», сохраняем пустую строку сегмента только между непустыми
                if (forcedSegments.Length > 1)
                {
                    resultLines.Add((string.Empty, isManualSegment));
                }

                continue;
            }

            if (double.IsPositiveInfinity(availableWidth))
            {
                resultLines.Add((trimmedSegment, isManualSegment));
            }
            else
            {
                var segmentLines = new List<string>();
                WrapSegment(trimmedSegment, availableWidth, fontHeightMm, segmentLines);
                for (var idx = 0; idx < segmentLines.Count; idx++)
                {
                    resultLines.Add((segmentLines[idx], isManualSegment && idx == 0));
                }
            }
        }

        if (resultLines.Count == 0)
        {
            return new[] { (string.Empty, false) };
        }

        // Возвращаем неразрывные пробелы в обычные пробелы и восстанавливаем ## -> #
        for (var i = 0; i < resultLines.Count; i++)
        {
            var cleaned = resultLines[i].Line
                .Replace(InternalNbsp, ' ')
                .Replace(literalHashToken, '#');
            resultLines[i] = (cleaned, resultLines[i].IsManualBreakStart);
        }

        return resultLines;
    }

    /// <summary>
    /// Форматирует перенесенные строки в формат атрибута SolidWorks «Переносы» (<c>$1$Строка1$2$Строка2</c>) по стандарту SWR.
    /// </summary>
    public string FormatWrapProperty(IReadOnlyList<string>? lines)
    {
        if (lines == null || lines.Count == 0)
        {
            return string.Empty;
        }

        if (lines.Count == 1)
        {
            return lines[0] ?? string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < lines.Count; i++)
        {
            sb.Append('$');
            sb.Append(i + 1);
            sb.Append('$');
            sb.Append((lines[i] ?? string.Empty).Replace("$", string.Empty, StringComparison.Ordinal));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Разбирает атрибут «Переносы» формата SWR (<c>$1$Строка1$2$Строка2</c>) обратно в список строк.
    /// Также поддерживает разделители <c>|</c> и <c>\n</c>.
    /// </summary>
    public IReadOnlyList<string> ParseWrapProperty(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return Array.Empty<string>();
        }

        var matches = SwrWrapTokenRegex.Matches(rawValue);
        if (matches.Count > 0)
        {
            var indexed = new List<(int Index, string Value)>(matches.Count);
            foreach (Match m in matches)
            {
                if (int.TryParse(m.Groups["idx"].Value, out var idx))
                {
                    indexed.Add((idx, m.Groups["val"].Value.Trim()));
                }
            }

            if (indexed.Count > 0)
            {
                return indexed
                    .OrderBy(x => x.Index)
                    .Select(x => x.Value)
                    .ToList();
            }
        }

        return rawValue
            .Replace("\r\n", "\n")
            .Split(new[] { HardBreakChar, '\n' }, StringSplitOptions.None)
            .Select(s => s.Trim())
            .ToList();
    }

    /// <summary>
    /// Разворачивает строки раздела с длинными значениями граф «Обозначение», «Наименование», «Примечание»
    /// в основную строку + строки продолжения (<see cref="RowKind.WrappedContinuation"/>).
    /// При <paramref name="manualBreaksOnly"/> разворачиваются только явные ручные переносы (<c>|</c> или <c>\n</c>).
    /// </summary>
    public List<SpecificationRow> ExpandWrappedRows(
        IEnumerable<SpecificationRow> rows,
        BlankDimensionsConfig? dimensions = null,
        double fontHeightMm = 3.5,
        bool manualBreaksOnly = false)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var dims = dimensions ?? BlankDimensionsConfig.CreateDefault();
        var desigWidth = dims.GetColumnWidthMm("Designation");
        var nameWidth = dims.GetColumnWidthMm("Name");
        var noteWidth = dims.GetColumnWidthMm("Note");

        var expanded = new List<SpecificationRow>();

        foreach (var row in rows)
        {
            if (row.Kind != RowKind.Component)
            {
                expanded.Add(row);
                continue;
            }

            var desigWrapped = WrapTextWithBreakFlags(row.Designation, desigWidth, fontHeightMm, manualBreaksOnly: manualBreaksOnly);
            var nameWrapped  = WrapTextWithBreakFlags(row.Name, nameWidth, fontHeightMm, manualBreaksOnly: manualBreaksOnly);
            var noteWrapped  = WrapTextWithBreakFlags(row.Note, noteWidth, fontHeightMm, manualBreaksOnly: manualBreaksOnly);

            var maxLines = Math.Max(desigWrapped.Count, Math.Max(nameWrapped.Count, noteWrapped.Count));
            if (maxLines <= 1)
            {
                var single = row.Clone();
                single.Designation = desigWrapped[0].Line;
                single.Name = nameWrapped[0].Line;
                single.Note = noteWrapped[0].Line;
                expanded.Add(single);
                continue;
            }

            // Первая строка содержит все атрибуты (Формат, Зона, Поз., Кол., первую часть текстов)
            var head = row.Clone();
            head.Designation = desigWrapped[0].Line;
            head.Name = nameWrapped[0].Line;
            head.Note = noteWrapped[0].Line;
            head.Cells["Name"] = SpecificationCell.Create(
                "Name",
                row.Name,
                nameWidth,
                TextHorizontalAlignment.Left,
                lines: nameWrapped.Select(x => x.Line).ToList());
            expanded.Add(head);

            // Строки продолжения (без дублирования Формата, Поз., Кол.)
            for (var lineIdx = 1; lineIdx < maxLines; lineIdx++)
            {
                var isManualCont =
                    (lineIdx < desigWrapped.Count && desigWrapped[lineIdx].IsManualBreakStart) ||
                    (lineIdx < nameWrapped.Count && nameWrapped[lineIdx].IsManualBreakStart) ||
                    (lineIdx < noteWrapped.Count && noteWrapped[lineIdx].IsManualBreakStart);

                var cont = SpecificationRow.CreateContinuation(
                    section: row.Section,
                    designation: lineIdx < desigWrapped.Count ? desigWrapped[lineIdx].Line : string.Empty,
                    name: lineIdx < nameWrapped.Count ? nameWrapped[lineIdx].Line : string.Empty,
                    note: lineIdx < noteWrapped.Count ? noteWrapped[lineIdx].Line : string.Empty,
                    sourceComponentId: row.SourceComponentId,
                    isManualWrap: isManualCont);
                cont.GroupKey = row.GroupKey;
                expanded.Add(cont);
            }
        }

        return expanded;
    }

    private void WrapSegment(string segment, double availableWidth, double fontHeightMm, List<string> output)
    {
        var words = segment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return;
        }

        var currentLine = new StringBuilder();

        foreach (var word in words)
        {
            if (currentLine.Length == 0)
            {
                if (MeasureTextWidthMm(word, fontHeightMm) <= availableWidth)
                {
                    currentLine.Append(word);
                }
                else
                {
                    SplitOversizedWord(word, availableWidth, fontHeightMm, output, currentLine);
                }
            }
            else
            {
                var candidate = $"{currentLine} {word}";
                if (MeasureTextWidthMm(candidate, fontHeightMm) <= availableWidth)
                {
                    currentLine.Append(' ').Append(word);
                }
                else
                {
                    output.Add(currentLine.ToString());
                    currentLine.Clear();

                    if (MeasureTextWidthMm(word, fontHeightMm) <= availableWidth)
                    {
                        currentLine.Append(word);
                    }
                    else
                    {
                        SplitOversizedWord(word, availableWidth, fontHeightMm, output, currentLine);
                    }
                }
            }
        }

        if (currentLine.Length > 0)
        {
            output.Add(currentLine.ToString());
        }
    }

    private void SplitOversizedWord(
        string word,
        double availableWidth,
        double fontHeightMm,
        List<string> output,
        StringBuilder currentLine)
    {
        // Сначала пробуем аккуратно разбить по естественным разделителям (дефис, слэш, точка)
        var start = 0;
        while (start < word.Length)
        {
            var remaining = word[start..];
            if (MeasureTextWidthMm(remaining, fontHeightMm) <= availableWidth)
            {
                currentLine.Append(remaining);
                break;
            }

            var fitLen = FindMaxFittingLength(remaining, availableWidth, fontHeightMm);
            if (fitLen < 1)
            {
                fitLen = 1;
            }

            // Ищем последний дефис/слэш внутри fitLen для аккуратного переноса
            var splitIdx = -1;
            for (var i = fitLen - 1; i >= 1; i--)
            {
                if (remaining[i] is '-' or '/' or '\\' or '.')
                {
                    splitIdx = i + 1;
                    break;
                }
            }

            var take = splitIdx > 0 ? splitIdx : fitLen;
            output.Add(remaining[..take]);
            start += take;
        }
    }

    private int FindMaxFittingLength(string text, double availableWidth, double fontHeightMm)
    {
        var lo = 1;
        var hi = text.Length;
        var best = 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (MeasureTextWidthMm(text[..mid], fontHeightMm) <= availableWidth)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    private static double GetCharWidthRatio(char ch)
    {
        if (ch is ' ' or InternalNbsp)
        {
            return 0.527;
        }

        if (ch is '!' or '.' or ':' or 'I' or 'i' or 'j' or '|')
        {
            return 0.263;
        }

        if (ch is '\'' or ',' or ';')
        {
            return 0.307;
        }

        if (ch is '(' or ')' or '[' or ']' or 'l')
        {
            return 0.351;
        }

        if (ch is '1' or '`' or '{' or '}')
        {
            return 0.439;
        }

        if (ch is '"' or 'J' or '^' or 'c' or 'f' or 'r' or 't' or 'с' or '°')
        {
            return 0.527;
        }

        if (ch is 'з')
        {
            return 0.571;
        }

        if (ch is '*' or '4' or 'B' or 'D' or 'G' or 'H' or 'K' or 'N' or 'O' or 'P' or 'Q' or 'R' or 'S' or 'T' or 'U' or 'Z'
            or 'Б' or 'В' or 'И' or 'Й' or 'К' or 'Л' or 'Н' or 'О' or 'П' or 'Р' or 'Т' or 'У' or 'Ч' or 'Ь' or 'Э' or 'Я'
            or 'а' or 'м' or 'ц' or 'ы' or '×' or '–')
        {
            return 0.703;
        }

        if (ch is 'ъ' or 'ю')
        {
            return 0.747;
        }

        if (ch is '#' or '&' or 'A' or 'M' or 'V' or 'X' or 'Y' or '_' or 'm' or 'w'
            or 'А' or 'Д' or 'М' or 'Х' or 'Ц' or 'Ы' or 'ж' or 'т' or 'ф' or 'ш')
        {
            return 0.790;
        }

        if (ch is 'Ю')
        {
            return 0.834;
        }

        if (ch is 'Ж' or 'Ф' or 'Ш' or 'Ъ' or 'щ' or '—')
        {
            return 0.878;
        }

        if (ch is '%' or '@' or 'W' or 'Щ')
        {
            return 0.966;
        }

        if (ch is '№')
        {
            return 1.054;
        }

        return 0.615;
    }
}
