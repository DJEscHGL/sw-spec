using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SWSpec.Core.Services;

namespace SWSpec.UI.Services;

/// <summary>
/// Асинхронный провайдер миниатюр (превью) деталей, сборок и чертежей SolidWorks
/// для карточки предпросмотра при наведении на элемент в дереве документа.
/// Tier 1: прямое чтение потоков <c>PreviewPNG</c>/<c>Preview</c> из OLE2 (<see cref="SolidWorksPreviewExtractor"/>);
/// Tier 2: кэш превью оболочки Windows (<c>IShellItemImageFactory</c>).
/// </summary>
public sealed class TreeNodePreviewProvider
{
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record CacheEntry(long LastWriteTicksUtc, ImageSource? Image);

    /// <summary>
    /// Возвращает закэшированное превью, если оно уже загружалось для актуальной версии файла на диске.
    /// </summary>
    public bool TryGetCached(string? filePath, out ImageSource? image)
    {
        image = null;
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var normalized = NormalizePath(filePath);
        if (!File.Exists(normalized))
        {
            return false;
        }

        long ticks = File.GetLastWriteTimeUtc(normalized).Ticks;
        if (_cache.TryGetValue(normalized, out var entry) && entry.LastWriteTicksUtc == ticks)
        {
            image = entry.Image;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Асинхронно загружает и кэширует замороженный <see cref="ImageSource"/> превью детали/сборки SolidWorks.
    /// </summary>
    public Task<ImageSource?> GetPreviewAsync(string? filePath, int thumbnailSizePx = 220)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        var normalized = NormalizePath(filePath);
        if (!File.Exists(normalized))
        {
            return Task.FromResult<ImageSource?>(null);
        }

        long ticks = File.GetLastWriteTimeUtc(normalized).Ticks;
        if (_cache.TryGetValue(normalized, out var cached) && cached.LastWriteTicksUtc == ticks)
        {
            return Task.FromResult(cached.Image);
        }

        return Task.Run(() =>
        {
            ImageSource? loaded = LoadPreviewCore(normalized, thumbnailSizePx);
            _cache[normalized] = new CacheEntry(ticks, loaded);
            return loaded;
        });
    }

    private static ImageSource? LoadPreviewCore(string filePath, int thumbnailSizePx)
    {
        try
        {
            var rawBytes = SolidWorksPreviewExtractor.TryExtractPreviewImageBytes(filePath);
            if (rawBytes is { Length: > 0 })
            {
                using var ms = new MemoryStream(rawBytes, writable: false);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("TreePreview", $"Не удалось декодировать встроенное превью SolidWorks для '{filePath}'.", ex);
        }

        return TryLoadShellThumbnail(filePath, thumbnailSizePx);
    }

    private static ImageSource? TryLoadShellThumbnail(string filePath, int sizePx)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
            int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out factory);
            if (hr != 0 || factory == null)
            {
                return null;
            }

            // SIIGBF_THUMBNAILONLY (0x08) | SIIGBF_BIGGERSIZEOK (0x01)
            hr = factory.GetImage(new SIZE(sizePx, sizePx), 0x09, out hBitmap);
            if (hr != 0 || hBitmap == IntPtr.Zero)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }
            if (factory != null && Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    #region Windows Shell Thumbnail Interop

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        out IShellItemImageFactory? ppv);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct SIZE
    {
        public readonly int cx;
        public readonly int cy;

        public SIZE(int width, int height)
        {
            cx = width;
            cy = height;
        }
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, uint flags, out IntPtr phbm);
    }

    #endregion
}
