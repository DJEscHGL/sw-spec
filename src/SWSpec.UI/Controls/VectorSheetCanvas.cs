using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Controls;

/// <summary>
/// Нативный DirectX/WPF векторный элемент управления для отображения листа спецификации
/// ГОСТ 2.106-96 / ГОСТ 2.104-2006 (Форма 2 и Форма 2а) без растрового масштабирования.
/// Обеспечивает идеальную чёткость линий (привязка к целым физическим пикселям) и векторных
/// шрифтов GOST-TypeA.ttf на любом масштабе от 25% до 400% (аналогично EMF/GDI32 просмотру).
/// </summary>
public sealed class VectorSheetCanvas : FrameworkElement
{
    private const double PtToDipBase = 96.0 / 72.0;
    private const double ItalicAngleDeg = -15.0;
    private static readonly double OverhangRatio = 0.64 * Math.Tan(15.0 * Math.PI / 180.0);

    private readonly record struct VecLine(double X1, double Y1, double X2, double Y2);
    private readonly record struct VecLabel(string Text, double X, double Y, double Size, bool Rotated);

    private sealed class PageTemplate
    {
        public List<VecLine> ThinLines { get; } = new();
        public List<VecLine> ThickLines { get; } = new();
        public List<VecLabel> Labels { get; } = new();
    }

    private double _pageWidthPt = 595.22;
    private double _pageHeightPt = 842.0;
    private double _rowY0 = 56.3;
    private double _rowH = 22.52;
    private double _baselineOffset = 16.04;
    private double _underlineOffset = 2.19;
    private double _szTable = 13.52;
    private double _szStampDesig = 30.15;
    private double _szStampName = 24.96;
    private double _szStampComp = 15.60;
    private double _szStampSmall = 11.44;

    private readonly PageTemplate _page1 = new();
    private readonly PageTemplate _page2 = new();
    private Typeface _gostTypeface;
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

        _gostTypeface = ResolveGostTypeface();
        LoadDefaultTemplate();
        DataContextChanged += OnDataContextChanged;
    }

    /// <summary>
    /// Проверяет, находится ли точка клика внутри области основной надписи (штампа).
    /// </summary>
    public bool IsPointInStamp(Point pt)
    {
        double scale = PtToDipBase * Zoom;
        if (scale <= 0.001) return false;
        double yPt = pt.Y / scale;
        int sheetNum = _vm?.CurrentPage ?? 1;
        return sheetNum == 1 ? yPt >= 709.0 : yPt >= 779.0;
    }

    private static Typeface ResolveGostTypeface()
    {
        try
        {
            var packUri = new Uri("pack://application:,,,/SWSpec.UI;component/Fonts/");
            foreach (FontFamily ff in Fonts.GetFontFamilies(packUri))
            {
                return new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            }
        }
        catch
        {
            // Fallback to filesystem search below
        }

        string[] fontDirs =
        {
            Path.Combine(AppContext.BaseDirectory, "Fonts"),
            Path.Combine(AppContext.BaseDirectory, "templates", "fonts")
        };

        foreach (string dir in fontDirs)
        {
            if (Directory.Exists(dir))
            {
                try
                {
                    string norm = dir.Replace('\\', '/');
                    if (!norm.EndsWith('/')) norm += "/";
                    foreach (FontFamily ff in Fonts.GetFontFamilies(new Uri("file:///" + norm)))
                    {
                        return new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                    }
                }
                catch
                {
                    // Continue fallback
                }
            }
        }

        return new Typeface(new FontFamily("GOST type A, Consolas, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    private void LoadDefaultTemplate()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "config", "templates", "gost_2_106_a4_vector.json"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "config", "templates", "gost_2_106_a4_vector.json")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "config", "templates", "gost_2_106_a4_vector.json"))
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) && LoadTemplateFromFile(candidate))
            {
                return;
            }
        }
    }

    public bool LoadTemplateFromFile(string jsonPath)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("page_width_pt", out JsonElement pw)) _pageWidthPt = pw.GetDouble();
            if (root.TryGetProperty("page_height_pt", out JsonElement ph)) _pageHeightPt = ph.GetDouble();

            if (root.TryGetProperty("metrics", out JsonElement m))
            {
                if (m.TryGetProperty("row_y0", out JsonElement v)) _rowY0 = v.GetDouble();
                if (m.TryGetProperty("row_h", out v)) _rowH = v.GetDouble();
                if (m.TryGetProperty("baseline_offset", out v)) _baselineOffset = v.GetDouble();
                if (m.TryGetProperty("underline_offset", out v)) _underlineOffset = v.GetDouble();
                if (m.TryGetProperty("sz_table", out v)) _szTable = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_desig", out v)) _szStampDesig = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_name", out v)) _szStampName = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_comp", out v)) _szStampComp = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_small", out v)) _szStampSmall = v.GetDouble();
            }

            if (root.TryGetProperty("page1", out JsonElement p1)) ParsePageTemplate(p1, _page1);
            if (root.TryGetProperty("page2", out JsonElement p2)) ParsePageTemplate(p2, _page2);

            InvalidateMeasure();
            InvalidateVisual();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ParsePageTemplate(JsonElement src, PageTemplate dst)
    {
        dst.ThinLines.Clear();
        dst.ThickLines.Clear();
        dst.Labels.Clear();

        if (src.TryGetProperty("thin_lines", out JsonElement thin))
        {
            foreach (JsonElement seg in thin.EnumerateArray())
            {
                dst.ThinLines.Add(new VecLine(seg[0].GetDouble(), seg[1].GetDouble(), seg[2].GetDouble(), seg[3].GetDouble()));
            }
        }

        if (src.TryGetProperty("thick_lines", out JsonElement thick))
        {
            foreach (JsonElement seg in thick.EnumerateArray())
            {
                dst.ThickLines.Add(new VecLine(seg[0].GetDouble(), seg[1].GetDouble(), seg[2].GetDouble(), seg[3].GetDouble()));
            }
        }

        if (src.TryGetProperty("labels", out JsonElement labels))
        {
            foreach (JsonElement lb in labels.EnumerateArray())
            {
                dst.Labels.Add(new VecLabel(
                    lb.GetProperty("text").GetString() ?? string.Empty,
                    lb.GetProperty("x").GetDouble(),
                    lb.GetProperty("y").GetDouble(),
                    lb.GetProperty("size").GetDouble(),
                    lb.GetProperty("rotated").GetBoolean()));
            }
        }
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

    private void OnSheetRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = PtToDipBase * Zoom;
        return new Size(Math.Round(_pageWidthPt * scale), Math.Round(_pageHeightPt * scale));
    }

    private static double SnapCoord(double dip, double dpi, double pxWidth)
    {
        bool odd = ((int)Math.Round(pxWidth) % 2) != 0;
        return odd ? (Math.Floor(dip * dpi) + 0.5) / dpi : Math.Round(dip * dpi) / dpi;
    }

    private static void DrawLines(DrawingContext dc, List<VecLine> lines, Pen pen, double pxWidth, double scale, double dpiX, double dpiY)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            VecLine ln = lines[i];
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

    private FormattedText CreateText(string text, double sizePt, double scale, double dpiX)
    {
        double emSize = Math.Max(1.0, sizePt * scale);
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            _gostTypeface,
            emSize,
            Brushes.Black,
            null,
            TextFormattingMode.Ideal,
            dpiX);
    }

    private void DrawItalicText(DrawingContext dc, string text, double xPt, double yBasePt, double sizePt, bool rotated, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;
        FormattedText ft = CreateText(text, sizePt, scale, dpiX);
        double ox = xPt * scale;
        double oy = yBasePt * scale;

        if (rotated)
        {
            dc.PushTransform(new RotateTransform(-90.0, ox, oy));
        }

        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();

        if (rotated)
        {
            dc.Pop();
        }
    }

    private void DrawCentered(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double pad, double scale, double dpiX, out double outXPt, out double outWidthPt)
    {
        outXPt = colLeft;
        outWidthPt = 0.0;
        if (string.IsNullOrEmpty(text)) return;

        double colW = colRight - colLeft;
        double avail = colW - 2.0 * pad;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double totalVisualW = tLenPt + sz * OverhangRatio;

        if (totalVisualW > avail && totalVisualW > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / totalVisualW));
            ft = CreateText(text, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        }

        double cx = (colLeft + colRight - tLenPt) * 0.5;
        if (colW < 25.0)
        {
            cx = Math.Max(colLeft + 1.0, cx - (sz * OverhangRatio) * 0.4);
        }

        double ox = cx * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();

        outXPt = cx;
        outWidthPt = tLenPt;
    }

    private void DrawLeft(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double padLeft, double padRight, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        if ((tLenPt + sz * OverhangRatio) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + sz * OverhangRatio)));
            ft = CreateText(text, sz, scale, dpiX);
        }

        double ox = (colLeft + padLeft) * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();
    }

    private void DrawRight(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double padLeft, double padRight, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double overhang = sz * OverhangRatio;
        if ((tLenPt + overhang) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + overhang)));
            ft = CreateText(text, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
            overhang = sz * OverhangRatio;
        }

        double xPt = colRight - padRight - tLenPt - (overhang * 0.75);
        double ox = xPt * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double dpiX = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
        double dpiY = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;

        double scale = PtToDipBase * Zoom;
        double sheetW = Math.Round(_pageWidthPt * scale);
        double sheetH = Math.Round(_pageHeightPt * scale);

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
        PageTemplate tmpl = sheetNumber == 1 ? _page1 : _page2;

        // 1. Векторная сетка и рамки бланка
        DrawLines(dc, tmpl.ThinLines, thinPen, thinPx, scale, dpiX, dpiY);
        DrawLines(dc, tmpl.ThickLines, thickPen, thickPx, scale, dpiX, dpiY);

        // 2. Статические надписи бланка ГОСТ 2.104 / 2.106
        for (int i = 0; i < tmpl.Labels.Count; i++)
        {
            VecLabel lb = tmpl.Labels[i];
            DrawItalicText(dc, lb.Text, lb.X, lb.Y, lb.Size, lb.Rotated, scale, dpiX);
        }

        if (_vm is null) return;

        // 3. Строки спецификации на текущем листе
        int maxRows = sheetNumber == 1 ? SheetPreviewViewModel.FirstSheetCapacity : SheetPreviewViewModel.SubsequentSheetCapacity;
        int count = Math.Min(maxRows, _vm.SheetRows.Count);
        for (int idx = 0; idx < count; idx++)
        {
            SpecificationRowViewModel r = _vm.SheetRows[idx];
            if (r.IsBlankRow || r.IsReserveRow) continue;

            double yBase = _rowY0 + idx * _rowH + _baselineOffset;
            if (r.IsSectionHeader)
            {
                if (!string.IsNullOrEmpty(r.Name))
                {
                    DrawCentered(dc, r.Name, 308.7, 485.5, yBase, _szTable, 2.0, scale, dpiX, out double cx, out double tw);
                    double yUl = SnapCoord((yBase + _underlineOffset) * scale, dpiY, ulPx);
                    dc.DrawLine(ulPen, new Point(cx * scale, yUl), new Point((cx + tw) * scale, yUl));
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(r.Format))
                    DrawCentered(dc, r.Format, 56.1, 73.0, yBase, _szTable, 1.0, scale, dpiX, out _, out _);
                if (!string.IsNullOrEmpty(r.Zone))
                    DrawCentered(dc, r.Zone, 73.0, 89.8, yBase, _szTable, 1.0, scale, dpiX, out _, out _);
                if (!string.IsNullOrEmpty(r.Position))
                    DrawCentered(dc, r.Position, 89.8, 112.2, yBase, _szTable, 1.0, scale, dpiX, out _, out _);
                if (!string.IsNullOrEmpty(r.Designation))
                    DrawLeft(dc, r.Designation, 112.2, 308.7, yBase, _szTable, 3.1, 2.5, scale, dpiX);
                if (!string.IsNullOrEmpty(r.Name))
                    DrawLeft(dc, r.Name, 308.7, 485.5, yBase, _szTable, 3.1, 2.5, scale, dpiX);
                if (!string.IsNullOrEmpty(r.Quantity))
                    DrawCentered(dc, r.Quantity, 485.5, 513.5, yBase, _szTable, 1.0, scale, dpiX, out _, out _);
                if (!string.IsNullOrEmpty(r.Note))
                    DrawLeft(dc, r.Note, 513.5, 575.3, yBase, _szTable, 2.5, 2.5, scale, dpiX);
            }
        }

        // 4. Основная надпись (Форма 2 / Форма 2а)
        if (sheetNumber == 1)
        {
            if (!string.IsNullOrEmpty(_vm.DocumentDesignation))
                DrawRight(dc, _vm.DocumentDesignation, 238.5, 575.3, 741.36, _szStampDesig, 3.0, 3.1, scale, dpiX);
            if (!string.IsNullOrEmpty(_vm.DocumentName))
                DrawCentered(dc, _vm.DocumentName, 238.5, 434.9, 795.78, _szStampName, 4.0, scale, dpiX, out _, out _);
            if (!string.IsNullOrEmpty(_vm.Organization))
                DrawCentered(dc, _vm.Organization, 434.9, 575.3, 805.0, _szStampComp, 3.0, scale, dpiX, out _, out _);

            if (!string.IsNullOrEmpty(_vm.Developer))
                DrawLeft(dc, _vm.Developer, 103.8, 168.4, 762.84, _szStampSmall, 3.0, 2.0, scale, dpiX);
            if (!string.IsNullOrEmpty(_vm.Checker))
                DrawLeft(dc, _vm.Checker, 103.8, 168.4, 776.88, _szStampSmall, 3.0, 2.0, scale, dpiX);
            if (!string.IsNullOrEmpty(_vm.TechControl))
                DrawLeft(dc, _vm.TechControl, 103.8, 168.4, 790.98, _szStampSmall, 3.0, 2.0, scale, dpiX);
            if (!string.IsNullOrEmpty(_vm.NormControl))
                DrawLeft(dc, _vm.NormControl, 103.8, 168.4, 805.08, _szStampSmall, 3.0, 2.0, scale, dpiX);
            if (!string.IsNullOrEmpty(_vm.Approver))
                DrawLeft(dc, _vm.Approver, 103.8, 168.4, 819.12, _szStampSmall, 3.0, 2.0, scale, dpiX);

            if (!string.IsNullOrEmpty(_vm.Letter1))
                DrawCentered(dc, _vm.Letter1, 434.9, 449.0, 776.88, _szStampSmall, 0.5, scale, dpiX, out _, out _);
            if (!string.IsNullOrEmpty(_vm.Letter2))
                DrawCentered(dc, _vm.Letter2, 449.0, 463.0, 776.88, _szStampSmall, 0.5, scale, dpiX, out _, out _);
            if (!string.IsNullOrEmpty(_vm.Letter3))
                DrawCentered(dc, _vm.Letter3, 463.0, 477.0, 776.88, _szStampSmall, 0.5, scale, dpiX, out _, out _);

            DrawCentered(dc, "1", 477.0, 519.2, 776.88, _szStampSmall, 1.0, scale, dpiX, out _, out _);
            DrawCentered(dc, totalSheets.ToString(CultureInfo.InvariantCulture), 519.2, 575.3, 776.88, _szStampSmall, 1.0, scale, dpiX, out _, out _);
        }
        else
        {
            if (!string.IsNullOrEmpty(_vm.DocumentDesignation))
                DrawRight(dc, _vm.DocumentDesignation, 238.5, 547.2, 811.74, _szStampDesig, 3.0, 3.0, scale, dpiX);
            DrawCentered(dc, sheetNumber.ToString(CultureInfo.InvariantCulture), 547.2, 575.3, 814.92, _szStampSmall, 1.0, scale, dpiX, out _, out _);
        }
    }
}
