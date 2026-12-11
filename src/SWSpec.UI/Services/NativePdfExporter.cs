using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Controls;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Services;

/// <summary>
/// Нативный экспортер спецификации в PDF без зависимости от Python/pymupdf.
/// Рендерит каждую страницу через 1:1 векторный движок <see cref="VectorSheetCanvas"/> (300 DPI)
/// и упаковывает в многостраничный PDF-1.4 формата А4.
/// </summary>
public static class NativePdfExporter
{
    private const double TargetDpi = 300.0;

    /// <summary>
    /// Рендерит все листы спецификации (<see cref="VectorSheetCanvas"/>) с разрешением 300 DPI
    /// и записывает многостраничный PDF-файл формата А4 по указанному пути.
    /// </summary>
    public static void Export(SpecificationDocument document, string outputPdfPath)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (string.IsNullOrWhiteSpace(outputPdfPath))
        {
            throw new ArgumentException("Путь к выходному PDF-файлу не задан.", nameof(outputPdfPath));
        }

        var previewVm = new SheetPreviewViewModel();
        previewVm.LoadFromStamp(document.Stamp);

        var flatRows = new List<SpecificationRowViewModel>();
        foreach (var row in document.GetAllFlatRows())
        {
            flatRows.Add(SpecificationRowViewModel.FromCoreRow(row));
        }
        previewVm.UpdateFromSpecification(flatRows);

        int totalPages = Math.Max(1, previewVm.TotalPages);
        var canvas = new VectorSheetCanvas
        {
            DataContext = previewVm,
            Zoom = 1.0
        };

        canvas.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Size dipSize = canvas.DesiredSize;
        if (dipSize.Width <= 0 || dipSize.Height <= 0)
        {
            dipSize = new Size(PdfImageDocumentWriter.A4WidthPt * (96.0 / 72.0), PdfImageDocumentWriter.A4HeightPt * (96.0 / 72.0));
        }
        canvas.Arrange(new Rect(0, 0, dipSize.Width, dipSize.Height));
        canvas.UpdateLayout();

        int pixelWidth = Math.Max(1, (int)Math.Round(dipSize.Width * (TargetDpi / 96.0)));
        int pixelHeight = Math.Max(1, (int)Math.Round(dipSize.Height * (TargetDpi / 96.0)));

        var renderedPages = new List<(byte[] JpegBytes, int PixelWidth, int PixelHeight)>(totalPages);
        for (int page = 1; page <= totalPages; page++)
        {
            previewVm.CurrentPage = page;
            canvas.InvalidateVisual();
            canvas.UpdateLayout();

            var rtb = new RenderTargetBitmap(pixelWidth, pixelHeight, TargetDpi, TargetDpi, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, dipSize.Width, dipSize.Height));
            }
            rtb.Render(dv);
            rtb.Render(canvas);

            var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            renderedPages.Add((ms.ToArray(), pixelWidth, pixelHeight));
        }

        PdfImageDocumentWriter.WriteA4JpegPages(outputPdfPath, renderedPages);
    }
}
