using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SWSpec.Core.Enums;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Controls;

/// <summary>
/// Пользовательский элемент управления: табличный редактор спецификации по ГОСТ 2.106.
/// </summary>
public partial class SpecificationDataGrid : UserControl
{
    private TableEditorViewModel? _hookedVm;
    private readonly List<DataGridColumn> _dynamicExecutionColumns = new();
    private TextBox? _activeEditTextBox;
    private SpecificationRowViewModel? _activeEditRow;
    private string? _activeEditColumnPath;

    public SpecificationDataGrid()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_hookedVm != null)
        {
            _hookedVm.ScrollToRowRequested -= ScrollToRow;
            _hookedVm.EditCellRequested -= OnEditCellRequested;
            _hookedVm.ExecutionConfigurationsChanged -= OnExecutionConfigurationsChanged;
            _hookedVm.PropertyChanged -= OnTableEditorPropertyChanged;
        }

        _hookedVm = e.NewValue as TableEditorViewModel;
        if (_hookedVm != null)
        {
            _hookedVm.ScrollToRowRequested += ScrollToRow;
            _hookedVm.EditCellRequested += OnEditCellRequested;
            _hookedVm.ExecutionConfigurationsChanged += OnExecutionConfigurationsChanged;
            _hookedVm.PropertyChanged += OnTableEditorPropertyChanged;
        }

        RebuildExecutionColumns();
    }

    private void OnExecutionConfigurationsChanged(object? sender, EventArgs e) => RebuildExecutionColumns();

    private void RebuildExecutionColumns()
    {
        foreach (var col in _dynamicExecutionColumns)
        {
            SpecGrid.Columns.Remove(col);
        }
        _dynamicExecutionColumns.Clear();

        var qtyCol = SpecGrid.Columns.FirstOrDefault(c =>
            c is DataGridBoundColumn bc &&
            bc.Binding is Binding b &&
            string.Equals(b.Path?.Path, nameof(SpecificationRowViewModel.Quantity), StringComparison.Ordinal));

        bool isMatrix = _hookedVm != null &&
                        _hookedVm.FormType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG &&
                        _hookedVm.ExecutionConfigurations.Count > 1;

        if (qtyCol != null)
        {
            qtyCol.Visibility = isMatrix ? Visibility.Collapsed : Visibility.Visible;
        }

        if (!isMatrix || _hookedVm == null)
        {
            return;
        }

        int insertAt = qtyCol != null ? SpecGrid.Columns.IndexOf(qtyCol) : Math.Max(0, SpecGrid.Columns.Count - 1);
        var centerStyle = new Style(typeof(TextBlock));
        centerStyle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
        centerStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        centerStyle.Setters.Add(new Setter(Behaviors.TextBlockAutoFit.FitToCellWidthProperty, true));

        foreach (var cfg in _hookedVm.ExecutionConfigurations)
        {
            var colKey = cfg.GetColumnHeader();
            var col = new DataGridTextColumn
            {
                Header = colKey,
                Width = new DataGridLength(44),
                ElementStyle = centerStyle,
                Binding = new Binding($"[{colKey}]")
                {
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
                }
            };
            SpecGrid.Columns.Insert(insertAt++, col);
            _dynamicExecutionColumns.Add(col);
        }
    }

    private void OnTableEditorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TableEditorViewModel.IsSearchOpen) && _hookedVm?.IsSearchOpen == true)
        {
            Dispatcher.BeginInvoke(() =>
            {
                SearchQueryBox.Focus();
                SearchQueryBox.SelectAll();
            });
        }
    }

    /// <summary>
    /// Прокручивает таблицу и переводит фокус на указанную строку (например, при клике по разделу в дереве).
    /// </summary>
    public void ScrollToRow(SpecificationRowViewModel? row)
    {
        if (row == null) return;
        SpecGrid.SelectedItem = row;
        SpecGrid.ScrollIntoView(row);
    }

    /// <summary>Открывает панель быстрого поиска и переводит фокус в поле ввода.</summary>
    public void FocusSearchBox()
    {
        if (DataContext is TableEditorViewModel vm)
        {
            vm.OpenSearch();
        }

        Dispatcher.BeginInvoke(() =>
        {
            SearchQueryBox.Focus();
            SearchQueryBox.SelectAll();
        });
    }

    private void OnEditCellRequested(SpecificationRowViewModel row, string propertyName)
    {
        ScrollToRow(row);
        var col = SpecGrid.Columns.FirstOrDefault(c =>
            c is DataGridBoundColumn bc &&
            bc.Binding is Binding b &&
            string.Equals(b.Path?.Path, propertyName, StringComparison.Ordinal));
        if (col == null) return;

        Dispatcher.BeginInvoke(() =>
        {
            SpecGrid.CurrentCell = new DataGridCellInfo(row, col);
            SpecGrid.BeginEdit();
        });
    }

    /// <summary>
    /// Выделяет строку под курсором перед открытием контекстного меню (если она ещё не выделена).
    /// </summary>
    private void OnSpecGridPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row != null && !row.IsSelected)
        {
            SpecGrid.SelectedItem = row.Item;
            row.IsSelected = true;
            row.Focus();
        }
    }

    /// <summary>
    /// Привязывает <see cref="ContextMenu.DataContext"/> к <see cref="TableEditorViewModel"/> перед открытием меню.
    /// </summary>
    private void OnSpecGridContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (SpecGrid.ContextMenu != null)
        {
            SpecGrid.ContextMenu.DataContext = DataContext;
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T matched)
            {
                return matched;
            }
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    /// <summary>
    /// Запрещает ручное редактирование строк-заголовков разделов и заблокированных строк (номер и все значения).
    /// </summary>
    private void OnSpecGridBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row.Item is SpecificationRowViewModel row && (row.IsSectionHeader || row.IsRowLocked))
        {
            e.Cancel = true;
        }
    }

    private void OnSpecGridPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        if (DataContext is TableEditorViewModel vm)
        {
            vm.IsCellEditing = true;
        }

        DetachActiveEditTextBox();

        if (e.EditingElement is TextBox tb && e.Row.Item is SpecificationRowViewModel row)
        {
            _activeEditTextBox = tb;
            _activeEditRow = row;
            _activeEditColumnPath = (e.Column as DataGridBoundColumn)?.Binding is Binding b ? b.Path?.Path : null;
            tb.PreviewKeyDown += OnEditingTextBoxPreviewKeyDown;
        }
    }

    private void OnSpecGridCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        DetachActiveEditTextBox();
        if (DataContext is TableEditorViewModel vm)
        {
            vm.IsCellEditing = false;
        }
    }

    private void DetachActiveEditTextBox()
    {
        if (_activeEditTextBox != null)
        {
            _activeEditTextBox.PreviewKeyDown -= OnEditingTextBoxPreviewKeyDown;
            _activeEditTextBox = null;
        }

        _activeEditRow = null;
        _activeEditColumnPath = null;
    }

    private void OnEditingTextBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Shift) == 0 && (mods & ModifierKeys.Alt) == 0)
        {
            return;
        }

        if (sender is not TextBox tb || _activeEditRow == null || DataContext is not TableEditorViewModel vm)
        {
            return;
        }

        e.Handled = true;
        var row = _activeEditRow;
        var colPath = _activeEditColumnPath;
        var text = tb.Text;
        var caret = tb.CaretIndex;

        SpecGrid.CancelEdit(DataGridEditingUnit.Cell);
        DetachActiveEditTextBox();
        vm.IsCellEditing = false;
        vm.SplitCellToManualContinuation(row, colPath, text, caret);
    }

    private void OnSpecGridPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not TableEditorViewModel vm || vm.IsCellEditing)
        {
            return;
        }

        var mods = Keyboard.Modifiers;
        if (e.Key == Key.F && mods == ModifierKeys.Control)
        {
            e.Handled = true;
            FocusSearchBox();
        }
        else if (e.Key == Key.F3 && mods == ModifierKeys.Shift)
        {
            e.Handled = true;
            if (vm.FindPrevCommand.CanExecute(null)) vm.FindPrevCommand.Execute(null);
        }
        else if (e.Key == Key.F3 && mods == ModifierKeys.None)
        {
            e.Handled = true;
            if (vm.FindNextCommand.CanExecute(null)) vm.FindNextCommand.Execute(null);
        }
        else if (e.Key == Key.Enter && mods == ModifierKeys.Control)
        {
            if (vm.InsertManualBreakCommand.CanExecute(null))
            {
                e.Handled = true;
                vm.InsertManualBreakCommand.Execute(null);
            }
        }
        else if (e.Key == Key.C && mods == ModifierKeys.Control)
        {
            if (vm.CopyRowsCommand.CanExecute(null))
            {
                e.Handled = true;
                vm.CopyRowsCommand.Execute(null);
            }
        }
        else if (e.Key == Key.V && mods == ModifierKeys.Control)
        {
            e.Handled = true;
            vm.PasteRowsCommand.Execute(null);
        }
        else if (e.Key == Key.Delete && mods == ModifierKeys.None)
        {
            if (vm.DeleteRowCommand.CanExecute(null))
            {
                e.Handled = true;
                vm.DeleteRowCommand.Execute(null);
            }
        }
    }

    private void OnSearchBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not TableEditorViewModel vm) return;

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            var cmd = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? vm.FindPrevCommand : vm.FindNextCommand;
            if (cmd.CanExecute(null)) cmd.Execute(null);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            vm.CloseSearchCommand.Execute(null);
            SpecGrid.Focus();
        }
    }

    private void OnSpecGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is TableEditorViewModel vm)
        {
            vm.UpdateSelectedRows(SpecGrid.SelectedItems.OfType<SpecificationRowViewModel>());
        }
    }
}
