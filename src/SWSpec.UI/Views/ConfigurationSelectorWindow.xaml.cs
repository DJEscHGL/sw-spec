using System.Windows;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Views;

/// <summary>
/// Окно выбора конфигураций сборки для создания спецификации.
/// </summary>
public partial class ConfigurationSelectorWindow : Window
{
    public ConfigurationSelectorWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
        DataContextChanged += OnDataContextChanged;
    }

    public ConfigurationSelectorWindow(ConfigurationSelectorViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    public ConfigurationSelectorViewModel? ViewModel => DataContext as ConfigurationSelectorViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ConfigurationSelectorViewModel oldVm)
        {
            oldVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is ConfigurationSelectorViewModel newVm)
        {
            newVm.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConfigurationSelectorViewModel.DialogResult) &&
            ViewModel?.DialogResult.HasValue == true)
        {
            DialogResult = ViewModel.DialogResult.Value;
        }
    }
}
