using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Controls;

/// <summary>
/// Нативный DirectX/WPF векторный элемент управления для отображения листа спецификации
/// ГОСТ 2.106-96 / ГОСТ 2.104-2006 (Форма 2 и Форма 2а) без растрового масштабирования.
/// Обеспечивает чёткость линий и векторных шрифтов GOST-TypeA.ttf на любом масштабе от 25% до 400%.
/// </summary>
public sealed class VectorSheetCanvas : FrameworkElement
{
    private readonly GostVectorSheetTemplate _template;
    private readonly Typeface _gostTypeface;
    private SheetPreviewViewModel? _vm;

    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom),
        typeof(double),
        typeof(VectorSheetCanvas),
        new FrameworkPropertyMetadata(
            1.0,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender,
            null,
            CoerceZoom));

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    private static object CoerceZoom(DependencyObject d, object baseValue)
    {
        double z = baseValue is double dv ? dv : 1.0;
        return Math.Clamp(z, 0.25, 4.0);
    }

    public VectorSheetCanvas()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        _gostTypeface = GostVectorSheetTemplate.ResolveGostTypeface();
        _template = GostVectorSheetTemplate.LoadDefault();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>
    /// Проверяет, находится ли точка клика внутри области основной надписи (штампа).
    /// </summary>
    public bool IsPointInStamp(Point pt)
    {
        double scale = GostVectorSheetTemplate.PtToDipBase * Zoom;
        if (scale <= 0.001) return false;
        double yPt = pt.Y / scale;
        int sheetNum = _vm?.CurrentPage ?? 1;
        return sheetNum == 1 ? yPt >= 709.0 : yPt >= 779.0;
    }

    public bool LoadTemplateFromFile(string jsonPath)
    {
        bool ok = _template.LoadFromFile(jsonPath);
        if (ok)
        {
            InvalidateMeasure();
            InvalidateVisual();
        }
        return ok;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.SheetRows.CollectionChanged -= OnSheetRowsChanged;
        }

        _vm = e.NewValue as SheetPreviewViewModel;

        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.SheetRows.CollectionChanged += OnSheetRowsChanged;
            Zoom = _vm.ZoomLevel;
        }

        InvalidateVisual();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SheetPreviewViewModel.ZoomLevel) && _vm is not null)
        {
            Zoom = _vm.ZoomLevel;
        }
        else
        {
            InvalidateVisual();
        }
    }

    private void OnSheetRowsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = GostVectorSheetTemplate.PtToDipBase * Zoom;
        return new Size(Math.Round(_template.PageWidthPt * scale), Math.Round(_template.PageHeightPt * scale));
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double dpiX = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
        double dpiY = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;

        int sheetNumber = _vm?.CurrentPage ?? 1;
        int totalSheets = _vm?.TotalPages ?? 1;
        IReadOnlyList<SpecificationRowViewModel> sheetRows = _vm != null
            ? _vm.SheetRows
            : Array.Empty<SpecificationRowViewModel>();

        _template.RenderPage(dc, _gostTypeface, _vm, sheetRows, sheetNumber, totalSheets, Zoom, dpiX, dpiY, snapToPixels: true, showSelectionHighlight: true);
    }
}
