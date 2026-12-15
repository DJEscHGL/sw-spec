using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Controls;

/// <summary>
/// Пользовательский элемент управления: табличный редактор спецификации по ГОСТ 2.106.
/// </summary>
public partial class SpecificationDataGrid : UserControl
{
    public SpecificationDataGrid()
    {
        InitializeComponent();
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

    private void OnSpecGridSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is TableEditorViewModel vm)
        {
            vm.UpdateSelectedRows(SpecGrid.SelectedItems.OfType<SpecificationRowViewModel>());
        }
    }
}
