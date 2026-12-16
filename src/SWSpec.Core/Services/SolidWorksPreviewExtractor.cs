using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SWSpec.Core.Services;

/// <summary>
/// Извлекает встроенное изображение предпросмотра (thumbnail) из файлов SolidWorks
/// (<c>.SLDPRT</c>, <c>.SLDASM</c>, <c>.SLDDRW</c>) через потоки <c>PreviewPNG</c> / <c>Preview</c>
/// OLE2 Structured Storage без запуска SolidWorks.
/// </summary>
public static class SolidWorksPreviewExtractor
{
    private const uint StgmRead = 0x00000000;
    private const uint StgmReadWrite = 0x00000002;
    private const uint StgmShareExclusive = 0x00000010;
    private const uint StgmShareDenyWrite = 0x00000020;
    private const uint StgmShareDenyNone = 0x00000040;
    private const uint StgmCreate = 0x00001000;
    private const uint StgmTransacted = 0x00010000;
    private const int MaxPreviewStreamBytes = 16 * 1024 * 1024;

    private static readonly byte[] PngHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] PngIendTrailer = { 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82 };

    /// <summary>
    /// Пытается извлечь байты изображения предпросмотра (PNG или BMP/DIB) из файла SolidWorks.
    /// Возвращает <c>null</c>, если файл не найден, не является OLE2-хранилищем или не содержит превью.
    /// </summary>
    public static byte[]? TryExtractPreviewImageBytes(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || !OperatingSystem.IsWindows())
        {
            return null;
        }

        IStorage? storage = null;
        try
        {
            var fullPath = Path.GetFullPath(filePath);
            int hr = StgOpenStorage(fullPath, IntPtr.Zero, StgmRead | StgmShareDenyWrite, IntPtr.Zero, 0, out storage);
            if (hr != 0 || storage == null)
            {
                hr = StgOpenStorage(fullPath, IntPtr.Zero, StgmRead | StgmShareDenyNone | StgmTransacted, IntPtr.Zero, 0, out storage);
            }

            if ((hr != 0 || storage == null) && TryOpenStorageViaMemoryCopy(fullPath, out var memoryStorage))
            {
                storage = memoryStorage;
            }

            if (storage == null)
            {
                return null;
            }

            var pngRaw = TryReadStreamBytes(storage, "PreviewPNG");
            var normalizedPng = NormalizePreviewPayload(pngRaw);
            if (normalizedPng != null)
            {
                return normalizedPng;
            }

            var legacyRaw = TryReadStreamBytes(storage, "Preview");
            return NormalizePreviewPayload(legacyRaw);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (storage != null && Marshal.IsComObject(storage))
            {
                Marshal.ReleaseComObject(storage);
            }
        }
    }

    /// <summary>
    /// Вспомогательный метод нормализации сырых байтов потока <c>PreviewPNG</c>/<c>Preview</c>
    /// в стандартный PNG или BMP (DIB с BITMAPFILEHEADER).
    /// </summary>
    public static byte[]? NormalizePreviewPayload(byte[]? rawBytes)
    {
        if (rawBytes == null || rawBytes.Length < 16)
        {
            return null;
        }

        // 1. Поиск встроенного PNG (некоторые версии SW предваряют поток служебным заголовком)
        int pngStart = IndexOfSequence(rawBytes, PngHeader, 0);
        if (pngStart >= 0)
        {
            int iendPos = IndexOfSequence(rawBytes, PngIendTrailer, pngStart + PngHeader.Length);
            if (iendPos > pngStart)
            {
                int pngLen = (iendPos - pngStart) + PngIendTrailer.Length;
                var sliced = new byte[pngLen];
                Buffer.BlockCopy(rawBytes, pngStart, sliced, 0, pngLen);
                return sliced;
            }

            if (pngStart == 0)
            {
                return rawBytes;
            }

            var tail = new byte[rawBytes.Length - pngStart];
            Buffer.BlockCopy(rawBytes, pngStart, tail, 0, tail.Length);
            return tail;
        }

        // 2. Полноценный BMP ('BM')
        if (rawBytes[0] == (byte)'B' && rawBytes[1] == (byte)'M')
        {
            return rawBytes;
        }

        // 3. Сырой DIB (BITMAPINFOHEADER: biSize == 40) со смещением 0 или 4 байта
        foreach (int offset in new[] { 0, 4, 8 })
        {
            if (TryWrapRawDibAsBmp(rawBytes, offset, out var bmpBytes))
            {
                return bmpBytes;
            }
        }

        return null;
    }

    /// <summary>
    /// Создаёт тестовый OLE2-файл с потоком <c>PreviewPNG</c> (используется в модульных тестах).
    /// </summary>
    public static void WriteOle2PreviewFileForTest(string filePath, string streamName, byte[] streamBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamName);
        ArgumentNullException.ThrowIfNull(streamBytes);

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        IStorage? storage = null;
        IStream? stream = null;
        try
        {
            int hr = StgCreateDocfile(
                filePath,
                StgmCreate | StgmReadWrite | StgmShareExclusive,
                0,
                out storage);
            Marshal.ThrowExceptionForHR(hr);

            hr = storage!.CreateStream(
                streamName,
                StgmCreate | StgmReadWrite | StgmShareExclusive,
                0,
                0,
                out stream);
            Marshal.ThrowExceptionForHR(hr);

            stream!.Write(streamBytes, streamBytes.Length, IntPtr.Zero);
            stream.Commit(0);
            storage.Commit(0);
        }
        finally
        {
            if (stream != null && Marshal.IsComObject(stream)) Marshal.ReleaseComObject(stream);
            if (storage != null && Marshal.IsComObject(storage)) Marshal.ReleaseComObject(storage);
        }
    }

    private static bool TryOpenStorageViaMemoryCopy(string fullPath, out IStorage? storage)
    {
        storage = null;
        IntPtr hGlobal = IntPtr.Zero;
        ILockBytes? lockBytes = null;
        try
        {
            byte[] fileBytes;
            using (var fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length <= 0 || fs.Length > 64 * 1024 * 1024)
                {
                    return false;
                }

                fileBytes = new byte[fs.Length];
                fs.ReadExactly(fileBytes);
            }

            hGlobal = Marshal.AllocHGlobal(fileBytes.Length);
            Marshal.Copy(fileBytes, 0, hGlobal, fileBytes.Length);
            if (CreateILockBytesOnHGlobal(hGlobal, fDeleteOnRelease: true, out lockBytes) != 0 || lockBytes == null)
            {
                Marshal.FreeHGlobal(hGlobal);
                return false;
            }

            hGlobal = IntPtr.Zero; // Теперь память освободит lockBytes
            int hr = StgOpenStorageOnILockBytes(lockBytes, IntPtr.Zero, StgmRead | StgmShareExclusive, IntPtr.Zero, 0, out storage);
            return hr == 0 && storage != null;
        }
        catch
        {
            if (hGlobal != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(hGlobal);
            }
            return false;
        }
        finally
        {
            if (lockBytes != null && Marshal.IsComObject(lockBytes))
            {
                Marshal.ReleaseComObject(lockBytes);
            }
        }
    }

    private static byte[]? TryReadStreamBytes(IStorage storage, string streamName)
    {
        IStream? stream = null;
        try
        {
            int hr = storage.OpenStream(streamName, IntPtr.Zero, StgmRead | StgmShareExclusive, 0, out stream);
            if (hr != 0 || stream == null)
            {
                return null;
            }

            stream.Stat(out var stat, 1 /* STATFLAG_NONAME */);
            if (stat.cbSize <= 0 || stat.cbSize > MaxPreviewStreamBytes)
            {
                return null;
            }

            var total = (int)stat.cbSize;
            var buffer = new byte[total];
            var readTotal = 0;
            var chunk = new byte[Math.Min(total, 65536)];

            IntPtr pcbReadPtr = Marshal.AllocCoTaskMem(sizeof(int));
            try
            {
                while (readTotal < total)
                {
                    int toRead = Math.Min(chunk.Length, total - readTotal);
                    stream.Read(chunk, toRead, pcbReadPtr);
                    int actualRead = Marshal.ReadInt32(pcbReadPtr);
                    if (actualRead <= 0)
                    {
                        break;
                    }

                    Buffer.BlockCopy(chunk, 0, buffer, readTotal, actualRead);
                    readTotal += actualRead;
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(pcbReadPtr);
            }

            if (readTotal <= 0)
            {
                return null;
            }

            if (readTotal == buffer.Length)
            {
                return buffer;
            }

            var trimmed = new byte[readTotal];
            Buffer.BlockCopy(buffer, 0, trimmed, 0, readTotal);
            return trimmed;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (stream != null && Marshal.IsComObject(stream))
            {
                Marshal.ReleaseComObject(stream);
            }
        }
    }

    private static bool TryWrapRawDibAsBmp(byte[] rawBytes, int offset, out byte[] bmpBytes)
    {
        bmpBytes = Array.Empty<byte>();
        if (offset + 40 > rawBytes.Length)
        {
            return false;
        }

        uint biSize = BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.AsSpan(offset, 4));
        if (biSize != 40)
        {
            return false;
        }

        int width = BinaryPrimitives.ReadInt32LittleEndian(rawBytes.AsSpan(offset + 4, 4));
        int height = BinaryPrimitives.ReadInt32LittleEndian(rawBytes.AsSpan(offset + 8, 4));
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(rawBytes.AsSpan(offset + 12, 2));
        ushort bpp = BinaryPrimitives.ReadUInt16LittleEndian(rawBytes.AsSpan(offset + 14, 2));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.AsSpan(offset + 16, 4));
        uint colorsUsed = BinaryPrimitives.ReadUInt32LittleEndian(rawBytes.AsSpan(offset + 32, 4));

        if (planes != 1 || width <= 0 || width > 4096 || Math.Abs(height) == 0 || Math.Abs(height) > 4096)
        {
            return false;
        }

        if (bpp is not (1 or 4 or 8 or 16 or 24 or 32))
        {
            return false;
        }

        uint paletteEntries = colorsUsed > 0
            ? colorsUsed
            : (bpp <= 8 ? (1u << bpp) : (compression == 3 ? 3u : 0u));

        int dibLength = rawBytes.Length - offset;
        int totalBmpLen = 14 + dibLength;
        int pixelDataOffset = 14 + (int)biSize + (int)(paletteEntries * 4);
        if (pixelDataOffset > totalBmpLen)
        {
            return false;
        }

        bmpBytes = new byte[totalBmpLen];
        bmpBytes[0] = (byte)'B';
        bmpBytes[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmpBytes.AsSpan(2, 4), totalBmpLen);
        BinaryPrimitives.WriteInt32LittleEndian(bmpBytes.AsSpan(10, 4), pixelDataOffset);
        Buffer.BlockCopy(rawBytes, offset, bmpBytes, 14, dibLength);
        return true;
    }

    private static int IndexOfSequence(byte[] haystack, byte[] needle, int startIndex)
    {
        int limit = haystack.Length - needle.Length;
        for (int i = startIndex; i <= limit; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    #region OLE32 COM Interop

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StgOpenStorage(
        [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
        IntPtr pstgPriority,
        uint grfMode,
        IntPtr snbExclude,
        uint reserved,
        out IStorage? ppstgOpen);

    [DllImport("ole32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int StgCreateDocfile(
        [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
        uint grfMode,
        uint reserved,
        out IStorage? ppstgOpen);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CreateILockBytesOnHGlobal(
        IntPtr hGlobal,
        [MarshalAs(UnmanagedType.Bool)] bool fDeleteOnRelease,
        out ILockBytes? pplkbyt);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int StgOpenStorageOnILockBytes(
        ILockBytes plkbyt,
        IntPtr pstgPriority,
        uint grfMode,
        IntPtr snbExclude,
        uint reserved,
        out IStorage? ppstgOpen);

    [ComImport]
    [Guid("0000000a-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ILockBytes
    {
    }

    [ComImport]
    [Guid("0000000b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        [PreserveSig]
        int CreateStream(
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
            uint grfMode,
            uint reserved1,
            uint reserved2,
            out IStream? ppstm);

        [PreserveSig]
        int OpenStream(
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
            IntPtr reserved1,
            uint grfMode,
            uint reserved2,
            out IStream? ppstm);

        [PreserveSig]
        int CreateStorage(
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
            uint grfMode,
            uint reserved1,
            uint reserved2,
            out IStorage? ppstg);

        [PreserveSig]
        int OpenStorage(
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
            IntPtr pstgPriority,
            uint grfMode,
            IntPtr snbExclude,
            uint reserved,
            out IStorage? ppstg);

        [PreserveSig]
        int CopyTo(
            uint ciidExclude,
            IntPtr rgiidExclude,
            IntPtr snbExclude,
            IStorage pstgDest);

        [PreserveSig]
        int MoveElementTo(
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsName,
            IStorage pstgDest,
            [MarshalAs(UnmanagedType.LPWStr)] string pwcsNewName,
            uint grfFlags);

        [PreserveSig]
        int Commit(uint grfCommitFlags);
    }

    #endregion
}
