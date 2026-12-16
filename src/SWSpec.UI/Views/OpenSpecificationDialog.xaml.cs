using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Views;

/// <summary>
/// Модальное окно выбора спецификации: список недавних файлов <c>.swspec</c>
/// и кнопка «Найти файл...» для вызова стандартного диалога открытия файла.
/// </summary>
public partial class OpenSpecificationDialog : Window
{
    private readonly MainViewModel _viewModel;
    private readonly string _fileFilter;
    private readonly string? _initialDirectory;

    public OpenSpecificationDialog(MainViewModel viewModel, string fileFilter, string? initialDirectory)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _fileFilter = fileFilter;
        _initialDirectory = initialDirectory;

        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);

        RefreshList();
    }

    /// <summary>Выбранный пользователем путь к файлу спецификации.</summary>
    public string? SelectedFilePath { get; private set; }

    private void RefreshList()
    {
        RecentFilesList.ItemsSource = null;
        RecentFilesList.ItemsSource = _viewModel.RecentFiles;

        var hasRecent = _viewModel.RecentFiles.Count > 0;
        TxtEmptyState.Visibility = hasRecent ? Visibility.Collapsed : Visibility.Visible;
        RecentFilesList.Visibility = hasRecent ? Visibility.Visible : Visibility.Collapsed;
        BtnClearRecent.Visibility = hasRecent ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRecentItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string filePath || string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        if (!File.Exists(filePath))
        {
            _viewModel.RemoveMissingRecentFile(filePath);
            RefreshList();

            var loc = LocalizationManager.Instance;
            ThemedMessageDialog.Show(
                loc.Format(
                    "Dialogs.RecentMissingFmt",
                    loc.IsRussian
                        ? "Файл больше не найден на диске и удалён из списка:\n{0}"
                        : "File was not found on disk and has been removed from recent files:\n{0}",
                    filePath),
                loc.GetString("Dialogs.OpenSwSpecErrorTitle", loc.IsRussian ? "Ошибка открытия .swspec" : "Error Opening .swspec"),
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        SelectedFilePath = filePath;
        DialogResult = true;
        Close();
    }

    private void OnClearRecentClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.ClearRecentFilesCommand.CanExecute(null))
        {
            _viewModel.ClearRecentFilesCommand.Execute(null);
            RefreshList();
        }
    }

    private void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationManager.Instance;
        var dialog = new OpenFileDialog
        {
            Title = loc.GetString("Dialogs.OpenSpecTitle", loc.IsRussian ? "Открыть спецификацию (.swspec)" : "Open Specification (.swspec)"),
            Filter = _fileFilter
        };

        if (!string.IsNullOrWhiteSpace(_initialDirectory) && Directory.Exists(_initialDirectory))
        {
            dialog.InitialDirectory = _initialDirectory;
        }

        if (dialog.ShowDialog(this) == true)
        {
            SelectedFilePath = dialog.FileName;
            DialogResult = true;
            Close();
        }
    }
}
