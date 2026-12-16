using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Сериализатор собственного открытого формата файла спецификации <c>.swspec</c> (UTF-8 JSON v2.0).
/// Обеспечивает:
/// <list type="bullet">
/// <item>Атомарную безопасную запись через временный файл <c>.tmp</c> и опциональный бэкап <c>.bak</c>;</item>
/// <item>Безпотерьное хранение всех 23 граф штампа ГОСТ 2.104, резервов, исполнений и CAD-связей;</item>
/// <item>Прозрачную миграцию и чтение legacy-файлов <c>.swspec</c> v1.0 и плоских <c>.json</c>;</item>
/// <item>Полную совместимость с векторным рендером бланка и нативным экспортом в PDF (<c>NativePdfExporter</c>).</item>
/// </list>
/// </summary>
public sealed class SwSpecFileSerializer
{
    public const string FileExtension = ".swspec";
    public const string CurrentSchemaVersion = "2.0";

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

    private readonly SwSpecFileValidator _validator = new();

    /// <summary>
    /// Сериализует <see cref="SpecificationDocument"/> в JSON-строку формата <c>.swspec</c> v2.0.
    /// </summary>
    public string Serialize(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var dto = ToDto(document);
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    /// <summary>
    /// Атомарно сохраняет документ спецификации в файл <c>.swspec</c> (UTF-8 без BOM).
    /// Сначала записывает во временный файл <c>.tmp</c>, затем заменяет целевой файл.
    /// </summary>
    public void SaveToFile(SpecificationDocument document, string filePath, bool createBackup = false)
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

        document.Format = "swspec";
        document.SchemaVersion = CurrentSchemaVersion;
        if (document.CreatedAt == default)
        {
            document.CreatedAt = DateTime.Now;
        }

        document.SavedAt = DateTime.Now;
        var json = Serialize(document);

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, json, Utf8NoBom);

            if (createBackup && File.Exists(fullPath))
            {
                var backupPath = fullPath + ".bak";
                File.Copy(fullPath, backupPath, overwrite: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Игнорируем ошибку очистки временного файла
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Загружает <see cref="SpecificationDocument"/> из файла <c>.swspec</c> (v2.0, v1.0 или совместимого JSON).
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
    /// Валидирует и загружает файл <c>.swspec</c>, возвращая как документ, так и отчет о проверке.
    /// </summary>
    public (SpecificationDocument? Document, SwSpecValidationResult Validation) ValidateAndLoadFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            var missing = new SwSpecValidationResult();
            missing.Errors.Add($"Файл спецификации не найден: {filePath}");
            return (null, missing);
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        var jsonCheck = _validator.ValidateJson(json);
        if (!jsonCheck.IsValid)
        {
            return (null, jsonCheck);
        }

        var doc = Deserialize(json);
        var docCheck = _validator.ValidateDocument(doc);
        jsonCheck.Errors.AddRange(docCheck.Errors);
        jsonCheck.Warnings.AddRange(docCheck.Warnings);
        return (doc, jsonCheck);
    }

    /// <summary>
    /// Десериализует JSON-строку формата <c>.swspec</c> (v1.0 или v2.0) обратно в <see cref="SpecificationDocument"/>.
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

        var reserves = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (SectionType sec in Enum.GetValues(typeof(SectionType)))
        {
            var val = doc.ReservePositionsBySection.TryGetValue(sec, out var explicitVal)
                ? explicitVal
                : doc.Pagination.GetReservePositions(sec);
            reserves[sec.ToString()] = Math.Max(0, val);
        }

        var dto = new SwSpecFileDto
        {
            Format        = string.IsNullOrWhiteSpace(doc.Format) ? "swspec" : doc.Format,
            SchemaVersion = CurrentSchemaVersion,
            AppVersion    = string.IsNullOrWhiteSpace(doc.AppVersion) ? "1.0.0" : doc.AppVersion,
            CreatedAt     = (doc.CreatedAt == default ? doc.SavedAt : doc.CreatedAt).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            SavedAt       = doc.SavedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            Language      = string.IsNullOrWhiteSpace(doc.Language) ? "ru-RU" : doc.Language,
            FormType      = doc.FormType.ToString(),
            MinPages      = doc.Pages.Count > 0 ? doc.Pages.Count : 1,
            CadSource     = new SwSpecCadSourceDto
            {
                AssemblyPath        = doc.SourceAssemblyPath ?? string.Empty,
                ActiveConfiguration = doc.ActiveConfiguration ?? string.Empty,
                SolidWorksVersion   = doc.SolidWorksVersion ?? string.Empty,
                LastSyncedAt        = doc.LastSyncedAt?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
            },
            Layout = new SwSpecLayoutDto
            {
                MaxLinesFirstPage         = doc.Pagination.MaxLinesFirstPage,
                MaxLinesSubsequentPages   = doc.Pagination.MaxLinesSubsequentPages,
                EmptyLinesAfterHeader     = doc.Pagination.EmptyLinesAfterHeader,
                EmptyLinesBetweenSections = doc.Pagination.EmptyLinesBetweenSections,
                AutoWrap                  = doc.AutoWrapText,
                ProfileName               = string.IsNullOrWhiteSpace(doc.ProfileName) ? "default" : doc.ProfileName,
                ReservesBySection         = reserves
            },
            Document = new SwSpecDocumentInfoDto
            {
                Designation        = doc.Stamp.Designation ?? string.Empty,
                Name               = doc.Stamp.Name ?? string.Empty,
                Company            = doc.Stamp.Organization ?? string.Empty,
                Department         = NullIfEmpty(doc.Stamp.Department),
                Developer          = doc.Stamp.DevelopedBy ?? string.Empty,
                DevelopedDate      = NullIfEmpty(doc.Stamp.DevelopedDate),
                Checker            = doc.Stamp.CheckedBy ?? string.Empty,
                CheckedDate        = NullIfEmpty(doc.Stamp.CheckedDate),
                TechChecker        = NullIfEmpty(doc.Stamp.TechControlBy),
                TechCheckedDate    = NullIfEmpty(doc.Stamp.TechControlDate),
                NormChecker        = doc.Stamp.NormControlBy ?? string.Empty,
                NormCheckedDate    = NullIfEmpty(doc.Stamp.NormControlDate),
                Approver           = doc.Stamp.ApprovedBy ?? string.Empty,
                ApprovedDate       = NullIfEmpty(doc.Stamp.ApprovedDate),
                Letter1            = NullIfEmpty(doc.Stamp.Letter1),
                Letter2            = NullIfEmpty(doc.Stamp.Letter2),
                Letter3            = NullIfEmpty(doc.Stamp.Letter3),
                PrimaryApplication = NullIfEmpty(doc.Stamp.PrimaryApplication),
                ReferenceNumber    = NullIfEmpty(doc.Stamp.ReferenceNumber),
                InvNumOrig         = NullIfEmpty(doc.Stamp.OriginalInventoryNumber),
                InvNumRepl         = NullIfEmpty(doc.Stamp.ReplacedInventoryNumber),
                InvNumDup          = NullIfEmpty(doc.Stamp.DuplicateInventoryNumber),
                SheetFormat        = string.IsNullOrWhiteSpace(doc.Stamp.SheetFormat) ? "А4" : doc.Stamp.SheetFormat
            },
            Configurations = doc.Configurations.Count > 0
                ? doc.Configurations.Select(c => new SwSpecConfigurationDto
                {
                    Name        = c.Name,
                    Suffix      = c.Suffix,
                    Designation = c.Designation,
                    IsBase      = c.IsBase,
                    Include     = c.IncludeInSpecification
                }).ToList()
                : null,
            ManualSectionOverrides = doc.ManualSectionOverrides.Count > 0
                ? doc.ManualSectionOverrides.ToDictionary(
                    static kv => kv.Key,
                    static kv => kv.Value.ToString(),
                    StringComparer.OrdinalIgnoreCase)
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
                Id          = NullIfEmpty(row.Id),
                Type        = "empty",
                Kind        = row.Kind.ToString(),
                Section     = row.Section.ToString(),
                IsRowLocked = row.IsRowLocked ? true : null
            };
        }

        if (row.Kind is RowKind.SectionHeader or RowKind.VariableDataHeader or RowKind.ConfigurationHeader)
        {
            return new SwSpecRowDto
            {
                Id              = NullIfEmpty(row.Id),
                Type            = "section",
                Kind            = row.Kind.ToString(),
                Section         = row.Section.ToString(),
                Name            = row.Name ?? string.Empty,
                ExecutionSuffix = NullIfEmpty(row.ExecutionSuffix),
                IsRowLocked     = row.IsRowLocked ? true : null,
                PageBreakBefore = row.PageBreakBefore ? true : null
            };
        }

        var hasCadLink = row.IsSolidWorksLinked ||
                         !string.IsNullOrWhiteSpace(row.SourceComponentId) ||
                         !string.IsNullOrWhiteSpace(row.CadFilePath) ||
                         !string.IsNullOrWhiteSpace(row.WrapBreaksRaw);

        return new SwSpecRowDto
        {
            Id                = NullIfEmpty(row.Id),
            Type              = "row",
            Kind              = row.Kind.ToString(),
            Section           = row.Section.ToString(),
            Format            = row.Format ?? string.Empty,
            Zone              = row.Zone ?? string.Empty,
            Pos               = row.Position ?? string.Empty,
            PositionDirective = NullIfEmpty(row.PositionDirective),
            IsPositionLocked  = row.IsPositionLocked ? true : null,
            IsRowLocked       = row.IsRowLocked ? true : null,
            IsManualWrap      = row.IsManualWrap ? true : null,
            Designation       = row.Designation ?? string.Empty,
            Name              = row.Name ?? string.Empty,
            Qty               = row.Quantity ?? string.Empty,
            NumericQty        = row.NumericQuantity,
            Unit              = NullIfEmpty(row.Unit),
            Note              = row.Note ?? string.Empty,
            GroupKey          = NullIfEmpty(row.GroupKey),
            ExecutionSuffix   = NullIfEmpty(row.ExecutionSuffix),
            IsModified        = row.IsModified ? true : null,
            ConfigQuantities  = row.ConfigurationQuantities.Count > 0
                ? new Dictionary<string, string>(row.ConfigurationQuantities)
                : null,
            CadLink = hasCadLink
                ? new SwSpecCadLinkDto
                {
                    ComponentId   = NullIfEmpty(row.SourceComponentId),
                    FilePath      = NullIfEmpty(row.CadFilePath),
                    Configuration = NullIfEmpty(row.CadConfiguration),
                    IsLinked      = row.IsSolidWorksLinked,
                    WrapBreaksRaw = NullIfEmpty(row.WrapBreaksRaw)
                }
                : null
        };
    }

    private static SpecificationDocument FromDto(SwSpecFileDto dto)
    {
        var doc = new SpecificationDocument
        {
            Format        = string.IsNullOrWhiteSpace(dto.Format) ? "swspec" : dto.Format,
            SchemaVersion = CurrentSchemaVersion, // Авто-миграция v1.0 -> v2.0 в памяти
            AppVersion    = string.IsNullOrWhiteSpace(dto.AppVersion) ? "1.0.0" : dto.AppVersion,
            Language      = string.IsNullOrWhiteSpace(dto.Language) ? "ru-RU" : dto.Language
        };

        if (TryParseIsoDate(dto.SavedAt, out var savedAt))
        {
            doc.SavedAt = savedAt;
        }

        doc.CreatedAt = TryParseIsoDate(dto.CreatedAt, out var createdAt) ? createdAt : doc.SavedAt;

        if (!string.IsNullOrWhiteSpace(dto.FormType) &&
            Enum.TryParse<SpecificationFormType>(dto.FormType, ignoreCase: true, out var parsedForm))
        {
            doc.FormType = parsedForm;
        }

        // CAD-источник (v2.0 cad_source с fallback на v1.0 source_assembly / active_configuration)
        doc.SourceAssemblyPath  = dto.CadSource?.AssemblyPath ?? dto.SourceAssembly ?? string.Empty;
        doc.ActiveConfiguration = dto.CadSource?.ActiveConfiguration ?? dto.ActiveConfiguration ?? string.Empty;
        doc.SolidWorksVersion   = dto.CadSource?.SolidWorksVersion ?? string.Empty;
        if (TryParseIsoDate(dto.CadSource?.LastSyncedAt, out var syncedAt))
        {
            doc.LastSyncedAt = syncedAt;
        }

        if (dto.ManualSectionOverrides != null)
        {
            foreach (var kv in dto.ManualSectionOverrides)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) &&
                    SectionTypeExtensions.TryParseSection(kv.Value, out var sec))
                {
                    doc.ManualSectionOverrides[kv.Key.Trim()] = sec;
                }
            }
        }

        // Настройки верстки и резервов (v2.0 layout)
        if (dto.Layout != null)
        {
            doc.AutoWrapText = dto.Layout.AutoWrap ?? true;
            doc.ProfileName  = string.IsNullOrWhiteSpace(dto.Layout.ProfileName) ? "default" : dto.Layout.ProfileName;

            if (dto.Layout.MaxLinesFirstPage is >= 10 and <= 40)
            {
                doc.Pagination.MaxLinesFirstPage = dto.Layout.MaxLinesFirstPage.Value;
            }

            if (dto.Layout.MaxLinesSubsequentPages is >= 10 and <= 45)
            {
                doc.Pagination.MaxLinesSubsequentPages = dto.Layout.MaxLinesSubsequentPages.Value;
            }

            if (dto.Layout.EmptyLinesAfterHeader is >= 0 and <= 5)
            {
                doc.Pagination.EmptyLinesAfterHeader = dto.Layout.EmptyLinesAfterHeader.Value;
            }

            if (dto.Layout.EmptyLinesBetweenSections is >= 0 and <= 5)
            {
                doc.Pagination.EmptyLinesBetweenSections = dto.Layout.EmptyLinesBetweenSections.Value;
            }

            if (dto.Layout.ReservesBySection != null)
            {
                foreach (var kv in dto.Layout.ReservesBySection)
                {
                    if (SectionTypeExtensions.TryParseSection(kv.Key, out var sec))
                    {
                        var clamped = Math.Max(0, kv.Value);
                        doc.Pagination.SetReservePositions(sec, clamped);
                        doc.ReservePositionsBySection[sec] = clamped;
                    }
                }
            }
        }

        // Основная надпись (все 23 графы ГОСТ 2.104)
        if (dto.Document != null)
        {
            doc.Stamp = new StampData
            {
                Designation              = dto.Document.Designation ?? string.Empty,
                Name                     = dto.Document.Name ?? string.Empty,
                Organization             = dto.Document.Company ?? string.Empty,
                Department               = dto.Document.Department ?? string.Empty,
                DevelopedBy              = dto.Document.Developer ?? string.Empty,
                DevelopedDate            = dto.Document.DevelopedDate ?? string.Empty,
                CheckedBy                = dto.Document.Checker ?? string.Empty,
                CheckedDate              = dto.Document.CheckedDate ?? string.Empty,
                TechControlBy            = dto.Document.TechChecker ?? string.Empty,
                TechControlDate          = dto.Document.TechCheckedDate ?? string.Empty,
                NormControlBy            = dto.Document.NormChecker ?? string.Empty,
                NormControlDate          = dto.Document.NormCheckedDate ?? string.Empty,
                ApprovedBy               = dto.Document.Approver ?? string.Empty,
                ApprovedDate             = dto.Document.ApprovedDate ?? string.Empty,
                Letter1                  = dto.Document.Letter1 ?? string.Empty,
                Letter2                  = dto.Document.Letter2 ?? string.Empty,
                Letter3                  = dto.Document.Letter3 ?? string.Empty,
                PrimaryApplication       = dto.Document.PrimaryApplication ?? string.Empty,
                ReferenceNumber          = dto.Document.ReferenceNumber ?? string.Empty,
                OriginalInventoryNumber  = dto.Document.InvNumOrig ?? string.Empty,
                ReplacedInventoryNumber  = dto.Document.InvNumRepl ?? string.Empty,
                DuplicateInventoryNumber = dto.Document.InvNumDup ?? string.Empty,
                SheetFormat              = string.IsNullOrWhiteSpace(dto.Document.SheetFormat) ? "А4" : dto.Document.SheetFormat
            };
        }

        // Исполнения
        if (dto.Configurations != null)
        {
            foreach (var cfgDto in dto.Configurations)
            {
                doc.Configurations.Add(new ConfigurationData
                {
                    Name                   = cfgDto.Name ?? string.Empty,
                    Suffix                 = string.IsNullOrWhiteSpace(cfgDto.Suffix) ? "00" : cfgDto.Suffix,
                    Designation            = cfgDto.Designation ?? string.Empty,
                    IsBase                 = cfgDto.IsBase,
                    IncludeInSpecification = cfgDto.Include ?? true
                });
            }
        }

        // Восстанавливаем строки, разделы и страницы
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
                    Id              = string.IsNullOrWhiteSpace(rowDto.Id) ? Guid.NewGuid().ToString("N") : rowDto.Id,
                    Kind            = rowKind,
                    Section         = currentSection,
                    Name            = rowDto.Name ?? string.Empty,
                    ExecutionSuffix = rowDto.ExecutionSuffix,
                    IsRowLocked     = rowDto.IsRowLocked ?? false,
                    PageBreakBefore = rowDto.PageBreakBefore ?? false
                };
                flatRows.Add(headerRow);

                if (rowKind == RowKind.VariableDataHeader)
                {
                    activeSectionObj = new SpecificationSection
                    {
                        SectionType = currentSection,
                        IsVariableDataSection = true,
                        Title = string.IsNullOrWhiteSpace(rowDto.Name) ? "Переменные данные для исполнений" : rowDto.Name.Trim()
                    };
                    doc.Sections.Add(activeSectionObj);
                }
                else if (rowKind == RowKind.SectionHeader)
                {
                    if (activeSectionObj?.IsVariableDataSection == true)
                    {
                        activeSectionObj.Rows.Add(headerRow);
                    }
                    else
                    {
                        activeSectionObj = doc.GetOrCreateSection(currentSection);
                        if (!string.IsNullOrWhiteSpace(rowDto.Name))
                        {
                            activeSectionObj.Title = rowDto.Name.Trim();
                        }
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
                if (!string.IsNullOrWhiteSpace(rowDto.Id))
                {
                    emptyRow.Id = rowDto.Id;
                }

                emptyRow.IsRowLocked = rowDto.IsRowLocked ?? false;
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

            if (!string.IsNullOrWhiteSpace(rowDto.Id))
            {
                componentRow.Id = rowDto.Id;
            }

            if (rowDto.NumericQty.HasValue)
            {
                componentRow.NumericQuantity = rowDto.NumericQty;
            }

            componentRow.Unit              = rowDto.Unit ?? string.Empty;
            componentRow.PositionDirective = rowDto.PositionDirective ?? string.Empty;
            componentRow.IsPositionLocked  = rowDto.IsPositionLocked ?? false;
            componentRow.IsRowLocked       = rowDto.IsRowLocked ?? false;
            componentRow.IsManualWrap      = rowDto.IsManualWrap ?? false;
            componentRow.GroupKey          = rowDto.GroupKey ?? string.Empty;
            componentRow.ExecutionSuffix   = rowDto.ExecutionSuffix;
            componentRow.IsModified        = rowDto.IsModified ?? false;

            if (rowDto.CadLink != null)
            {
                componentRow.SourceComponentId  = rowDto.CadLink.ComponentId;
                componentRow.CadFilePath        = rowDto.CadLink.FilePath ?? string.Empty;
                componentRow.CadConfiguration   = rowDto.CadLink.Configuration ?? string.Empty;
                componentRow.IsSolidWorksLinked = rowDto.CadLink.IsLinked;
                componentRow.WrapBreaksRaw      = rowDto.CadLink.WrapBreaksRaw ?? string.Empty;
            }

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

        var paginationEngine = new PaginationEngine(doc.Pagination);
        doc.Pages = paginationEngine.PaginateFlatRows(flatRows, doc.Stamp);
        doc.Stamp.SheetNumber = 1;
        doc.Stamp.TotalSheets = doc.Pages.Count;

        return doc;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool TryParseIsoDate(string? raw, out DateTime value) =>
        DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out value);

    #region DTO-модели формата .swspec v2.0

    private sealed class SwSpecFileDto
    {
        [JsonPropertyName("format")]
        public string Format { get; set; } = "swspec";

        [JsonPropertyName("schema_version")]
        public string SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("app_version")]
        public string? AppVersion { get; set; }

        [JsonPropertyName("created_at")]
        public string? CreatedAt { get; set; }

        [JsonPropertyName("saved_at")]
        public string? SavedAt { get; set; }

        [JsonPropertyName("language")]
        public string Language { get; set; } = "ru-RU";

        [JsonPropertyName("form_type")]
        public string? FormType { get; set; }

        [JsonPropertyName("min_pages")]
        public int? MinPages { get; set; }

        // Legacy v1.0 fields (read-only fallback)
        [JsonPropertyName("source_assembly")]
        public string? SourceAssembly { get; set; }

        [JsonPropertyName("active_configuration")]
        public string? ActiveConfiguration { get; set; }

        [JsonPropertyName("cad_source")]
        public SwSpecCadSourceDto? CadSource { get; set; }

        [JsonPropertyName("layout")]
        public SwSpecLayoutDto? Layout { get; set; }

        [JsonPropertyName("document")]
        public SwSpecDocumentInfoDto? Document { get; set; }

        [JsonPropertyName("configurations")]
        public List<SwSpecConfigurationDto>? Configurations { get; set; }

        [JsonPropertyName("manual_section_overrides")]
        public Dictionary<string, string>? ManualSectionOverrides { get; set; }

        [JsonPropertyName("rows")]
        public List<SwSpecRowDto>? Rows { get; set; }
    }

    private sealed class SwSpecCadSourceDto
    {
        [JsonPropertyName("assembly_path")]
        public string AssemblyPath { get; set; } = string.Empty;

        [JsonPropertyName("active_configuration")]
        public string ActiveConfiguration { get; set; } = string.Empty;

        [JsonPropertyName("solidworks_version")]
        public string SolidWorksVersion { get; set; } = string.Empty;

        [JsonPropertyName("last_synced_at")]
        public string? LastSyncedAt { get; set; }
    }

    private sealed class SwSpecLayoutDto
    {
        [JsonPropertyName("max_lines_first_page")]
        public int? MaxLinesFirstPage { get; set; }

        [JsonPropertyName("max_lines_subsequent_pages")]
        public int? MaxLinesSubsequentPages { get; set; }

        [JsonPropertyName("empty_lines_after_header")]
        public int? EmptyLinesAfterHeader { get; set; }

        [JsonPropertyName("empty_lines_between_sections")]
        public int? EmptyLinesBetweenSections { get; set; }

        [JsonPropertyName("auto_wrap")]
        public bool? AutoWrap { get; set; }

        [JsonPropertyName("profile_name")]
        public string? ProfileName { get; set; }

        [JsonPropertyName("reserves_by_section")]
        public Dictionary<string, int>? ReservesBySection { get; set; }
    }

    private sealed class SwSpecDocumentInfoDto
    {
        [JsonPropertyName("designation")]
        public string Designation { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("company")]
        public string Company { get; set; } = string.Empty;

        [JsonPropertyName("department")]
        public string? Department { get; set; }

        [JsonPropertyName("developer")]
        public string Developer { get; set; } = string.Empty;

        [JsonPropertyName("developed_date")]
        public string? DevelopedDate { get; set; }

        [JsonPropertyName("checker")]
        public string Checker { get; set; } = string.Empty;

        [JsonPropertyName("checked_date")]
        public string? CheckedDate { get; set; }

        [JsonPropertyName("tech_checker")]
        public string? TechChecker { get; set; }

        [JsonPropertyName("tech_checked_date")]
        public string? TechCheckedDate { get; set; }

        [JsonPropertyName("norm_checker")]
        public string NormChecker { get; set; } = string.Empty;

        [JsonPropertyName("norm_checked_date")]
        public string? NormCheckedDate { get; set; }

        [JsonPropertyName("approver")]
        public string Approver { get; set; } = string.Empty;

        [JsonPropertyName("approved_date")]
        public string? ApprovedDate { get; set; }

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

        [JsonPropertyName("inv_num_orig")]
        public string? InvNumOrig { get; set; }

        [JsonPropertyName("inv_num_repl")]
        public string? InvNumRepl { get; set; }

        [JsonPropertyName("inv_num_dup")]
        public string? InvNumDup { get; set; }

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

        [JsonPropertyName("include")]
        public bool? Include { get; set; }
    }

    private sealed class SwSpecCadLinkDto
    {
        [JsonPropertyName("component_id")]
        public string? ComponentId { get; set; }

        [JsonPropertyName("file_path")]
        public string? FilePath { get; set; }

        [JsonPropertyName("configuration")]
        public string? Configuration { get; set; }

        [JsonPropertyName("is_linked")]
        public bool IsLinked { get; set; }

        [JsonPropertyName("wrap_breaks_raw")]
        public string? WrapBreaksRaw { get; set; }
    }

    private sealed class SwSpecRowDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("type")]
        public string Type { get; set; } = "row";

        [JsonPropertyName("kind")]
        public string? Kind { get; set; }

        [JsonPropertyName("section")]
        public string? Section { get; set; }

        [JsonPropertyName("format")]
        public string? Format { get; set; }

        [JsonPropertyName("zone")]
        public string? Zone { get; set; }

        [JsonPropertyName("pos")]
        public string? Pos { get; set; }

        [JsonPropertyName("position_directive")]
        public string? PositionDirective { get; set; }

        [JsonPropertyName("is_position_locked")]
        public bool? IsPositionLocked { get; set; }

        [JsonPropertyName("is_row_locked")]
        public bool? IsRowLocked { get; set; }

        [JsonPropertyName("is_manual_wrap")]
        public bool? IsManualWrap { get; set; }

        [JsonPropertyName("page_break_before")]
        public bool? PageBreakBefore { get; set; }

        [JsonPropertyName("designation")]
        public string? Designation { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("qty")]
        public string? Qty { get; set; }

        [JsonPropertyName("numeric_qty")]
        public double? NumericQty { get; set; }

        [JsonPropertyName("unit")]
        public string? Unit { get; set; }

        [JsonPropertyName("note")]
        public string? Note { get; set; }

        [JsonPropertyName("group_key")]
        public string? GroupKey { get; set; }

        [JsonPropertyName("execution_suffix")]
        public string? ExecutionSuffix { get; set; }

        [JsonPropertyName("is_modified")]
        public bool? IsModified { get; set; }

        [JsonPropertyName("config_quantities")]
        public Dictionary<string, string>? ConfigQuantities { get; set; }

        [JsonPropertyName("cad_link")]
        public SwSpecCadLinkDto? CadLink { get; set; }
    }

    #endregion
}
