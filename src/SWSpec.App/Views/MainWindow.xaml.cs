using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using SWSpec.Core.Models;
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

        Closing += OnWindowClosing;

        if (DataContext is MainViewModel vm)
        {
            vm.EditStampRequested += OnEditStampRequested;
            vm.ScrollToRowRequested += OnScrollToRowRequested;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm && !vm.ConfirmDiscardUnsavedChanges())
        {
            e.Cancel = true;
        }
    }

    private void OnEditStampRequested(object? sender, StampData currentStamp)
    {
        if (DataContext is not MainViewModel vm) return;

        var dialog = new StampEditorWindow(currentStamp, vm.ConfigManager)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            vm.ApplyEditedStamp(dialog.ViewModel.GetEditedStamp());
        }
    }

    private void OnScrollToRowRequested(object? sender, SpecificationRowViewModel row)
    {
        SpecDataGridControl.ScrollToRow(row);
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm && e.NewValue is DocumentSectionNode sectionNode)
        {
            vm.DocumentTree.SelectedSection = sectionNode;
        }
    }

    private void OnDocumentCardClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.EditStampCommand.CanExecute(null))
        {
            vm.EditStampCommand.Execute(null);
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
