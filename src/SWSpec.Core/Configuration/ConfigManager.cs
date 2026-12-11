using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Результат проверки конфигурации приложения и профилей.
/// </summary>
public sealed class ConfigValidationResult
{
    public bool IsValid => Errors.Count == 0;
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Менеджер загрузки, сохранения и валидации JSON-конфигураций SW-Specification (White-Label).
/// </summary>
public sealed class ConfigManager
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented               = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling         = JsonCommentHandling.Skip,
        AllowTrailingCommas         = true,
        Encoder                     = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Корневая папка конфигурации (обычно <c>config/</c>).</summary>
    public string ConfigDirectory { get; }

    /// <summary>Корневая папка шаблонов (обычно <c>templates/</c>).</summary>
    public string TemplatesDirectory { get; }

    /// <summary>Папка профилей основной надписи (<c>config/profiles/</c>).</summary>
    public string ProfilesDirectory => Path.Combine(ConfigDirectory, "profiles");

    /// <summary>Создаёт менеджер конфигураций для указанной папки <c>config/</c> и опциональной папки <c>templates/</c>.</summary>
    public ConfigManager(string configDirectory, string? templatesDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(configDirectory))
        {
            throw new ArgumentException("Путь к папке конфигурации не может быть пустым.", nameof(configDirectory));
        }

        ConfigDirectory = Path.GetFullPath(configDirectory);
        TemplatesDirectory = string.IsNullOrWhiteSpace(templatesDirectory)
            ? Path.Combine(Directory.GetParent(ConfigDirectory)?.FullName ?? ConfigDirectory, "templates")
            : Path.GetFullPath(templatesDirectory);
    }

    /// <summary>Загружает общие настройки приложения (<c>settings.json</c>).</summary>
    public AppSettings LoadSettings() =>
        LoadOrDefault(Path.Combine(ConfigDirectory, "settings.json"), static () => new AppSettings());

    /// <summary>Сохраняет настройки приложения в <c>settings.json</c>.</summary>
    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveJson(Path.Combine(ConfigDirectory, "settings.json"), settings);
    }

    /// <summary>Загружает карту приоритета чтения свойств SolidWorks (<c>property_mappings.json</c>).</summary>
    public PropertyMappingConfig LoadPropertyMappings() =>
        LoadOrDefault(Path.Combine(ConfigDirectory, "property_mappings.json"), PropertyMappingConfig.CreateDefault);

    /// <summary>Сохраняет карту сопоставления свойств в <c>property_mappings.json</c>.</summary>
    public void SavePropertyMappings(PropertyMappingConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SaveJson(Path.Combine(ConfigDirectory, "property_mappings.json"), config);
    }

    /// <summary>Загружает правила классификации разделов ЕСКД (<c>groups.json</c>).</summary>
    public GroupsConfig LoadGroups() =>
        LoadOrDefault(Path.Combine(ConfigDirectory, "groups.json"), GroupsConfig.CreateDefault);

    /// <summary>Сохраняет правила классификации разделов в <c>groups.json</c>.</summary>
    public void SaveGroups(GroupsConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SaveJson(Path.Combine(ConfigDirectory, "groups.json"), config);
    }

    /// <summary>Загружает геометрические размеры бланка спецификации по ГОСТ 2.106 (<c>templates/tables/blank_dimensions.json</c>).</summary>
    public BlankDimensionsConfig LoadBlankDimensions() =>
        LoadOrDefault(
            Path.Combine(TemplatesDirectory, "tables", "blank_dimensions.json"),
            BlankDimensionsConfig.CreateDefault);

    /// <summary>Загружает профиль основной надписи из <c>config/profiles/&lt;name&gt;.json</c>.</summary>
    public StampProfile LoadProfile(string profileName = "default")
    {
        var safeName = SanitizeProfileName(profileName);
        var path = Path.Combine(ProfilesDirectory, $"{safeName}.json");
        var profile = LoadOrDefault(path, StampProfile.CreateDefaultWhiteLabel);
        if (string.IsNullOrWhiteSpace(profile.ProfileName))
        {
            profile.ProfileName = safeName;
        }

        return profile;
    }

    /// <summary>Сохраняет профиль основной надписи в <c>config/profiles/</c> (White-Label).</summary>
    public void SaveProfile(StampProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var safeName = SanitizeProfileName(profile.ProfileName);
        profile.ProfileName = safeName;
        SaveJson(Path.Combine(ProfilesDirectory, $"{safeName}.json"), profile);
    }

    /// <summary>
    /// Возвращает список всех доступных профилей основной надписи из <c>config/profiles/</c>.
    /// </summary>
    public IReadOnlyList<string> ListProfileNames()
    {
        if (!Directory.Exists(ProfilesDirectory))
        {
            return new[] { "default" };
        }

        var names = Directory
            .EnumerateFiles(ProfilesDirectory, "*.json", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileNameWithoutExtension)
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .Select(static n => n!)
            .OrderBy(static n => string.Equals(n, "default", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return names.Count > 0 ? names : new[] { "default" };
    }

    /// <summary>
    /// Выполняет комплексную проверку корректности всех JSON-файлов конфигурации и соответствия требованиям ГОСТ/White-Label.
    /// </summary>
    public ConfigValidationResult ValidateAll()
    {
        var result = new ConfigValidationResult();

        ValidateJsonFile<AppSettings>(Path.Combine(ConfigDirectory, "settings.json"), result, settings =>
        {
            if (settings.Pagination.MaxLinesFirstPage < 10 || settings.Pagination.MaxLinesFirstPage > 40)
            {
                result.Errors.Add($"Некорректное значение MaxLinesFirstPage: {settings.Pagination.MaxLinesFirstPage}.");
            }

            if (settings.Pagination.MaxLinesSubsequentPages < 10 || settings.Pagination.MaxLinesSubsequentPages > 45)
            {
                result.Errors.Add($"Некорректное значение MaxLinesSubsequentPages: {settings.Pagination.MaxLinesSubsequentPages}.");
            }

            if (string.IsNullOrWhiteSpace(settings.Formatting.WrapPropertyName))
            {
                result.Errors.Add("Не задано имя свойства переносов (Formatting.WrapPropertyName).");
            }
        });

        ValidateJsonFile<PropertyMappingConfig>(Path.Combine(ConfigDirectory, "property_mappings.json"), result, mappings =>
        {
            string[] requiredKeys = { "Format", "Designation", "Name", "Quantity", "Note", "Section" };
            foreach (var key in requiredKeys)
            {
                if (!mappings.Columns.TryGetValue(key, out var col) || col.CandidateProperties.Count == 0)
                {
                    result.Errors.Add($"В property_mappings.json отсутствует обязательное сопоставление '{key}'.");
                }
            }
        });

        ValidateJsonFile<GroupsConfig>(Path.Combine(ConfigDirectory, "groups.json"), result, groups =>
        {
            if (groups.StandardProducts.Categories.Count == 0)
            {
                result.Warnings.Add("В groups.json не задано ни одной категории стандартных изделий.");
            }
        });

        ValidateJsonFile<StampProfile>(Path.Combine(ProfilesDirectory, "default.json"), result, profile =>
        {
            if (!profile.IsBlankWhiteLabel())
            {
                result.Errors.Add("Профиль по умолчанию (profiles/default.json) нарушает требование White-Label: содержит заполненные персональные или организационные поля.");
            }
        });

        var blankPath = Path.Combine(TemplatesDirectory, "tables", "blank_dimensions.json");
        if (File.Exists(blankPath))
        {
            ValidateJsonFile<BlankDimensionsConfig>(blankPath, result, blank =>
            {
                var sumWidth = blank.Table.Columns.Sum(c => c.WidthMm);
                if (Math.Abs(sumWidth - blank.Table.WidthMm) > 0.1)
                {
                    result.Errors.Add($"Сумма ширин столбцов ({sumWidth:0.##} мм) не равна ширине таблицы ({blank.Table.WidthMm:0.##} мм).");
                }
            });
        }

        return result;
    }

    private static T LoadOrDefault<T>(string filePath, Func<T> defaultFactory) where T : class
    {
        if (!File.Exists(filePath))
        {
            return defaultFactory();
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(json))
        {
            return defaultFactory();
        }

        return JsonSerializer.Deserialize<T>(json, SerializerOptions) ?? defaultFactory();
    }

    private static void SaveJson<T>(string filePath, T value)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(value, SerializerOptions);
        File.WriteAllText(filePath, json, Utf8NoBom);
    }

    private static void ValidateJsonFile<T>(string path, ConfigValidationResult result, Action<T> validator) where T : class
    {
        if (!File.Exists(path))
        {
            result.Errors.Add($"Файл конфигурации не найден: {path}");
            return;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var model = JsonSerializer.Deserialize<T>(json, SerializerOptions);
            if (model == null)
            {
                result.Errors.Add($"Не удалось десериализовать файл конфигурации: {path}");
                return;
            }

            validator(model);
        }
        catch (Exception ex)
        {
            result.Errors.Add($"Ошибка разбора JSON '{path}': {ex.Message}");
        }
    }

    private static string SanitizeProfileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "default";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "default" : cleaned;
    }
}
