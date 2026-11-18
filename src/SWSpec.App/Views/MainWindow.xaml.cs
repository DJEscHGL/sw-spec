using System.Windows;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.App.Views;

/// <summary>
/// Логика взаимодействия для MainWindow.xaml.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm && e.NewValue is DocumentSectionNode sectionNode)
        {
            vm.DocumentTree.SelectedSection = sectionNode;
        }
    }

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow
        {
            Owner = this
        };
        dialog.ShowDialog();
    }
}
