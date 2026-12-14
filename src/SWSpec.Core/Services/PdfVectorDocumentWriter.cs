using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SWSpec.Core.Services;

/// <summary>
/// Автономный векторный генератор PDF-1.4 документов (без растрирования и внешних библиотек):
/// векторные линии/рамки, кубические кривые Безье и встроенный сжатый TrueType-шрифт (CIDFontType2 + ToUnicode CMap).
/// </summary>
public static class PdfVectorDocumentWriter
{
    public const double A4WidthPt = 595.22;
    public const double A4HeightPt = 842.0;

    /// <summary>Векторный отрезок на странице PDF (в пунктах 1/72 дюйма, координаты сверху вниз от левого верхнего угла).</summary>
    public readonly record struct VectorPdfLine(double X1, double Y1, double X2, double Y2);

    /// <summary>Векторная текстовая строка (рендерится через встроенный TrueType CIDFontType2 с поддержкой наклона и поворота -90°).</summary>
    public readonly record struct VectorPdfText(
        string Text,
        double XPt,
        double YBaselinePt,
        double FontSizePt,
        double SkewAngleDeg,
        bool RotatedMinus90);

    /// <summary>Сегмент запасного векторного контура для редких символов вне таблицы глифов основного шрифта.</summary>
    public readonly record struct VectorPdfPathSegment(
        VectorPdfSegmentKind Kind,
        double X1,
        double Y1,
        double X2 = 0,
        double Y2 = 0,
        double X3 = 0,
        double Y3 = 0);

    /// <summary>Тип команды в векторном контуре PDF.</summary>
    public enum VectorPdfSegmentKind : byte
    {
        MoveTo,
        LineTo,
        CurveTo,
        ClosePath
    }

    /// <summary>Данные одной векторной страницы PDF.</summary>
    public sealed class VectorPdfPage
    {
        public double WidthPt { get; init; } = A4WidthPt;
        public double HeightPt { get; init; } = A4HeightPt;
        public double ThinWidthPt { get; init; } = 0.55;
        public double ThickWidthPt { get; init; } = 1.45;
        public double ExtraLineWidthPt { get; init; } = 0.85;
        public IReadOnlyList<VectorPdfLine> ThinLines { get; init; } = Array.Empty<VectorPdfLine>();
        public IReadOnlyList<VectorPdfLine> ThickLines { get; init; } = Array.Empty<VectorPdfLine>();
        public IReadOnlyList<VectorPdfLine> ExtraLines { get; init; } = Array.Empty<VectorPdfLine>();
        public IReadOnlyList<VectorPdfText> Texts { get; init; } = Array.Empty<VectorPdfText>();
        public IReadOnlyList<VectorPdfPathSegment> FallbackGlyphOutlines { get; init; } = Array.Empty<VectorPdfPathSegment>();
    }

    /// <summary>Разобранные метрики TrueType-шрифта и таблица <c>cmap</c>/<c>hmtx</c>.</summary>
    public sealed class TrueTypeFontMetrics
    {
        private readonly Dictionary<int, ushort> _codePointToGid;
        private readonly int[] _glyphWidthsPdf1000;

        public string PostScriptName { get; }
        public int AscentPdf { get; }
        public int DescentPdf { get; }
        public int CapHeightPdf { get; }
        public int[] FontBBoxPdf { get; }
        public int GlyphCount => _glyphWidthsPdf1000.Length;

        private TrueTypeFontMetrics(
            string postScriptName,
            int ascentPdf,
            int descentPdf,
            int capHeightPdf,
            int[] fontBBoxPdf,
            int[] glyphWidthsPdf1000,
            Dictionary<int, ushort> codePointToGid)
        {
            PostScriptName = postScriptName;
            AscentPdf = ascentPdf;
            DescentPdf = descentPdf;
            CapHeightPdf = capHeightPdf;
            FontBBoxPdf = fontBBoxPdf;
            _glyphWidthsPdf1000 = glyphWidthsPdf1000;
            _codePointToGid = codePointToGid;
        }

        /// <summary>Проверяет наличие глифа для указанного Unicode-символа.</summary>
        public bool ContainsChar(char ch) => _codePointToGid.TryGetValue(ch, out var gid) && gid != 0;

        /// <summary>Проверяет, все ли символы строки присутствуют в встроенном шрифте.</summary>
        public bool SupportsAllChars(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return true;
            }

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (char.IsSurrogate(ch))
                {
                    return false;
                }

                if (!_codePointToGid.TryGetValue(ch, out var gid) || (gid == 0 && !char.IsWhiteSpace(ch)))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Возвращает идентификатор глифа для BMP-символа.</summary>
        public ushort GetGlyphId(char ch) => _codePointToGid.TryGetValue(ch, out var gid) ? gid : (ushort)0;

        /// <summary>Возвращает ширину глифа в 1/1000 единицах em-квадрата PDF.</summary>
        public int GetPdfWidth(int gid) => (uint)gid < (uint)_glyphWidthsPdf1000.Length ? _glyphWidthsPdf1000[gid] : 500;

        /// <summary>Вычисляет ширину строки в пунктах при указанном кегле.</summary>
        public double MeasureTextWidthPt(string text, double fontSizePt)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0.0;
            }

            long totalUnits = 0;
            for (int i = 0; i < text.Length; i++)
            {
                ushort gid = GetGlyphId(text[i]);
                totalUnits += GetPdfWidth(gid);
            }

            return totalUnits * (fontSizePt / 1000.0);
        }

        /// <summary>Разбирает бинарный SFNT/TrueType поток шрифта (таблицы head, hhea, maxp, hmtx, OS/2, cmap).</summary>
        public static TrueTypeFontMetrics Parse(byte[] ttfBytes, string postScriptName = "GOSTTypeA")
        {
            if (ttfBytes == null || ttfBytes.Length < 12)
            {
                throw new ArgumentException("Некорректные данные TrueType-шрифта.", nameof(ttfBytes));
            }

            int numTables = ReadUInt16BE(ttfBytes, 4);
            var tables = new Dictionary<string, (int Offset, int Length)>(numTables, StringComparer.Ordinal);
            for (int i = 0; i < numTables; i++)
            {
                int recOff = 12 + i * 16;
                if (recOff + 16 > ttfBytes.Length)
                {
                    break;
                }

                string tag = Encoding.ASCII.GetString(ttfBytes, recOff, 4);
                int offset = (int)ReadUInt32BE(ttfBytes, recOff + 8);
                int length = (int)ReadUInt32BE(ttfBytes, recOff + 12);
                if (offset >= 0 && length >= 0 && offset + length <= ttfBytes.Length)
                {
                    tables[tag] = (offset, length);
                }
            }

            if (!tables.TryGetValue("head", out var head) ||
                !tables.TryGetValue("hhea", out var hhea) ||
                !tables.TryGetValue("maxp", out var maxp) ||
                !tables.TryGetValue("hmtx", out var hmtx) ||
                !tables.TryGetValue("cmap", out var cmap))
            {
                throw new InvalidDataException("TrueType-шрифт не содержит обязательных таблиц SFNT (head/hhea/maxp/hmtx/cmap).");
            }

            int unitsPerEm = ReadUInt16BE(ttfBytes, head.Offset + 18);
            if (unitsPerEm <= 0)
            {
                unitsPerEm = 1000;
            }

            int Scale(int v) => (int)Math.Round(v * 1000.0 / unitsPerEm);

            int xMin = Scale(ReadInt16BE(ttfBytes, head.Offset + 36));
            int yMin = Scale(ReadInt16BE(ttfBytes, head.Offset + 38));
            int xMax = Scale(ReadInt16BE(ttfBytes, head.Offset + 40));
            int yMax = Scale(ReadInt16BE(ttfBytes, head.Offset + 42));

            int ascent = Scale(ReadInt16BE(ttfBytes, hhea.Offset + 4));
            int descent = Scale(ReadInt16BE(ttfBytes, hhea.Offset + 6));
            int numHMetrics = ReadUInt16BE(ttfBytes, hhea.Offset + 34);
            int numGlyphs = Math.Max(1, (int)ReadUInt16BE(ttfBytes, maxp.Offset + 4));

            int capHeight = (int)Math.Round(ascent * 0.66);
            if (tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90)
            {
                int os2Ver = ReadUInt16BE(ttfBytes, os2.Offset);
                if (os2Ver >= 2)
                {
                    int rawCap = ReadInt16BE(ttfBytes, os2.Offset + 88);
                    if (rawCap > 0)
                    {
                        capHeight = Scale(rawCap);
                    }
                }
            }

            var widths = new int[numGlyphs];
            int lastAdv = 500;
            for (int gid = 0; gid < numGlyphs; gid++)
            {
                if (gid < numHMetrics && hmtx.Offset + gid * 4 + 2 <= ttfBytes.Length)
                {
                    lastAdv = Scale(ReadUInt16BE(ttfBytes, hmtx.Offset + gid * 4));
                }

                widths[gid] = lastAdv;
            }

            var codePointToGid = ParseCmap(ttfBytes, cmap.Offset, cmap.Length);

            return new TrueTypeFontMetrics(
                postScriptName,
                ascent,
                descent,
                capHeight,
                new[] { xMin, yMin, xMax, yMax },
                widths,
                codePointToGid);
        }

        private static Dictionary<int, ushort> ParseCmap(byte[] data, int cmapOffset, int cmapLength)
        {
            var map = new Dictionary<int, ushort>();
            int subtableCount = ReadUInt16BE(data, cmapOffset + 2);

            int format12Offset = -1;
            int format4Offset = -1;

            for (int i = 0; i < subtableCount; i++)
            {
                int rec = cmapOffset + 4 + i * 8;
                if (rec + 8 > cmapOffset + cmapLength)
                {
                    break;
                }

                int platformId = ReadUInt16BE(data, rec);
                int encodingId = ReadUInt16BE(data, rec + 2);
                int subRel = (int)ReadUInt32BE(data, rec + 4);
                int subAbs = cmapOffset + subRel;
                if (subAbs + 2 > data.Length)
                {
                    continue;
                }

                int format = ReadUInt16BE(data, subAbs);
                if (format == 12 && (platformId == 3 || platformId == 0) && format12Offset < 0)
                {
                    format12Offset = subAbs;
                }
                else if (format == 4 && ((platformId == 3 && encodingId == 1) || platformId == 0))
                {
                    if (format4Offset < 0 || platformId == 3)
                    {
                        format4Offset = subAbs;
                    }
                }
            }

            if (format12Offset >= 0)
            {
                uint numGroups = ReadUInt32BE(data, format12Offset + 12);
                for (uint g = 0; g < numGroups; g++)
                {
                    int entry = format12Offset + 16 + (int)(g * 12);
                    if (entry + 12 > data.Length)
                    {
                        break;
                    }

                    uint startCode = ReadUInt32BE(data, entry);
                    uint endCode = ReadUInt32BE(data, entry + 4);
                    uint startGlyph = ReadUInt32BE(data, entry + 8);
                    for (uint cp = startCode; cp <= endCode && cp <= 0x10FFFF; cp++)
                    {
                        map[(int)cp] = (ushort)(startGlyph + (cp - startCode));
                    }
                }

                if (map.Count > 0)
                {
                    return map;
                }
            }

            if (format4Offset >= 0)
            {
                int segCount = ReadUInt16BE(data, format4Offset + 6) / 2;
                int endCodeBase = format4Offset + 14;
                int startCodeBase = endCodeBase + segCount * 2 + 2;
                int idDeltaBase = startCodeBase + segCount * 2;
                int idRangeOffsetBase = idDeltaBase + segCount * 2;

                for (int s = 0; s < segCount; s++)
                {
                    int endCode = ReadUInt16BE(data, endCodeBase + s * 2);
                    int startCode = ReadUInt16BE(data, startCodeBase + s * 2);
                    short idDelta = ReadInt16BE(data, idDeltaBase + s * 2);
                    int idRangeOffsetPos = idRangeOffsetBase + s * 2;
                    int idRangeOffset = ReadUInt16BE(data, idRangeOffsetPos);

                    if (startCode == 0xFFFF && endCode == 0xFFFF)
                    {
                        continue;
                    }

                    for (int cp = startCode; cp <= endCode; cp++)
                    {
                        int gid;
                        if (idRangeOffset == 0)
                        {
                            gid = (cp + idDelta) & 0xFFFF;
                        }
                        else
                        {
                            int glyphIndexAddr = idRangeOffsetPos + idRangeOffset + 2 * (cp - startCode);
                            if (glyphIndexAddr + 2 > data.Length)
                            {
                                continue;
                            }

                            gid = ReadUInt16BE(data, glyphIndexAddr);
                            if (gid != 0)
                            {
                                gid = (gid + idDelta) & 0xFFFF;
                            }
                        }

                        if (gid != 0)
                        {
                            map[cp] = (ushort)gid;
                        }
                    }
                }
            }

            return map;
        }
    }

    /// <summary>
    /// Записывает многостраничный векторный PDF-1.4 документ со сжатием FlateDecode и встроенным TrueType-шрифтом.
    /// </summary>
    public static void WriteVectorPages(
        string outputPath,
        byte[]? trueTypeFontBytes,
        IReadOnlyList<VectorPdfPage> pages)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Путь к PDF-файлу не может быть пустым.", nameof(outputPath));
        }

        if (pages == null || pages.Count == 0)
        {
            throw new ArgumentException("Список страниц для экспорта в PDF пуст.", nameof(pages));
        }

        bool hasTexts = pages.Any(p => p.Texts.Count > 0);
        if (hasTexts && (trueTypeFontBytes == null || trueTypeFontBytes.Length == 0))
        {
            throw new ArgumentException("Для вывода векторного текста требуется TrueType-шрифт.", nameof(trueTypeFontBytes));
        }

        TrueTypeFontMetrics? font = trueTypeFontBytes != null && trueTypeFontBytes.Length > 0
            ? TrueTypeFontMetrics.Parse(trueTypeFontBytes)
            : null;

        var usedGidToUnicode = new SortedDictionary<ushort, char>();
        if (font != null)
        {
            foreach (var page in pages)
            {
                foreach (var run in page.Texts)
                {
                    for (int i = 0; i < run.Text.Length; i++)
                    {
                        char ch = run.Text[i];
                        ushort gid = font.GetGlyphId(ch);
                        if (!usedGidToUnicode.ContainsKey(gid))
                        {
                            usedGidToUnicode[gid] = ch;
                        }
                    }
                }
            }
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        WriteAscii(fs, "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // Распределение номеров PDF-объектов:
        // 1: Catalog
        // 2: Pages
        // Если есть встроенный шрифт:
        //   3: Type0 /F1
        //   4: CIDFontType2
        //   5: FontDescriptor
        //   6: FontFile2 (FlateDecode)
        //   7: ToUnicode CMap (FlateDecode)
        // Далее для каждой страницы i: PageObj, ContentStreamObj
        int fontObjCount = font != null ? 5 : 0;
        int firstPageObjId = 3 + fontObjCount;
        int totalObjects = 2 + fontObjCount + pages.Count * 2;

        var offsets = new long[totalObjects + 1];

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
            kids.Append($"{firstPageObjId + i * 2} 0 R");
        }

        BeginObj(2);
        WriteAscii(fs, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\n");
        EndObj();

        if (font != null && trueTypeFontBytes != null)
        {
            // obj 3: Type0 composite font
            BeginObj(3);
            WriteAscii(
                fs,
                $"<< /Type /Font /Subtype /Type0 /BaseFont /{font.PostScriptName} " +
                "/Encoding /Identity-H /DescendantFonts [4 0 R] /ToUnicode 7 0 R >>\n");
            EndObj();

            // obj 4: CIDFontType2 с таблицей ширин глифов /W
            var wArray = new StringBuilder();
            wArray.Append("[0 [");
            for (int g = 0; g < font.GlyphCount; g++)
            {
                if (g > 0) wArray.Append(' ');
                wArray.Append(font.GetPdfWidth(g).ToString(CultureInfo.InvariantCulture));
            }
            wArray.Append("]]");

            BeginObj(4);
            WriteAscii(
                fs,
                $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{font.PostScriptName} " +
                "/CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> " +
                $"/FontDescriptor 5 0 R /DW 500 /W {wArray} /CIDToGIDMap /Identity >>\n");
            EndObj();

            // obj 5: FontDescriptor
            BeginObj(5);
            WriteAscii(
                fs,
                $"<< /Type /FontDescriptor /FontName /{font.PostScriptName} /Flags 4 " +
                $"/FontBBox [{font.FontBBoxPdf[0]} {font.FontBBoxPdf[1]} {font.FontBBoxPdf[2]} {font.FontBBoxPdf[3]}] " +
                $"/ItalicAngle 0 /Ascent {font.AscentPdf} /Descent {font.DescentPdf} /CapHeight {font.CapHeightPdf} " +
                "/StemV 80 /FontFile2 6 0 R >>\n");
            EndObj();

            // obj 6: Сжатый исходный TTF (/FontFile2)
            byte[] compressedFont = CompressZlib(trueTypeFontBytes);
            BeginObj(6);
            WriteAscii(
                fs,
                $"<< /Length {compressedFont.Length} /Length1 {trueTypeFontBytes.Length} /Filter /FlateDecode >>\nstream\n");
            fs.Write(compressedFont, 0, compressedFont.Length);
            WriteAscii(fs, "\nendstream\n");
            EndObj();

            // obj 7: ToUnicode CMap для копирования и поиска кириллицы/латиницы
            byte[] cmapRaw = Encoding.ASCII.GetBytes(BuildToUnicodeCMap(usedGidToUnicode));
            byte[] compressedCMap = CompressZlib(cmapRaw);
            BeginObj(7);
            WriteAscii(fs, $"<< /Length {compressedCMap.Length} /Filter /FlateDecode >>\nstream\n");
            fs.Write(compressedCMap, 0, compressedCMap.Length);
            WriteAscii(fs, "\nendstream\n");
            EndObj();
        }

        string fontResource = font != null ? "/Font << /F1 3 0 R >>" : string.Empty;

        for (int i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            int pageObjId = firstPageObjId + i * 2;
            int contentObjId = pageObjId + 1;

            string wStr = Fmt(page.WidthPt);
            string hStr = Fmt(page.HeightPt);

            BeginObj(pageObjId);
            WriteAscii(
                fs,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {wStr} {hStr}] " +
                $"/Resources << {fontResource} >> /Contents {contentObjId} 0 R >>\n");
            EndObj();

            byte[] contentRaw = Encoding.ASCII.GetBytes(BuildPageContentStream(page, font));
            byte[] contentCompressed = CompressZlib(contentRaw);

            BeginObj(contentObjId);
            WriteAscii(fs, $"<< /Length {contentCompressed.Length} /Filter /FlateDecode >>\nstream\n");
            fs.Write(contentCompressed, 0, contentCompressed.Length);
            WriteAscii(fs, "\nendstream\n");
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

    private static string BuildPageContentStream(VectorPdfPage page, TrueTypeFontMetrics? font)
    {
        var sb = new StringBuilder(16384);
        double h = page.HeightPt;

        // Белый фон листа и чёрный цвет линий/заливки
        sb.Append("q 1 1 1 rg 0 0 ").Append(Fmt(page.WidthPt)).Append(' ').Append(Fmt(h)).AppendLine(" re f Q");
        sb.AppendLine("0 0 0 RG 0 0 0 rg 0 j");

        AppendLines(sb, page.ThinLines, page.ThinWidthPt, h, squareCap: true);
        AppendLines(sb, page.ThickLines, page.ThickWidthPt, h, squareCap: true);
        AppendLines(sb, page.ExtraLines, page.ExtraLineWidthPt, h, squareCap: false);

        if (font != null && page.Texts.Count > 0)
        {
            sb.AppendLine("BT");
            for (int i = 0; i < page.Texts.Count; i++)
            {
                var run = page.Texts[i];
                if (string.IsNullOrEmpty(run.Text))
                {
                    continue;
                }

                double tan = Math.Tan(Math.Abs(run.SkewAngleDeg) * Math.PI / 180.0);
                double px = run.XPt;
                double py = h - run.YBaselinePt;

                string tm = run.RotatedMinus90
                    ? $"0 1 -1 {FmtPrecise(tan)} {Fmt(px)} {Fmt(py)} Tm"
                    : $"1 0 {FmtPrecise(tan)} 1 {Fmt(px)} {Fmt(py)} Tm";

                sb.Append("/F1 ").Append(Fmt(run.FontSizePt)).Append(" Tf ").Append(tm).Append(" <");
                for (int c = 0; c < run.Text.Length; c++)
                {
                    ushort gid = font.GetGlyphId(run.Text[c]);
                    sb.Append(gid.ToString("X4", CultureInfo.InvariantCulture));
                }
                sb.AppendLine("> Tj");
            }
            sb.AppendLine("ET");
        }

        if (page.FallbackGlyphOutlines.Count > 0)
        {
            foreach (var seg in page.FallbackGlyphOutlines)
            {
                switch (seg.Kind)
                {
                    case VectorPdfSegmentKind.MoveTo:
                        sb.Append(Fmt(seg.X1)).Append(' ').Append(Fmt(h - seg.Y1)).AppendLine(" m");
                        break;
                    case VectorPdfSegmentKind.LineTo:
                        sb.Append(Fmt(seg.X1)).Append(' ').Append(Fmt(h - seg.Y1)).AppendLine(" l");
                        break;
                    case VectorPdfSegmentKind.CurveTo:
                        sb.Append(Fmt(seg.X1)).Append(' ').Append(Fmt(h - seg.Y1)).Append(' ')
                          .Append(Fmt(seg.X2)).Append(' ').Append(Fmt(h - seg.Y2)).Append(' ')
                          .Append(Fmt(seg.X3)).Append(' ').Append(Fmt(h - seg.Y3)).AppendLine(" c");
                        break;
                    case VectorPdfSegmentKind.ClosePath:
                        sb.AppendLine("h");
                        break;
                }
            }
            sb.AppendLine("f*");
        }

        return sb.ToString();
    }

    private static void AppendLines(
        StringBuilder sb,
        IReadOnlyList<VectorPdfLine> lines,
        double strokeWidthPt,
        double pageHeightPt,
        bool squareCap)
    {
        if (lines.Count == 0)
        {
            return;
        }

        sb.Append(squareCap ? "2 J " : "0 J ")
          .Append(Fmt(strokeWidthPt)).AppendLine(" w");

        for (int i = 0; i < lines.Count; i++)
        {
            var ln = lines[i];
            sb.Append(Fmt(ln.X1)).Append(' ').Append(Fmt(pageHeightPt - ln.Y1)).Append(" m ")
              .Append(Fmt(ln.X2)).Append(' ').Append(Fmt(pageHeightPt - ln.Y2)).AppendLine(" l");
        }

        sb.AppendLine("S");
    }

    private static string BuildToUnicodeCMap(SortedDictionary<ushort, char> usedGidToUnicode)
    {
        var sb = new StringBuilder();
        sb.AppendLine("/CIDInit /ProcSet findresource begin");
        sb.AppendLine("12 dict begin");
        sb.AppendLine("begincmap");
        sb.AppendLine("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def");
        sb.AppendLine("/CMapName /Adobe-Identity-UCS def");
        sb.AppendLine("/CMapType 2 def");
        sb.AppendLine("1 begincodespacerange");
        sb.AppendLine("<0000> <FFFF>");
        sb.AppendLine("endcodespacerange");

        var entries = usedGidToUnicode.ToList();
        const int chunkSize = 100;
        for (int offset = 0; offset < entries.Count; offset += chunkSize)
        {
            int count = Math.Min(chunkSize, entries.Count - offset);
            sb.Append(count.ToString(CultureInfo.InvariantCulture)).AppendLine(" beginbfchar");
            for (int i = 0; i < count; i++)
            {
                var kv = entries[offset + i];
                sb.Append('<').Append(kv.Key.ToString("X4", CultureInfo.InvariantCulture))
                  .Append("> <").Append(((int)kv.Value).ToString("X4", CultureInfo.InvariantCulture))
                  .AppendLine(">");
            }
            sb.AppendLine("endbfchar");
        }

        sb.AppendLine("endcmap");
        sb.AppendLine("CMapName currentdict /CMap defineresource pop");
        sb.AppendLine("end");
        sb.AppendLine("end");
        return sb.ToString();
    }

    private static byte[] CompressZlib(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }
        return ms.ToArray();
    }

    private static ushort ReadUInt16BE(byte[] data, int offset) =>
        (ushort)((data[offset] << 8) | data[offset + 1]);

    private static short ReadInt16BE(byte[] data, int offset) =>
        (short)((data[offset] << 8) | data[offset + 1]);

    private static uint ReadUInt32BE(byte[] data, int offset) =>
        ((uint)data[offset] << 24) |
        ((uint)data[offset + 1] << 16) |
        ((uint)data[offset + 2] << 8) |
        data[offset + 3];

    private static string Fmt(double val) => val.ToString("0.###", CultureInfo.InvariantCulture);

    private static string FmtPrecise(double val) => val.ToString("0.#####", CultureInfo.InvariantCulture);

    private static void WriteAscii(Stream stream, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
