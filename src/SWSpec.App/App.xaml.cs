using System;
using System.IO;
using System.Linq;
using System.Windows;
using SWSpec.AddIn.Registration;
using SWSpec.UI.Services;

namespace SWSpec.App;

/// <summary>
/// Точка входа и логика взаимодействия для App.xaml.
/// Поддерживает параметры командной строки для саморегистрации надстройки SolidWorks:
/// <c>--register-addin</c>, <c>--unregister-addin</c>, <c>--generate-reg</c>.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args != null && e.Args.Length > 0)
        {
            if (e.Args.Any(a => a.Equals("--register-addin", StringComparison.OrdinalIgnoreCase) ||
                                a.Equals("/register", StringComparison.OrdinalIgnoreCase)))
            {
                var success = AddInRegistry.RegisterAddIn(out var msg);
                MessageBox.Show(
                    msg ?? (success ? "Успешно" : "Ошибка"),
                    "Регистрация SW-Спецификация",
                    MessageBoxButton.OK,
                    success ? MessageBoxImage.Information : MessageBoxImage.Error);

                Shutdown(success ? 0 : 1);
                return;
            }

            if (e.Args.Any(a => a.Equals("--unregister-addin", StringComparison.OrdinalIgnoreCase) ||
                                a.Equals("/unregister", StringComparison.OrdinalIgnoreCase)))
            {
                var success = AddInRegistry.UnregisterAddIn(out var msg);
                MessageBox.Show(
                    msg ?? (success ? "Успешно" : "Ошибка"),
                    "Удаление надстройки SW-Спецификация",
                    MessageBoxButton.OK,
                    success ? MessageBoxImage.Information : MessageBoxImage.Error);

                Shutdown(success ? 0 : 1);
                return;
            }

            if (e.Args.Any(a => a.Equals("--generate-reg", StringComparison.OrdinalIgnoreCase)))
            {
                var outDir = AppContext.BaseDirectory;
                AddInRegistry.GenerateRegistryScripts(outDir);
                MessageBox.Show(
                    $"Регистрационные скрипты сгенерированы в папке:\n{outDir}",
                    "Генерация .reg скриптов",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                Shutdown(0);
                return;
            }
        }

        // Инициализация менеджера тем и активация CAD Dark Theme по умолчанию
        ThemeManager.Instance.SetTheme(AppTheme.Dark);
    }
}
