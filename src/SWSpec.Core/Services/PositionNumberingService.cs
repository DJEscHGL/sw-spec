using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Параметры автоматической простановки позиций спецификации по ГОСТ 2.106-96.
/// </summary>
public sealed class PositionNumberingOptions
{
    /// <summary>Начальный номер первой позиции (по умолчанию 1).</summary>
    public int StartPosition { get; set; } = 1;

    /// <summary>Шаг нумерации (по умолчанию 1).</summary>
    public int Step { get; set; } = 1;

    /// <summary>Присваивать одинаковый номер позиции строкам с одинаковым непустым <see cref="SpecificationRow.GroupKey"/>.</summary>
    public bool SharePositionForSameGroupKey { get; set; } = true;

    /// <summary>Соблюдать заблокированные вручную позиции (<see cref="SpecificationRow.IsPositionLocked"/>).</summary>
    public bool RespectLockedPositions { get; set; } = true;

    /// <summary>Добавлять резервные позиции после каждого раздела из <see cref="SpecificationSection.ReservePositions"/>.</summary>
    public bool ApplySectionReserves { get; set; } = true;
}

/// <summary>
/// Сервис сквозной нумерации позиций спецификации по ГОСТ 2.106-96.
/// Поддерживает пропуск раздела «Документация», резервирование позиций по разделам,
/// фиксацию позиций и управляющие директивы SWR (<c>#</c> — без позиции, <c>|N</c> — переход к номеру N).
/// </summary>
public sealed class PositionNumberingService
{
    /// <summary>
    /// Выполняет сквозную нумерацию позиций всех разделов документа.
    /// Возвращает следующий свободный номер позиции.
    /// </summary>
    public int NumberDocument(SpecificationDocument document, PositionNumberingOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var opts = options ?? new PositionNumberingOptions();
        var nextPos = Math.Max(1, opts.StartPosition);
        var step = Math.Max(1, opts.Step);

        var assignedByGroupKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var section in document.GetOrderedNonEmptySections())
        {
            nextPos = NumberSection(section, nextPos, step, opts, assignedByGroupKey);
        }

        return nextPos;
    }

    /// <summary>
    /// Выполняет нумерацию одного раздела спецификации начиная с <paramref name="startPosition"/>.
    /// </summary>
    public int NumberSection(
        SpecificationSection section,
        int startPosition = 1,
        int step = 1,
        PositionNumberingOptions? options = null,
        Dictionary<string, int>? sharedGroupPositions = null)
    {
        ArgumentNullException.ThrowIfNull(section);

        var opts = options ?? new PositionNumberingOptions();
        var nextPos = Math.Max(1, startPosition);
        var safeStep = Math.Max(1, step);
        var groupPositions = sharedGroupPositions ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (!section.SectionType.UsesPositionNumbers())
        {
            foreach (var row in section.Rows)
            {
                row.PositionNumber = null;
                row.Position = string.Empty;
            }

            return nextPos;
        }

        var numberedCountInSection = 0;
        var reservedLockedNumbers = new HashSet<int>();
        if (opts.RespectLockedPositions)
        {
            foreach (var r in section.Rows)
            {
                if (r.Kind == RowKind.Component && (r.IsPositionLocked || r.IsRowLocked) && r.PositionNumber.HasValue)
                {
                    reservedLockedNumbers.Add(r.PositionNumber.Value);
                }
            }
        }

        foreach (var row in section.Rows)
        {
            if (row.Kind != RowKind.Component || !row.Section.UsesPositionNumbers() || IsAssemblyDrawingRow(row))
            {
                if (row.Kind != RowKind.Reserve)
                {
                    row.PositionNumber = null;
                    row.Position = string.Empty;
                }

                continue;
            }

            var directive = (row.PositionDirective ?? string.Empty).Trim();

            // Директива «#» — строка без номера позиции (например, материал на изделие или ссылочная запись)
            if (directive == "#")
            {
                row.PositionNumber = null;
                row.Position = string.Empty;
                continue;
            }

            // Директива «|N» — принудительный переход нумерации к номеру N
            if (TryParseJumpDirective(directive, out var jumpPosition))
            {
                row.PositionNumber = jumpPosition;
                row.Position = jumpPosition.ToString(CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(row.GroupKey))
                {
                    groupPositions[row.GroupKey] = jumpPosition;
                }

                nextPos = Math.Max(nextPos, jumpPosition + safeStep);
                numberedCountInSection++;
                continue;
            }

            // Зафиксированная вручную позиция или заблокированная строка
            if (opts.RespectLockedPositions && (row.IsPositionLocked || row.IsRowLocked) && row.PositionNumber.HasValue)
            {
                var locked = row.PositionNumber.Value;
                row.Position = locked.ToString(CultureInfo.InvariantCulture);
                if (!string.IsNullOrWhiteSpace(row.GroupKey))
                {
                    groupPositions.TryAdd(row.GroupKey, locked);
                }

                nextPos = Math.Max(nextPos, locked + safeStep);
                numberedCountInSection++;
                continue;
            }

            // Группировка одинаковых компонентов (например, в групповой спецификации Варианта А)
            if (opts.SharePositionForSameGroupKey &&
                !string.IsNullOrWhiteSpace(row.GroupKey) &&
                groupPositions.TryGetValue(row.GroupKey, out var existingPos))
            {
                row.PositionNumber = existingPos;
                row.Position = existingPos.ToString(CultureInfo.InvariantCulture);
                numberedCountInSection++;
                continue;
            }

            while (reservedLockedNumbers.Contains(nextPos))
            {
                nextPos += safeStep;
            }

            // Обычное последовательное присвоение позиции
            row.PositionNumber = nextPos;
            row.Position = nextPos.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(row.GroupKey))
            {
                groupPositions[row.GroupKey] = nextPos;
            }

            nextPos += safeStep;
            numberedCountInSection++;
        }

        // Резервируем свободные номера позиций в конце раздела, если в нем были пронумерованные позиции
        if (opts.ApplySectionReserves && numberedCountInSection > 0 && section.ReservePositions > 0)
        {
            nextPos += section.ReservePositions * safeStep;
        }

        return nextPos;
    }

    private static bool IsAssemblyDrawingRow(SpecificationRow row)
    {
        var name = (row.Name ?? string.Empty).Trim();
        var desig = (row.Designation ?? string.Empty).Trim();
        return string.Equals(name, "Сборочный чертеж", StringComparison.OrdinalIgnoreCase) &&
               (desig.EndsWith("СБ", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(row.Quantity));
    }

    /// <summary>
    /// Разбирает директиву перехода вида <c>|15</c>.
    /// </summary>
    public static bool TryParseJumpDirective(string? directive, out int targetPosition)
    {
        targetPosition = 0;
        if (string.IsNullOrWhiteSpace(directive))
        {
            return false;
        }

        var trimmed = directive.Trim();
        if (!trimmed.StartsWith('|') || trimmed.Length < 2)
        {
            return false;
        }

        if (int.TryParse(trimmed[1..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            targetPosition = parsed;
            return true;
        }

        return false;
    }
}
