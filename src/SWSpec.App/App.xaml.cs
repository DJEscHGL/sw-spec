using System.Windows;
using SWSpec.UI.Services;

namespace SWSpec.App;

/// <summary>
/// Точка входа и логика взаимодействия для App.xaml.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Инициализация менеджера тем и активация CAD Dark Theme по умолчанию
        ThemeManager.Instance.SetTheme(AppTheme.Dark);
    }
}
