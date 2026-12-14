using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using SWSpec.Core.Services;

namespace SWSpec.UI.Services;

/// <summary>
/// Сервис многоязычной локализации интерфейса на основе внешних и встроенных JSON-словарей (ru-RU / en-US).
/// Поддерживает живое обновление всех WPF-привязок (<c>{Binding [Key]}</c> и <c>{DynamicResource Loc.Key}</c>).
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged
{
    private static readonly Lazy<LocalizationManager> _instance = new(() => new LocalizationManager());

    private string _currentLanguage = "ru-RU";
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

    private LocalizationManager()
    {
        LoadLanguage(_currentLanguage);
    }

    public static LocalizationManager Instance => _instance.Value;

    public string CurrentLanguage => _currentLanguage;

    public bool IsRussian => !string.Equals(_currentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);

    public event EventHandler<string>? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Получение локализованной строки по ключу (поддерживает индексаторную привязку XAML).</summary>
    public string this[string key] => GetString(key);

    /// <summary>Возвращает переведенную строку или значение по умолчанию, если перевод не найден.</summary>
    public string GetString(string key, string? defaultValue = null)
    {
        if (_strings.TryGetValue(key, out var value))
        {
            return value;
        }

        return defaultValue ?? key;
    }

    /// <summary>Форматирует локализованную строку по ключу с fallback-шаблоном.</summary>
    public string Format(string key, string fallbackFormat, params object[] args)
    {
        var fmt = GetString(key, fallbackFormat);
        try
        {
            return string.Format(fmt, args);
        }
        catch
        {
            return string.Format(fallbackFormat, args);
        }
    }

    /// <summary>Устанавливает текущий язык и обновляет все словари/привязки интерфейса.</summary>
    public void SetLanguage(string languageCode)
    {
        var normalized = string.Equals(languageCode, "en-US", StringComparison.OrdinalIgnoreCase)
            ? "en-US"
            : "ru-RU";

        if (string.Equals(_currentLanguage, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (LoadLanguage(normalized))
        {
            _currentLanguage = normalized;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRussian)));
            LanguageChanged?.Invoke(this, _currentLanguage);
        }
    }

    public void ToggleLanguage() =>
        SetLanguage(IsRussian ? "en-US" : "ru-RU");

    /// <summary>Синхронизирует ресурсы <c>Loc.*</c> с активным экземпляром <see cref="Application.Current"/>.</summary>
    public void SyncResources() => UpdateWpfResources();

    private bool LoadLanguage(string code)
    {
        try
        {
            var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var loadedAny = false;

            // 1. Встроенный словарь сборки служит полным базовым эталоном (защита от устаревших файлов на диске)
            var resName = $"SWSpec.UI.Assets.i18n.{code}.json";
            using (var stream = typeof(LocalizationManager).Assembly.GetManifestResourceStream(resName))
            {
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    var embeddedJson = reader.ReadToEnd();
                    if (!string.IsNullOrWhiteSpace(embeddedJson))
                    {
                        using var doc = JsonDocument.Parse(embeddedJson);
                        FlattenJson(doc.RootElement, string.Empty, merged);
                        loadedAny = true;
                    }
                }
            }

            // 2. Внешний файл config/i18n/{code}.json дополняет или переопределяет ключи
            var foundPath = ResolveLanguageFilePath(code);
            if (foundPath != null)
            {
                var fileJson = File.ReadAllText(foundPath);
                if (!string.IsNullOrWhiteSpace(fileJson))
                {
                    using var doc = JsonDocument.Parse(fileJson);
                    FlattenJson(doc.RootElement, string.Empty, merged);
                    loadedAny = true;
                }
            }

            if (!loadedAny)
            {
                DiagnosticLog.Warn("LocalizationManager", $"Файл локализации '{code}.json' не найден.");
                return false;
            }

            _strings.Clear();
            foreach (var kv in merged)
            {
                _strings[kv.Key] = kv.Value;
            }

            UpdateWpfResources();
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("LocalizationManager", $"Ошибка загрузки языка '{code}'.", ex);
            return false;
        }
    }

    private static string? ResolveLanguageFilePath(string code)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "config", "i18n", $"{code}.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static void FlattenJson(JsonElement element, string prefix, IDictionary<string, string> target)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJson(prop.Value, key, target);
                }
                break;

            case JsonValueKind.String:
                target[prefix] = element.GetString() ?? string.Empty;
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                target[prefix] = element.ToString();
                break;
        }
    }

    private void UpdateWpfResources()
    {
        var app = Application.Current;
        if (app == null) return;

        foreach (var kv in _strings)
        {
            app.Resources[$"Loc.{kv.Key}"] = kv.Value;
        }
    }
}
