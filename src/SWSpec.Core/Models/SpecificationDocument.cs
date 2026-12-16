using System;
using System.Collections.Generic;
using System.Linq;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Models;

/// <summary>
/// Корневая модель документа спецификации SW-Specification (.swspec).
/// </summary>
public sealed class SpecificationDocument
{
    /// <summary>Идентификатор формата файла спецификации.</summary>
    public string Format { get; set; } = "swspec";

    /// <summary>Версия схемы файла .swspec.</summary>
    public string SchemaVersion { get; set; } = "2.0";

    /// <summary>Версия приложения, создавшего или сохранившего документ.</summary>
    public string AppVersion { get; set; } = "1.0.0";

    /// <summary>Метка времени первичного создания документа.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>Метка времени последнего сохранения.</summary>
    public DateTime SavedAt { get; set; } = DateTime.Now;

    /// <summary>Код языка локализации документа (ru-RU / en-US).</summary>
    public string Language { get; set; } = "ru-RU";

    /// <summary>Тип бланка спецификации (единичная или групповая Варианты А, Б, В, Г).</summary>
    public SpecificationFormType FormType { get; set; } = SpecificationFormType.Single;

    /// <summary>Путь к исходному файлу сборки SolidWorks (.sldasm), из которой считана спецификация.</summary>
    public string SourceAssemblyPath { get; set; } = string.Empty;

    /// <summary>Активная (базовая) конфигурация сборки.</summary>
    public string ActiveConfiguration { get; set; } = string.Empty;

    /// <summary>Версия SolidWorks, использованная при последней синхронизации.</summary>
    public string SolidWorksVersion { get; set; } = string.Empty;

    /// <summary>Дата и время последней синхронизации со сборкой SolidWorks.</summary>
    public DateTime? LastSyncedAt { get; set; }

    /// <summary>Имя активного профиля основной надписи (White-Label).</summary>
    public string ProfileName { get; set; } = "default";

    /// <summary>Включен ли автоматический перенос длинных строк для данного документа.</summary>
    public bool AutoWrapText { get; set; } = true;

    /// <summary>Параметры пагинации (26/30 строк, отступы, резервы) данного документа.</summary>
    public PaginationSettings Pagination { get; set; } = new();

    /// <summary>Данные основной и дополнительной надписи (штампа).</summary>
    public StampData Stamp { get; set; } = new();

    /// <summary>Разделы спецификации, сгруппированные по ГОСТ 2.106-96.</summary>
    public List<SpecificationSection> Sections { get; set; } = new();

    /// <summary>Исполнения (конфигурации) для групповых спецификаций.</summary>
    public List<ConfigurationData> Configurations { get; set; } = new();

    /// <summary>Постраничное представление документа (результат работы PaginationEngine).</summary>
    public List<SpecificationPage> Pages { get; set; } = new();

    /// <summary>Индивидуальные настройки резервных позиций по разделам.</summary>
    public Dictionary<SectionType, int> ReservePositionsBySection { get; set; } = new();

    /// <summary>
    /// Ручные привязки нераспределенных 3D-компонентов (нормализованный путь к файлу -> раздел ЕСКД),
    /// заданные пользователем через дерево документа без изменения файлов SolidWorks.
    /// </summary>
    public Dictionary<string, SectionType> ManualSectionOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Возвращает существующий раздел указанного типа или создает новый.
    /// </summary>
    public SpecificationSection GetOrCreateSection(SectionType sectionType)
    {
        var existing = Sections.FirstOrDefault(s => !s.IsVariableDataSection && s.SectionType == sectionType);
        if (existing != null)
        {
            return existing;
        }

        var created = new SpecificationSection(sectionType, Language);
        if (ReservePositionsBySection.TryGetValue(sectionType, out var reserve))
        {
            created.ReservePositions = reserve;
        }

        Sections.Add(created);
        return created;
    }

    /// <summary>
    /// Возвращает разделы в строгом порядке ГОСТ 2.106-96 (1..8), содержащие строки.
    /// </summary>
    public IReadOnlyList<SpecificationSection> GetOrderedNonEmptySections() =>
        Sections
            .Where(s => s.Rows.Count > 0)
            .OrderBy(s => s.SortOrder)
            .ToList();

    /// <summary>
    /// Возвращает плоский список всех строк документа (из сформированных страниц, либо из разделов).
    /// </summary>
    public List<SpecificationRow> GetAllFlatRows()
    {
        if (Pages.Count > 0)
        {
            return Pages.SelectMany(p => p.Rows).ToList();
        }

        var flat = new List<SpecificationRow>();
        foreach (var section in GetOrderedNonEmptySections())
        {
            if (section.IsVariableDataSection)
            {
                if (section.Rows.FirstOrDefault()?.Kind != RowKind.VariableDataHeader)
                {
                    flat.Add(SpecificationRow.CreateVariableDataHeader(section.Title));
                }
            }
            else
            {
                flat.Add(SpecificationRow.CreateSectionHeader(section.SectionType, section.Title, Language));
            }
            flat.AddRange(section.Rows);
        }

        return flat;
    }
}
