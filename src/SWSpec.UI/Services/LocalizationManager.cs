using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace SWSpec.UI.Services;

/// <summary>
/// Сервис многоязычной локализации интерфейса на основе внешних JSON-словарей (ru-RU / en-US).
/// </summary>
public sealed class LocalizationManager
{
    private static readonly Lazy<LocalizationManager> _instance = new(() => new LocalizationManager());

    private string _currentLanguage = "ru-RU";
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

    private LocalizationManager()
    {
        LoadLanguage(_currentLanguage);
    }

    /// <summary>
    /// Singleton экземпляр LocalizationManager.
    /// </summary>
    public static LocalizationManager Instance => _instance.Value;

    /// <summary>
    /// Текущий активный код языка (ru-RU или en-US).
    /// </summary>
    public string CurrentLanguage => _currentLanguage;

    /// <summary>
    /// Событие смены языка интерфейса.
    /// </summary>
    public event EventHandler<string>? LanguageChanged;

    /// <summary>
    /// Получение локализованной строки по ключу.
    /// </summary>
    public string this[string key] => GetString(key);

    /// <summary>
    /// Возвращает переведенную строку или исходный ключ, если перевод не найден.
    /// </summary>
    public string GetString(string key, string? defaultValue = null)
    {
        if (_strings.TryGetValue(key, out var value))
        {
            return value;
        }

        return defaultValue ?? key;
    }

    /// <summary>
    /// Устанавливает текущий язык и перезагружает словарь переводов.
    /// </summary>
    /// <param name="languageCode">Код языка: "ru-RU" или "en-US".</param>
    public void SetLanguage(string languageCode)
    {
        if (string.Equals(_currentLanguage, languageCode, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (LoadLanguage(languageCode))
        {
            _currentLanguage = languageCode;
            LanguageChanged?.Invoke(this, _currentLanguage);
        }
    }

    /// <summary>
    /// Переключает язык между русским и английским.
    /// </summary>
    public void ToggleLanguage()
    {
        var nextLang = string.Equals(_currentLanguage, "ru-RU", StringComparison.OrdinalIgnoreCase) ? "en-US" : "ru-RU";
        SetLanguage(nextLang);
    }

    private bool LoadLanguage(string code)
    {
        try
        {
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "config", "i18n", $"{code}.json"),
                Path.Combine(baseDir, "..", "..", "..", "..", "config", "i18n", $"{code}.json"),
                Path.Combine(baseDir, "..", "..", "config", "i18n", $"{code}.json"),
                Path.Combine(@"D:\Antigravity\SWSpec\sw-spec\config\i18n", $"{code}.json")
            };

            string? foundPath = null;
            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    foundPath = path;
                    break;
                }
            }

            if (foundPath == null)
            {
                return false;
            }

            var jsonText = File.ReadAllText(foundPath);
            using var doc = JsonDocument.Parse(jsonText);

            _strings.Clear();
            FlattenJson(doc.RootElement, string.Empty);

            // Обновление ресурсов WPF
            UpdateWpfResources();

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void FlattenJson(JsonElement element, string prefix)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJson(prop.Value, key);
                }
                break;

            case JsonValueKind.String:
                _strings[prefix] = element.GetString() ?? string.Empty;
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                _strings[prefix] = element.ToString();
                break;
        }
    }

    private void UpdateWpfResources()
    {
        var app = Application.Current;
        if (app == null) return;

        foreach (var kv in _strings)
        {
            var resourceKey = $"Loc.{kv.Key}";
            app.Resources[resourceKey] = kv.Value;
        }
    }
}
