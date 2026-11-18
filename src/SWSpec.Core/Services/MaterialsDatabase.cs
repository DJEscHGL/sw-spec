using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using SWSpec.Core.Configuration;

namespace SWSpec.Core.Services;

/// <summary>
/// Иерархический справочник материалов ЕСКД (поддержка JSON config/materials.json и legacy SWR Materials.dat).
/// </summary>
public sealed class MaterialsDatabase
{
    private readonly List<MaterialEntry> _entries = new();
    private readonly Dictionary<string, MaterialEntry> _exactLookup = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Исходная иерархическая структура категорий материалов.</summary>
    public MaterialsCatalog Catalog { get; private set; } = new();

    /// <summary>Плоский список всех записей материалов с индексами сортировки.</summary>
    public IReadOnlyList<MaterialEntry> Entries => _entries;

    public MaterialsDatabase()
    {
        LoadCatalog(CreateDefaultCatalog());
    }

    public MaterialsDatabase(MaterialsCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        LoadCatalog(catalog);
    }

    /// <summary>
    /// Загружает справочник материалов из JSON-файла (<c>config/materials.json</c>).
    /// </summary>
    public static MaterialsDatabase LoadFromJsonFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new MaterialsDatabase();
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        return LoadFromJson(json);
    }

    /// <summary>
    /// Загружает справочник материалов из JSON-строки.
    /// </summary>
    public static MaterialsDatabase LoadFromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MaterialsDatabase();
        }

        var catalog = JsonSerializer.Deserialize<MaterialsCatalog>(json, ConfigManager.SerializerOptions);
        return catalog != null ? new MaterialsDatabase(catalog) : new MaterialsDatabase();
    }

    /// <summary>
    /// Загружает справочник материалов из устаревшего файла SWR <c>Materials.dat</c>.
    /// Поддерживает секционный формат (<c>[Категория]</c>, табуляция/отступы) и разделитель <c>|</c>.
    /// </summary>
    public static MaterialsDatabase LoadFromLegacyDatFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new MaterialsDatabase();
        }

        // Materials.dat в старых версиях мог быть в UTF-8 или Windows-1251
        var bytes = File.ReadAllBytes(filePath);
        string content;
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            content = strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            content = DecodeWindows1251(bytes);
        }

        return LoadFromLegacyDat(content);
    }

    /// <summary>
    /// Разбирает текстовое содержимое legacy-файла <c>Materials.dat</c>.
    /// </summary>
    public static MaterialsDatabase LoadFromLegacyDat(string content)
    {
        var catalog = new MaterialsCatalog
        {
            Description = "Импортировано из Materials.dat",
            Version     = "1.0"
        };

        if (string.IsNullOrWhiteSpace(content))
        {
            return new MaterialsDatabase(catalog);
        }

        MaterialCategory? currentCategory = null;
        MaterialSubcategory? currentSubcategory = null;

        using var reader = new StringReader(content);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith('#') || trimmed.StartsWith(';') || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            // Формат Category|Subcategory|Material
            if (trimmed.Contains('|'))
            {
                var parts = trimmed.Split('|', StringSplitOptions.TrimEntries);
                if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]))
                {
                    AddEntry(catalog, parts[0], parts[1], parts[2]);
                    continue;
                }

                if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]))
                {
                    AddEntry(catalog, parts[0], "Общие", parts[1]);
                    continue;
                }
            }

            // Формат [Категория]
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
            {
                var catName = trimmed[1..^1].Trim();
                currentCategory = GetOrCreateCategory(catalog, catName);
                currentSubcategory = null;
                continue;
            }

            // Иерархия по отступам (0 пробелов/табов = категория, 1 = подкатегория, 2+ = материал)
            var indent = CountIndentLevel(rawLine);
            if (indent == 0 && !LooksLikeMaterialSpecification(trimmed))
            {
                currentCategory = GetOrCreateCategory(catalog, trimmed);
                currentSubcategory = null;
            }
            else if (indent == 1 && currentCategory != null && !LooksLikeMaterialSpecification(trimmed))
            {
                currentSubcategory = GetOrCreateSubcategory(currentCategory, trimmed);
            }
            else
            {
                currentCategory ??= GetOrCreateCategory(catalog, "Общие материалы");
                currentSubcategory ??= GetOrCreateSubcategory(currentCategory, "Прочие");
                if (!currentSubcategory.Materials.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                {
                    currentSubcategory.Materials.Add(trimmed);
                }
            }
        }

        return new MaterialsDatabase(catalog);
    }

    /// <summary>
    /// Проверяет, присутствует ли указанный материал (точное совпадение или совпадение по марке/ГОСТ) в базе.
    /// </summary>
    public bool Contains(string? nameOrMaterial) => FindMatch(nameOrMaterial) != null;

    /// <summary>
    /// Находит наиболее релевантную запись материала в справочнике.
    /// </summary>
    public MaterialEntry? FindMatch(string? nameOrMaterial)
    {
        if (string.IsNullOrWhiteSpace(nameOrMaterial))
        {
            return null;
        }

        var normalized = NormalizeKey(nameOrMaterial);
        if (_exactLookup.TryGetValue(normalized, out var exact))
        {
            return exact;
        }

        // Частичное совпадение: входная строка содержит эталонный материал или наоборот (например «Сталь 45 ГОСТ 1050-88» <-> «Круг 20 Сталь 45 ГОСТ 1050-88»)
        foreach (var entry in _entries)
        {
            if (normalized.Contains(entry.NormalizedName, StringComparison.OrdinalIgnoreCase) ||
                entry.NormalizedName.Contains(normalized, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        // Совпадение по ключевому префиксу подкатегории/материала (первым 2 токенам, например «Сталь 45» или «Эмаль ПФ-115»)
        foreach (var entry in _entries)
        {
            if (!string.IsNullOrEmpty(entry.GradeToken) &&
                normalized.Contains(entry.GradeToken, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>
    /// Возвращает кортеж рангов сортировки (индекс категории, подкатегории, материала) по иерархии справочника.
    /// Для неизвестных материалов возвращает <c>(int.MaxValue, int.MaxValue, int.MaxValue)</c>.
    /// </summary>
    public (int CategoryIndex, int SubcategoryIndex, int MaterialIndex) GetSortRank(string? nameOrMaterial)
    {
        var match = FindMatch(nameOrMaterial);
        if (match != null)
        {
            return (match.CategoryIndex, match.SubcategoryIndex, match.MaterialIndex);
        }

        // Если точной записи нет, пробуем сопоставить хотя бы с категорией/подкатегорией по ключевым словам
        if (!string.IsNullOrWhiteSpace(nameOrMaterial))
        {
            var lower = nameOrMaterial.Trim().ToLowerInvariant();
            for (var c = 0; c < Catalog.Categories.Count; c++)
            {
                var cat = Catalog.Categories[c];
                for (var s = 0; s < cat.Subcategories.Count; s++)
                {
                    var sub = cat.Subcategories[s];
                    if (MatchesSubcategoryHint(lower, sub.Name))
                    {
                        return (c, s, int.MaxValue);
                    }
                }
            }
        }

        return (int.MaxValue, int.MaxValue, int.MaxValue);
    }

    /// <summary>
    /// Выполняет поиск материалов по подстроке (наименование, подкатегория или категория).
    /// </summary>
    public IReadOnlyList<MaterialEntry> Search(string? query, int maxResults = 50)
    {
        if (maxResults <= 0)
        {
            return Array.Empty<MaterialEntry>();
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return _entries.Take(maxResults).ToList();
        }

        var tokens = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _entries
            .Where(e => tokens.All(t =>
                e.Name.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                e.Subcategory.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                e.Category.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .Take(maxResults)
            .ToList();
    }

    private void LoadCatalog(MaterialsCatalog catalog)
    {
        Catalog = catalog;
        _entries.Clear();
        _exactLookup.Clear();

        for (var c = 0; c < catalog.Categories.Count; c++)
        {
            var category = catalog.Categories[c];
            for (var s = 0; s < category.Subcategories.Count; s++)
            {
                var subcategory = category.Subcategories[s];
                for (var m = 0; m < subcategory.Materials.Count; m++)
                {
                    var rawName = subcategory.Materials[m]?.Trim();
                    if (string.IsNullOrWhiteSpace(rawName))
                    {
                        continue;
                    }

                    var normalized = NormalizeKey(rawName);
                    var entry = new MaterialEntry(
                        Name: rawName,
                        Category: category.Name,
                        Subcategory: subcategory.Name,
                        CategoryIndex: c,
                        SubcategoryIndex: s,
                        MaterialIndex: m,
                        NormalizedName: normalized,
                        GradeToken: ExtractGradeToken(normalized));

                    _entries.Add(entry);
                    _exactLookup.TryAdd(normalized, entry);
                }
            }
        }
    }

    private static string NormalizeKey(string value)
    {
        var sb = new StringBuilder(value.Length);
        var prevSpace = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    private static string ExtractGradeToken(string normalizedName)
    {
        var gostIdx = normalizedName.IndexOf("ГОСТ", StringComparison.OrdinalIgnoreCase);
        var tuIdx = normalizedName.IndexOf("ТУ ", StringComparison.OrdinalIgnoreCase);
        var cutIdx = gostIdx >= 0 && tuIdx >= 0 ? Math.Min(gostIdx, tuIdx) : Math.Max(gostIdx, tuIdx);
        var prefix = (cutIdx > 0 ? normalizedName[..cutIdx] : normalizedName).Trim();
        return prefix.Length >= 4 ? prefix : string.Empty;
    }

    private static bool MatchesSubcategoryHint(string lowerName, string subcategoryName)
    {
        var sub = subcategoryName.ToLowerInvariant();
        if (sub.Contains("стал") && (lowerName.Contains("сталь") || lowerName.Contains("ст3") || lowerName.Contains("12х18")))
        {
            return true;
        }

        if (sub.Contains("алюмин") && (lowerName.Contains("амг") || lowerName.Contains("д16") || lowerName.Contains("алюмин")))
        {
            return true;
        }

        if (sub.Contains("пластмасс") && (lowerName.Contains("полиамид") || lowerName.Contains("фторопласт") || lowerName.Contains("текстолит") || lowerName.Contains("гетинакс")))
        {
            return true;
        }

        if (sub.Contains("резин") && (lowerName.Contains("резин") || lowerName.Contains("силикон")))
        {
            return true;
        }

        if ((sub.Contains("грунтов") || sub.Contains("лакокрас")) &&
            (lowerName.Contains("грунтовк") || lowerName.Contains("эмаль") || lowerName.Contains("краск") || lowerName.Contains("лак ")))
        {
            return true;
        }

        return false;
    }

    private static int CountIndentLevel(string line)
    {
        var spaces = 0;
        foreach (var ch in line)
        {
            if (ch == '\t')
            {
                spaces += 4;
            }
            else if (ch == ' ')
            {
                spaces++;
            }
            else
            {
                break;
            }
        }

        return spaces / 2;
    }

    private static bool LooksLikeMaterialSpecification(string text) =>
        text.Contains("ГОСТ", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("ТУ ", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("ОСТ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Декодирует байты кодировки Windows-1251 (CP1251) без зависимости от внешнего NuGet-пакета System.Text.Encoding.CodePages.
    /// </summary>
    private static string DecodeWindows1251(byte[] bytes)
    {
        const string upperHalf =
            "\u0402\u0403\u201A\u0453\u201E\u2026\u2020\u2021\u20AC\u2030\u0409\u2039\u040A\u040C\u040B\u040F" +
            "\u0452\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u003F\u2122\u0459\u203A\u045A\u045C\u045B\u045F" +
            "\u00A0\u040E\u045E\u0408\u00A4\u0490\u00A6\u00A7\u0401\u00A9\u0404\u00AB\u00AC\u00AD\u00AE\u0407" +
            "\u00B0\u00B1\u0406\u0456\u0491\u00B5\u00B6\u00B7\u0451\u2116\u0454\u00BB\u0458\u0405\u0455\u0457" +
            "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ" +
            "абвгдежзийклмнопрстуфхцчшщъыьэюя";

        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            var b = bytes[i];
            chars[i] = b < 0x80 ? (char)b : upperHalf[b - 0x80];
        }

        return new string(chars);
    }

    private static MaterialCategory GetOrCreateCategory(MaterialsCatalog catalog, string name)
    {
        var existing = catalog.Categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            return existing;
        }

        var created = new MaterialCategory { Name = name };
        catalog.Categories.Add(created);
        return created;
    }

    private static MaterialSubcategory GetOrCreateSubcategory(MaterialCategory category, string name)
    {
        var existing = category.Subcategories.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            return existing;
        }

        var created = new MaterialSubcategory { Name = name };
        category.Subcategories.Add(created);
        return created;
    }

    private static void AddEntry(MaterialsCatalog catalog, string categoryName, string subcategoryName, string materialName)
    {
        var cat = GetOrCreateCategory(catalog, string.IsNullOrWhiteSpace(categoryName) ? "Общие материалы" : categoryName);
        var sub = GetOrCreateSubcategory(cat, string.IsNullOrWhiteSpace(subcategoryName) ? "Прочие" : subcategoryName);
        if (!sub.Materials.Contains(materialName, StringComparer.OrdinalIgnoreCase))
        {
            sub.Materials.Add(materialName);
        }
    }

    public static MaterialsCatalog CreateDefaultCatalog() => new()
    {
        Description = "Иерархический классификатор материалов ЕСКД",
        Version     = "1.0",
        Categories  = new List<MaterialCategory>
        {
            new()
            {
                Name = "Металлы",
                Subcategories = new List<MaterialSubcategory>
                {
                    new()
                    {
                        Name = "Стали углеродистые",
                        Materials = new List<string>
                        {
                            "Сталь 20 ГОСТ 1050-88",
                            "Сталь 35 ГОСТ 1050-88",
                            "Сталь 45 ГОСТ 1050-88",
                            "Сталь 3сп ГОСТ 380-2005"
                        }
                    },
                    new()
                    {
                        Name = "Стали коррозионно-стойкие",
                        Materials = new List<string>
                        {
                            "12Х18Н10Т ГОСТ 5632-2014",
                            "08Х18Н10 ГОСТ 5632-2014"
                        }
                    },
                    new()
                    {
                        Name = "Алюминиевые сплавы",
                        Materials = new List<string>
                        {
                            "АМг3 ГОСТ 4784-97",
                            "АМг6 ГОСТ 4784-97",
                            "Д16Т ГОСТ 4784-97"
                        }
                    }
                }
            },
            new()
            {
                Name = "Неметаллы",
                Subcategories = new List<MaterialSubcategory>
                {
                    new()
                    {
                        Name = "Пластмассы",
                        Materials = new List<string>
                        {
                            "Полиамид ПА-6 ГОСТ 10589-87",
                            "Фторопласт-4 ГОСТ 10007-80",
                            "Текстолит ПТ ГОСТ 5-78Е",
                            "Гетинакс ГОСТ 2718-74"
                        }
                    },
                    new()
                    {
                        Name = "Резины и эластомеры",
                        Materials = new List<string>
                        {
                            "Резина 7-В-14 ТУ 38.005.1166-98",
                            "Силикон термостойкий"
                        }
                    },
                    new()
                    {
                        Name = "Грунтовки и лакокрасочные покрытия",
                        Materials = new List<string>
                        {
                            "Грунтовка ГФ-0119 ГОСТ 23343-78",
                            "Грунтовка ВЛ-02 ГОСТ 12707-77",
                            "Грунтовка ФЛ-03К ГОСТ 9109-81",
                            "Эмаль ПФ-115 ГОСТ 6465-76"
                        }
                    }
                }
            }
        }
    };
}

public sealed class MaterialsCatalog
{
    public string Description { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0";
    public List<MaterialCategory> Categories { get; set; } = new();
}

public sealed class MaterialCategory
{
    public string Name { get; set; } = string.Empty;
    public List<MaterialSubcategory> Subcategories { get; set; } = new();
}

public sealed class MaterialSubcategory
{
    public string Name { get; set; } = string.Empty;
    public List<string> Materials { get; set; } = new();
}

public sealed record MaterialEntry(
    string Name,
    string Category,
    string Subcategory,
    int CategoryIndex,
    int SubcategoryIndex,
    int MaterialIndex,
    string NormalizedName,
    string GradeToken);
