using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Services;

/// <summary>
/// Нативный векторный экспорт документа спецификации (Форма 2 / Форма 2а) в чистый PDF-1.4:
/// без промежуточного растрирования JPEG — все рамки, линии и шрифт GOST-TypeA.ttf экспортируются как вектор.
/// </summary>
public static class NativePdfExporter
{
    public static void Export(SpecificationDocument document, string outputPdfPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(outputPdfPath))
        {
            throw new ArgumentException("Путь к PDF-файлу не может быть пустым.", nameof(outputPdfPath));
        }

        var sheetVm = new SheetPreviewViewModel();
        sheetVm.LoadFromStamp(document.Stamp);

        var template = GostVectorSheetTemplate.LoadDefault();
        var typeface = GostVectorSheetTemplate.ResolveGostTypeface();
        byte[] ttfBytes = GostVectorSheetTemplate.LoadGostTrueTypeBytes(typeface);
        var fontMetrics = PdfVectorDocumentWriter.TrueTypeFontMetrics.Parse(ttfBytes);

        // Формируем постраничные срезы строк: если PaginationEngine уже разбил документ по листам — сохраняем точные разрывы
        var pageRowSlices = new List<IReadOnlyList<SpecificationRowViewModel>>();
        if (document.Pages.Count > 0)
        {
            foreach (var docPage in document.Pages)
            {
                pageRowSlices.Add(docPage.Rows.Select(SpecificationRowViewModel.FromCoreRow).ToList());
            }
        }
        else
        {
            var rowVms = document.GetAllFlatRows().Select(SpecificationRowViewModel.FromCoreRow).ToList();
            sheetVm.UpdateFromSpecification(rowVms);
            for (int p = 1; p <= Math.Max(1, sheetVm.TotalPages); p++)
            {
                sheetVm.CurrentPage = p;
                pageRowSlices.Add(sheetVm.SheetRows.ToList());
            }
        }

        int totalPages = Math.Max(1, pageRowSlices.Count);
        var pdfPages = new List<PdfVectorDocumentWriter.VectorPdfPage>(totalPages);

        for (int idx = 0; idx < totalPages; idx++)
        {
            int page = idx + 1;
            var pageTemplate = page == 1 ? template.Page1 : template.Page2;

            var texts = new List<GostVectorSheetTemplate.PlacedTextRun>(128);
            var underlines = new List<GostVectorSheetTemplate.VecLine>(8);
            template.CollectDynamicContent(
                sheetVm,
                pageRowSlices[idx],
                page,
                totalPages,
                typeface,
                scale: 1.0,
                dpiX: 1.0,
                texts,
                underlines);

            var pdfTexts = new List<PdfVectorDocumentWriter.VectorPdfText>(texts.Count);
            var fallbackOutlines = new List<PdfVectorDocumentWriter.VectorPdfPathSegment>();

            for (int i = 0; i < texts.Count; i++)
            {
                var run = texts[i];
                if (fontMetrics.SupportsAllChars(run.Text))
                {
                    pdfTexts.Add(new PdfVectorDocumentWriter.VectorPdfText(
                        run.Text,
                        run.XPt,
                        run.YBasePt,
                        run.SizePt,
                        GostVectorSheetTemplate.ItalicAngleDeg,
                        run.Rotated));
                }
                else
                {
                    // Редкие Unicode-символы вне таблицы GOST-TypeA переводим в векторные кривые Безье
                    AppendFallbackGlyphOutlines(run, typeface, fallbackOutlines);
                }
            }

            pdfPages.Add(new PdfVectorDocumentWriter.VectorPdfPage
            {
                WidthPt = template.PageWidthPt,
                HeightPt = template.PageHeightPt,
                ThinLines = ConvertLines(pageTemplate.ThinLines),
                ThickLines = ConvertLines(pageTemplate.ThickLines),
                ExtraLines = ConvertLines(underlines),
                Texts = pdfTexts,
                FallbackGlyphOutlines = fallbackOutlines
            });
        }

        PdfVectorDocumentWriter.WriteVectorPages(outputPdfPath, ttfBytes, pdfPages);
    }

    private static List<PdfVectorDocumentWriter.VectorPdfLine> ConvertLines(List<GostVectorSheetTemplate.VecLine> source)
    {
        var list = new List<PdfVectorDocumentWriter.VectorPdfLine>(source.Count);
        for (int i = 0; i < source.Count; i++)
        {
            var ln = source[i];
            list.Add(new PdfVectorDocumentWriter.VectorPdfLine(ln.X1, ln.Y1, ln.X2, ln.Y2));
        }
        return list;
    }

    private static void AppendFallbackGlyphOutlines(
        GostVectorSheetTemplate.PlacedTextRun run,
        Typeface typeface,
        List<PdfVectorDocumentWriter.VectorPdfPathSegment> target)
    {
        var ft = GostVectorSheetTemplate.CreateText(run.Text, typeface, run.SizePt, scale: 1.0, dpiX: 1.0);
        Geometry rawGeo = ft.BuildGeometry(new Point(0, -ft.Baseline));

        var transform = new TransformGroup();
        transform.Children.Add(new SkewTransform(GostVectorSheetTemplate.ItalicAngleDeg, 0.0, 0, 0));
        if (run.Rotated)
        {
            transform.Children.Add(new RotateTransform(-90.0, 0, 0));
        }
        transform.Children.Add(new TranslateTransform(run.XPt, run.YBasePt));

        PathGeometry pathGeo = rawGeo.GetOutlinedPathGeometry();
        pathGeo.Transform = transform;
        PathGeometry flat = pathGeo.GetFlattenedPathGeometry(0.05, ToleranceType.Absolute);

        foreach (PathFigure fig in flat.Figures)
        {
            target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                PdfVectorDocumentWriter.VectorPdfSegmentKind.MoveTo,
                fig.StartPoint.X,
                fig.StartPoint.Y));

            foreach (PathSegment seg in fig.Segments)
            {
                switch (seg)
                {
                    case LineSegment line:
                        target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                            PdfVectorDocumentWriter.VectorPdfSegmentKind.LineTo,
                            line.Point.X,
                            line.Point.Y));
                        break;
                    case PolyLineSegment poly:
                        foreach (Point p in poly.Points)
                        {
                            target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                                PdfVectorDocumentWriter.VectorPdfSegmentKind.LineTo,
                                p.X,
                                p.Y));
                        }
                        break;
                    case BezierSegment bez:
                        target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                            PdfVectorDocumentWriter.VectorPdfSegmentKind.CurveTo,
                            bez.Point1.X, bez.Point1.Y,
                            bez.Point2.X, bez.Point2.Y,
                            bez.Point3.X, bez.Point3.Y));
                        break;
                    case PolyBezierSegment polyBez:
                        for (int k = 0; k + 2 < polyBez.Points.Count; k += 3)
                        {
                            target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                                PdfVectorDocumentWriter.VectorPdfSegmentKind.CurveTo,
                                polyBez.Points[k].X, polyBez.Points[k].Y,
                                polyBez.Points[k + 1].X, polyBez.Points[k + 1].Y,
                                polyBez.Points[k + 2].X, polyBez.Points[k + 2].Y));
                        }
                        break;
                }
            }

            if (fig.IsClosed)
            {
                target.Add(new PdfVectorDocumentWriter.VectorPdfPathSegment(
                    PdfVectorDocumentWriter.VectorPdfSegmentKind.ClosePath, 0, 0));
            }
        }
    }
}
