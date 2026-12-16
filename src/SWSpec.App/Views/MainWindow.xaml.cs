using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using SWSpec.App.Services;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Controls;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;
using SWSpec.UI.Views;

namespace SWSpec.App.Views;

/// <summary>
/// Главное окно редактора спецификаций SW-Specification (.NET 11 / WPF).
/// </summary>
public partial class MainWindow : Window
{
    private readonly App.StartupAction? _startupAction;
    private readonly DispatcherTimer _ipcTimer;
    private readonly string _ipcFilePath;
    private readonly SpecificationDataGrid _specDataGridControl;
    private readonly SpecificationSheetViewer _sheetViewerControl;

    /// <summary>
    /// Экземпляр табличного редактора спецификации в текущей рабочей области.
    /// </summary>
    public SpecificationDataGrid SpecDataGridControl => _specDataGridControl;

    public MainWindow() : this(null)
    {
    }

    public MainWindow(App.StartupAction? startupAction)
    {
        InitializeComponent();
        _specDataGridControl = new SpecificationDataGrid();
        _sheetViewerControl = new SpecificationSheetViewer();
        _startupAction = startupAction;
        _ipcFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SWSpec",
            "ipc_command.json");

        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);

        Activated += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.RefreshCadStatus();
            }
        };

        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
        Closed += (_, _) => _ipcTimer?.Stop();

        if (DataContext is MainViewModel vm)
        {
            vm.SetCadBridgeService(new SolidWorksCadBridgeService());
            vm.EditStampRequested += OnEditStampRequested;
            vm.ScrollToRowRequested += OnScrollToRowRequested;
            vm.SelectConfigurationsRequested += OnSelectConfigurationsRequested;
            vm.PropertyChanged += OnMainViewModelPropertyChanged;
        }

        UpdateWorkspaceLayout();

        _ipcTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _ipcTimer.Tick += async (_, _) => await PollIpcCommandAsync().ConfigureAwait(true);
    }

    private void OnMainViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSplitViewEnabled))
        {
            UpdateWorkspaceLayout();
        }
    }

    private void UpdateWorkspaceLayout()
    {
        var isSplit = (DataContext as MainViewModel)?.IsSplitViewEnabled == true;
        WorkspaceTabControl.Visibility = isSplit ? Visibility.Collapsed : Visibility.Visible;
        SplitWorkspaceGrid.Visibility = isSplit ? Visibility.Visible : Visibility.Collapsed;

        // Освобождаем прежний хост перед переносом живого контрола в новый контейнер
        if (isSplit)
        {
            TabEditorHost.Content = null;
            TabPreviewHost.Content = null;
            SplitEditorHost.Content = _specDataGridControl;
            SplitPreviewHost.Content = _sheetViewerControl;
        }
        else
        {
            SplitEditorHost.Content = null;
            SplitPreviewHost.Content = null;
            TabEditorHost.Content = _specDataGridControl;
            TabPreviewHost.Content = _sheetViewerControl;
        }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.RefreshCadStatus();
        }

        _ipcTimer.Start();

        if (_startupAction != null)
        {
            await HandleCommandActionAsync(_startupAction.Action, _startupAction.TargetPath).ConfigureAwait(true);
        }
    }

    private async Task PollIpcCommandAsync()
    {
        if (!File.Exists(_ipcFilePath))
        {
            return;
        }

        string raw;
        try
        {
            raw = File.ReadAllText(_ipcFilePath);
            File.Delete(_ipcFilePath);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("MainWindow", "Не удалось прочитать файл IPC-команды.", ex);
            return;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            var action = root.TryGetProperty("action", out var a) ? (a.GetString() ?? "activate") : "activate";
            var targetPath = root.TryGetProperty("targetPath", out var tp) ? (tp.GetString() ?? string.Empty) : string.Empty;

            if (!string.Equals(action, "sync-drawing", StringComparison.OrdinalIgnoreCase))
            {
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
                Activate();
                Focus();
            }

            await HandleCommandActionAsync(action, targetPath).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("MainWindow", "Ошибка обработки входящей IPC-команды.", ex);
        }
    }

    private async Task HandleCommandActionAsync(string action, string targetPath)
    {
        if (DataContext is not MainViewModel vm) return;

        vm.RefreshCadStatus();
        switch (action.ToLowerInvariant())
        {
            case "load-transfer":
                if (!string.IsNullOrWhiteSpace(targetPath))
                {
                    await vm.LoadTransferSnapshotAsync(targetPath).ConfigureAwait(true);
                }
                break;

            case "read-assembly":
                await vm.ExecuteReadAssemblyAsync(targetPath).ConfigureAwait(true);
                break;

            case "sync-drawing":
                await vm.ExecuteUpdateDrawingAsync(targetPath, fromSolidWorks: true).ConfigureAwait(true);
                break;

            case "open-spec":
                if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath))
                {
                    if (targetPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
                        targetPath.IndexOf("transfer", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        await vm.LoadTransferSnapshotAsync(targetPath).ConfigureAwait(true);
                    }
                    else
                    {
                        vm.OpenFile(targetPath);
                    }
                }
                break;
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            if (!vm.ConfirmDiscardUnsavedChanges())
            {
                e.Cancel = true;
                return;
            }

            vm.SaveUserWorkspaceState();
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

        vm.RefreshStampProfiles();
    }

    private void OnScrollToRowRequested(object? sender, SpecificationRowViewModel row)
    {
        SpecDataGridControl.ScrollToRow(row);
    }

    private void OnSelectConfigurationsRequested(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;

        var configs = vm.DocumentTree.Configurations;
        var active = vm.DocumentTree.SelectedConfiguration;

        var selectorVm = new ConfigurationSelectorViewModel(configs, active);
        var dialog = new ConfigurationSelectorWindow(selectorVm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true)
        {
            var selected = selectorVm.GetSelectedConfigurationNames();
            vm.ApplySelectedConfigurations(selected);
        }
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm && e.NewValue is DocumentSectionNode sectionNode)
        {
            vm.DocumentTree.SelectedSection = sectionNode;
        }
    }

    private void OnTreeItemPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.TreeViewItem item)
        {
            item.IsSelected = true;
            item.Focus();
        }
    }

    private async void OnTreeNodeMouseEnter(object sender, MouseEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            sender is FrameworkElement fe &&
            fe.DataContext is DocumentSectionNode node &&
            node.IsComponentNode)
        {
            await vm.DocumentTree.EnsurePreviewLoadedAsync(node).ConfigureAwait(true);
        }
    }

    private async void OnTreeNodeToolTipOpening(object sender, System.Windows.Controls.ToolTipEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            sender is FrameworkElement fe &&
            fe.DataContext is DocumentSectionNode node &&
            node.IsComponentNode)
        {
            await vm.DocumentTree.EnsurePreviewLoadedAsync(node).ConfigureAwait(true);
        }
    }

    private void OnTreeAssignSectionMenuClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm &&
            sender is System.Windows.Controls.MenuItem menuItem &&
            menuItem.Tag is string sectionTag &&
            SWSpec.Core.Enums.SectionTypeExtensions.TryParseSection(sectionTag, out var targetSection))
        {
            var node = (menuItem.DataContext as DocumentSectionNode) ?? vm.DocumentTree.SelectedSection;
            vm.AssignUnclassifiedNodeToSection(node, targetSection);
        }
    }

    private void OnTreeOpenModelMenuClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is System.Windows.Controls.MenuItem menuItem)
        {
            var node = (menuItem.DataContext as DocumentSectionNode) ?? vm.DocumentTree.SelectedSection;
            vm.OpenTreeNodeModelCommand.Execute(node);
        }
    }

    private void OnTreeOpenDrawingMenuClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is System.Windows.Controls.MenuItem menuItem)
        {
            var node = (menuItem.DataContext as DocumentSectionNode) ?? vm.DocumentTree.SelectedSection;
            vm.OpenTreeNodeDrawingCommand.Execute(node);
        }
    }

    private void OnTreeRevealMenuClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm && sender is System.Windows.Controls.MenuItem menuItem)
        {
            var node = (menuItem.DataContext as DocumentSectionNode) ?? vm.DocumentTree.SelectedSection;
            vm.RevealTreeNodeFileCommand.Execute(node);
        }
    }

    private void OnDocumentCardClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is MainViewModel vm && vm.EditStampCommand.CanExecute(null))
        {
            vm.EditStampCommand.Execute(null);
        }
    }

    private void OnRecentFilesButtonClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || sender is not FrameworkElement anchor)
        {
            return;
        }

        var loc = LocalizationManager.Instance;
        var menu = new System.Windows.Controls.ContextMenu
        {
            PlacementTarget = anchor,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        if (vm.RecentFiles.Count == 0)
        {
            menu.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = loc.GetString("Main.RecentEmpty", "Нет недавних файлов"),
                IsEnabled = false
            });
        }
        else
        {
            foreach (var recent in vm.RecentFiles)
            {
                var item = new System.Windows.Controls.MenuItem
                {
                    Header = recent.FileName,
                    ToolTip = recent.FilePath,
                    Command = vm.OpenRecentFileCommand,
                    CommandParameter = recent.FilePath
                };
                menu.Items.Add(item);
            }

            menu.Items.Add(new System.Windows.Controls.Separator());
            menu.Items.Add(new System.Windows.Controls.MenuItem
            {
                Header = loc.GetString("Main.ClearRecent", "Очистить список"),
                Command = vm.ClearRecentFilesCommand
            });
        }

        anchor.ContextMenu = menu;
        menu.IsOpen = true;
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
