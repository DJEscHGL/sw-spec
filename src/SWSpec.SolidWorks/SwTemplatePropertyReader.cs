using System;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SWSpec.SolidWorks;

/// <summary>
/// Набор свойств компонента, считанных по встроенным шаблонам <c>swTemplates</c>
/// (<c>part.prtprp</c>, <c>assembly.asmprp</c>, <c>drawing.drwprp</c>)
/// с учетом приоритета <c>Config -&gt; Global</c> и флагов SolidWorks Toolbox.
/// </summary>
public sealed record SwTemplateProperties
{
    public string Format { get; init; } = string.Empty;
    public string Designation { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Note { get; init; } = string.Empty;
    public string SectionRaw { get; init; } = string.Empty;
    public bool IsToolbox { get; init; }
    public bool FileNameAsProductName { get; init; }
}

/// <summary>
/// Заголовочные свойства корневой сборки (.SLDASM), используемые для заполнения
/// основной надписи и автоматической строки «Документация» (...СБ).
/// </summary>
public sealed record SwRootAssemblyHeader
{
    public string Designation { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Format { get; init; } = string.Empty;
}

/// <summary>
/// Читатель пользовательских свойств SolidWorks на базе встроенных шаблонов <c>swTemplates</c>.
/// Читает строго 5 свойств спецификации (<c>Формат</c>, <c>Обозначение</c>, <c>Наименование</c>,
/// <c>Примечание</c>, <c>Раздел</c>) и признаки SolidWorks Toolbox.
/// Технологические свойства (<c>Заготовка</c>, <c>Типоразмер</c>, <c>Материал</c>, <c>Масса</c>)
/// намеренно не считываются в строки спецификации.
/// </summary>
public sealed class SwTemplatePropertyReader
{
    /// <summary>Имя свойства «Формат» из шаблонов <c>swTemplates</c>.</summary>
    public const string PropertyFormat = "Формат";

    /// <summary>Имя свойства «Обозначение» из шаблонов <c>swTemplates</c>.</summary>
    public const string PropertyDesignation = "Обозначение";

    /// <summary>Имя свойства «Наименование» из шаблонов <c>swTemplates</c>.</summary>
    public const string PropertyName = "Наименование";

    /// <summary>Имя свойства «Примечание» из шаблонов <c>swTemplates</c>.</summary>
    public const string PropertyNote = "Примечание";

    /// <summary>Имя свойства «Раздел» из шаблонов <c>swTemplates</c>.</summary>
    public const string PropertySection = "Раздел";

    /// <summary>Свойство SolidWorks Toolbox: использовать имя файла как наименование изделия (<c>Да</c>/<c>Yes</c>).</summary>
    public const string PropertyFileNameAsProductName = "file_name_as_product_name";

    /// <summary>Свойство SolidWorks Toolbox: признак крепежного изделия (<c>1</c>/<c>Yes</c>/<c>True</c>).</summary>
    public const string PropertyIsFastener = "IsFastener";

    /// <summary>Свойство SolidWorks Toolbox: тип компонента Toolbox.</summary>
    public const string PropertySwToolboxPartType = "SwToolboxPartType";

    private static readonly string[] ToolboxPathMarkers =
    [
        @"\solidworks data\",
        @"/solidworks data/",
        @"\toolbox\",
        @"/toolbox/",
        @"\copiedparts\",
        @"/copiedparts/",
        @"\browser\gost\",
        @"\browser\iso\",
        @"\browser\din\",
        @"\browser\ansi\"
    ];

    /// <summary>
    /// Считывает свойства спецификации и признаки SolidWorks Toolbox для компонента
    /// с приоритетом <c>Config -&gt; Global</c>.
    /// </summary>
    public SwTemplateProperties ReadComponentProperties(
        IModelDoc2? modelDoc,
        string? configurationName,
        string? filePath = null)
    {
        var effectivePath = !string.IsNullOrWhiteSpace(filePath)
            ? filePath
            : SafeGetPathName(modelDoc);

        if (modelDoc is null)
        {
            return new SwTemplateProperties
            {
                IsToolbox = IsToolboxLibraryPath(effectivePath)
            };
        }

        var configManager = TryGetCustomPropertyManager(modelDoc, configurationName);
        var globalManager = TryGetCustomPropertyManager(modelDoc, string.Empty);

        var format = ReadWithPriority(configManager, globalManager, PropertyFormat);
        var designation = ReadWithPriority(configManager, globalManager, PropertyDesignation);
        var name = ReadCompositeName(configManager, globalManager, multiline: false);
        var note = ReadWithPriority(configManager, globalManager, PropertyNote);
        var sectionRaw = ReadWithPriority(configManager, globalManager, PropertySection);

        var fileNameAsProductNameRaw = ReadWithPriority(configManager, globalManager, PropertyFileNameAsProductName);
        var isFastenerRaw = ReadWithPriority(configManager, globalManager, PropertyIsFastener);
        var toolboxPartTypeRaw = ReadWithPriority(configManager, globalManager, PropertySwToolboxPartType);

        var fileNameAsProductName = IsAffirmativeFlag(fileNameAsProductNameRaw);
        var isToolbox =
            IsAffirmativeFlag(isFastenerRaw) ||
            IsToolboxPartTypePropertySet(toolboxPartTypeRaw) ||
            IsModelExtensionToolboxPart(modelDoc) ||
            IsToolboxLibraryPath(effectivePath);

        return new SwTemplateProperties
        {
            Format = format,
            Designation = designation,
            Name = name,
            Note = note,
            SectionRaw = sectionRaw,
            IsToolbox = isToolbox,
            FileNameAsProductName = fileNameAsProductName
        };
    }

    /// <summary>
    /// Считывает основные реквизиты корневой сборки (.SLDASM):
    /// <c>Обозначение</c>, <c>Наименование</c>, <c>Формат</c> с приоритетом <c>Config -&gt; Global</c>.
    /// </summary>
    public SwRootAssemblyHeader ReadRootAssemblyHeader(IModelDoc2 assemblyDoc, string? activeConfiguration)
    {
        ArgumentNullException.ThrowIfNull(assemblyDoc);

        var configManager = TryGetCustomPropertyManager(assemblyDoc, activeConfiguration);
        var globalManager = TryGetCustomPropertyManager(assemblyDoc, string.Empty);

        return new SwRootAssemblyHeader
        {
            Designation = ReadWithPriority(configManager, globalManager, PropertyDesignation),
            Name = ReadCompositeName(configManager, globalManager, multiline: true),
            Format = ReadWithPriority(configManager, globalManager, PropertyFormat)
        };
    }

    private static readonly string[] NameLine1Candidates = ["Наименование", "Наименование 1", "Наименование1", "Наименование_1", "Name"];
    private static readonly string[] NameLine2Candidates = ["Наименование 2", "Наименование2", "Наименование_2", "Наименование строка 2", "Name 2", "Name2"];
    private static readonly string[] NameLine3Candidates = ["Наименование 3", "Наименование3", "Наименование_3", "Наименование строка 3", "Name 3", "Name3"];

    /// <summary>
    /// Считывает полное наименование: основное свойство и, при наличии, дополнительные строки
    /// («Наименование 2», «Наименование 3»). Для штампа строки разделяются переносом, для таблицы — пробелом.
    /// </summary>
    private static string ReadCompositeName(
        ICustomPropertyManager? configManager,
        ICustomPropertyManager? globalManager,
        bool multiline)
    {
        var part1 = ReadFirstNonEmpty(configManager, globalManager, NameLine1Candidates);
        var part2 = ReadFirstNonEmpty(configManager, globalManager, NameLine2Candidates);
        var part3 = ReadFirstNonEmpty(configManager, globalManager, NameLine3Candidates);

        var parts = new System.Collections.Generic.List<string>(3);
        if (part1.Length > 0) parts.Add(part1);
        if (part2.Length > 0 && !part1.Contains(part2, StringComparison.OrdinalIgnoreCase)) parts.Add(part2);
        if (part3.Length > 0 && !part1.Contains(part3, StringComparison.OrdinalIgnoreCase)) parts.Add(part3);
        if (parts.Count == 0) return string.Empty;

        var normalized = SWSpec.Core.Services.FileNamePropertyParser.NormalizeMultilineProperty(string.Join("\n", parts));
        return multiline ? normalized : normalized.Replace('\n', ' ');
    }

    private static string ReadFirstNonEmpty(
        ICustomPropertyManager? configManager,
        ICustomPropertyManager? globalManager,
        string[] candidateNames)
    {
        foreach (var prop in candidateNames)
        {
            var val = ReadWithPriority(configManager, globalManager, prop);
            if (!string.IsNullOrWhiteSpace(val)) return val;
        }
        return string.Empty;
    }

    /// <summary>
    /// Считывает одно пользовательское свойство документа с приоритетом:
    /// сначала активная конфигурация (<c>Config</c>), затем общие свойства файла (<c>Global</c>).
    /// </summary>
    public string ReadPropertyConfigThenGlobal(IModelDoc2 modelDoc, string? configurationName, string propertyName)
    {
        ArgumentNullException.ThrowIfNull(modelDoc);

        if (string.IsNullOrWhiteSpace(propertyName))
        {
            return string.Empty;
        }

        var configManager = TryGetCustomPropertyManager(modelDoc, configurationName);
        var globalManager = TryGetCustomPropertyManager(modelDoc, string.Empty);

        return ReadWithPriority(configManager, globalManager, propertyName.Trim());
    }

    /// <summary>
    /// Проверяет, представляет ли строковое значение утвердительный флаг SolidWorks / Toolbox
    /// (<c>Да</c>, <c>Yes</c>, <c>True</c>, <c>1</c>).
    /// </summary>
    public static bool IsAffirmativeFlag(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim();
        return normalized.Equals("Да", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("True", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("1", StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет, указывает ли значение свойства <c>SwToolboxPartType</c> на компонент Toolbox.
    /// </summary>
    public static bool IsToolboxPartTypePropertySet(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim();
        return !normalized.Equals("0", StringComparison.Ordinal) &&
               !normalized.Equals("False", StringComparison.OrdinalIgnoreCase) &&
               !normalized.Equals("No", StringComparison.OrdinalIgnoreCase) &&
               !normalized.Equals("Нет", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Определяет по пути файла, расположен ли компонент в библиотеке SolidWorks Toolbox.
    /// </summary>
    public static bool IsToolboxLibraryPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = filePath.Trim();
        foreach (var marker in ToolboxPathMarkers)
        {
            if (normalized.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ReadWithPriority(
        ICustomPropertyManager? configManager,
        ICustomPropertyManager? globalManager,
        string propertyName)
    {
        if (configManager is not null &&
            TryReadSingleProperty(configManager, propertyName, out var configValue))
        {
            return configValue;
        }

        if (globalManager is not null &&
            TryReadSingleProperty(globalManager, propertyName, out var globalValue))
        {
            return globalValue;
        }

        return string.Empty;
    }

    private static bool TryReadSingleProperty(
        ICustomPropertyManager manager,
        string propertyName,
        out string value)
    {
        value = string.Empty;

        try
        {
            var result = manager.Get5(propertyName, false, out string rawValue, out string resolvedValue, out _);
            if (result == (int)swCustomInfoGetResult_e.swCustomInfoGetResult_NotPresent)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(resolvedValue))
            {
                value = resolvedValue.Trim();
                return true;
            }

            if (!string.IsNullOrWhiteSpace(rawValue))
            {
                var trimmedRaw = rawValue.Trim();
                // Не подставляем нераскрытые формулы $PRP:... если вычисленное значение пусто.
                if (!trimmedRaw.StartsWith("$PRP", StringComparison.OrdinalIgnoreCase))
                {
                    value = trimmedRaw;
                    return true;
                }
            }
        }
        catch (COMException)
        {
            // Ошибка COM при чтении свойства — безопасно откатываемся на следующий уровень приоритета.
        }
        catch (InvalidComObjectException)
        {
            // Освобожденный COM-объект.
        }

        return false;
    }

    private static ICustomPropertyManager? TryGetCustomPropertyManager(
        IModelDoc2 modelDoc,
        string? configurationName)
    {
        try
        {
            var extension = modelDoc.Extension;
            if (extension is null)
            {
                return null;
            }

            var cfgKey = string.IsNullOrWhiteSpace(configurationName)
                ? string.Empty
                : configurationName.Trim();

            return extension.get_CustomPropertyManager(cfgKey);
        }
        catch (COMException)
        {
            return null;
        }
        catch (InvalidComObjectException)
        {
            return null;
        }
    }

    private static bool IsModelExtensionToolboxPart(IModelDoc2 modelDoc)
    {
        try
        {
            var extension = modelDoc.Extension;
            if (extension is null)
            {
                return false;
            }

            // 0 = swNotAToolboxPart, 1 = swToolboxCopiedPart, 2 = swToolboxStandardPart.
            return extension.ToolboxPartType > 0;
        }
        catch (COMException)
        {
            return false;
        }
        catch (InvalidComObjectException)
        {
            return false;
        }
    }

    private static string SafeGetPathName(IModelDoc2? modelDoc)
    {
        if (modelDoc is null)
        {
            return string.Empty;
        }

        try
        {
            return modelDoc.GetPathName() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
