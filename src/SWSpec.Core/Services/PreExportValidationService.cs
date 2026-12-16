using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Уровень критичности замечания предэкспортной проверки.
/// </summary>
public enum ValidationSeverity
{
    Info,
    Warning,
    Error
}

/// <summary>
/// Отдельное замечание проверки спецификации перед экспортом PDF или синхронизацией с чертежом.
/// </summary>
public sealed record PreExportValidationIssue(
    ValidationSeverity Severity,
    string Code,
    string Message,
    int? RowNumber = null);

/// <summary>
/// Результат предэкспортной проверки документа спецификации.
/// </summary>
public sealed class PreExportValidationResult
{
    public PreExportValidationResult(IReadOnlyList<PreExportValidationIssue> issues)
    {
        Issues = issues ?? Array.Empty<PreExportValidationIssue>();
    }

    public IReadOnlyList<PreExportValidationIssue> Issues { get; }

    public bool HasIssues => Issues.Count > 0;

    public bool HasWarningsOrErrors =>
        Issues.Any(i => i.Severity is ValidationSeverity.Warning or ValidationSeverity.Error);

    /// <summary>
    /// Форматирует сводку найденных замечаний для диалога подтверждения.
    /// </summary>
    public string FormatSummary(int maxItems = 12)
    {
        if (Issues.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        var shown = Math.Min(maxItems, Issues.Count);
        for (int i = 0; i < shown; i++)
        {
            var issue = Issues[i];
            var marker = issue.Severity == ValidationSeverity.Error ? "✖" : "⚠";
            var prefix = issue.RowNumber.HasValue ? $"[стр. {issue.RowNumber.Value}] " : string.Empty;
            sb.AppendLine($"{marker} {prefix}{issue.Message}");
        }

        if (Issues.Count > shown)
        {
            sb.AppendLine($"... и ещё замечаний: {Issues.Count - shown}");
        }

        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Сервис предэкспортной проверки спецификации (перед сохранением PDF и обновлением выносок чертежа):
/// дубликаты позиций, незаполненные обязательные поля, неперенесённые длинные строки и наличие строки «СБ».
/// </summary>
public sealed class PreExportValidationService
{
    private readonly TextWrappingService _wrappingService = new();

    /// <summary>
    /// Выполняет комплексную проверку документа <paramref name="document"/> по правилам ГОСТ 2.106 / 2.304.
    /// </summary>
    public PreExportValidationResult Validate(
        SpecificationDocument document,
        BlankDimensionsConfig? blankDimensions = null,
        double fontHeightMm = 3.5)
    {
        ArgumentNullException.ThrowIfNull(document);

        var dims = blankDimensions ?? BlankDimensionsConfig.CreateDefault();
        var desigWidth = dims.GetColumnWidthMm("Designation");
        var nameWidth = dims.GetColumnWidthMm("Name");
        var noteWidth = dims.GetColumnWidthMm("Note");

        var flatRows = document.GetAllFlatRows();
        var issues = new List<PreExportValidationIssue>();

        var componentRows = flatRows.Where(r => r.Kind == RowKind.Component).ToList();
        if (componentRows.Count == 0)
        {
            issues.Add(new PreExportValidationIssue(
                ValidationSeverity.Warning,
                "EmptySpecification",
                "В спецификации нет ни одной строки компонента или документа."));
            return new PreExportValidationResult(issues);
        }

        // 1. Проверка дубликатов позиций в нумеруемых разделах
        var seenPositions = new Dictionary<int, (string Key, int FirstRowNum)>();
        // 2. Проверка наличия сборочного чертежа в разделе «Документация»
        bool hasAssemblyDrawingDoc = false;
        bool hasNumberedItems = false;

        for (int i = 0; i < flatRows.Count; i++)
        {
            var row = flatRows[i];
            if (row.Kind != RowKind.Component)
            {
                continue;
            }

            var rowNum = i + 1;

            if (row.Section == SectionType.Documentation && IsAssemblyDrawingRow(row))
            {
                hasAssemblyDrawingDoc = true;
            }

            if (row.Section.UsesPositionNumbers())
            {
                hasNumberedItems = true;
            }

            // Проверка дубликатов позиций
            if (row.Section.UsesPositionNumbers() &&
                TryParsePositiveInt(row.Position, out var posNum))
            {
                var identityKey = $"{row.Section}|{(row.Designation ?? string.Empty).Trim()}|{(row.Name ?? string.Empty).Trim()}";
                if (seenPositions.TryGetValue(posNum, out var existing))
                {
                    if (!string.Equals(existing.Key, identityKey, StringComparison.OrdinalIgnoreCase))
                    {
                        issues.Add(new PreExportValidationIssue(
                            ValidationSeverity.Warning,
                            "DuplicatePosition",
                            $"Дубликат позиции {posNum}: «{row.Name}» (уже встречалась в стр. {existing.FirstRowNum}).",
                            rowNum));
                    }
                }
                else
                {
                    seenPositions[posNum] = (identityKey, rowNum);
                }
            }

            // Проверка обязательных полей
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                issues.Add(new PreExportValidationIssue(
                    ValidationSeverity.Warning,
                    "MissingName",
                    $"Не заполнено «Наименование» ({row.Section.GetTitle("ru-RU")}).",
                    rowNum));
            }

            if (row.Section is SectionType.Parts or SectionType.AssemblyUnits or SectionType.Complexes &&
                string.IsNullOrWhiteSpace(row.Designation))
            {
                issues.Add(new PreExportValidationIssue(
                    ValidationSeverity.Warning,
                    "MissingDesignation",
                    $"Не заполнено «Обозначение» для «{row.Name}».",
                    rowNum));
            }

            // Проверка длинных строк без строк продолжения WrappedContinuation
            bool hasContinuationAfter = i + 1 < flatRows.Count && flatRows[i + 1].Kind == RowKind.WrappedContinuation;
            if (!hasContinuationAfter)
            {
                var overflowFields = new List<string>(3);
                if (_wrappingService.WrapText(row.Designation, desigWidth, fontHeightMm).Count > 1)
                {
                    overflowFields.Add("Обозначение");
                }
                if (_wrappingService.WrapText(row.Name, nameWidth, fontHeightMm).Count > 1)
                {
                    overflowFields.Add("Наименование");
                }
                if (_wrappingService.WrapText(row.Note, noteWidth, fontHeightMm).Count > 1)
                {
                    overflowFields.Add("Примечание");
                }

                if (overflowFields.Count > 0)
                {
                    var label = string.IsNullOrWhiteSpace(row.Name) ? row.Designation : row.Name;
                    issues.Add(new PreExportValidationIssue(
                        ValidationSeverity.Warning,
                        "UnwrappedOverflow",
                        $"Текст «{label}» выходит за ширину графы ({string.Join(", ", overflowFields)}) — рекомендуется «Оформить».",
                        rowNum));
                }
            }
        }

        if (hasNumberedItems &&
            !hasAssemblyDrawingDoc &&
            !string.IsNullOrWhiteSpace(document.Stamp?.Designation))
        {
            issues.Add(new PreExportValidationIssue(
                ValidationSeverity.Warning,
                "MissingAssemblyDrawing",
                "В разделе «Документация» не найдена строка сборочного чертежа (СБ)."));
        }

        return new PreExportValidationResult(issues);
    }

    private static bool TryParsePositiveInt(string? raw, out int value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(raw) &&
               int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
               value > 0;
    }

    private static bool IsAssemblyDrawingRow(SpecificationRow row)
    {
        var desig = (row.Designation ?? string.Empty).Trim();
        var name = (row.Name ?? string.Empty).Trim();
        return desig.EndsWith("СБ", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("сборочный чертеж", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("сборочный чертёж", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("assembly drawing", StringComparison.OrdinalIgnoreCase);
    }
}
