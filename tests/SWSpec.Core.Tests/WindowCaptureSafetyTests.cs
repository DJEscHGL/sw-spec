using System;
using System.IO;
using System.Linq;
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
