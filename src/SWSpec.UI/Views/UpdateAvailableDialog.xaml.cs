using System.ComponentModel;
using System.Windows;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Views;

/// <summary>
/// Диалоговое окно информации о доступном обновлении SW-Specification.
/// </summary>
public partial class UpdateAvailableDialog : Window
{
    public UpdateAvailableDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
        DataContextChanged += OnDataContextChanged;
    }

    public UpdateAvailableDialog(UpdateAvailableViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    public UpdateAvailableViewModel? ViewModel => DataContext as UpdateAvailableViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is UpdateAvailableViewModel oldVm)
        {
            oldVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is UpdateAvailableViewModel newVm)
        {
            newVm.PropertyChanged += OnViewModelPropertyChanged;
            ReleaseNotesViewer.Document = MarkdownFlowDocumentRenderer.Render(newVm.ReleaseNotes);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UpdateAvailableViewModel.DialogResult) &&
            ViewModel?.DialogResult.HasValue == true)
        {
            DialogResult = ViewModel.DialogResult.Value;
        }
    }
}
