using System;
using System.Collections.Generic;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Правила группировки и сортировки разделов «Стандартные изделия» и «Прочие изделия»
/// (соответствуют файлу config/groups.json).
/// </summary>
public sealed class GroupsConfig
{
    public string Description { get; set; } = "Правила группировки и сортировки для разделов 'Стандартные изделия' и 'Прочие изделия'";
    public string Version { get; set; } = "1.0";
    public StandardProductsConfig StandardProducts { get; set; } = new();
    public OtherProductsConfig OtherProducts { get; set; } = new();

    /// <summary>
    /// Находит категорию стандартного изделия по ключевым словам в наименовании.
    /// </summary>
    public StandardProductCategory? FindStandardCategory(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        foreach (var category in StandardProducts.Categories)
        {
            foreach (var keyword in category.Keywords)
            {
                if (!string.IsNullOrWhiteSpace(keyword) &&
                    MatchesKeywordPrefixOrWord(trimmed, keyword.Trim()))
                {
                    return category;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Находит группу прочего (покупного) изделия по ключевым словам в наименовании.
    /// </summary>
    public OtherProductGroup? FindOtherProductGroup(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        foreach (var group in OtherProducts.Groups)
        {
            foreach (var item in group.Items)
            {
                if (!string.IsNullOrWhiteSpace(item) &&
                    MatchesKeywordPrefixOrWord(trimmed, item.Trim()))
                {
                    return group;
                }
            }
        }

        return null;
    }

    private static bool MatchesKeywordPrefixOrWord(string text, string keyword)
    {
        var idx = text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return false;
        }

        // Проверяем границу слова слева, чтобы «Винт» не совпал внутри другого слова
        if (idx > 0 && char.IsLetterOrDigit(text[idx - 1]))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Создает конфигурацию групп по умолчанию.
    /// </summary>
    public static GroupsConfig CreateDefault() => new()
    {
        StandardProducts = new StandardProductsConfig
        {
            SortBy = "NameThenStandard",
            Categories = new List<StandardProductCategory>
            {
                new() { Id = 1, Name = "Крепежные изделия", Keywords = new() { "Болт", "Винт", "Гайка", "Шайба", "Шпилька", "Шплинт", "Штифт", "Заклепка", "Шуруп", "Саморез" } },
                new() { Id = 2, Name = "Подшипники", Keywords = new() { "Подшипник" } },
                new() { Id = 3, Name = "Уплотнения и кольца", Keywords = new() { "Кольцо", "Манжета", "Прокладка", "Сальник" } }
            }
        },
        OtherProducts = new OtherProductsConfig
        {
            SortBy = "GroupNumberThenName",
            DefaultGroupNumber = 255,
            Groups = new List<OtherProductGroup>
            {
                new() { Number = 1, Name = "Стекла и оптика", Items = new() { "Стекло", "Линза", "Светофильтр" } },
                new() { Number = 2, Name = "Замки и фурнитура", Items = new() { "Замок", "Петля", "Ручка", "Защелка" } },
                new() { Number = 3, Name = "Электрооборудование", Items = new() { "Разъем", "Тумблер", "Переключатель", "Реле", "Предохранитель" } }
            }
        }
    };
}

public sealed class StandardProductsConfig
{
    public string SortBy { get; set; } = "NameThenStandard";
    public List<StandardProductCategory> Categories { get; set; } = new();
}

public sealed class StandardProductCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Keywords { get; set; } = new();
}

public sealed class OtherProductsConfig
{
    public string SortBy { get; set; } = "GroupNumberThenName";
    public int DefaultGroupNumber { get; set; } = 255;
    public List<OtherProductGroup> Groups { get; set; } = new();
}

public sealed class OtherProductGroup
{
    public int Number { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<string> Items { get; set; } = new();
}
