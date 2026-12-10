using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace SWSpec.Core.Tests;

/// <summary>
/// Гарантирует, что приложение SW-Specification не блокирует захват экрана (скриншоты)
/// средствами Windows (Win+Shift+S, PrintScreen, ShareX, Lightshot и др.)
/// ни через SetWindowDisplayAffinity, ни через повышенные права UIPI, ни через AllowsTransparency.
/// </summary>
public sealed class WindowCaptureSafetyTests
{
    [Fact]
    public void AppAndUiSources_ShouldNotRestrictScreenCaptureOrRequireElevation()
    {
        var repoRoot = FindRepoRoot();
        var srcDirs = new[]
        {
            Path.Combine(repoRoot, "src", "SWSpec.App"),
            Path.Combine(repoRoot, "src", "SWSpec.UI")
        };

        foreach (var dir in srcDirs)
        {
            Directory.Exists(dir).Should().BeTrue($"каталог {dir} должен существовать");

            var sourceFiles = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(p =>
                    !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                    !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                .Where(p =>
                    p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".manifest", StringComparison.OrdinalIgnoreCase) ||
                    p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var file in sourceFiles)
            {
                var content = File.ReadAllText(file);

                content.Should().NotContain(
                    "SetWindowDisplayAffinity",
                    because: $"файл {file} не должен вызывать SetWindowDisplayAffinity, блокирующий скриншоты");
                content.Should().NotContain(
                    "WDA_EXCLUDEFROMCAPTURE",
                    because: $"файл {file} не должен использовать WDA_EXCLUDEFROMCAPTURE");
                content.Should().NotContain(
                    "WDA_MONITOR",
                    because: $"файл {file} не должен использовать WDA_MONITOR");
                content.Should().NotContain(
                    "requireAdministrator",
                    because: $"файл {file} не должен требовать прав администратора (UIPI блокирует горячие клавиши скриншотов)");
                content.Should().NotContain(
                    "highestAvailable",
                    because: $"файл {file} не должен запрашивать повышение прав (UIPI)");
            }
        }

        var mainWindowXaml = Path.Combine(repoRoot, "src", "SWSpec.App", "Views", "MainWindow.xaml");
        File.ReadAllText(mainWindowXaml).Should().NotContain(
            "AllowsTransparency=\"True\"",
            because: "AllowsTransparency=True на главном окне может вызывать чёрный экран при снятии скриншотов");

        var appManifest = Path.Combine(repoRoot, "src", "SWSpec.App", "app.manifest");
        File.Exists(appManifest).Should().BeTrue("app.manifest должен явно задавать asInvoker и PerMonitorV2");
        var manifestText = File.ReadAllText(appManifest);
        manifestText.Should().Contain("level=\"asInvoker\"");
        manifestText.Should().Contain("PerMonitorV2");

        var updateInstaller = Path.Combine(repoRoot, "src", "SWSpec.Updater", "Services", "UpdateInstaller.cs");
        File.ReadAllText(updateInstaller).Should().Contain(
            "\"explorer.exe\"",
            because: "SWSpec.Updater запускается с правами администратора и должен перезапускать SWSpec.exe через explorer.exe без повышения прав, иначе UIPI блокирует скриншоты");
    }

    [Fact]
    public void ViewsXaml_AllStaticResourceReferences_ShouldExistInDictionaries()
    {
        var repoRoot = FindRepoRoot();
        var stylesXaml = Path.Combine(repoRoot, "src", "SWSpec.UI", "Styles", "Styles.xaml");
        var darkThemeXaml = Path.Combine(repoRoot, "src", "SWSpec.UI", "Themes", "DarkTheme.xaml");

        var globalKeys = new HashSet<string>(StringComparer.Ordinal);
        CollectKeys(File.ReadAllText(stylesXaml), globalKeys);
        CollectKeys(File.ReadAllText(darkThemeXaml), globalKeys);

        var viewFiles = Directory.EnumerateFiles(Path.Combine(repoRoot, "src", "SWSpec.UI", "Views"), "*.xaml")
            .Concat(Directory.EnumerateFiles(Path.Combine(repoRoot, "src", "SWSpec.App", "Views"), "*.xaml"))
            .ToList();

        viewFiles.Should().NotBeEmpty();

        var staticResourceRegex = new Regex(@"\{StaticResource\s+([^\}\s,]+)\}", RegexOptions.Compiled);

        foreach (var viewFile in viewFiles)
        {
            var xaml = File.ReadAllText(viewFile);
            var localKeys = new HashSet<string>(globalKeys, StringComparer.Ordinal);
            CollectKeys(xaml, localKeys);

            foreach (Match match in staticResourceRegex.Matches(xaml))
            {
                var key = match.Groups[1].Value;
                localKeys.Should().Contain(
                    key,
                    because: $"StaticResource '{key}' в {Path.GetFileName(viewFile)} должен существовать в Styles.xaml, теме или самом окне, иначе окно упадёт при открытии");
            }
        }
    }

    private static void CollectKeys(string xaml, HashSet<string> keys)
    {
        foreach (Match match in Regex.Matches(xaml, @"x:Key=""([^""]+)"""))
        {
            keys.Add(match.Groups[1].Value);
        }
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
