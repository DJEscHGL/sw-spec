using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Метаданные активной сборки, полученные от внутрипроцессного Add-In SolidWorks по Named Pipe.
/// </summary>
public sealed record CadMetadataResult
{
    public bool Ok { get; init; }
    public string ErrorCode { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string ActiveConfiguration { get; init; } = string.Empty;
    public string SolidWorksVersion { get; init; } = string.Empty;
    public IReadOnlyList<string> Configurations { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Пакет снимков сборки по выбранным конфигурациям, полученный через Add-In IPC или transfer-файл.
/// </summary>
public sealed record CadSnapshotResult
{
    public bool Ok { get; init; }
    public string ErrorCode { get; init; } = string.Empty;
    public string ErrorMessage { get; init; } = string.Empty;
    public SwAssemblySnapshot? PrimarySnapshot { get; init; }
    public IReadOnlyDictionary<string, SwAssemblySnapshot> SnapshotsByConfig { get; init; } =
        new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> SelectedConfigurations { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Элемент запроса синхронизации позиционной выноски чертежа.
/// </summary>
public sealed record CadBalloonSyncItem(
    string Pos,
    string Designation,
    string Name,
    string FilePath,
    string Configuration);

/// <summary>
/// Высокоскоростной клиент Named Pipe IPC для взаимодействия с внутрипроцессным COM-плагином
/// <c>SWSpec.AddIn</c> внутри SolidWorks (чтение сборки за ~15–50 мс, обновление выносок, активация окна).
/// </summary>
public sealed class CadPipeClient
{
    private const string BasePipeName = "SWSpec_AddIn_Pipe";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    #region Win32 Window Activation

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    #endregion

    /// <summary>
    /// Проверяет, запущен ли SolidWorks и доступен ли внутрипроцессный Named Pipe сервер Add-In.
    /// </summary>
    public (bool IsSolidWorksOpen, bool IsAddInActive, string? ActivePipeName) CheckConnectionStatus()
    {
        var swProcesses = Process.GetProcessesByName("SLDWORKS");
        var swOpen = swProcesses.Length > 0;
        var pipeName = DiscoverActivePipeName(swProcesses);

        foreach (var p in swProcesses)
        {
            try { p.Dispose(); } catch { }
        }

        if (!string.IsNullOrWhiteSpace(pipeName))
        {
            return (true, true, pipeName);
        }

        return (swOpen, false, null);
    }

    /// <summary>
    /// Быстро считывает метаданные и список конфигураций активной сборки SolidWorks по Named Pipe.
    /// </summary>
    public CadMetadataResult? TryGetMetadata(string? preferredPath = null, int timeoutMs = 1500)
    {
        var req = new
        {
            cmd = "GET_METADATA",
            preferredPath = preferredPath ?? string.Empty
        };

        var jsonResp = SendPipeCommand(req, timeoutMs);
        if (string.IsNullOrWhiteSpace(jsonResp))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonResp);
            var root = doc.RootElement;
            var ok = GetBool(root, "Ok");
            if (!ok)
            {
                return new CadMetadataResult
                {
                    Ok = false,
                    ErrorCode = GetString(root, "Error"),
                    ErrorMessage = GetString(root, "Message")
                };
            }

            return new CadMetadataResult
            {
                Ok = true,
                FilePath = GetString(root, "FilePath"),
                ActiveConfiguration = GetString(root, "ActiveConfiguration"),
                SolidWorksVersion = GetString(root, "SolidWorksVersion"),
                Configurations = GetStringArray(root, "Configurations")
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Быстро считывает снимок активной сборки (для одной или нескольких выбранных конфигураций) по Named Pipe.
    /// </summary>
    public CadSnapshotResult? TryGetSnapshot(
        string? preferredPath = null,
        IReadOnlyList<string>? selectedConfigs = null,
        int timeoutMs = 15000)
    {
        var req = new
        {
            cmd = "GET_SNAPSHOT",
            preferredPath = preferredPath ?? string.Empty,
            configs = selectedConfigs ?? Array.Empty<string>()
        };

        var jsonResp = SendPipeCommand(req, timeoutMs);
        if (string.IsNullOrWhiteSpace(jsonResp))
        {
            return null;
        }

        return ParseSnapshotJson(jsonResp);
    }

    /// <summary>
    /// Загружает снимок сборки из transfer-файла (<c>cad_transfer.json</c>), сформированного Add-In.
    /// </summary>
    public CadSnapshotResult? ParseTransferFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var raw = File.ReadAllText(filePath, Encoding.UTF8);
            return ParseSnapshotJson(raw);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("CadPipeClient", $"Ошибка чтения transfer-файла '{filePath}'.", ex);
            return new CadSnapshotResult
            {
                Ok = false,
                ErrorCode = "READ_ERROR",
                ErrorMessage = ex.Message
            };
        }
    }

    /// <summary>
    /// Синхронизирует позиционные выноски на чертеже SolidWorks через внутрипроцессный Add-In Named Pipe.
    /// </summary>
    public DrawingBalloonUpdateResult? TryUpdateDrawingBalloons(
        string? drawingPath,
        string? assemblyPath,
        IReadOnlyList<CadBalloonSyncItem> items,
        bool fromApp = true,
        bool bringToFront = true,
        int timeoutMs = 15000)
    {
        if (items == null || items.Count == 0)
        {
            return null;
        }

        var payload = new
        {
            cmd = "UPDATE_BALLOONS",
            drawingPath = drawingPath ?? string.Empty,
            assemblyPath = assemblyPath ?? string.Empty,
            fromApp,
            bringToFront,
            items = items.Select(it => new
            {
                pos = it.Pos,
                designation = it.Designation,
                name = it.Name,
                filePath = it.FilePath,
                configuration = it.Configuration
            }).ToArray()
        };

        var jsonResp = SendPipeCommand(payload, timeoutMs);
        if (string.IsNullOrWhiteSpace(jsonResp))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonResp);
            var root = doc.RootElement;
            var ok = GetBool(root, "Ok");
            var errorCode = GetString(root, "Error");
            var msg = GetString(root, "Message");

            if (!ok)
            {
                return new DrawingBalloonUpdateResult
                {
                    Success = false,
                    DrawingFilePath = GetString(root, "DrawingPath"),
                    Message = !string.IsNullOrWhiteSpace(msg) ? msg : errorCode
                };
            }

            var missing = new List<MissingDrawingPositionItem>();
            if (TryGetPropertyIgnoreCase(root, "MissingItems", out var missingElem) &&
                missingElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in missingElem.EnumerateArray())
                {
                    var mp = GetString(item, "Pos").Trim();
                    if (string.IsNullOrEmpty(mp)) continue;
                    missing.Add(new MissingDrawingPositionItem(
                        mp,
                        GetString(item, "Designation").Trim(),
                        GetString(item, "Name").Trim()));
                }
            }

            return new DrawingBalloonUpdateResult
            {
                Success = true,
                DrawingFilePath = GetString(root, "DrawingPath"),
                TotalBalloonsInspected = GetInt(root, "Inspected"),
                UpdatedCount = GetInt(root, "Updated"),
                UnchangedCount = GetInt(root, "Unchanged"),
                UnmatchedCount = GetInt(root, "Unmatched"),
                Message = msg,
                MissingItems = missing
            };
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Переводит окно SolidWorks на передний план (без подъёма окна редактора спецификаций).
    /// </summary>
    public bool ActivateSolidWorksWindow()
    {
        // 1. Сначала пробуем через Add-In внутри процесса SolidWorks
        var pipeResp = SendPipeCommand(new { cmd = "BRING_TO_FRONT" }, 1500);
        if (!string.IsNullOrWhiteSpace(pipeResp))
        {
            try
            {
                using var doc = JsonDocument.Parse(pipeResp);
                if (GetBool(doc.RootElement, "Ok"))
                {
                    return true;
                }
            }
            catch { }
        }

        // 2. Win32 fallback по главному окну SLDWORKS.exe
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        IntPtr hwnd = IntPtr.Zero;
        foreach (var proc in Process.GetProcessesByName("SLDWORKS"))
        {
            try
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                {
                    hwnd = proc.MainWindowHandle;
                    break;
                }
            }
            catch { }
            finally
            {
                proc.Dispose();
            }
        }

        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            ShowWindow(hwnd, IsIconic(hwnd) ? 9 : 5);
            var fg = GetForegroundWindow();
            var curTid = GetCurrentThreadId();
            var fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
            var attached = false;
            try
            {
                if (fgTid != 0 && fgTid != curTid)
                {
                    attached = AttachThreadInput(curTid, fgTid, true);
                }
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                {
                    try { AttachThreadInput(curTid, fgTid, false); } catch { }
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Разбирает JSON ответа <c>GET_SNAPSHOT</c> или <c>cad_transfer.json</c> в модель снимков <see cref="SwAssemblySnapshot"/>.
    /// </summary>
    public static CadSnapshotResult ParseSnapshotJson(string jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            return new CadSnapshotResult { Ok = false, ErrorCode = "EMPTY", ErrorMessage = "Пустой ответ от SolidWorks." };
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;

            if (TryGetPropertyIgnoreCase(root, "Ok", out var okProp) &&
                okProp.ValueKind == JsonValueKind.False)
            {
                return new CadSnapshotResult
                {
                    Ok = false,
                    ErrorCode = GetString(root, "Error"),
                    ErrorMessage = GetString(root, "Message")
                };
            }

            var filePath = GetString(root, "FilePath");
            var activeConfig = GetString(root, "ActiveConfiguration");
            var swVersion = GetString(root, "SolidWorksVersion");
            var designation = GetString(root, "Designation");
            var name = GetString(root, "Name");
            var format = GetString(root, "Format");
            var allConfigs = GetStringArray(root, "Configurations");
            var selectedConfigs = GetStringArray(root, "SelectedConfigurations");

            var primaryComponents = ParseComponentsArray(root, "Components");
            var primarySnapshot = new SwAssemblySnapshot
            {
                FilePath = filePath,
                ActiveConfiguration = activeConfig,
                Configurations = allConfigs,
                SolidWorksVersion = swVersion,
                Designation = designation,
                Name = name,
                Format = format,
                Components = primaryComponents
            };

            var byConfig = new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase);

            if (TryGetPropertyIgnoreCase(root, "ComponentsByConfig", out var cbcElem) &&
                cbcElem.ValueKind == JsonValueKind.Object)
            {
                TryGetPropertyIgnoreCase(root, "HeadersByConfig", out var hbcElem);

                foreach (var prop in cbcElem.EnumerateObject())
                {
                    var cfgName = prop.Name;
                    var hdrDesig = designation;
                    var hdrName = name;
                    var hdrFmt = format;

                    if (hbcElem.ValueKind == JsonValueKind.Object &&
                        TryGetPropertyIgnoreCase(hbcElem, cfgName, out var hdrObj) &&
                        hdrObj.ValueKind == JsonValueKind.Object)
                    {
                        var d = GetString(hdrObj, "Designation");
                        var n = GetString(hdrObj, "Name");
                        var f = GetString(hdrObj, "Format");
                        if (!string.IsNullOrEmpty(d)) hdrDesig = d;
                        if (!string.IsNullOrEmpty(n)) hdrName = n;
                        if (!string.IsNullOrEmpty(f)) hdrFmt = f;
                    }

                    var comps = ParseComponentsElement(prop.Value);
                    byConfig[cfgName] = new SwAssemblySnapshot
                    {
                        FilePath = filePath,
                        ActiveConfiguration = cfgName,
                        Configurations = allConfigs,
                        SolidWorksVersion = swVersion,
                        Designation = hdrDesig,
                        Name = hdrName,
                        Format = hdrFmt,
                        Components = comps
                    };
                }
            }

            if (byConfig.Count == 0 && !string.IsNullOrWhiteSpace(activeConfig))
            {
                byConfig[activeConfig] = primarySnapshot;
            }

            if (selectedConfigs.Count == 0 && byConfig.Count > 0)
            {
                selectedConfigs = byConfig.Keys.ToArray();
            }

            return new CadSnapshotResult
            {
                Ok = true,
                PrimarySnapshot = primarySnapshot,
                SnapshotsByConfig = byConfig,
                SelectedConfigurations = selectedConfigs
            };
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("CadPipeClient", "Ошибка разбора JSON-снимка от SolidWorks Add-In.", ex);
            return new CadSnapshotResult
            {
                Ok = false,
                ErrorCode = "PARSE_ERROR",
                ErrorMessage = ex.Message
            };
        }
    }

    private string SendPipeCommand(object payloadObj, int timeoutMs)
    {
        var reqJson = JsonSerializer.Serialize(payloadObj, JsonOptions);
        var swProcesses = Process.GetProcessesByName("SLDWORKS");
        try
        {
            var pipeName = DiscoverActivePipeName(swProcesses);
            if (string.IsNullOrWhiteSpace(pipeName))
            {
                return string.Empty;
            }

            return InvokeSinglePipe(pipeName, reqJson, timeoutMs);
        }
        finally
        {
            foreach (var p in swProcesses)
            {
                try { p.Dispose(); } catch { }
            }
        }
    }

    private string? DiscoverActivePipeName(Process[] swProcesses)
    {
        var candidates = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            var trimmed = name.Trim();
            if (seen.Add(trimmed)) candidates.Add(trimmed);
        }

        // 0. Default pipe name started by SWSpecAddIn
        AddCandidate(BasePipeName);

        // 1. Marker files addin.active (LocalAppData / logs / ProgramData)
        foreach (var markerDir in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec", "logs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SWSpec")
        })
        {
            var marker = Path.Combine(markerDir, "addin.active");
            if (File.Exists(marker))
            {
                try
                {
                    var text = File.ReadAllText(marker);
                    var pipeIdx = text.IndexOf("PIPE:", StringComparison.OrdinalIgnoreCase);
                    if (pipeIdx >= 0)
                    {
                        var after = text[(pipeIdx + 5)..].Trim();
                        var endIdx = after.IndexOfAny(new[] { ' ', '\r', '\n', '\t' });
                        AddCandidate(endIdx > 0 ? after[..endIdx] : after);
                    }
                }
                catch { }
            }
        }

        // 2. Registry HKCU\Software\SolidWorks\AddIns\{...} (RuntimePipe) & HKCU\Software\SWSpec\Runtime
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var addinRk = Registry.CurrentUser.OpenSubKey(@"Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}");
                if (addinRk?.GetValue("RuntimePipe") is string addinPipe)
                {
                    AddCandidate(addinPipe);
                }
            }
            catch { }

            try
            {
                using var rk = Registry.CurrentUser.OpenSubKey(@"Software\SWSpec\Runtime");
                if (rk?.GetValue("ActivePipeName") is string regPipe)
                {
                    AddCandidate(regPipe);
                }
            }
            catch { }
        }

        // 3. Running SLDWORKS PIDs
        foreach (var p in swProcesses)
        {
            try { AddCandidate($"{BasePipeName}_{p.Id}"); } catch { }
        }

        foreach (var candidate in candidates)
        {
            var pong = InvokeSinglePipe(candidate, "{\"cmd\":\"PING\"}", 250);
            if (!string.IsNullOrWhiteSpace(pong) &&
                pong.Contains("\"Ok\":true", StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string InvokeSinglePipe(string pipeName, string requestJson, int timeoutMs)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            pipe.Connect(Math.Max(100, timeoutMs));

            var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            using (var writer = new StreamWriter(pipe, utf8NoBom, 4096, leaveOpen: true))
            {
                writer.WriteLine(requestJson);
                writer.Flush();
            }

            using var reader = new StreamReader(pipe, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
            return reader.ReadLine() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static IReadOnlyList<SwComponentSnapshot> ParseComponentsArray(JsonElement root, string propName) =>
        TryGetPropertyIgnoreCase(root, propName, out var arr)
            ? ParseComponentsElement(arr)
            : Array.Empty<SwComponentSnapshot>();

    private static IReadOnlyList<SwComponentSnapshot> ParseComponentsElement(JsonElement arr)
    {
        if (arr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<SwComponentSnapshot>();
        }

        var list = new List<SwComponentSnapshot>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            list.Add(new SwComponentSnapshot
            {
                FilePath = GetString(item, "FilePath"),
                FileNameWithoutExt = GetString(item, "FileNameWithoutExt"),
                Configuration = GetString(item, "Configuration"),
                Format = GetString(item, "Format"),
                Designation = GetString(item, "Designation"),
                Name = GetString(item, "Name"),
                Note = GetString(item, "Note"),
                SectionRaw = GetString(item, "SectionRaw"),
                Quantity = Math.Max(1, GetInt(item, "Quantity", 1)),
                IsEnvelope = GetBool(item, "IsEnvelope"),
                IsSuppressed = GetBool(item, "IsSuppressed"),
                IsExcludedFromBom = GetBool(item, "IsExcludedFromBom"),
                IsToolbox = GetBool(item, "IsToolbox"),
                FileNameAsProductName = GetBool(item, "FileNameAsProductName")
            });
        }
        return list;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value)) return true;
            foreach (var p in obj.EnumerateObject())
            {
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = p.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static string GetString(JsonElement obj, string name) =>
        TryGetPropertyIgnoreCase(obj, name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? string.Empty
            : string.Empty;

    private static bool GetBool(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v)) return false;
        return v.ValueKind == JsonValueKind.True ||
               (v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) && b);
    }

    private static int GetInt(JsonElement obj, string name, int fallback = 0)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var si)) return si;
        return fallback;
    }

    private static IReadOnlyList<string> GetStringArray(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var s = item.GetString()?.Trim();
                if (!string.IsNullOrEmpty(s) && seen.Add(s))
                {
                    list.Add(s);
                }
            }
        }
        return list;
    }

    /// <summary>
    /// Передаёт пакетное заполнение свойств «Обозначение»/«Наименование» из имени файла через Named Pipe Add-In.
    /// Возвращает <see langword="null"/>, если канал недоступен и требуется fallback через прямой COM.
    /// </summary>
    public FileNameAsPropBatchResult? TryApplyFileNameAsProperties(IReadOnlyList<string> filePaths, int timeoutMs = 60000)
    {
        if (filePaths == null || filePaths.Count == 0)
        {
            return null;
        }

        return SendAndParseJson(new { cmd = "APPLY_FILENAME_PROPS", filePaths }, timeoutMs, root =>
        {
            var failed = new List<(string FilePath, string Error)>();
            if (TryGetPropertyIgnoreCase(root, "FailedFiles", out var failArr) && failArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in failArr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    failed.Add((GetString(item, "FilePath"), GetString(item, "Error")));
                }
            }

            return new FileNameAsPropBatchResult
            {
                Success = GetBool(root, "Ok"),
                ErrorMessage = GetString(root, "Message"),
                UpdatedFiles = GetStringArray(root, "UpdatedFiles"),
                SkippedNoUnderscore = GetStringArray(root, "SkippedNoUnderscore"),
                FailedFiles = failed
            };
        });
    }

    /// <summary>
    /// Запрашивает сбор ведомости покупных или заказных изделий из активной сборки через Named Pipe Add-In.
    /// </summary>
    public BuyTableCollectResult? TryCollectBuyTable(bool productionOnly, int timeoutMs = 45000) =>
        SendAndParseJson(new { cmd = "COLLECT_BUY_TABLE", productionOnly }, timeoutMs, root =>
        {
            if (!GetBool(root, "Ok"))
            {
                return new BuyTableCollectResult
                {
                    Success = false,
                    ErrorMessage = GetString(root, "Message")
                };
            }

            var items = new List<BuyTableItem>();
            if (TryGetPropertyIgnoreCase(root, "Items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    items.Add(new BuyTableItem(GetString(item, "DisplayName"), GetInt(item, "Quantity", 1)));
                }
            }

            return new BuyTableCollectResult
            {
                Success = true,
                AssemblyPath = GetString(root, "AssemblyPath"),
                AssemblyTitle = GetString(root, "AssemblyTitle"),
                Items = items
            };
        });

    /// <summary>
    /// Запрашивает сбор производственной таблицы («Шахматка») из активной сборки через Named Pipe Add-In.
    /// </summary>
    public RoutingMatrixCollectResult? TryCollectRoutingMatrix(int timeoutMs = 45000) =>
        SendAndParseJson(new { cmd = "COLLECT_ROUTING_MATRIX" }, timeoutMs, root =>
        {
            if (!GetBool(root, "Ok"))
            {
                return new RoutingMatrixCollectResult
                {
                    Success = false,
                    ErrorMessage = GetString(root, "Message")
                };
            }

            var rows = new List<RoutingMatrixRow>();
            if (TryGetPropertyIgnoreCase(root, "Rows", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    rows.Add(new RoutingMatrixRow
                    {
                        Level = GetInt(item, "Level"),
                        DisplayName = GetString(item, "DisplayName"),
                        Quantity = GetInt(item, "Quantity", 1),
                        IsAssembly = GetBool(item, "IsAssembly"),
                        Material = GetString(item, "Material"),
                        Cutting = GetBool(item, "Cutting"),
                        Bending = GetBool(item, "Bending"),
                        Locksmith = GetBool(item, "Locksmith"),
                        Turning = GetBool(item, "Turning"),
                        Milling = GetBool(item, "Milling"),
                        Welding = GetBool(item, "Welding"),
                        Print3D = GetBool(item, "Print3D"),
                        AssemblyOp = GetBool(item, "AssemblyOp"),
                        Coating = GetBool(item, "Coating"),
                        CoatingType = GetString(item, "CoatingType"),
                        Engraving = GetBool(item, "Labeling"),
                        Note = GetString(item, "Note")
                    });
                }
            }

            return new RoutingMatrixCollectResult
            {
                Success = true,
                AssemblyPath = GetString(root, "AssemblyPath"),
                Rows = rows
            };
        });

    private T? SendAndParseJson<T>(object payloadObj, int timeoutMs, Func<JsonElement, T?> parser) where T : class
    {
        var jsonResp = SendPipeCommand(payloadObj, timeoutMs);
        if (string.IsNullOrWhiteSpace(jsonResp))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(jsonResp);
            return parser(doc.RootElement);
        }
        catch
        {
            return null;
        }
    }
}
