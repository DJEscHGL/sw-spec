using System.Windows.Controls;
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
}
