using System.Windows;
using SWSpec.Core.Configuration;
using SWSpec.Core.Models;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.App.Views;

/// <summary>
/// Модальное окно редактирования основной и дополнительной надписи (штампа ГОСТ 2.104).
/// </summary>
public partial class StampEditorWindow : Window
{
    public StampEditorViewModel ViewModel { get; }

    public StampEditorWindow(StampData initialStamp, ConfigManager? configManager = null)
    {
        InitializeComponent();
        ViewModel = new StampEditorViewModel(initialStamp, configManager);
        DataContext = ViewModel;

        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
