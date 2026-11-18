using System;
using System.Collections.Generic;

namespace SWSpec.Core.Models;

/// <summary>
/// Неизменяемый снимок корневой сборки SolidWorks (.SLDASM) и списка компонентов 1-го уровня,
/// считанных напрямую по шаблонам <c>swTemplates</c> (приоритет Config -> Global).
/// </summary>
public sealed record SwAssemblySnapshot
{
    public string FilePath { get; init; } = string.Empty;
    public string ActiveConfiguration { get; init; } = string.Empty;
    public IReadOnlyList<string> Configurations { get; init; } = Array.Empty<string>();
    public string SolidWorksVersion { get; init; } = string.Empty;
    public string Designation { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Format { get; init; } = string.Empty;
    public IReadOnlyList<SwComponentSnapshot> Components { get; init; } = Array.Empty<SwComponentSnapshot>();
}

/// <summary>
/// Неизменяемый снимок компонента 1-го уровня сборки SolidWorks, включая
/// свойства спецификации (<c>Формат</c>, <c>Обозначение</c>, <c>Наименование</c>, <c>Примечание</c>, <c>Раздел</c>)
/// и признаки фильтрации / SolidWorks Toolbox.
/// </summary>
public sealed record SwComponentSnapshot
{
    public string FilePath { get; init; } = string.Empty;
    public string FileNameWithoutExt { get; init; } = string.Empty;
    public string Configuration { get; init; } = string.Empty;
    public string Format { get; init; } = string.Empty;
    public string Designation { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string SectionRaw { get; init; } = string.Empty;
    public int Quantity { get; init; } = 1;
    public bool IsEnvelope { get; init; }
    public bool IsSuppressed { get; init; }
    public bool IsExcludedFromBom { get; init; }
    public bool IsToolbox { get; init; }
    public bool FileNameAsProductName { get; init; }
}

/// <summary>
/// Информация о компоненте сборки, который не был распределен в таблицу спецификации
/// (например, отсутствует или не распознано свойство «Раздел» и компонент не является Toolbox).
/// Отображается красным индикатором в узле «Не распределено» дерева документа.
/// </summary>
public sealed record UnclassifiedComponentInfo
{
    public string FilePath { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Configuration { get; init; } = string.Empty;
    public int Quantity { get; init; } = 1;
    public string Reason { get; init; } = string.Empty;
}

/// <summary>
/// Итоговая статистика и список нераспределенных компонентов после операции Smart Merge
/// снимка сборки SolidWorks в документ спецификации с учетом блокировки строк (<c>IsRowLocked</c>).
/// </summary>
public sealed record AssemblyMergeResult
{
    public int AddedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int RemovedCount { get; init; }
    public int SkippedLockedCount { get; init; }
    public IReadOnlyList<UnclassifiedComponentInfo> UnclassifiedComponents { get; init; } = Array.Empty<UnclassifiedComponentInfo>();
}
