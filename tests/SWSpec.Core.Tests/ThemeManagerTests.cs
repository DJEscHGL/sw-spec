using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.UI.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class ThemeManagerTests
{
    private static readonly string[] RequiredWinUiKeys =
    {
        "Brush.WinUI.CardBackground",
        "Brush.WinUI.CardBorder",
        "Brush.WinUI.CardHighlight",
        "Brush.WinUI.ControlFill",
        "Brush.WinUI.ControlFillHover",
        "Brush.WinUI.ControlFillPressed",
        "Brush.WinUI.ControlStroke",
        "Brush.WinUI.ControlStrokeBottom",
        "Brush.WinUI.SubtleFillHover",
        "Brush.WinUI.SubtleFillPressed",
        "Brush.WinUI.TextBoxBottomBorder",
        "Brush.WinUI.SuccessSubtle",
        "Brush.WinUI.DangerSubtle"
    };

    [Fact]
    public void DarkAndLightThemes_ShouldContainAllWinUi3Tokens()
    {
        var repoRoot = FindRepoRoot();
        var darkKeys = CollectKeys(File.ReadAllText(Path.Combine(repoRoot, "src", "SWSpec.UI", "Themes", "DarkTheme.xaml")));
        var lightKeys = CollectKeys(File.ReadAllText(Path.Combine(repoRoot, "src", "SWSpec.UI", "Themes", "LightTheme.xaml")));

        foreach (var key in RequiredWinUiKeys)
        {
            darkKeys.Should().Contain(key, $"DarkTheme.xaml должен содержать WinUI 3 токен {key}");
            lightKeys.Should().Contain(key, $"LightTheme.xaml должен содержать WinUI 3 токен {key}");
        }

        lightKeys.Should().Contain(darkKeys, "LightTheme.xaml должен иметь паритет всех ключей с DarkTheme.xaml");
    }

    [Fact]
    public void PopulateDerivedBrushes_MinimalCustomTheme_DerivesAllWinUiAndSecondaryTokens()
    {
        var dict = new ResourceDictionary();
        var explicitKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void SetExplicit(string key, string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            dict[key] = brush;
            explicitKeys.Add(key);
        }

        // Минимальная пользовательская тема (пользователь задал только 5 базовых цветов)
        SetExplicit("Brush.Window.Background", "#1B1528");
        SetExplicit("Brush.Surface.Background", "#251E36");
        SetExplicit("Brush.Surface.Border", "#3D3354");
        SetExplicit("Brush.Text.Primary", "#F4EFFA");
        SetExplicit("Brush.Accent", "#A855F7");

        ThemeManager.PopulateDerivedBrushes(dict, isDark: true, explicitKeys: explicitKeys);

        foreach (var key in RequiredWinUiKeys)
        {
            dict.Contains(key).Should().BeTrue($"отсутствует производный токен {key}");
            var brush = dict[key].Should().BeOfType<SolidColorBrush>().Subject;
            brush.IsFrozen.Should().BeTrue($"{key} должен быть frozen для производительности WPF");
        }

        // Проверяем, что вторичные токены вычислены от пользовательской палитры, а не захардкожены
        var cardBg = ((SolidColorBrush)dict["Brush.WinUI.CardBackground"]).Color;
        cardBg.Should().Be(Color.FromRgb(0x25, 0x1E, 0x36));

        var comboBg = ((SolidColorBrush)dict["Brush.Combo.Background"]).Color;
        comboBg.Should().NotBe(Color.FromRgb(0x2A, 0x2E, 0x39));

        var tabActive = ((SolidColorBrush)dict["Brush.Tab.ActiveBackground"]).Color;
        tabActive.Should().Be(Color.FromRgb(0x25, 0x1E, 0x36));

        // Яркий пастельный акцент (#C084FC) должен автоматически дать тёмный контрастный Accent.Foreground
        var brightAccentDict = new ResourceDictionary();
        var brightExplicit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var brightBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0x84, 0xFC));
        brightBrush.Freeze();
        brightAccentDict["Brush.Accent"] = brightBrush;
        brightExplicit.Add("Brush.Accent");
        ThemeManager.PopulateDerivedBrushes(brightAccentDict, isDark: true, explicitKeys: brightExplicit);
        ((SolidColorBrush)brightAccentDict["Brush.Accent.Foreground"]).Color.Should().Be(Color.FromRgb(0x11, 0x13, 0x18));
    }

    [Fact]
    public void PopulateDerivedBrushes_ExplicitWinUiOverrides_ShouldNotBeOverwritten()
    {
        var dict = new ResourceDictionary();
        var explicitKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var customCardColor = Color.FromRgb(0x12, 0x34, 0x56);
        var customCardBrush = new SolidColorBrush(customCardColor);
        customCardBrush.Freeze();
        dict["Brush.WinUI.CardBackground"] = customCardBrush;
        explicitKeys.Add("Brush.WinUI.CardBackground");

        var surfaceBrush = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
        surfaceBrush.Freeze();
        dict["Brush.Surface.Background"] = surfaceBrush;
        explicitKeys.Add("Brush.Surface.Background");

        ThemeManager.PopulateDerivedBrushes(dict, isDark: true, explicitKeys: explicitKeys);

        ((SolidColorBrush)dict["Brush.WinUI.CardBackground"]).Color.Should().Be(customCardColor);
    }

    [Fact]
    public void AllBundledThemePresets_ShouldDeriveValidWinUiBrushes()
    {
        var repoRoot = FindRepoRoot();
        var themesDir = Path.Combine(repoRoot, "config", "themes");
        var files = Directory.GetFiles(themesDir, "*.json");
        files.Should().NotBeEmpty();

        var jsonOpts = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        foreach (var file in files)
        {
            var def = JsonSerializer.Deserialize<ColorThemeDefinition>(File.ReadAllText(file), jsonOpts);
            def.Should().NotBeNull();

            var dict = new ResourceDictionary();
            var explicitKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in def!.Colors)
            {
                var color = (Color)ColorConverter.ConvertFromString(kv.Value.Trim());
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                dict[kv.Key] = brush;
                explicitKeys.Add(kv.Key);
            }

            ThemeManager.PopulateDerivedBrushes(dict, def.IsDark, explicitKeys);

            foreach (var key in RequiredWinUiKeys)
            {
                dict.Contains(key).Should().BeTrue($"в теме '{def.Name}' должен быть вычислен {key}");
                dict[key].Should().BeOfType<SolidColorBrush>().Which.IsFrozen.Should().BeTrue();
            }
        }
    }

    private static HashSet<string> CollectKeys(string xaml)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(xaml, @"x:Key=""([^""]+)"""))
        {
            keys.Add(m.Groups[1].Value);
        }
        return keys;
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current != null)
        {
            if (File.Exists(Path.Combine(current.FullName, "SWSpec.sln")))
            {
                return current.FullName;
            }
            current = current.Parent;
        }
        throw new InvalidOperationException("Не удалось найти корень репозитория SWSpec.sln.");
    }
}
