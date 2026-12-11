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
        "Brush.WinUI.ComboItemHover",
        "Brush.WinUI.TextBoxBottomBorder",
        "Brush.WinUI.SuccessSubtle",
        "Brush.WinUI.DangerSubtle"
    };

    private static readonly string[] RequiredIconKeys =
    {
        "Brush.Icon.PrimaryStroke",
        "Brush.Icon.GridStroke",
        "Brush.Icon.SurfaceFill",
        "Brush.Icon.Accent",
        "Brush.Icon.AccentFill",
        "Brush.Icon.Success",
        "Brush.Icon.SuccessSolid",
        "Brush.Icon.SuccessFill",
        "Brush.Icon.Warning",
        "Brush.Icon.WarningFill",
        "Brush.Icon.Danger",
        "Brush.Icon.DangerFill",
        "Brush.Icon.Orange",
        "Brush.Icon.OrangeFill",
        "Brush.Icon.MetalLight",
        "Brush.Icon.MetalMid",
        "Brush.Icon.MetalDark",
        "Brush.Icon.CubeTop",
        "Brush.Icon.CubeLeft",
        "Brush.Icon.CubeRight",
        "Brush.Icon.CubeEdge",
        "Brush.Icon.SwTop",
        "Brush.Icon.SwLeft",
        "Brush.Icon.SwRight",
        "Brush.Icon.SwEdge",
        "Brush.Icon.OnColor"
    };

    [Fact]
    public void DarkAndLightThemes_ShouldContainAllWinUi3Tokens()
    {
        var repoRoot = FindRepoRoot();
        var darkKeys = CollectKeys(File.ReadAllText(Path.Combine(repoRoot, "src", "SWSpec.UI", "Themes", "DarkTheme.xaml")));
        var lightKeys = CollectKeys(File.ReadAllText(Path.Combine(repoRoot, "src", "SWSpec.UI", "Themes", "LightTheme.xaml")));

        foreach (var key in RequiredWinUiKeys.Concat(RequiredIconKeys))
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

        foreach (var key in RequiredWinUiKeys.Concat(RequiredIconKeys))
        {
            dict.Contains(key).Should().BeTrue($"отсутствует производный токен {key}");
            var brush = dict[key].Should().BeOfType<SolidColorBrush>().Subject;
            brush.IsFrozen.Should().BeTrue($"{key} должен быть frozen для производительности WPF");
        }

        ((SolidColorBrush)dict["Brush.WinUI.ComboItemHover"]).Color.A.Should().Be(255, "hover элемента ComboBox должен быть непрозрачным во избежание ореолов");

        var toolbarColor = ((SolidColorBrush)dict["Brush.Toolbar.Background"]).Color;
        foreach (var iconKey in new[] { "Brush.Icon.PrimaryStroke", "Brush.Icon.Accent", "Brush.Icon.Success", "Brush.Icon.Warning", "Brush.Icon.Danger", "Brush.Icon.Orange" })
        {
            var iconColor = ((SolidColorBrush)dict[iconKey]).Color;
            ContrastRatio(iconColor, toolbarColor).Should().BeGreaterThanOrEqualTo(2.8, $"иконка {iconKey} должна быть читаема на тёмном тулбаре");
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

        var customIconStroke = Color.FromRgb(0xAB, 0xCD, 0xEF);
        var customIconBrush = new SolidColorBrush(customIconStroke);
        customIconBrush.Freeze();
        dict["Brush.Icon.PrimaryStroke"] = customIconBrush;
        explicitKeys.Add("Brush.Icon.PrimaryStroke");
        ThemeManager.PopulateDerivedBrushes(dict, isDark: true, explicitKeys: explicitKeys);
        ((SolidColorBrush)dict["Brush.Icon.PrimaryStroke"]).Color.Should().Be(customIconStroke);
    }

    [Fact]
    public void PopulateDerivedBrushes_MinimalLightCustomTheme_ProducesHighContrastSurfacesAndIcons()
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

        // Светлая пользовательская тема с минимальным набором 5 цветов
        SetExplicit("Brush.Window.Background", "#E8EDF5");
        SetExplicit("Brush.Surface.Background", "#FFFFFF");
        SetExplicit("Brush.Surface.Border", "#C0CAD8");
        SetExplicit("Brush.Text.Primary", "#111827");
        SetExplicit("Brush.Accent", "#2563EB");

        ThemeManager.PopulateDerivedBrushes(dict, isDark: false, explicitKeys: explicitKeys);

        foreach (var key in RequiredWinUiKeys.Concat(RequiredIconKeys))
        {
            dict.Contains(key).Should().BeTrue($"в светлой пользовательской теме отсутствует {key}");
            dict[key].Should().BeOfType<SolidColorBrush>().Which.IsFrozen.Should().BeTrue();
        }

        ((SolidColorBrush)dict["Brush.WinUI.ComboItemHover"]).Color.A.Should().Be(255);
        ((SolidColorBrush)dict["Brush.Table.Background"]).Color.Should().NotBe(((SolidColorBrush)dict["Brush.Window.Background"]).Color);

        var toolbarColor = ((SolidColorBrush)dict["Brush.Toolbar.Background"]).Color;
        foreach (var iconKey in new[] { "Brush.Icon.PrimaryStroke", "Brush.Icon.Accent", "Brush.Icon.Success", "Brush.Icon.Warning", "Brush.Icon.Danger", "Brush.Icon.Orange" })
        {
            var iconColor = ((SolidColorBrush)dict[iconKey]).Color;
            ContrastRatio(iconColor, toolbarColor).Should().BeGreaterThanOrEqualTo(2.8, $"иконка {iconKey} должна быть читаема на светлом тулбаре");
        }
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

            foreach (var key in RequiredWinUiKeys.Concat(RequiredIconKeys))
            {
                dict.Contains(key).Should().BeTrue($"в теме '{def.Name}' должен быть вычислен {key}");
                dict[key].Should().BeOfType<SolidColorBrush>().Which.IsFrozen.Should().BeTrue();
            }

            ((SolidColorBrush)dict["Brush.WinUI.ComboItemHover"]).Color.A.Should().Be(255, $"тема '{def.Name}' должна иметь непрозрачный фон hover в ComboBox");

            // Зелёный индикатор должен оставаться насыщенно-зелёным, а не блёкло-оливковым
            var successColor = ((SolidColorBrush)dict["Brush.Accent.Success"]).Color;
            (successColor.G - successColor.R).Should().BeGreaterThanOrEqualTo(40, $"зелёный индикатор темы '{def.Name}' не должен быть тускло-оливковым");
            (successColor.G - successColor.B).Should().BeGreaterThanOrEqualTo(40, $"зелёный индикатор темы '{def.Name}' не должен уходить в серый/бирюзовый");

            var toolbarColor = ((SolidColorBrush)dict["Brush.Toolbar.Background"]).Color;
            foreach (var iconKey in new[] { "Brush.Icon.PrimaryStroke", "Brush.Icon.Accent", "Brush.Icon.Success", "Brush.Icon.Warning", "Brush.Icon.Danger", "Brush.Icon.Orange" })
            {
                var iconColor = ((SolidColorBrush)dict[iconKey]).Color;
                ContrastRatio(iconColor, toolbarColor).Should().BeGreaterThanOrEqualTo(2.8, $"иконка {iconKey} в теме '{def.Name}' должна чётко читаться");
            }
        }
    }

    private static double ContrastRatio(Color foreground, Color background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        var brighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (brighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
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
