using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Сериализатор формата файла спецификации <c>.swspec</c> (UTF-8 JSON v1.0).
/// Обеспечивает полную совместимость с движком PDF-экспорта (<c>tools/export_pdf.py</c>),
/// WPF-редактором и безпотерьным сохранением/открытием документов <see cref="SpecificationDocument"/>.
/// </summary>
public sealed class SwSpecFileSerializer
{
    public const string FileExtension = ".swspec";
    public const string CurrentSchemaVersion = "1.0";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented               = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition      = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling         = JsonCommentHandling.Skip,
        AllowTrailingCommas         = true,
        Encoder                     = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Сериализует <see cref="SpecificationDocument"/> в JSON-строку формата <c>.swspec</c>.
    /// </summary>
    public string Serialize(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var dto = ToDto(document);
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    /// <summary>
    /// Сохраняет документ спецификации в файл <c>.swspec</c> (UTF-8 без BOM).
    /// </summary>
    public void SaveToFile(SpecificationDocument document, string filePath)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Путь к файлу спецификации не может быть пустым.", nameof(filePath));
        }

        var fullPath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        document.SavedAt = DateTime.Now;
        var json = Serialize(document);
        File.WriteAllText(fullPath, json, Utf8NoBom);
    }

    /// <summary>
    /// Загружает <see cref="SpecificationDocument"/> из файла <c>.swspec</c> (или совместимого JSON).
    /// </summary>
    public SpecificationDocument LoadFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Путь к файлу не может быть пустым.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException($"Файл спецификации не найден: {filePath}", filePath);
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        return Deserialize(json);
    }

    /// <summary>
    /// Десериализует JSON-строку формата <c>.swspec</c> обратно в <see cref="SpecificationDocument"/>,
    /// восстанавливая штамп, разделы, строки, конфигурации и постраничную структуру.
    /// </summary>
    public SpecificationDocument Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Содержимое файла спецификации пусто.");
        }

        var dto = JsonSerializer.Deserialize<SwSpecFileDto>(json, JsonOptions)
            ?? throw new InvalidDataException("Не удалось разобрать JSON-структуру файла .swspec.");

        return FromDto(dto);
    }

    private static SwSpecFileDto ToDto(SpecificationDocument doc)
    {
        var flatRows = doc.GetAllFlatRows();
        var rowDtos = new List<SwSpecRowDto>(flatRows.Count);

        foreach (var row in flatRows)
        {
            rowDtos.Add(MapRowToDto(row));
        }

        var dto = new SwSpecFileDto
        {
            Format        = string.IsNullOrWhiteSpace(doc.Format) ? "swspec" : doc.Format,
            SchemaVersion = string.IsNullOrWhiteSpace(doc.SchemaVersion) ? CurrentSchemaVersion : doc.SchemaVersion,
            SavedAt       = doc.SavedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            Language      = string.IsNullOrWhiteSpace(doc.Language) ? "ru-RU" : doc.Language,
            FormType      = doc.FormType.ToString(),
            SourceAssembly = string.IsNullOrWhiteSpace(doc.SourceAssemblyPath) ? null : doc.SourceAssemblyPath,
            ActiveConfiguration = string.IsNullOrWhiteSpace(doc.ActiveConfiguration) ? null : doc.ActiveConfiguration,
            MinPages      = doc.Pages.Count > 0 ? doc.Pages.Count : 1,
            Document      = new SwSpecDocumentInfoDto
            {
                Designation        = doc.Stamp.Designation ?? string.Empty,
                Name               = doc.Stamp.Name ?? string.Empty,
                Developer          = doc.Stamp.DevelopedBy ?? string.Empty,
                Checker            = doc.Stamp.CheckedBy ?? string.Empty,
                TechChecker        = string.IsNullOrWhiteSpace(doc.Stamp.TechControlBy) ? null : doc.Stamp.TechControlBy,
                NormChecker        = doc.Stamp.NormControlBy ?? string.Empty,
                Approver           = doc.Stamp.ApprovedBy ?? string.Empty,
                Company            = doc.Stamp.Organization ?? string.Empty,
                Department         = string.IsNullOrWhiteSpace(doc.Stamp.Department) ? null : doc.Stamp.Department,
                Letter1            = string.IsNullOrWhiteSpace(doc.Stamp.Letter1) ? null : doc.Stamp.Letter1,
                Letter2            = string.IsNullOrWhiteSpace(doc.Stamp.Letter2) ? null : doc.Stamp.Letter2,
                Letter3            = string.IsNullOrWhiteSpace(doc.Stamp.Letter3) ? null : doc.Stamp.Letter3,
                PrimaryApplication = string.IsNullOrWhiteSpace(doc.Stamp.PrimaryApplication) ? null : doc.Stamp.PrimaryApplication,
                ReferenceNumber    = string.IsNullOrWhiteSpace(doc.Stamp.ReferenceNumber) ? null : doc.Stamp.ReferenceNumber,
                SheetFormat        = string.IsNullOrWhiteSpace(doc.Stamp.SheetFormat) ? "А4" : doc.Stamp.SheetFormat
            },
            Configurations = doc.Configurations.Count > 0
                ? doc.Configurations.Select(c => new SwSpecConfigurationDto
                {
                    Name        = c.Name,
                    Suffix      = c.Suffix,
                    Designation = c.Designation,
                    IsBase      = c.IsBase
                }).ToList()
                : null,
            Rows = rowDtos
        };

        return dto;
    }

    private static SwSpecRowDto MapRowToDto(SpecificationRow row)
    {
        if (row.Kind is RowKind.Blank or RowKind.Reserve)
        {
            return new SwSpecRowDto
            {
                Type    = "empty",
                Kind    = row.Kind == RowKind.Reserve ? nameof(RowKind.Reserve) : null,
                Section = row.Section.ToString()
            };
        }

        if (row.Kind is RowKind.SectionHeader or RowKind.VariableDataHeader or RowKind.ConfigurationHeader)
        {
            return new SwSpecRowDto
            {
                Type    = "section",
                Name    = row.Name ?? string.Empty,
                Kind    = row.Kind == RowKind.SectionHeader ? null : row.Kind.ToString(),
                Section = row.Section.ToString()
            };
        }

        return new SwSpecRowDto
        {
            Type             = "row",
            Format           = row.Format ?? string.Empty,
            Zone             = row.Zone ?? string.Empty,
            Pos              = row.Position ?? string.Empty,
            Designation      = row.Designation ?? string.Empty,
            Name             = row.Name ?? string.Empty,
            Qty              = row.Quantity ?? string.Empty,
            Note             = row.Note ?? string.Empty,
            Kind             = row.Kind == RowKind.Component ? null : row.Kind.ToString(),
            Section          = row.Section.ToString(),
            ConfigQuantities = row.ConfigurationQuantities.Count > 0
                ? new Dictionary<string, string>(row.ConfigurationQuantities)
                : null
        };
    }

    private static SpecificationDocument FromDto(SwSpecFileDto dto)
    {
        var doc = new SpecificationDocument
        {
            Format              = string.IsNullOrWhiteSpace(dto.Format) ? "swspec" : dto.Format,
            SchemaVersion       = string.IsNullOrWhiteSpace(dto.SchemaVersion) ? CurrentSchemaVersion : dto.SchemaVersion,
            Language            = string.IsNullOrWhiteSpace(dto.Language) ? "ru-RU" : dto.Language,
            SourceAssemblyPath  = dto.SourceAssembly ?? string.Empty,
            ActiveConfiguration = dto.ActiveConfiguration ?? string.Empty
        };

        if (!string.IsNullOrWhiteSpace(dto.SavedAt) &&
            DateTime.TryParse(dto.SavedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var savedAt))
        {
            doc.SavedAt = savedAt;
        }

        if (!string.IsNullOrWhiteSpace(dto.FormType) &&
            Enum.TryParse<SpecificationFormType>(dto.FormType, ignoreCase: true, out var parsedForm))
        {
            doc.FormType = parsedForm;
        }

        if (dto.Document != null)
        {
            doc.Stamp = new StampData
            {
                Designation        = dto.Document.Designation ?? string.Empty,
                Name               = dto.Document.Name ?? string.Empty,
                DevelopedBy        = dto.Document.Developer ?? string.Empty,
                CheckedBy          = dto.Document.Checker ?? string.Empty,
                TechControlBy      = dto.Document.TechChecker ?? string.Empty,
                NormControlBy      = dto.Document.NormChecker ?? string.Empty,
                ApprovedBy         = dto.Document.Approver ?? string.Empty,
                Organization       = dto.Document.Company ?? string.Empty,
                Department         = dto.Document.Department ?? string.Empty,
                Letter1            = dto.Document.Letter1 ?? string.Empty,
                Letter2            = dto.Document.Letter2 ?? string.Empty,
                Letter3            = dto.Document.Letter3 ?? string.Empty,
                PrimaryApplication = dto.Document.PrimaryApplication ?? string.Empty,
                ReferenceNumber    = dto.Document.ReferenceNumber ?? string.Empty,
                SheetFormat        = string.IsNullOrWhiteSpace(dto.Document.SheetFormat) ? "А4" : dto.Document.SheetFormat
            };
        }

        if (dto.Configurations != null)
        {
            foreach (var cfgDto in dto.Configurations)
            {
                doc.Configurations.Add(new ConfigurationData
                {
                    Name        = cfgDto.Name ?? string.Empty,
                    Suffix      = string.IsNullOrWhiteSpace(cfgDto.Suffix) ? "00" : cfgDto.Suffix,
                    Designation = cfgDto.Designation ?? string.Empty,
                    IsBase      = cfgDto.IsBase
                });
            }
        }

        // Восстанавливаем плоские строки и группируем их в Sections + Pages
        var flatRows = new List<SpecificationRow>();
        var currentSection = SectionType.Documentation;
        SpecificationSection? activeSectionObj = null;

        foreach (var rowDto in dto.Rows ?? new List<SwSpecRowDto>())
        {
            var rtype = (rowDto.Type ?? "row").Trim().ToLowerInvariant();
            if (SectionTypeExtensions.TryParseSection(rowDto.Section, out var explicitSec))
            {
                currentSection = explicitSec;
            }

            if (rtype == "section")
            {
                if (SectionTypeExtensions.TryParseSection(rowDto.Name, out var headerSec))
                {
                    currentSection = headerSec;
                }

                var rowKind = Enum.TryParse<RowKind>(rowDto.Kind, ignoreCase: true, out var parsedKind)
                    ? parsedKind
                    : RowKind.SectionHeader;

                var headerRow = new SpecificationRow
                {
                    Kind    = rowKind,
                    Section = currentSection,
                    Name    = rowDto.Name ?? string.Empty
                };
                flatRows.Add(headerRow);

                if (rowKind == RowKind.SectionHeader)
                {
                    activeSectionObj = doc.GetOrCreateSection(currentSection);
                    if (!string.IsNullOrWhiteSpace(rowDto.Name))
                    {
                        activeSectionObj.Title = rowDto.Name.Trim();
                    }
                }
                else
                {
                    activeSectionObj ??= doc.GetOrCreateSection(currentSection);
                    activeSectionObj.Rows.Add(headerRow);
                }

                continue;
            }

            if (rtype == "empty")
            {
                var isReserve = string.Equals(rowDto.Kind, nameof(RowKind.Reserve), StringComparison.OrdinalIgnoreCase);
                var emptyRow = isReserve
                    ? SpecificationRow.CreateReserve(currentSection)
                    : SpecificationRow.CreateBlank(currentSection);
                flatRows.Add(emptyRow);
                continue;
            }

            var isContinuation = string.Equals(rowDto.Kind, nameof(RowKind.WrappedContinuation), StringComparison.OrdinalIgnoreCase);
            var componentRow = isContinuation
                ? SpecificationRow.CreateContinuation(
                    section: currentSection,
                    designation: rowDto.Designation ?? string.Empty,
                    name: rowDto.Name ?? string.Empty,
                    note: rowDto.Note ?? string.Empty)
                : SpecificationRow.CreateComponent(
                    section: currentSection,
                    format: rowDto.Format ?? string.Empty,
                    zone: rowDto.Zone ?? string.Empty,
                    position: rowDto.Pos ?? string.Empty,
                    designation: rowDto.Designation ?? string.Empty,
                    name: rowDto.Name ?? string.Empty,
                    quantity: rowDto.Qty ?? string.Empty,
                    note: rowDto.Note ?? string.Empty);

            if (rowDto.ConfigQuantities != null && rowDto.ConfigQuantities.Count > 0)
            {
                foreach (var kv in rowDto.ConfigQuantities)
                {
                    componentRow.ConfigurationQuantities[kv.Key] = kv.Value;
                }
            }

            flatRows.Add(componentRow);
            activeSectionObj ??= doc.GetOrCreateSection(currentSection);
            activeSectionObj.Rows.Add(componentRow);
        }

        // Формируем листы 26 + 30 из загруженных плоских строк
        var paginationEngine = new PaginationEngine(new PaginationSettings
        {
            MaxLinesFirstPage       = 26,
            MaxLinesSubsequentPages = 30
        });
        doc.Pages = paginationEngine.PaginateFlatRows(flatRows, doc.Stamp);
        doc.Stamp.SheetNumber = 1;
        doc.Stamp.TotalSheets = doc.Pages.Count;

        return doc;
    }

    private sealed class SwSpecFileDto
    {
        [JsonPropertyName("format")]
        public string Format { get; set; } = "swspec";

        [JsonPropertyName("schema_version")]
        public string SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("saved_at")]
        public string? SavedAt { get; set; }

        [JsonPropertyName("language")]
        public string Language { get; set; } = "ru-RU";

        [JsonPropertyName("form_type")]
        public string? FormType { get; set; }

        [JsonPropertyName("source_assembly")]
        public string? SourceAssembly { get; set; }

        [JsonPropertyName("active_configuration")]
        public string? ActiveConfiguration { get; set; }

        [JsonPropertyName("min_pages")]
        public int? MinPages { get; set; }

        [JsonPropertyName("document")]
        public SwSpecDocumentInfoDto? Document { get; set; }

        [JsonPropertyName("configurations")]
        public List<SwSpecConfigurationDto>? Configurations { get; set; }

        [JsonPropertyName("rows")]
        public List<SwSpecRowDto>? Rows { get; set; }
    }

    private sealed class SwSpecDocumentInfoDto
    {
        [JsonPropertyName("designation")]
        public string Designation { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("developer")]
        public string Developer { get; set; } = string.Empty;

        [JsonPropertyName("checker")]
        public string Checker { get; set; } = string.Empty;

        [JsonPropertyName("tech_checker")]
        public string? TechChecker { get; set; }

        [JsonPropertyName("norm_checker")]
        public string NormChecker { get; set; } = string.Empty;

        [JsonPropertyName("approver")]
        public string Approver { get; set; } = string.Empty;

        [JsonPropertyName("company")]
        public string Company { get; set; } = string.Empty;

        [JsonPropertyName("department")]
        public string? Department { get; set; }

        [JsonPropertyName("letter1")]
        public string? Letter1 { get; set; }

        [JsonPropertyName("letter2")]
        public string? Letter2 { get; set; }

        [JsonPropertyName("letter3")]
        public string? Letter3 { get; set; }

        [JsonPropertyName("primary_application")]
        public string? PrimaryApplication { get; set; }

        [JsonPropertyName("reference_number")]
        public string? ReferenceNumber { get; set; }

        [JsonPropertyName("sheet_format")]
        public string? SheetFormat { get; set; }
    }

    private sealed class SwSpecConfigurationDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("suffix")]
        public string Suffix { get; set; } = "00";

        [JsonPropertyName("designation")]
        public string Designation { get; set; } = string.Empty;

        [JsonPropertyName("is_base")]
        public bool IsBase { get; set; }
    }

    private sealed class SwSpecRowDto
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "row";

        [JsonPropertyName("format")]
        public string? Format { get; set; }

        [JsonPropertyName("zone")]
        public string? Zone { get; set; }

        [JsonPropertyName("pos")]
        public string? Pos { get; set; }

        [JsonPropertyName("designation")]
        public string? Designation { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("qty")]
        public string? Qty { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("section")]
        public string? Section { get; set; }

        [JsonPropertyName("kind")]
        public string? Kind { get; set; }

        [JsonPropertyName("config_quantities")]
        public Dictionary<string, string>? ConfigQuantities { get; set; }
    }
}
