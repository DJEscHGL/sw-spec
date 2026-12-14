using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using SWSpec.Core.Services;
using SWSpec.UI.Services;
using SWSpec.Updater.Services;
using SWSpec.Updater.Views;

namespace SWSpec.Updater;

/// <summary>
/// Точка входа автономного установщика обновлений SWSpec.Updater.
/// Поддерживает параметры командной строки, автоматический и графический режимы.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DiagnosticLog.Info("Updater", $"Запуск SWSpec.Updater, args=[{string.Join(" ", e.Args ?? Array.Empty<string>())}]", DiagnosticLog.UpdaterLogFileName);
        DispatcherUnhandledException += (_, exArgs) =>
        {
            DiagnosticLog.Error("Updater", "Необработанное исключение UI-потока Updater.", exArgs.Exception, DiagnosticLog.UpdaterLogFileName);
        };

        var options = CommandLineOptions.Parse(e.Args);

        if (options.ShowHelp)
        {
            MessageBox.Show(
                CommandLineOptions.GetUsageHelp(),
                "SW-Спецификация — Справка установщика обновлений",
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            Shutdown(0);
            return;
        }

        if (!options.IsValid)
        {
            var errorText = options.ErrorMessage ?? "Некорректные параметры командной строки.";
            MessageBox.Show(
                $"{errorText}\n\n{CommandLineOptions.GetUsageHelp()}",
                "Ошибка параметров обновления",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
            return;
        }

        // Определение темы оформления (из настроек установленного приложения или системы)
        var themeName = DetectPreferredThemeName(options.TargetDirectory);
        ThemeManager.Instance.SetThemeByName(themeName);

        // Режим без графического интерфейса (--silent)
        if (options.Silent)
        {
            var installer = new UpdateInstaller();
            var result = Task.Run(() => installer.InstallAsync(options)).GetAwaiter().GetResult();
            Shutdown(result.Success ? 0 : 1);
            return;
        }

        // Графический режим с окном прогресса
        var window = new UpdaterProgressWindow(options);
        MainWindow = window;
        window.Show();
    }

    private static string DetectPreferredThemeName(string targetDirectory)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(targetDirectory) && Directory.Exists(targetDirectory))
            {
                var settingsPath = Path.Combine(targetDirectory, "config", "settings.json");
                if (File.Exists(settingsPath))
                {
                    var json = File.ReadAllText(settingsPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("General", out var generalProp) &&
                        generalProp.TryGetProperty("Theme", out var themeProp))
                    {
                        var val = themeProp.GetString();
                        if (!string.IsNullOrWhiteSpace(val)) return val;
                    }
                }

                var candidates = new[]
                {
                    Path.Combine(targetDirectory, "config", "user_settings.json"),
                    Path.Combine(targetDirectory, "user_settings.json")
                };

                foreach (var candidate in candidates)
                {
                    if (File.Exists(candidate))
                    {
                        var json = File.ReadAllText(candidate);
                        using var doc = JsonDocument.Parse(json);
                        if (doc.RootElement.TryGetProperty("theme", out var themeProp))
                        {
                            var val = themeProp.GetString();
                            if (!string.IsNullOrWhiteSpace(val)) return val;
                        }
                    }
                }
            }
        }
        catch { }

        return "Dark";
    }
}
