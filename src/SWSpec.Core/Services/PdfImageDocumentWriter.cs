using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SWSpec.Core.Services;

/// <summary>
/// Автономный генератор PDF-1.4 документа из JPEG-изображений страниц формата А4 (без внешних библиотек и Python).
/// </summary>
public static class PdfImageDocumentWriter
{
    public const double A4WidthPt = 595.22;
    public const double A4HeightPt = 842.0;

    public static void WriteA4JpegPages(
        string outputPath,
        IReadOnlyList<(byte[] JpegBytes, int PixelWidth, int PixelHeight)> pages)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Путь к PDF-файлу не может быть пустым.", nameof(outputPath));
        }

        if (pages == null || pages.Count == 0)
        {
            throw new ArgumentException("Список страниц для экспорта в PDF пуст.", nameof(pages));
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        WriteAscii(fs, "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // Object layout:
        // 1: Catalog
        // 2: Pages
        // For page i (0..N-1):
        //   3 + 3*i + 0 : Page object
        //   3 + 3*i + 1 : Image XObject (/Im0)
        //   3 + 3*i + 2 : Content stream
        var offsets = new List<long> { 0 }; // index 0 unused

        int totalObjects = 2 + pages.Count * 3;
        while (offsets.Count <= totalObjects)
        {
            offsets.Add(0);
        }

        void BeginObj(int id)
        {
            offsets[id] = fs.Position;
            WriteAscii(fs, $"{id} 0 obj\n");
        }

        void EndObj() => WriteAscii(fs, "endobj\n");

        BeginObj(1);
        WriteAscii(fs, "<< /Type /Catalog /Pages 2 0 R >>\n");
        EndObj();

        var kids = new StringBuilder();
        for (int i = 0; i < pages.Count; i++)
        {
            if (i > 0) kids.Append(' ');
            kids.Append($"{3 + i * 3} 0 R");
        }

        BeginObj(2);
        WriteAscii(fs, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\n");
        EndObj();

        string wStr = A4WidthPt.ToString("0.##", CultureInfo.InvariantCulture);
        string hStr = A4HeightPt.ToString("0.##", CultureInfo.InvariantCulture);

        for (int i = 0; i < pages.Count; i++)
        {
            int pageId = 3 + i * 3;
            int imgId = pageId + 1;
            int contentId = pageId + 2;
            var (jpegBytes, pxW, pxH) = pages[i];

            BeginObj(pageId);
            WriteAscii(
                fs,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {wStr} {hStr}] " +
                $"/Resources << /XObject << /Im0 {imgId} 0 R >> >> /Contents {contentId} 0 R >>\n");
            EndObj();

            BeginObj(imgId);
            WriteAscii(
                fs,
                $"<< /Type /XObject /Subtype /Image /Width {pxW} /Height {pxH} " +
                $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpegBytes.Length} >>\nstream\n");
            fs.Write(jpegBytes, 0, jpegBytes.Length);
            WriteAscii(fs, "\nendstream\n");
            EndObj();

            string drawCmd = $"q {wStr} 0 0 {hStr} 0 0 cm /Im0 Do Q\n";
            byte[] drawBytes = Encoding.ASCII.GetBytes(drawCmd);

            BeginObj(contentId);
            WriteAscii(fs, $"<< /Length {drawBytes.Length} >>\nstream\n");
            fs.Write(drawBytes, 0, drawBytes.Length);
            WriteAscii(fs, "endstream\n");
            EndObj();
        }

        long xrefOffset = fs.Position;
        WriteAscii(fs, $"xref\n0 {totalObjects + 1}\n");
        WriteAscii(fs, "0000000000 65535 f \n");
        for (int id = 1; id <= totalObjects; id++)
        {
            WriteAscii(fs, $"{offsets[id]:D10} 00000 n \n");
        }

        WriteAscii(fs, $"trailer\n<< /Size {totalObjects + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
    }

    private static void WriteAscii(Stream stream, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
