using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SWSpec.Core.Services;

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
    public string ProfilesDirectory => UserProfilesDirectory;
    public string BundledProfilesDirectory => Path.Combine(ConfigDirectory, "profiles");
    public string UserConfigDirectory { get; }
    public string UserProfilesDirectory => Path.Combine(UserConfigDirectory, "profiles");

    /// <summary>Возвращает стандартную пользовательскую папку конфигурации в <c>%LOCALAPPDATA%\SWSpec\config</c>.</summary>
    public static string GetDefaultUserConfigDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec", "config");

    /// <summary>Создаёт менеджер конфигураций для указанной папки <c>config/</c>, опциональной папки <c>templates/</c> и пользовательской папки записи.</summary>
    public ConfigManager(string configDirectory, string? templatesDirectory = null, string? userConfigDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(configDirectory))
        {
            throw new ArgumentException("Путь к папке конфигурации не может быть пустым.", nameof(configDirectory));
        }

        ConfigDirectory = Path.GetFullPath(configDirectory);
        TemplatesDirectory = string.IsNullOrWhiteSpace(templatesDirectory)
            ? Path.Combine(Directory.GetParent(ConfigDirectory)?.FullName ?? ConfigDirectory, "templates")
            : Path.GetFullPath(templatesDirectory);
        UserConfigDirectory = string.IsNullOrWhiteSpace(userConfigDirectory)
            ? (IsDirectoryWritable(ConfigDirectory) ? ConfigDirectory : GetDefaultUserConfigDirectory())
            : Path.GetFullPath(userConfigDirectory);
    }

    /// <summary>Загружает общие настройки приложения (<c>settings.json</c>).</summary>
    public AppSettings LoadSettings()
    {
        var userPath = Path.Combine(UserConfigDirectory, "settings.json");
        if (File.Exists(userPath))
        {
            return LoadOrDefault(userPath, static () => new AppSettings());
        }

        return LoadOrDefault(Path.Combine(ConfigDirectory, "settings.json"), static () => new AppSettings());
    }

    /// <summary>Сохраняет настройки приложения в <c>settings.json</c> (в пользовательскую папку данных).</summary>
    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveJson(Path.Combine(UserConfigDirectory, "settings.json"), settings);
    }

    /// <summary>Загружает карту приоритета чтения свойств SolidWorks (<c>property_mappings.json</c>).</summary>
    public PropertyMappingConfig LoadPropertyMappings() =>
        LoadOrDefault(ResolveReadableConfigPath("property_mappings.json"), PropertyMappingConfig.CreateDefault);

    /// <summary>Сохраняет карту сопоставления свойств в <c>property_mappings.json</c>.</summary>
    public void SavePropertyMappings(PropertyMappingConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SaveJson(Path.Combine(UserConfigDirectory, "property_mappings.json"), config);
    }

    /// <summary>Загружает правила классификации разделов ЕСКД (<c>groups.json</c>).</summary>
    public GroupsConfig LoadGroups() =>
        LoadOrDefault(ResolveReadableConfigPath("groups.json"), GroupsConfig.CreateDefault);

    /// <summary>Сохраняет правила классификации разделов в <c>groups.json</c>.</summary>
    public void SaveGroups(GroupsConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SaveJson(Path.Combine(UserConfigDirectory, "groups.json"), config);
    }

    /// <summary>Загружает иерархический справочник материалов (<c>materials.json</c>).</summary>
    public MaterialsDatabase LoadMaterials()
    {
        var path = ResolveReadableConfigPath("materials.json");
        return File.Exists(path) ? MaterialsDatabase.LoadFromJsonFile(path) : new MaterialsDatabase();
    }

    /// <summary>Загружает пользовательское состояние рабочего пространства (<c>user_settings.json</c>).</summary>
    public UserSettings LoadUserSettings() =>
        LoadOrDefault(Path.Combine(UserConfigDirectory, "user_settings.json"), static () => new UserSettings());

    /// <summary>Сохраняет пользовательское состояние рабочего пространства (<c>user_settings.json</c>).</summary>
    public void SaveUserSettings(UserSettings userSettings)
    {
        ArgumentNullException.ThrowIfNull(userSettings);
        SaveJson(Path.Combine(UserConfigDirectory, "user_settings.json"), userSettings);
    }

    /// <summary>Возвращает путь к файлу конфигурации с приоритетом пользовательской папки <see cref="UserConfigDirectory"/>.</summary>
    private string ResolveReadableConfigPath(string fileName)
    {
        var userPath = Path.Combine(UserConfigDirectory, fileName);
        if (File.Exists(userPath))
        {
            return userPath;
        }

        return Path.Combine(ConfigDirectory, fileName);
    }

    /// <summary>Загружает геометрические размеры бланка спецификации по ГОСТ 2.106 (<c>templates/tables/blank_dimensions.json</c>).</summary>
    public BlankDimensionsConfig LoadBlankDimensions() =>
        LoadOrDefault(
            Path.Combine(TemplatesDirectory, "tables", "blank_dimensions.json"),
            BlankDimensionsConfig.CreateDefault);

    /// <summary>Загружает профиль основной надписи из пользовательской или встроенной папки <c>profiles/&lt;name&gt;.json</c>.</summary>
    public StampProfile LoadProfile(string profileName = "default")
    {
        var safeName = SanitizeProfileName(profileName);
        var userPath = Path.Combine(UserProfilesDirectory, $"{safeName}.json");
        var bundledPath = Path.Combine(BundledProfilesDirectory, $"{safeName}.json");

        string resolvedPath;
        if (string.Equals(safeName, "default", StringComparison.OrdinalIgnoreCase))
        {
            resolvedPath = File.Exists(bundledPath) ? bundledPath : userPath;
        }
        else
        {
            resolvedPath = File.Exists(userPath) ? userPath : bundledPath;
        }

        var profile = LoadOrDefault(resolvedPath, StampProfile.CreateDefaultWhiteLabel);
        if (string.IsNullOrWhiteSpace(profile.ProfileName))
        {
            profile.ProfileName = safeName;
        }

        return profile;
    }

    /// <summary>Сохраняет профиль основной надписи в пользовательскую папку <c>profiles/</c>.</summary>
    public void SaveProfile(StampProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var safeName = SanitizeProfileName(profile.ProfileName);
        profile.ProfileName = safeName;
        SaveJson(Path.Combine(UserProfilesDirectory, $"{safeName}.json"), profile);
    }

    /// <summary>
    /// Возвращает список всех доступных профилей основной надписи из встроенной и пользовательской папок <c>profiles/</c>.
    /// </summary>
    public IReadOnlyList<string> ListProfileNames()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var dir in new[] { BundledProfilesDirectory, UserProfilesDirectory })
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    seen.Add(name);
                }
            }
        }

        var names = seen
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

        ValidateJsonFile<StampProfile>(Path.Combine(BundledProfilesDirectory, "default.json"), result, profile =>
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

        var materialsPath = ResolveReadableConfigPath("materials.json");
        if (File.Exists(materialsPath))
        {
            ValidateJsonFile<MaterialsCatalog>(materialsPath, result, catalog =>
            {
                if (catalog.Categories.Count == 0)
                {
                    result.Warnings.Add("В materials.json не задано ни одной категории материалов.");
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

    private static bool IsDirectoryWritable(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return false;
            }

            var probe = Path.Combine(directory, $".write_test_{Guid.NewGuid():N}.tmp");
            using var fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch
        {
            return false;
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
