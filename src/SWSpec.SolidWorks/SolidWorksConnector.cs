using System;
using System.Globalization;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace SWSpec.SolidWorks;

/// <summary>
/// Безопасный COM-коннектор к запущенному экземпляру SolidWorks (2020 SP5.0 – 2026+).
/// Использует нативные вызовы <c>ole32.dll</c> / <c>oleaut32.dll</c> для совместимости с .NET 8 (net8.0-windows).
/// </summary>
public sealed class SolidWorksConnector : ISolidWorksConnector
{
    /// <summary>
    /// Приоритетный список ProgID для поиска запущенного экземпляра SolidWorks в ROT:
    /// сначала общий ProgID, затем версионные ProgID от SW 2026 (34) до SW 2020 (28).
    /// </summary>
    private static readonly string[] CandidateProgIds =
    [
        "SldWorks.Application",
        "SldWorks.Application.34",
        "SldWorks.Application.33",
        "SldWorks.Application.32",
        "SldWorks.Application.31",
        "SldWorks.Application.30",
        "SldWorks.Application.29",
        "SldWorks.Application.28"
    ];

    private ISldWorks? _application;
    private bool _ownsComReference;
    private bool _disposed;

    /// <inheritdoc />
    public ISldWorks? Application => IsConnected ? _application : null;

    /// <inheritdoc />
    public bool IsConnected => CheckConnectionAlive();

    /// <inheritdoc />
    public string SolidWorksVersion { get; private set; } = string.Empty;

    /// <inheritdoc />
    public string RawRevisionNumber { get; private set; } = string.Empty;

    /// <inheritdoc />
    public string? LastError { get; private set; }

    /// <inheritdoc />
    public bool TryConnect() => TryConnect(out _);

    /// <inheritdoc />
    public bool TryConnect(out string? errorMessage)
    {
        errorMessage = null;
        LastError = null;

        if (_disposed)
        {
            errorMessage = "SolidWorksConnector уже освобожден (Disposed).";
            LastError = errorMessage;
            return false;
        }

        if (CheckConnectionAlive())
        {
            return true;
        }

        DisconnectInternal();

        if (!OperatingSystem.IsWindows())
        {
            errorMessage = "COM-подключение к SolidWorks поддерживается только в ОС Windows.";
            LastError = errorMessage;
            return false;
        }

        foreach (var progId in CandidateProgIds)
        {
            if (TryGetActiveComObject(progId, out var comObj) && comObj is ISldWorks swApp)
            {
                try
                {
                    var revision = swApp.RevisionNumber() ?? string.Empty;
                    _application = swApp;
                    _ownsComReference = true;
                    RawRevisionNumber = revision.Trim();
                    SolidWorksVersion = FormatSolidWorksVersion(RawRevisionNumber);
                    LastError = null;
                    return true;
                }
                catch (COMException)
                {
                    ReleaseIfNeeded(comObj);
                }
                catch (InvalidComObjectException)
                {
                    // Экземпляр SolidWorks закрывается — пробуем следующий ProgID.
                }
                catch (Exception)
                {
                    ReleaseIfNeeded(comObj);
                }
            }
        }

        errorMessage = "Запущенный экземпляр SolidWorks не обнаружен.";
        LastError = errorMessage;
        return false;
    }

    /// <inheritdoc />
    public void Attach(ISldWorks application)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(application);

        DisconnectInternal();

        _application = application;
        _ownsComReference = false;
        LastError = null;

        try
        {
            RawRevisionNumber = (application.RevisionNumber() ?? string.Empty).Trim();
            SolidWorksVersion = FormatSolidWorksVersion(RawRevisionNumber);
        }
        catch (Exception ex)
        {
            RawRevisionNumber = string.Empty;
            SolidWorksVersion = string.Empty;
            LastError = ex.Message;
        }
    }

    /// <inheritdoc />
    public void Disconnect()
    {
        DisconnectInternal();
        LastError = null;
    }

    /// <inheritdoc />
    public IModelDoc2? GetActiveDocument()
    {
        var app = Application;
        if (app is null)
        {
            return null;
        }

        try
        {
            return app.ActiveDoc as IModelDoc2;
        }
        catch (COMException ex)
        {
            LastError = ex.Message;
            return null;
        }
        catch (InvalidComObjectException ex)
        {
            LastError = ex.Message;
            DisconnectInternal();
            return null;
        }
    }

    /// <inheritdoc />
    public IModelDoc2? GetActiveAssemblyDocument()
    {
        var doc = GetActiveDocument();
        if (doc is null)
        {
            return null;
        }

        try
        {
            return doc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY ? doc : null;
        }
        catch (COMException ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    /// <inheritdoc />
    public IModelDoc2? GetActiveDrawingDocument()
    {
        var doc = GetActiveDocument();
        if (doc is null)
        {
            return null;
        }

        try
        {
            return doc.GetType() == (int)swDocumentTypes_e.swDocDRAWING ? doc : null;
        }
        catch (COMException ex)
        {
            LastError = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Преобразует внутренний номер ревизии SolidWorks (например, <c>28.5.0</c>)
    /// в читаемое наименование версии (например, <c>SolidWorks 2020 SP5.0 (28.5.0)</c>).
    /// </summary>
    public static string FormatSolidWorksVersion(string? rawRevision)
    {
        if (string.IsNullOrWhiteSpace(rawRevision))
        {
            return string.Empty;
        }

        var trimmed = rawRevision.Trim();
        var parts = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1 &&
            int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major) &&
            major >= 20)
        {
            var releaseYear = 1992 + major;
            if (parts.Length >= 2 &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var spMajor))
            {
                var spMinor = parts.Length >= 3 ? parts[2] : "0";
                return $"SolidWorks {releaseYear} SP{spMajor}.{spMinor} ({trimmed})";
            }

            return $"SolidWorks {releaseYear} ({trimmed})";
        }

        return $"SolidWorks ({trimmed})";
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        DisconnectInternal();
        _disposed = true;
    }

    private bool CheckConnectionAlive()
    {
        if (_disposed || _application is null)
        {
            return false;
        }

        try
        {
            var revision = _application.RevisionNumber();
            if (!string.IsNullOrWhiteSpace(revision) && string.IsNullOrWhiteSpace(RawRevisionNumber))
            {
                RawRevisionNumber = revision.Trim();
                SolidWorksVersion = FormatSolidWorksVersion(RawRevisionNumber);
            }

            return true;
        }
        catch (COMException)
        {
            DisconnectInternal();
            return false;
        }
        catch (InvalidComObjectException)
        {
            DisconnectInternal();
            return false;
        }
        catch (Exception)
        {
            DisconnectInternal();
            return false;
        }
    }

    private void DisconnectInternal()
    {
        if (_application is not null)
        {
            if (_ownsComReference)
            {
                ReleaseIfNeeded(_application);
            }

            _application = null;
        }

        _ownsComReference = false;
        RawRevisionNumber = string.Empty;
        SolidWorksVersion = string.Empty;
    }

    private static void ReleaseIfNeeded(object? comObject)
    {
        if (comObject is null || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObject))
            {
                Marshal.ReleaseComObject(comObject);
            }
        }
        catch
        {
            // Безопасное подавление ошибок освобождения COM-ссылки при закрытом процессе SolidWorks.
        }
    }

    private static bool TryGetActiveComObject(string progId, out object? instance)
    {
        instance = null;

        try
        {
            var hrClsid = NativeComMethods.CLSIDFromProgIDEx(progId, out var clsid);
            if (hrClsid < 0)
            {
                hrClsid = NativeComMethods.CLSIDFromProgID(progId, out clsid);
            }

            if (hrClsid < 0)
            {
                return false;
            }

            var hrActive = NativeComMethods.GetActiveObject(ref clsid, IntPtr.Zero, out var comObj);
            if (hrActive >= 0 && comObj is not null)
            {
                instance = comObj;
                return true;
            }
        }
        catch
        {
            // COM-регистрация отсутствует или недоступна.
        }

        return false;
    }

    private static class NativeComMethods
    {
        private const string Ole32 = "ole32.dll";
        private const string OleAut32 = "oleaut32.dll";

        [DllImport(Ole32, ExactSpelling = true, CharSet = CharSet.Unicode, PreserveSig = true)]
        internal static extern int CLSIDFromProgIDEx(
            [MarshalAs(UnmanagedType.LPWStr)] string progId,
            out Guid clsid);

        [DllImport(Ole32, ExactSpelling = true, CharSet = CharSet.Unicode, PreserveSig = true)]
        internal static extern int CLSIDFromProgID(
            [MarshalAs(UnmanagedType.LPWStr)] string progId,
            out Guid clsid);

        [DllImport(OleAut32, ExactSpelling = true, PreserveSig = true)]
        internal static extern int GetActiveObject(
            ref Guid rclsid,
            IntPtr reserved,
            [MarshalAs(UnmanagedType.Interface)] out object? ppunk);
    }
}
