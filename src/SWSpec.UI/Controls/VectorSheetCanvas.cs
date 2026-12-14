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

    private static double SnapCoord(double dip, double dpi, double pxWidth)
    {
        bool odd = ((int)Math.Round(pxWidth) % 2) != 0;
        return odd ? (Math.Floor(dip * dpi) + 0.5) / dpi : Math.Round(dip * dpi) / dpi;
    }

    private static void DrawLines(
        DrawingContext dc,
        List<GostVectorSheetTemplate.VecLine> lines,
        Pen pen,
        double pxWidth,
        double scale,
        double dpiX,
        double dpiY)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var ln = lines[i];
            bool isHoriz = Math.Abs(ln.Y1 - ln.Y2) <= 0.15;
            bool isVert = Math.Abs(ln.X1 - ln.X2) <= 0.15;
            double x1 = ln.X1 * scale;
            double y1 = ln.Y1 * scale;
            double x2 = ln.X2 * scale;
            double y2 = ln.Y2 * scale;

            if (isHoriz)
            {
                double sy = SnapCoord((y1 + y2) * 0.5, dpiY, pxWidth);
                double sx1 = Math.Round(x1 * dpiX) / dpiX;
                double sx2 = Math.Round(x2 * dpiX) / dpiX;
                dc.DrawLine(pen, new Point(sx1, sy), new Point(sx2, sy));
            }
            else if (isVert)
            {
                double sx = SnapCoord((x1 + x2) * 0.5, dpiX, pxWidth);
                double sy1 = Math.Round(y1 * dpiY) / dpiY;
                double sy2 = Math.Round(y2 * dpiY) / dpiY;
                dc.DrawLine(pen, new Point(sx, sy1), new Point(sx, sy2));
            }
            else
            {
                dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
            }
        }
    }

    private void DrawItalicText(
        DrawingContext dc,
        string text,
        double xPt,
        double yBasePt,
        double sizePt,
        bool rotated,
        double scale,
        double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;

        FormattedText ft = GostVectorSheetTemplate.CreateText(text, _gostTypeface, sizePt, scale, dpiX);
        double ox = xPt * scale;
        double oy = yBasePt * scale;

        if (rotated)
        {
            dc.PushTransform(new RotateTransform(-90.0, ox, oy));
        }

        dc.PushTransform(new SkewTransform(GostVectorSheetTemplate.ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();

        if (rotated)
        {
            dc.Pop();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double dpiX = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
        double dpiY = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;

        double scale = GostVectorSheetTemplate.PtToDipBase * Zoom;
        double sheetW = Math.Round(_template.PageWidthPt * scale);
        double sheetH = Math.Round(_template.PageHeightPt * scale);

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, sheetW, sheetH));

        double thinPx = Math.Max(1.0, Math.Round(0.55 * scale * dpiX));
        double thickPx = Math.Max(2.0, Math.Round(1.45 * scale * dpiX));
        double ulPx = Math.Max(1.0, Math.Round(0.85 * scale * dpiX));

        Pen thinPen = new(Brushes.Black, thinPx / dpiX) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thinPen.Freeze();
        Pen thickPen = new(Brushes.Black, thickPx / dpiX) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thickPen.Freeze();
        Pen ulPen = new(Brushes.Black, ulPx / dpiX);
        ulPen.Freeze();

        int sheetNumber = _vm?.CurrentPage ?? 1;
        int totalSheets = _vm?.TotalPages ?? 1;
        var tmpl = sheetNumber == 1 ? _template.Page1 : _template.Page2;

        // 1. Векторная сетка и рамки бланка
        DrawLines(dc, tmpl.ThinLines, thinPen, thinPx, scale, dpiX, dpiY);
        DrawLines(dc, tmpl.ThickLines, thickPen, thickPx, scale, dpiX, dpiY);

        if (_vm is null)
        {
            for (int i = 0; i < tmpl.Labels.Count; i++)
            {
                var lb = tmpl.Labels[i];
                DrawItalicText(dc, lb.Text, lb.X, lb.Y, lb.Size, lb.Rotated, scale, dpiX);
            }
            return;
        }

        // 2. Общий расчёт позиций текста и подчёркиваний заголовков разделов
        var texts = new List<GostVectorSheetTemplate.PlacedTextRun>(128);
        var underlines = new List<GostVectorSheetTemplate.VecLine>(8);
        _template.CollectDynamicContent(_vm, _vm.SheetRows, sheetNumber, totalSheets, _gostTypeface, scale, dpiX, texts, underlines);

        for (int i = 0; i < underlines.Count; i++)
        {
            var ul = underlines[i];
            double yUl = SnapCoord(ul.Y1 * scale, dpiY, ulPx);
            dc.DrawLine(ulPen, new Point(ul.X1 * scale, yUl), new Point(ul.X2 * scale, yUl));
        }

        for (int i = 0; i < texts.Count; i++)
        {
            var run = texts[i];
            DrawItalicText(dc, run.Text, run.XPt, run.YBasePt, run.SizePt, run.Rotated, scale, dpiX);
        }
    }
}
