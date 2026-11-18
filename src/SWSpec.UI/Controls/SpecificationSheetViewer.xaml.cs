using System.Windows.Controls;
using System.Windows.Input;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Controls;

/// <summary>
/// Пользовательский элемент управления: нативный DirectX векторный предпросмотр
/// листа спецификации 1:1 по ГОСТ 2.104/2.106 (без растрового размытия на масштабах 25%–400%).
/// </summary>
public partial class SpecificationSheetViewer : UserControl
{
    public SpecificationSheetViewer()
    {
        InitializeComponent();
    }

    private void OnSheetPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && DataContext is SheetPreviewViewModel vm)
        {
            e.Handled = true;
            double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
            vm.ZoomLevel *= factor;
        }
    }
}
