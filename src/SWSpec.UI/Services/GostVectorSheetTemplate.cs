using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Services;

/// <summary>
/// Общая модель векторного бланка спецификации ГОСТ 2.106-96 / ГОСТ 2.104-2006 (Форма 2 и Форма 2а):
/// используется и для экранного DirectX-просмотра (<c>VectorSheetCanvas</c>), и для векторного экспорта в PDF (<c>NativePdfExporter</c>).
/// </summary>
internal sealed class GostVectorSheetTemplate
{
    internal const double PtToDipBase = 96.0 / 72.0;
    internal const double ItalicAngleDeg = -15.0;
    internal static readonly double OverhangRatio = 0.64 * Math.Tan(15.0 * Math.PI / 180.0);

    internal readonly record struct VecLine(double X1, double Y1, double X2, double Y2);
    internal readonly record struct VecLabel(string Text, double X, double Y, double Size, bool Rotated);
    internal readonly record struct PlacedTextRun(string Text, double XPt, double YBasePt, double SizePt, bool Rotated);

    internal sealed class PageTemplate
    {
        public List<VecLine> ThinLines { get; } = new();
        public List<VecLine> ThickLines { get; } = new();
        public List<VecLabel> Labels { get; } = new();
    }

    public double PageWidthPt { get; private set; } = PdfVectorDocumentWriter.A4WidthPt;
    public double PageHeightPt { get; private set; } = PdfVectorDocumentWriter.A4HeightPt;
    public double RowY0 { get; private set; } = 56.3;
    public double RowH { get; private set; } = 22.52;
    public double BaselineOffset { get; private set; } = 16.04;
    public double UnderlineOffset { get; private set; } = 2.19;
    public double SzTable { get; private set; } = 13.52;
    public double SzStampDesig { get; private set; } = 30.15;
    public double SzStampName { get; private set; } = 24.96;
    public double SzStampComp { get; private set; } = 15.60;
    public double SzStampSmall { get; private set; } = 11.44;

    public PageTemplate Page1 { get; } = new();
    public PageTemplate Page2 { get; } = new();

    public static GostVectorSheetTemplate LoadDefault()
    {
        var template = new GostVectorSheetTemplate();
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "config", "templates", "gost_2_106_a4_vector.json"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "config", "templates", "gost_2_106_a4_vector.json")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "config", "templates", "gost_2_106_a4_vector.json"))
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate) && template.LoadFromFile(candidate))
            {
                return template;
            }
        }

        // Резервная загрузка встроенного ресурса шаблона ГОСТ 2.106 (гарантирует рамки при запуске из любой папки)
        using Stream? embedded = typeof(GostVectorSheetTemplate).Assembly
            .GetManifestResourceStream("SWSpec.UI.Assets.Templates.gost_2_106_a4_vector.json");
        if (embedded != null)
        {
            using var reader = new StreamReader(embedded);
            template.LoadFromJsonText(reader.ReadToEnd());
        }

        return template;
    }

    public bool LoadFromFile(string jsonPath)
    {
        try
        {
            return LoadFromJsonText(File.ReadAllText(jsonPath));
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("GostVectorSheetTemplate", $"Не удалось прочитать файл шаблона бланка '{jsonPath}'.", ex);
            return false;
        }
    }

    public bool LoadFromJsonText(string jsonText)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonText);

            if (doc.RootElement.TryGetProperty("page_width_pt", out JsonElement pw)) PageWidthPt = pw.GetDouble();
            if (doc.RootElement.TryGetProperty("page_height_pt", out JsonElement ph)) PageHeightPt = ph.GetDouble();

            if (doc.RootElement.TryGetProperty("metrics", out JsonElement m))
            {
                if (m.TryGetProperty("row_y0", out JsonElement v)) RowY0 = v.GetDouble();
                if (m.TryGetProperty("row_h", out v)) RowH = v.GetDouble();
                if (m.TryGetProperty("baseline_offset", out v)) BaselineOffset = v.GetDouble();
                if (m.TryGetProperty("underline_offset", out v)) UnderlineOffset = v.GetDouble();
                if (m.TryGetProperty("sz_table", out v)) SzTable = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_desig", out v)) SzStampDesig = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_name", out v)) SzStampName = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_comp", out v)) SzStampComp = v.GetDouble();
                if (m.TryGetProperty("sz_stamp_small", out v)) SzStampSmall = v.GetDouble();
            }

            if (doc.RootElement.TryGetProperty("page1", out JsonElement p1)) ParsePageTemplate(p1, Page1);
            if (doc.RootElement.TryGetProperty("page2", out JsonElement p2)) ParsePageTemplate(p2, Page2);
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("GostVectorSheetTemplate", "Ошибка разбора JSON-шаблона бланка спецификации.", ex);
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

    /// <summary>Находит шрифт GOST Type A в ресурсах WPF или на диске.</summary>
    public static Typeface ResolveGostTypeface()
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

        string[] candidateDirs =
        {
            Path.Combine(AppContext.BaseDirectory, "Fonts"),
            Path.Combine(AppContext.BaseDirectory, "templates", "fonts"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "templates", "fonts")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "templates", "fonts"))
        };

        foreach (string dir in candidateDirs)
        {
            if (Directory.Exists(dir))
            {
                string norm = dir.Replace('\\', '/');
                if (!norm.EndsWith('/')) norm += "/";
                foreach (FontFamily ff in Fonts.GetFontFamilies(new Uri("file:///" + norm)))
                {
                    return new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                }
            }
        }

        return new Typeface(new FontFamily("GOST type A"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    /// <summary>Извлекает исходные байты файла <c>GOST-TypeA.ttf</c> для встраивания в PDF.</summary>
    public static byte[] LoadGostTrueTypeBytes(Typeface typeface)
    {
        if (typeface.TryGetGlyphTypeface(out GlyphTypeface gt))
        {
            using Stream s = gt.GetFontStream();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (ms.Length > 0)
            {
                return ms.ToArray();
            }
        }

        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/SWSpec.UI;component/Fonts/GOST-TypeA.ttf"));
            if (streamInfo != null)
            {
                using Stream s = streamInfo.Stream;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }
        catch
        {
            // Fallback to disk below
        }

        string[] fileCandidates =
        {
            Path.Combine(AppContext.BaseDirectory, "Fonts", "GOST-TypeA.ttf"),
            Path.Combine(AppContext.BaseDirectory, "templates", "fonts", "GOST-TypeA.ttf"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "templates", "fonts", "GOST-TypeA.ttf")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "templates", "fonts", "GOST-TypeA.ttf"))
        };

        foreach (string path in fileCandidates)
        {
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }

        throw new FileNotFoundException("Не найден шрифт GOST-TypeA.ttf для векторного экспорта PDF.");
    }

    public static FormattedText CreateText(string text, Typeface typeface, double sizePt, double scale, double dpiX)
    {
        double emSize = Math.Max(1.0, sizePt * scale);
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            emSize,
            Brushes.Black,
            null,
            TextFormattingMode.Ideal,
            dpiX);
    }

    /// <summary>Вычисляет геометрию линий бланка (включая графы исполнений Варианта Б ГОСТ 2.106 Форма 1а).</summary>
    public void BuildSheetGeometry(
        SheetPreviewViewModel? vm,
        int sheetNumber,
        out List<VecLine> thinLinesOut,
        out List<VecLine> thickLinesOut,
        out double nameColRightPt,
        out double matrixLeftPt,
        out double matrixColWidthPt,
        out IReadOnlyList<ConfigurationData> execColumns)
    {
        PageTemplate tmpl = sheetNumber == 1 ? Page1 : Page2;
        execColumns = vm != null ? vm.GetExecutionColumnsForSheet(sheetNumber) : Array.Empty<ConfigurationData>();

        if (vm == null || !vm.IsVariantBMatrix || execColumns.Count <= 1)
        {
            thinLinesOut = tmpl.ThinLines;
            thickLinesOut = tmpl.ThickLines;
            nameColRightPt = 485.5;
            matrixLeftPt = 485.5;
            matrixColWidthPt = 28.0;
            return;
        }

        const double matrixRightPt = 513.54;
        const double headerSplitY = 33.0;
        const double headerTopY = 14.04;
        double tableBottomY = sheetNumber == 1 ? 641.88 : 732.0;

        int execCount = execColumns.Count;
        matrixColWidthPt = execCount <= 5 ? 22.0 : Math.Max(14.0, 140.0 / execCount);
        matrixLeftPt = matrixRightPt - matrixColWidthPt * execCount;
        nameColRightPt = matrixLeftPt;

        thinLinesOut = new List<VecLine>(tmpl.ThinLines.Count + execCount);
        thinLinesOut.AddRange(tmpl.ThinLines);
        for (int k = 1; k < execCount; k++)
        {
            double x = matrixLeftPt + k * matrixColWidthPt;
            thinLinesOut.Add(new VecLine(x, headerSplitY, x, tableBottomY));
        }

        thickLinesOut = new List<VecLine>(tmpl.ThickLines.Count + 2);
        for (int i = 0; i < tmpl.ThickLines.Count; i++)
        {
            var ln = tmpl.ThickLines[i];
            if (Math.Abs(ln.X1 - 485.46) < 0.3 && Math.Abs(ln.X2 - 485.46) < 0.3)
            {
                thickLinesOut.Add(new VecLine(matrixLeftPt, ln.Y1, matrixLeftPt, ln.Y2));
            }
            else
            {
                thickLinesOut.Add(ln);
            }
        }
        thickLinesOut.Add(new VecLine(matrixLeftPt, headerSplitY, matrixRightPt, headerSplitY));
        // Если на бланке не было линии на 485.46, гарантируем левую границу матрицы:
        double leftBound = matrixLeftPt;
        if (!thickLinesOut.Exists(l => Math.Abs(l.X1 - leftBound) < 0.2 && Math.Abs(l.X2 - leftBound) < 0.2))
        {
            thickLinesOut.Add(new VecLine(leftBound, headerTopY, leftBound, tableBottomY));
        }
    }

    /// <summary>
    /// Раскладывает строки таблицы и поля основной надписи для указанного листа с общим расчётом автоужатия шрифта.
    /// </summary>
    public void CollectDynamicContent(
        SheetPreviewViewModel vm,
        IReadOnlyList<SpecificationRowViewModel> sheetRows,
        int sheetNumber,
        int totalSheets,
        Typeface typeface,
        double scale,
        double dpiX,
        List<PlacedTextRun> textsOut,
        List<VecLine> underlinesOut)
    {
        BuildSheetGeometry(
            vm,
            sheetNumber,
            out _,
            out _,
            out double nameColRightPt,
            out double matrixLeftPt,
            out double matrixColWidthPt,
            out IReadOnlyList<ConfigurationData> execColumns);

        bool isMatrix = vm.IsVariantBMatrix && execColumns.Count > 1;
        PageTemplate tmpl = sheetNumber == 1 ? Page1 : Page2;

        for (int i = 0; i < tmpl.Labels.Count; i++)
        {
            VecLabel lb = tmpl.Labels[i];
            if (string.IsNullOrEmpty(lb.Text)) continue;
            if (isMatrix && (lb.Text == "Наименование" || lb.Text == "Кол."))
            {
                continue;
            }
            textsOut.Add(new PlacedTextRun(lb.Text, lb.X, lb.Y, lb.Size, lb.Rotated));
        }

        if (isMatrix)
        {
            const double matrixRightPt = 513.54;
            textsOut.Add(PlaceCentered("Наименование", 308.7, nameColRightPt, 41.16, 16.64, 2.0, typeface, scale, dpiX, out _, out _));

            string matrixHeader = LocalizationManager.Instance.IsRussian
                ? (execColumns.Count >= 4 ? "Количество на исполнение" : "Кол. на исп.")
                : "Qty per config";
            textsOut.Add(PlaceCentered(matrixHeader, matrixLeftPt, matrixRightPt, 27.0, 10.5, 1.5, typeface, scale, dpiX, out _, out _));

            double suffixSize = execColumns.Count >= 8 ? 9.5 : 11.0;
            for (int k = 0; k < execColumns.Count; k++)
            {
                double xL = matrixLeftPt + k * matrixColWidthPt;
                double xR = xL + matrixColWidthPt;
                string colHeader = execColumns[k].GetColumnHeader();
                textsOut.Add(PlaceCentered(colHeader, xL, xR, 48.0, suffixSize, 0.6, typeface, scale, dpiX, out _, out _));
            }
        }

        int maxRows = sheetNumber == 1 ? SheetPreviewViewModel.FirstSheetCapacity : SheetPreviewViewModel.SubsequentSheetCapacity;
        int count = Math.Min(maxRows, sheetRows.Count);
        for (int idx = 0; idx < count; idx++)
        {
            SpecificationRowViewModel r = sheetRows[idx];
            if (r.IsBlankRow || r.IsReserveRow) continue;

            double yBase = RowY0 + idx * RowH + BaselineOffset;
            if (r.IsSectionHeader)
            {
                if (!string.IsNullOrEmpty(r.Name))
                {
                    var placed = PlaceCentered(r.Name, 308.7, nameColRightPt, yBase, SzTable, 2.0, typeface, scale, dpiX, out double cx, out double tw);
                    textsOut.Add(placed);
                    double yUl = yBase + UnderlineOffset;
                    underlinesOut.Add(new VecLine(cx, yUl, cx + tw, yUl));
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(r.Format))
                    textsOut.Add(PlaceCentered(r.Format, 56.1, 73.0, yBase, SzTable, 1.0, typeface, scale, dpiX, out _, out _));
                if (!string.IsNullOrEmpty(r.Zone))
                    textsOut.Add(PlaceCentered(r.Zone, 73.0, 89.8, yBase, SzTable, 1.0, typeface, scale, dpiX, out _, out _));
                if (!string.IsNullOrEmpty(r.Position))
                    textsOut.Add(PlaceCentered(r.Position, 89.8, 112.2, yBase, SzTable, 1.0, typeface, scale, dpiX, out _, out _));
                if (!string.IsNullOrEmpty(r.Designation))
                    textsOut.Add(PlaceLeft(r.Designation, 112.2, 308.7, yBase, SzTable, 3.1, 2.5, typeface, scale, dpiX));
                if (!string.IsNullOrEmpty(r.Name))
                    textsOut.Add(PlaceLeft(r.Name, 308.7, nameColRightPt, yBase, SzTable, 3.1, 2.5, typeface, scale, dpiX));

                if (isMatrix)
                {
                    if (r.Kind == Core.Enums.RowKind.Component)
                    {
                        for (int k = 0; k < execColumns.Count; k++)
                        {
                            string colKey = execColumns[k].GetColumnHeader();
                            string val = r.ConfigurationQuantities.TryGetValue(colKey, out var qVal)
                                ? qVal
                                : (r.Quantity ?? string.Empty);
                            if (!string.IsNullOrEmpty(val))
                            {
                                double xL = matrixLeftPt + k * matrixColWidthPt;
                                double xR = xL + matrixColWidthPt;
                                textsOut.Add(PlaceCentered(val, xL, xR, yBase, SzTable, 0.5, typeface, scale, dpiX, out _, out _));
                            }
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(r.Quantity))
                {
                    textsOut.Add(PlaceCentered(r.Quantity, 485.5, 513.5, yBase, SzTable, 1.0, typeface, scale, dpiX, out _, out _));
                }

                if (!string.IsNullOrEmpty(r.Note))
                    textsOut.Add(PlaceLeft(r.Note, 513.5, 575.3, yBase, SzTable, 2.5, 2.5, typeface, scale, dpiX));
            }
        }

        // Основная надпись (Форма 2 / Форма 2а)
        if (sheetNumber == 1)
        {
            if (!string.IsNullOrEmpty(vm.DocumentDesignation))
                textsOut.Add(PlaceRight(vm.DocumentDesignation, 238.5, 575.3, 741.36, SzStampDesig, 3.0, 3.1, typeface, scale, dpiX));
            if (!string.IsNullOrEmpty(vm.DocumentName))
                PlaceCenteredMultiline(vm.DocumentName, 238.5, 434.94, 751.68, 822.06, 795.78, SzStampName, 19.0, 7.0, 3, typeface, scale, dpiX, textsOut);
            if (!string.IsNullOrEmpty(vm.Organization))
                PlaceCenteredMultiline(vm.Organization, 434.94, 575.28, 779.88, 822.06, 805.0, SzStampComp, 10.0, 6.0, 2, typeface, scale, dpiX, textsOut);

            if (!string.IsNullOrEmpty(vm.Developer))
                textsOut.Add(PlaceLeft(vm.Developer, 103.8, 168.4, 762.84, SzStampSmall, 3.0, 2.0, typeface, scale, dpiX));
            if (!string.IsNullOrEmpty(vm.Checker))
                textsOut.Add(PlaceLeft(vm.Checker, 103.8, 168.4, 776.88, SzStampSmall, 3.0, 2.0, typeface, scale, dpiX));
            if (!string.IsNullOrEmpty(vm.TechControl))
                textsOut.Add(PlaceLeft(vm.TechControl, 103.8, 168.4, 790.98, SzStampSmall, 3.0, 2.0, typeface, scale, dpiX));
            if (!string.IsNullOrEmpty(vm.NormControl))
                textsOut.Add(PlaceLeft(vm.NormControl, 103.8, 168.4, 805.08, SzStampSmall, 3.0, 2.0, typeface, scale, dpiX));
            if (!string.IsNullOrEmpty(vm.Approver))
                textsOut.Add(PlaceLeft(vm.Approver, 103.8, 168.4, 819.12, SzStampSmall, 3.0, 2.0, typeface, scale, dpiX));

            if (!string.IsNullOrEmpty(vm.Letter1))
                textsOut.Add(PlaceCentered(vm.Letter1, 434.9, 449.0, 776.88, SzStampSmall, 0.5, typeface, scale, dpiX, out _, out _));
            if (!string.IsNullOrEmpty(vm.Letter2))
                textsOut.Add(PlaceCentered(vm.Letter2, 449.0, 463.0, 776.88, SzStampSmall, 0.5, typeface, scale, dpiX, out _, out _));
            if (!string.IsNullOrEmpty(vm.Letter3))
                textsOut.Add(PlaceCentered(vm.Letter3, 463.0, 477.0, 776.88, SzStampSmall, 0.5, typeface, scale, dpiX, out _, out _));

            textsOut.Add(PlaceCentered("1", 477.0, 519.2, 776.88, SzStampSmall, 1.0, typeface, scale, dpiX, out _, out _));
            textsOut.Add(PlaceCentered(totalSheets.ToString(CultureInfo.InvariantCulture), 519.2, 575.3, 776.88, SzStampSmall, 1.0, typeface, scale, dpiX, out _, out _));
        }
        else
        {
            if (!string.IsNullOrEmpty(vm.DocumentDesignation))
                textsOut.Add(PlaceRight(vm.DocumentDesignation, 238.5, 547.2, 811.74, SzStampDesig, 3.0, 3.0, typeface, scale, dpiX));
            textsOut.Add(PlaceCentered(sheetNumber.ToString(CultureInfo.InvariantCulture), 547.2, 575.3, 814.92, SzStampSmall, 1.0, typeface, scale, dpiX, out _, out _));
        }
    }

    private static PlacedTextRun PlaceCentered(
        string text,
        double colLeft,
        double colRight,
        double yBasePt,
        double sizePt,
        double pad,
        Typeface typeface,
        double scale,
        double dpiX,
        out double outXPt,
        out double outWidthPt)
    {
        double colW = colRight - colLeft;
        double avail = colW - 2.0 * pad;
        double sz = sizePt;

        FormattedText ft = CreateText(text, typeface, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double totalVisualW = tLenPt + sz * OverhangRatio;

        if (totalVisualW > avail && totalVisualW > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / totalVisualW));
            ft = CreateText(text, typeface, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        }

        double cx = (colLeft + colRight - tLenPt) * 0.5;
        if (colW < 25.0)
        {
            cx = Math.Max(colLeft + 1.0, cx - (sz * OverhangRatio) * 0.4);
        }

        outXPt = cx;
        outWidthPt = tLenPt;
        return new PlacedTextRun(text, cx, yBasePt, sz, Rotated: false);
    }

    /// <summary>
    /// Размещает многострочный текст по центру ячейки основной надписи с переносом по словам и масштабированием шрифта.
    /// </summary>
    internal static void PlaceCenteredMultiline(
        string text,
        double xLeftPt,
        double xRightPt,
        double yTopPt,
        double yBottomPt,
        double singleLineBaseYPt,
        double fontSizePt,
        double minSingleLineFontSizePt,
        double minFontSizePt,
        int maxLines,
        Typeface typeface,
        double scale,
        double dpiX,
        System.Collections.Generic.List<PlacedTextRun> textsOut)
    {
        var normalized = SWSpec.Core.Services.FileNamePropertyParser.NormalizeMultilineProperty(text);
        if (string.IsNullOrEmpty(normalized))
            return;

        double maxWidthPt = Math.Max(10.0, (xRightPt - xLeftPt) - 8.0);
        double cellHeightPt = Math.Max(fontSizePt, yBottomPt - yTopPt);

        // Проверяем, помещается ли текст в 1 строку (допустимо небольшое уменьшение кегля до minSingleLineFontSizePt).
        if (!normalized.Contains('\n'))
        {
            double singleSz = fontSizePt;
            while (singleSz >= minSingleLineFontSizePt)
            {
                double singleW = MeasureStampTextWidthPt(normalized, typeface, singleSz, scale, dpiX);
                if (singleW <= maxWidthPt)
                {
                    double baselineShift = (fontSizePt - singleSz) * 0.35;
                    textsOut.Add(PlaceCentered(normalized, xLeftPt, xRightPt, singleLineBaseYPt - baselineShift, singleSz, minFontSizePt, typeface, scale, dpiX, out _, out _));
                    return;
                }

                if (singleSz <= minSingleLineFontSizePt)
                    break;

                singleSz = Math.Max(minSingleLineFontSizePt, singleSz - 0.5);
            }
        }

        double sz = fontSizePt;
        System.Collections.Generic.List<string> lines = SplitIntoStampLines(normalized, maxWidthPt, maxLines, typeface, sz, scale, dpiX);

        // Подбираем размер шрифта, чтобы все строки поместились по ширине и высоте ячейки.
        while (sz > minFontSizePt)
        {
            lines = SplitIntoStampLines(normalized, maxWidthPt, maxLines, typeface, sz, scale, dpiX);
            double lineStepPt = sz * 1.18;
            double totalHeightPt = lines.Count * sz + Math.Max(0, lines.Count - 1) * (lineStepPt - sz);
            double maxLineW = MeasureMaxLineWidthPt(lines, typeface, sz, scale, dpiX);
            if (maxLineW <= maxWidthPt && totalHeightPt <= cellHeightPt - 4.0)
                break;

            sz = Math.Max(minFontSizePt, sz - 0.5);
            if (sz <= minFontSizePt)
            {
                lines = SplitIntoStampLines(normalized, maxWidthPt, maxLines, typeface, sz, scale, dpiX);
                break;
            }
        }

        if (lines.Count == 1)
        {
            textsOut.Add(PlaceCentered(lines[0], xLeftPt, xRightPt, singleLineBaseYPt, sz, minFontSizePt, typeface, scale, dpiX, out _, out _));
            return;
        }

        double stepPt = sz * 1.18;
        // Центрируем блок строк вертикально внутри ячейки (базовая линия ~0.78 от высоты строки).
        double blockHeightPt = (lines.Count - 1) * stepPt + sz * 0.78;
        double firstBaseYPt = yTopPt + (cellHeightPt - blockHeightPt) / 2.0 + sz * 0.78;

        for (int i = 0; i < lines.Count; i++)
        {
            double yBase = firstBaseYPt + i * stepPt;
            textsOut.Add(PlaceCentered(lines[i], xLeftPt, xRightPt, yBase, sz, minFontSizePt, typeface, scale, dpiX, out _, out _));
        }
    }

    private static double MeasureStampTextWidthPt(string text, Typeface typeface, double fontSizePt, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text))
            return 0.0;

        var ft = CreateText(text, typeface, fontSizePt, scale, dpiX);
        return (ft.WidthIncludingTrailingWhitespace / scale) + fontSizePt * OverhangRatio;
    }

    private static double MeasureMaxLineWidthPt(
        System.Collections.Generic.List<string> lines,
        Typeface typeface,
        double fontSizePt,
        double scale,
        double dpiX)
    {
        double max = 0.0;
        for (int i = 0; i < lines.Count; i++)
        {
            double w = MeasureStampTextWidthPt(lines[i], typeface, fontSizePt, scale, dpiX);
            if (w > max) max = w;
        }
        return max;
    }

    private static System.Collections.Generic.List<string> SplitIntoStampLines(
        string normalized,
        double maxWidthPt,
        int maxLines,
        Typeface typeface,
        double fontSizePt,
        double scale,
        double dpiX)
    {
        var result = new System.Collections.Generic.List<string>();
        var rawLines = normalized.Split('\n');

        for (int r = 0; r < rawLines.Length; r++)
        {
            string segment = rawLines[r].Trim();
            if (string.IsNullOrEmpty(segment))
                continue;

            if (MeasureStampTextWidthPt(segment, typeface, fontSizePt, scale, dpiX) <= maxWidthPt)
            {
                result.Add(segment);
                continue;
            }

            if (rawLines.Length == 1 && maxLines >= 2)
            {
                var twoLine = FindBalancedTwoLineSplit(segment, maxWidthPt, typeface, fontSizePt, scale, dpiX);
                if (twoLine != null)
                {
                    result.AddRange(twoLine);
                    continue;
                }
            }

            var wrapped = GreedyWordWrap(segment, maxWidthPt, typeface, fontSizePt, scale, dpiX);
            result.AddRange(wrapped);
        }

        if (result.Count == 0)
            result.Add(normalized.Replace("\n", " "));

        // Если строк больше maxLines, склеиваем хвост в последнюю строку, чтобы не потерять слова.
        if (maxLines > 0 && result.Count > maxLines)
        {
            while (result.Count > maxLines)
            {
                result[result.Count - 2] = result[result.Count - 2] + " " + result[result.Count - 1];
                result.RemoveAt(result.Count - 1);
            }
        }

        return result;
    }

    private static System.Collections.Generic.List<string>? FindBalancedTwoLineSplit(
        string text,
        double maxWidthPt,
        Typeface typeface,
        double fontSizePt,
        double scale,
        double dpiX)
    {
        var words = text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
            return null;

        double bestDiff = double.MaxValue;
        System.Collections.Generic.List<string>? best = null;

        for (int split = 1; split < words.Length; split++)
        {
            string line1 = string.Join(" ", words, 0, split);
            string line2 = string.Join(" ", words, split, words.Length - split);
            double w1 = MeasureStampTextWidthPt(line1, typeface, fontSizePt, scale, dpiX);
            double w2 = MeasureStampTextWidthPt(line2, typeface, fontSizePt, scale, dpiX);

            if (w1 <= maxWidthPt && w2 <= maxWidthPt)
            {
                double diff = Math.Abs(w1 - w2);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = new System.Collections.Generic.List<string> { line1, line2 };
                }
            }
        }

        return best;
    }

    private static System.Collections.Generic.List<string> GreedyWordWrap(
        string text,
        double maxWidthPt,
        Typeface typeface,
        double fontSizePt,
        double scale,
        double dpiX)
    {
        var words = text.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
        var lines = new System.Collections.Generic.List<string>();
        if (words.Length == 0)
            return lines;

        string current = words[0];
        for (int i = 1; i < words.Length; i++)
        {
            string candidate = current + " " + words[i];
            if (MeasureStampTextWidthPt(candidate, typeface, fontSizePt, scale, dpiX) <= maxWidthPt)
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                current = words[i];
            }
        }
        lines.Add(current);
        return lines;
    }

    private static PlacedTextRun PlaceLeft(
        string text,
        double colLeft,
        double colRight,
        double yBasePt,
        double sizePt,
        double padLeft,
        double padRight,
        Typeface typeface,
        double scale,
        double dpiX)
    {
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, typeface, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        if ((tLenPt + sz * OverhangRatio) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + sz * OverhangRatio)));
        }

        return new PlacedTextRun(text, colLeft + padLeft, yBasePt, sz, Rotated: false);
    }

    private static PlacedTextRun PlaceRight(
        string text,
        double colLeft,
        double colRight,
        double yBasePt,
        double sizePt,
        double padLeft,
        double padRight,
        Typeface typeface,
        double scale,
        double dpiX)
    {
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, typeface, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double overhang = sz * OverhangRatio;
        if ((tLenPt + overhang) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + overhang)));
            ft = CreateText(text, typeface, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
            overhang = sz * OverhangRatio;
        }

        double xPt = colRight - padRight - tLenPt - (overhang * 0.75);
        return new PlacedTextRun(text, xPt, yBasePt, sz, Rotated: false);
    }

    /// <summary>
    /// Отрисовывает одну векторную страницу бланка спецификации в <see cref="DrawingContext"/>
    /// (используется как в экранном контроле <c>VectorSheetCanvas</c>, так и при прямой векторной печати).
    /// </summary>
    public void RenderPage(
        DrawingContext dc,
        Typeface typeface,
        SheetPreviewViewModel? vm,
        IReadOnlyList<SpecificationRowViewModel> sheetRows,
        int sheetNumber,
        int totalSheets,
        double zoom,
        double dpiX,
        double dpiY,
        bool snapToPixels = true,
        bool showSelectionHighlight = false)
    {
        double scale = PtToDipBase * zoom;
        double sheetW = snapToPixels ? Math.Round(PageWidthPt * scale) : PageWidthPt * scale;
        double sheetH = snapToPixels ? Math.Round(PageHeightPt * scale) : PageHeightPt * scale;

        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, sheetW, sheetH));

        if (showSelectionHighlight && vm != null && !string.IsNullOrEmpty(vm.HighlightedRowId))
        {
            DrawSelectionHighlightBand(dc, vm.HighlightedRowId, sheetRows, sheetNumber, scale);
        }

        double thinDip;
        double thickDip;
        double ulDip;
        double thinPx = 1.0;
        double thickPx = 2.0;
        double ulPx = 1.0;

        if (snapToPixels)
        {
            thinPx = Math.Max(1.0, Math.Round(0.55 * scale * dpiX));
            thickPx = Math.Max(2.0, Math.Round(1.45 * scale * dpiX));
            ulPx = Math.Max(1.0, Math.Round(0.85 * scale * dpiX));
            thinDip = thinPx / dpiX;
            thickDip = thickPx / dpiX;
            ulDip = ulPx / dpiX;
        }
        else
        {
            thinDip = 0.55 * scale;
            thickDip = 1.45 * scale;
            ulDip = 0.85 * scale;
        }

        Pen thinPen = new(Brushes.Black, thinDip) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thinPen.Freeze();
        Pen thickPen = new(Brushes.Black, thickDip) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thickPen.Freeze();
        Pen ulPen = new(Brushes.Black, ulDip);
        ulPen.Freeze();

        var tmpl = sheetNumber == 1 ? Page1 : Page2;
        BuildSheetGeometry(vm, sheetNumber, out var thinLines, out var thickLines, out _, out _, out _, out _);

        // 1. Векторная сетка и рамки бланка
        DrawVectorLines(dc, thinLines, thinPen, thinPx, scale, dpiX, dpiY, snapToPixels);
        DrawVectorLines(dc, thickLines, thickPen, thickPx, scale, dpiX, dpiY, snapToPixels);

        if (vm is null)
        {
            for (int i = 0; i < tmpl.Labels.Count; i++)
            {
                var lb = tmpl.Labels[i];
                DrawVectorText(dc, typeface, lb.Text, lb.X, lb.Y, lb.Size, lb.Rotated, scale, dpiX);
            }
            return;
        }

        // 2. Расчёт позиций текста и подчёркиваний заголовков разделов
        var texts = new List<PlacedTextRun>(128);
        var underlines = new List<VecLine>(8);
        CollectDynamicContent(vm, sheetRows, sheetNumber, totalSheets, typeface, scale, dpiX, texts, underlines);

        for (int i = 0; i < underlines.Count; i++)
        {
            var ul = underlines[i];
            double yUl = snapToPixels ? SnapPixelCoord(ul.Y1 * scale, dpiY, ulPx) : ul.Y1 * scale;
            dc.DrawLine(ulPen, new Point(ul.X1 * scale, yUl), new Point(ul.X2 * scale, yUl));
        }

        for (int i = 0; i < texts.Count; i++)
        {
            var run = texts[i];
            DrawVectorText(dc, typeface, run.Text, run.XPt, run.YBasePt, run.SizePt, run.Rotated, scale, dpiX);
        }
    }

    private void DrawSelectionHighlightBand(
        DrawingContext dc,
        string highlightedRowId,
        IReadOnlyList<SpecificationRowViewModel> sheetRows,
        int sheetNumber,
        double scale)
    {
        int maxRows = sheetNumber == 1 ? SheetPreviewViewModel.FirstSheetCapacity : SheetPreviewViewModel.SubsequentSheetCapacity;
        int count = Math.Min(maxRows, sheetRows.Count);
        var fillBrush = new SolidColorBrush(Color.FromArgb(46, 14, 165, 233));
        fillBrush.Freeze();
        var markerBrush = new SolidColorBrush(Color.FromArgb(225, 2, 132, 199));
        markerBrush.Freeze();

        for (int idx = 0; idx < count; idx++)
        {
            if (!string.Equals(sheetRows[idx].Id, highlightedRowId, StringComparison.Ordinal))
            {
                continue;
            }

            double x = 56.1 * scale;
            double y = (RowY0 + idx * RowH) * scale;
            double w = (575.3 - 56.1) * scale;
            double h = RowH * scale;
            dc.DrawRectangle(fillBrush, null, new Rect(x, y, w, h));
            dc.DrawRectangle(markerBrush, null, new Rect(x, y, 2.8 * scale, h));
            break;
        }
    }

    private static double SnapPixelCoord(double dip, double dpi, double pxWidth)
    {
        bool odd = ((int)Math.Round(pxWidth) % 2) != 0;
        return odd ? (Math.Floor(dip * dpi) + 0.5) / dpi : Math.Round(dip * dpi) / dpi;
    }

    private static void DrawVectorLines(
        DrawingContext dc,
        List<VecLine> lines,
        Pen pen,
        double pxWidth,
        double scale,
        double dpiX,
        double dpiY,
        bool snapToPixels)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var ln = lines[i];
            double x1 = ln.X1 * scale;
            double y1 = ln.Y1 * scale;
            double x2 = ln.X2 * scale;
            double y2 = ln.Y2 * scale;

            if (snapToPixels)
            {
                bool isHoriz = Math.Abs(ln.Y1 - ln.Y2) <= 0.15;
                bool isVert = Math.Abs(ln.X1 - ln.X2) <= 0.15;
                if (isHoriz)
                {
                    double sy = SnapPixelCoord((y1 + y2) * 0.5, dpiY, pxWidth);
                    dc.DrawLine(pen, new Point(Math.Round(x1 * dpiX) / dpiX, sy), new Point(Math.Round(x2 * dpiX) / dpiX, sy));
                    continue;
                }
                if (isVert)
                {
                    double sx = SnapPixelCoord((x1 + x2) * 0.5, dpiX, pxWidth);
                    dc.DrawLine(pen, new Point(sx, Math.Round(y1 * dpiY) / dpiY), new Point(sx, Math.Round(y2 * dpiY) / dpiY));
                    continue;
                }
            }

            dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        }
    }

    private static void DrawVectorText(
        DrawingContext dc,
        Typeface typeface,
        string text,
        double xPt,
        double yBasePt,
        double sizePt,
        bool rotated,
        double scale,
        double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;

        FormattedText ft = CreateText(text, typeface, sizePt, scale, dpiX);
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
}
