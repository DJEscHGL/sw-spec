using System;
using System.Windows;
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
    private const double BaseSheetWidthDip = 595.22 * (96.0 / 72.0);
    private const double BaseSheetHeightDip = 842.0 * (96.0 / 72.0);
    private const double ViewportMarginDip = 52.0; // ScrollViewer Padding (24*2) + Border (2) + breathing room

    private enum AutoFitMode
    {
        None,
        FitToWidth,
        FitToPage
    }

    private AutoFitMode _autoFitMode = AutoFitMode.FitToPage;

    public SpecificationSheetViewer()
    {
        InitializeComponent();
        SheetScrollViewer.SizeChanged += (_, _) => QueueAutoFit();
        DataContextChanged += (_, _) => QueueAutoFit();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                QueueAutoFit();
            }
        };
    }

    private void QueueAutoFit()
    {
        if (_autoFitMode == AutoFitMode.None) return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, ApplyCurrentAutoFit);
    }

    private void ApplyCurrentAutoFit()
    {
        switch (_autoFitMode)
        {
            case AutoFitMode.FitToPage:
                ApplyFitToPage();
                break;
            case AutoFitMode.FitToWidth:
                ApplyFitToWidth();
                break;
        }
    }

    private void OnSheetPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && DataContext is SheetPreviewViewModel vm)
        {
            e.Handled = true;
            _autoFitMode = AutoFitMode.None;
            double factor = e.Delta > 0 ? 1.15 : (1.0 / 1.15);
            vm.ZoomLevel *= factor;
        }
    }

    private void OnManualZoomClick(object sender, RoutedEventArgs e)
    {
        _autoFitMode = AutoFitMode.None;
    }

    private void OnFitToWidthClick(object sender, RoutedEventArgs e)
    {
        _autoFitMode = AutoFitMode.FitToWidth;
        ApplyFitToWidth();
    }

    private void ApplyFitToWidth()
    {
        if (DataContext is not SheetPreviewViewModel vm || SheetScrollViewer.ViewportWidth <= 100.0) return;
        double availW = Math.Max(100.0, SheetScrollViewer.ViewportWidth - ViewportMarginDip);
        vm.ZoomLevel = Math.Clamp(availW / BaseSheetWidthDip, 0.25, 4.0);
    }

    private void OnFitToPageClick(object sender, RoutedEventArgs e)
    {
        _autoFitMode = AutoFitMode.FitToPage;
        ApplyFitToPage();
    }

    private void ApplyFitToPage()
    {
        if (DataContext is not SheetPreviewViewModel vm ||
            SheetScrollViewer.ViewportWidth <= 100.0 ||
            SheetScrollViewer.ViewportHeight <= 100.0)
        {
            return;
        }

        double availW = Math.Max(100.0, SheetScrollViewer.ViewportWidth - ViewportMarginDip);
        double availH = Math.Max(100.0, SheetScrollViewer.ViewportHeight - ViewportMarginDip);
        double zoomW = availW / BaseSheetWidthDip;
        double zoomH = availH / BaseSheetHeightDip;
        vm.ZoomLevel = Math.Clamp(Math.Min(zoomW, zoomH), 0.25, 4.0);
    }
}
