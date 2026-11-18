using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Результат валидации файла спецификации <c>.swspec</c> или модели <see cref="SpecificationDocument"/>.
/// </summary>
public sealed class SwSpecValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public string DetectedSchemaVersion { get; set; } = string.Empty;
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Валидатор структуры, версии схемы и целостности данных файлов формата <c>.swspec</c> (v1.0 и v2.0).
/// </summary>
public sealed class SwSpecFileValidator
{
    private static readonly HashSet<string> SupportedSchemaVersions = new(StringComparer.OrdinalIgnoreCase)
    {
        "1.0",
        "2.0"
    };

    private static readonly HashSet<string> AllowedRowTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "section",
        "empty",
        "row"
    };

    /// <summary>
    /// Проверяет JSON-содержимое файла <c>.swspec</c> до загрузки в редактор.
    /// </summary>
    public SwSpecValidationResult ValidateJson(string json)
    {
        var result = new SwSpecValidationResult();
        if (string.IsNullOrWhiteSpace(json))
        {
            result.Errors.Add("Файл спецификации пуст.");
            return result;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling     = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException ex)
        {
            result.Errors.Add($"Синтаксическая ошибка JSON: {ex.Message}");
            return result;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                result.Errors.Add("Корневой элемент файла .swspec должен быть JSON-объектом.");
                return result;
            }

            // Проверка сигнатуры формата
            if (root.TryGetProperty("format", out var formatEl))
            {
                var fmt = formatEl.GetString();
                if (!string.Equals(fmt, "swspec", StringComparison.OrdinalIgnoreCase))
                {
                    result.Errors.Add($"Неподдерживаемый идентификатор формата '{fmt}'. Ожидается 'swspec'.");
                }
            }
            else
            {
                result.Warnings.Add("Отсутствует поле 'format': файл будет обработан как legacy JSON.");
            }

            // Проверка версии схемы
            if (root.TryGetProperty("schema_version", out var verEl))
            {
                var ver = verEl.GetString() ?? string.Empty;
                result.DetectedSchemaVersion = ver;
                if (!SupportedSchemaVersions.Contains(ver))
                {
                    result.Errors.Add($"Неподдерживаемая версия схемы '{ver}'. Поддерживаются версии: 1.0, 2.0.");
                }
            }
            else
            {
                result.DetectedSchemaVersion = "1.0";
                result.Warnings.Add("Отсутствует поле 'schema_version': применена совместимость с v1.0.");
            }

            // Проверка блока document
            if (!root.TryGetProperty("document", out var docEl) || docEl.ValueKind != JsonValueKind.Object)
            {
                result.Warnings.Add("Отсутствует блок основной надписи 'document'. Будут использованы пустые поля штампа.");
            }

            // Проверка массива rows
            if (!root.TryGetProperty("rows", out var rowsEl) || rowsEl.ValueKind != JsonValueKind.Array)
            {
                result.Errors.Add("В файле отсутствует обязательный массив строк 'rows'.");
                return result;
            }

            var rowIndex = 0;
            foreach (var row in rowsEl.EnumerateArray())
            {
                rowIndex++;
                if (row.ValueKind != JsonValueKind.Object)
                {
                    result.Errors.Add($"Строка #{rowIndex} не является JSON-объектом.");
                    continue;
                }

                if (row.TryGetProperty("type", out var typeEl))
                {
                    var rtype = typeEl.GetString() ?? string.Empty;
                    if (!AllowedRowTypes.Contains(rtype))
                    {
                        result.Errors.Add($"Строка #{rowIndex}: недопустимый тип '{rtype}' (допустимы: section, empty, row).");
                    }
                }
                else
                {
                    result.Errors.Add($"Строка #{rowIndex}: отсутствует обязательное поле 'type'.");
                }
            }

            // Проверка блока layout (если есть)
            if (root.TryGetProperty("layout", out var layoutEl) && layoutEl.ValueKind == JsonValueKind.Object)
            {
                if (layoutEl.TryGetProperty("max_lines_first_page", out var m1) &&
                    m1.ValueKind == JsonValueKind.Number &&
                    m1.TryGetInt32(out var max1) &&
                    (max1 < 10 || max1 > 40))
                {
                    result.Errors.Add($"Некорректное значение layout.max_lines_first_page: {max1}.");
                }

                if (layoutEl.TryGetProperty("max_lines_subsequent_pages", out var m2) &&
                    m2.ValueKind == JsonValueKind.Number &&
                    m2.TryGetInt32(out var max2) &&
                    (max2 < 10 || max2 > 45))
                {
                    result.Errors.Add($"Некорректное значение layout.max_lines_subsequent_pages: {max2}.");
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Проверяет семантическую целостность загруженного документа <see cref="SpecificationDocument"/>.
    /// </summary>
    public SwSpecValidationResult ValidateDocument(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var result = new SwSpecValidationResult
        {
            DetectedSchemaVersion = document.SchemaVersion
        };

        if (!string.Equals(document.Format, "swspec", StringComparison.OrdinalIgnoreCase))
        {
            result.Errors.Add($"Некорректный формат документа: '{document.Format}'.");
        }

        if (string.IsNullOrWhiteSpace(document.Stamp.Designation))
        {
            result.Warnings.Add("В основной надписи не заполнено обозначение документа (графа 1).");
        }

        // Проверяем конфликты номеров позиций среди различных компонентов в единичной спецификации
        if (document.FormType == SpecificationFormType.Single)
        {
            var seenPositions = new Dictionary<int, string>();
            var flatRows = document.GetAllFlatRows();

            foreach (var row in flatRows)
            {
                if (row.Kind != RowKind.Component || !row.PositionNumber.HasValue)
                {
                    continue;
                }

                if (row.Section == SectionType.Documentation)
                {
                    result.Warnings.Add($"В разделе «Документация» указан номер позиции {row.PositionNumber.Value} (по ГОСТ 2.106 графа Поз. не заполняется).");
                    continue;
                }

                var pos = row.PositionNumber.Value;
                var key = !string.IsNullOrWhiteSpace(row.GroupKey)
                    ? row.GroupKey
                    : $"{(int)row.Section}|{row.Designation}|{row.Name}";

                if (seenPositions.TryGetValue(pos, out var existingKey) &&
                    !string.Equals(existingKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    result.Warnings.Add($"Обнаружен дублирующийся номер позиции {pos} у разных компонентов.");
                }
                else
                {
                    seenPositions[pos] = key;
                }
            }
        }

        return result;
    }
}
