using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swpublished;
using SolidWorks.Interop.swconst;

namespace SWSpec.AddIn
{
    /// <summary>
    /// Централизованный структурированный логгер для Add-In SolidWorks.
    /// Ведет запись в %LOCALAPPDATA%\SWSpec\logs\addin.log и %PROGRAMDATA%\SWSpec\logs\addin.log
    /// с автоматической ротацией (>5 МБ) и безопасным доступом к файлу при многопоточности.
    /// </summary>
    internal static class AddInLogger
    {
        private static readonly object _syncRoot = new object();
        private const long MaxLogSizeBytes = 5 * 1024 * 1024; // 5 MB

        private static string GetLocalDirectory()
        {
            try
            {
                string env = System.Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
                    return env;
                string user = System.Environment.GetEnvironmentVariable("USERPROFILE");
                if (!string.IsNullOrEmpty(user))
                {
                    string appdata = Path.Combine(user, "AppData", "Local");
                    if (Directory.Exists(appdata)) return appdata;
                }
                return System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
            }
            catch { return null; }
        }

        private static string GetProgramDataDirectory()
        {
            try
            {
                string pd = System.Environment.GetEnvironmentVariable("ProgramData");
                if (!string.IsNullOrEmpty(pd) && Directory.Exists(pd))
                    return pd;
                return System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData);
            }
            catch { return null; }
        }

        public static string PrimaryLogDirectory
        {
            get
            {
                try
                {
                    string local = GetLocalDirectory();
                    if (!string.IsNullOrEmpty(local))
                    {
                        string dir = Path.Combine(local, "SWSpec", "logs");
                        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        return dir;
                    }
                }
                catch { }

                try
                {
                    string pd = GetProgramDataDirectory();
                    string dir = Path.Combine(pd, "SWSpec", "logs");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    return dir;
                }
                catch { }

                return null;
            }
        }

        public static string PrimaryLogFile
        {
            get
            {
                string dir = PrimaryLogDirectory;
                return !string.IsNullOrEmpty(dir) ? Path.Combine(dir, "addin.log") : null;
            }
        }

        public static void Info(string category, string message)
        {
            Write("INFO ", category, message);
        }

        public static void Warn(string category, string message)
        {
            Write("WARN ", category, message);
        }

        public static void Error(string category, string message, Exception ex = null)
        {
            string full = (ex != null) ? message + System.Environment.NewLine + ex.ToString() : message;
            Write("ERROR", category, full);
        }

        public static void Debug(string category, string message)
        {
            Write("DEBUG", category, message);
        }

        private static readonly int ProcessId = Process.GetCurrentProcess().Id;

        private static void Write(string level, string category, string message)
        {
            lock (_syncRoot)
            {
                try
                {
                    string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                    int pid = ProcessId;
                    int tid = System.Threading.Thread.CurrentThread.ManagedThreadId;

                    string formatted = string.Format("[{0}] [{1}] [P:{2}/T:{3}] [{4}] {5}{6}",
                        timestamp, level, pid, tid, category, message, System.Environment.NewLine);

                    // 1. Запись в LocalAppData
                    try
                    {
                        string local = GetLocalDirectory();
                        if (!string.IsNullOrEmpty(local))
                        {
                            WriteEntry(Path.Combine(local, "SWSpec", "logs"), "addin.log", formatted);
                        }
                    }
                    catch { }

                    // 2. Зеркалирование в ProgramData (доступно всем пользователям и службам)
                    try
                    {
                        string pd = GetProgramDataDirectory();
                        if (!string.IsNullOrEmpty(pd))
                        {
                            WriteEntry(Path.Combine(pd, "SWSpec", "logs"), "addin.log", formatted);
                            // Для обратной совместимости также пишем в корень ProgramData\SWSpec
                            WriteEntry(Path.Combine(pd, "SWSpec"), "addin.log", formatted);
                        }
                    }
                    catch { }

                    // 3. Каталог сборки (если доступен для записи)
                    try
                    {
                        string asmLoc = typeof(SwAddin).Assembly.Location;
                        if (!string.IsNullOrEmpty(asmLoc))
                        {
                            string asmDir = Path.GetDirectoryName(asmLoc);
                            if (Directory.Exists(asmDir))
                            {
                                WriteEntry(Path.Combine(asmDir, "logs"), "addin.log", formatted);
                            }
                        }
                    }
                    catch { }
                }
                catch { }
            }
        }

        private static void WriteEntry(string folder, string fileName, string text)
        {
            try
            {
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string fullPath = Path.Combine(folder, fileName);

                // Автоматическая ротация при превышении лимита 5 МБ
                if (File.Exists(fullPath))
                {
                    FileInfo fi = new FileInfo(fullPath);
                    if (fi.Length > MaxLogSizeBytes)
                    {
                        string oldPath = Path.Combine(folder, Path.GetFileNameWithoutExtension(fileName) + ".old.log");
                        try
                        {
                            if (File.Exists(oldPath)) File.Delete(oldPath);
                            File.Move(fullPath, oldPath);
                        }
                        catch { }
                    }
                }

                using (FileStream fs = new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (StreamWriter sw = new StreamWriter(fs, System.Text.Encoding.UTF8))
                {
                    sw.Write(text);
                    sw.Flush();
                }
            }
            catch { }
        }
    }

    [Guid("A5B6C7D8-E9F0-4123-8ABC-DEF012345678")]
    [ComVisible(true)]
    [InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    public interface ISWSpecAddIn
    {
        bool IsLoaded();
        string GetVersion();
        void TransferToSpecification();
        string GetAssemblyMetadataJson();
        string GetAssemblySnapshotJson();
        string GetAssemblySnapshotForConfigsJson(string configsCsv);
        bool ExtractSnapshotToFile(string outputPath, string configsCsv);
        string UpdateDrawingBalloonsJson(string payloadJson);
        bool BringSolidWorksToForeground();
    }

    [Guid("4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    [ProgId("SWSpec.AddIn")]
    public class SwAddin : ISwAddin, ISWSpecAddIn
    {
        private const int CommandGroupId = 2027; // Инкремент для сброса устаревшего кэша команд в SolidWorks
        private const string BasePipeName = "SWSpec_AddIn_Pipe";
        private ISldWorks _swApp;
        private ICommandManager _cmdMgr;
        private int _cookie;

        private Control _uiDispatcher;
        private int _uiThreadId;
        private Thread _pipeThread;
        private volatile bool _pipeRunning;
        private string _activePipeName = BasePipeName;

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
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        public bool IsLoaded() { return true; }
        public string GetVersion() { return "1.0.0"; }
        public void TransferToSpecification() { TransferDataToSpecification(); }

        public string GetAssemblyMetadataJson()
        {
            return GetAssemblyMetadataJsonInternal("");
        }

        public string GetAssemblySnapshotJson()
        {
            return GetAssemblySnapshotJsonInternal("", null, false);
        }

        public string GetAssemblySnapshotForConfigsJson(string configsCsv)
        {
            List<string> cfgs = SplitCsvConfigs(configsCsv);
            return GetAssemblySnapshotJsonInternal("", cfgs, true);
        }

        public bool ExtractSnapshotToFile(string outputPath, string configsCsv)
        {
            try
            {
                if (string.IsNullOrEmpty(outputPath)) return false;
                List<string> cfgs = SplitCsvConfigs(configsCsv);
                string json = GetAssemblySnapshotJsonInternal("", cfgs, false);
                if (string.IsNullOrEmpty(json)) return false;

                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                WriteFileAtomic(outputPath, json);
                return true;
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "ExtractSnapshotToFile failed: " + ex.Message, ex);
                return false;
            }
        }

        [ComVisible(true)]
        public string UpdateDrawingBalloonsJson(string payloadJson)
        {
            return ExecuteOnSwUiThread(delegate
            {
                return UpdateDrawingBalloonsJsonInternal(payloadJson);
            }, 30000);
        }

        private IntPtr GetSolidWorksMainWindowHandle()
        {
            IntPtr hwnd = IntPtr.Zero;
            if (_swApp != null)
            {
                try
                {
                    IFrame frame = _swApp.IFrameObject() as IFrame;
                    if (frame == null) frame = _swApp.Frame() as IFrame;
                    if (frame != null)
                    {
                        try
                        {
                            long h64 = frame.GetHWndx64();
                            if (h64 != 0L) hwnd = new IntPtr(h64);
                        }
                        catch { }

                        if (hwnd == IntPtr.Zero)
                        {
                            int rawHwnd = frame.GetHWnd();
                            if (rawHwnd != 0) hwnd = new IntPtr(rawHwnd);
                        }
                    }
                }
                catch { }
            }

            if (hwnd == IntPtr.Zero)
            {
                try { hwnd = Process.GetCurrentProcess().MainWindowHandle; } catch { }
            }
            return hwnd;
        }

        [ComVisible(true)]
        public bool BringSolidWorksToForeground()
        {
            try
            {
                IntPtr swHwnd = GetSolidWorksMainWindowHandle();
                if (swHwnd == IntPtr.Zero) return false;

                if (IsIconic(swHwnd))
                {
                    ShowWindow(swHwnd, 9); // SW_RESTORE
                }
                else
                {
                    ShowWindow(swHwnd, 5); // SW_SHOW
                }

                BringWindowToTop(swHwnd);
                IntPtr foreHwnd = GetForegroundWindow();
                if (foreHwnd != swHwnd)
                {
                    uint forePid;
                    uint foreThread = (foreHwnd != IntPtr.Zero) ? GetWindowThreadProcessId(foreHwnd, out forePid) : 0;
                    uint currentThread = GetCurrentThreadId();
                    if (foreThread != 0 && foreThread != currentThread)
                    {
                        AttachThreadInput(currentThread, foreThread, true);
                        SetForegroundWindow(swHwnd);
                        AttachThreadInput(currentThread, foreThread, false);
                    }
                    else
                    {
                        SetForegroundWindow(swHwnd);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                AddInLogger.Warn("AddIn", "BringSolidWorksToForeground failed: " + ex.Message);
                return false;
            }
        }

        private static List<string> SplitCsvConfigs(string configsCsv)
        {
            List<string> list = new List<string>();
            if (string.IsNullOrEmpty(configsCsv)) return list;
            string[] parts = configsCsv.Split(new char[] { '|', ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string trimmed = parts[i].Trim();
                if (!string.IsNullOrEmpty(trimmed) && !list.Contains(trimmed))
                {
                    list.Add(trimmed);
                }
            }
            return list;
        }

        private ModelDoc2 GetTargetAssemblyDoc(string preferredPath, bool activeOnlyPreferred)
        {
            if (_swApp == null) return null;

            if (!string.IsNullOrEmpty(preferredPath))
            {
                try
                {
                    ModelDoc2 byName = _swApp.GetOpenDocumentByName(preferredPath) as ModelDoc2;
                    if (byName != null && byName.GetType() == 2) return byName;
                }
                catch { }

                try
                {
                    object[] docs = _swApp.GetDocuments() as object[];
                    if (docs != null)
                    {
                        string prefLeaf = Path.GetFileName(preferredPath);
                        for (int i = 0; i < docs.Length; i++)
                        {
                            ModelDoc2 md = docs[i] as ModelDoc2;
                            if (md == null || md.GetType() != 2) continue;
                            string dp = md.GetPathName() ?? "";
                            string dt = md.GetTitle() ?? "";
                            if ((!string.IsNullOrEmpty(dp) && string.Equals(dp, preferredPath, StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(dt) && string.Equals(dt, prefLeaf, StringComparison.OrdinalIgnoreCase)))
                            {
                                return md;
                            }
                        }
                    }
                }
                catch { }
            }

            ModelDoc2 active = null;
            try
            {
                active = _swApp.IActiveDoc2;
                if (active == null) active = _swApp.ActiveDoc as ModelDoc2;
            }
            catch { }

            if (active != null && active.GetType() == 2) return active;
            if (activeOnlyPreferred && active != null) return active;

            try
            {
                object[] docs = _swApp.GetDocuments() as object[];
                if (docs != null)
                {
                    for (int i = 0; i < docs.Length; i++)
                    {
                        ModelDoc2 md = docs[i] as ModelDoc2;
                        if (md != null && md.GetType() == 2) return md;
                    }
                }
            }
            catch { }

            return active;
        }

        private string GetAssemblyMetadataJsonInternal(string preferredPath)
        {
            try
            {
                ModelDoc2 doc = GetTargetAssemblyDoc(preferredPath, false);
                if (doc == null || doc.GetType() != 2)
                {
                    return "{\"Ok\":false,\"Error\":\"NO_ACTIVE_ASSEMBLY\",\"Message\":\"В SolidWorks не открыт документ сборки (.sldasm).\"}";
                }
                return ExtractAssemblyMetadataJson(doc, true);
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "GetAssemblyMetadataJsonInternal failed: " + ex.Message, ex);
                return "{\"Ok\":false,\"Error\":\"EXCEPTION\",\"Message\":\"" + EscapeJson(ex.Message) + "\"}";
            }
        }

        private string GetAssemblySnapshotJsonInternal(string preferredPath, IList<string> selectedConfigs, bool compact)
        {
            try
            {
                ModelDoc2 doc = GetTargetAssemblyDoc(preferredPath, false);
                if (doc == null || doc.GetType() != 2)
                {
                    return compact
                        ? "{\"Ok\":false,\"Error\":\"NO_ACTIVE_ASSEMBLY\",\"Message\":\"В SolidWorks не открыт документ сборки (.sldasm).\"}"
                        : string.Empty;
                }
                return ExtractAssemblySnapshotJson(doc, selectedConfigs, compact);
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "GetAssemblySnapshotJsonInternal failed: " + ex.Message, ex);
                return compact
                    ? "{\"Ok\":false,\"Error\":\"EXCEPTION\",\"Message\":\"" + EscapeJson(ex.Message) + "\"}"
                    : string.Empty;
            }
        }

        private static string NormalizeFsPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string trimmed = path.Trim().Replace('/', '\\');
            try
            {
                if (Path.IsPathRooted(trimmed))
                {
                    trimmed = Path.GetFullPath(trimmed);
                }
            }
            catch { }
            return trimmed;
        }

        private sealed class BalloonLookupIndex
        {
            private readonly Dictionary<string, string> _byFileAndConfig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _byFileOnly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _byDesigAndName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _byDesigOnly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _byFileNameNoExt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public int ValidCount { get; private set; }

            public static BalloonLookupIndex Build(List<BalloonTargetItem> items)
            {
                BalloonLookupIndex idx = new BalloonLookupIndex();
                if (items == null) return idx;

                for (int i = 0; i < items.Count; i++)
                {
                    BalloonTargetItem it = items[i];
                    if (it == null) continue;
                    string pos = (it.Pos ?? "").Trim();
                    if (string.IsNullOrEmpty(pos)) continue;

                    idx.ValidCount++;
                    string normPath = NormalizeFsPath(it.FilePath);
                    string cfg = (it.Configuration ?? "").Trim();
                    string desig = (it.Designation ?? "").Trim();
                    string name = (it.Name ?? "").Trim();

                    if (!string.IsNullOrEmpty(normPath))
                    {
                        string fcKey = normPath + "||" + cfg;
                        if (!idx._byFileAndConfig.ContainsKey(fcKey))
                        {
                            idx._byFileAndConfig[fcKey] = pos;
                        }

                        string existingFilePos;
                        if (!idx._byFileOnly.TryGetValue(normPath, out existingFilePos))
                        {
                            idx._byFileOnly[normPath] = pos;
                        }
                        else if (existingFilePos != null && !string.Equals(existingFilePos, pos, StringComparison.Ordinal))
                        {
                            idx._byFileOnly[normPath] = null;
                        }

                        string fnNoExt = "";
                        try { fnNoExt = Path.GetFileNameWithoutExtension(normPath).Trim(); } catch { }
                        if (!string.IsNullOrEmpty(fnNoExt))
                        {
                            string existingFnPos;
                            if (!idx._byFileNameNoExt.TryGetValue(fnNoExt, out existingFnPos))
                            {
                                idx._byFileNameNoExt[fnNoExt] = pos;
                            }
                            else if (existingFnPos != null && !string.Equals(existingFnPos, pos, StringComparison.Ordinal))
                            {
                                idx._byFileNameNoExt[fnNoExt] = null;
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(desig) || !string.IsNullOrEmpty(name))
                    {
                        string dnKey = desig + "||" + name;
                        if (!idx._byDesigAndName.ContainsKey(dnKey))
                        {
                            idx._byDesigAndName[dnKey] = pos;
                        }
                    }

                    if (!string.IsNullOrEmpty(desig))
                    {
                        string existingDesigPos;
                        if (!idx._byDesigOnly.TryGetValue(desig, out existingDesigPos))
                        {
                            idx._byDesigOnly[desig] = pos;
                        }
                        else if (existingDesigPos != null && !string.Equals(existingDesigPos, pos, StringComparison.Ordinal))
                        {
                            idx._byDesigOnly[desig] = null;
                        }
                    }
                }

                return idx;
            }

            public bool TryMatchByFileAndConfig(string filePath, string configName, out string position)
            {
                position = "";
                string norm = NormalizeFsPath(filePath);
                if (string.IsNullOrEmpty(norm)) return false;
                string key = norm + "||" + (configName ?? "").Trim();
                return _byFileAndConfig.TryGetValue(key, out position) && !string.IsNullOrEmpty(position);
            }

            public bool TryMatchByFileOnly(string filePath, out string position)
            {
                position = "";
                string norm = NormalizeFsPath(filePath);
                if (string.IsNullOrEmpty(norm)) return false;
                string found;
                if (_byFileOnly.TryGetValue(norm, out found) && !string.IsNullOrEmpty(found))
                {
                    position = found;
                    return true;
                }
                return false;
            }

            public bool TryMatchByDesignationAndName(string designation, string name, out string position)
            {
                position = "";
                string d = (designation ?? "").Trim();
                string n = (name ?? "").Trim();
                if (string.IsNullOrEmpty(d) && string.IsNullOrEmpty(n)) return false;
                string key = d + "||" + n;
                return _byDesigAndName.TryGetValue(key, out position) && !string.IsNullOrEmpty(position);
            }

            public bool TryMatchByDesignationOnly(string designation, out string position)
            {
                position = "";
                string d = (designation ?? "").Trim();
                if (string.IsNullOrEmpty(d)) return false;
                string found;
                if (_byDesigOnly.TryGetValue(d, out found) && !string.IsNullOrEmpty(found))
                {
                    position = found;
                    return true;
                }
                return false;
            }

            public bool TryMatchByFileNameNoExt(string filePath, out string position)
            {
                position = "";
                if (string.IsNullOrEmpty(filePath)) return false;
                string fnNoExt = "";
                try { fnNoExt = Path.GetFileNameWithoutExtension(filePath.Trim()).Trim(); } catch { }
                if (string.IsNullOrEmpty(fnNoExt)) return false;
                string found;
                if (_byFileNameNoExt.TryGetValue(fnNoExt, out found) && !string.IsNullOrEmpty(found))
                {
                    position = found;
                    return true;
                }
                return false;
            }
        }

        private sealed class MissingBalloonItem
        {
            public string Pos = "";
            public string Designation = "";
            public string Name = "";
            public int OriginalIndex;
        }

        private static int CompareMissingItemsByPos(MissingBalloonItem a, MissingBalloonItem b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return -1;
            if (b == null) return 1;

            int numA, numB;
            bool isNumA = int.TryParse(a.Pos, out numA);
            bool isNumB = int.TryParse(b.Pos, out numB);
            if (isNumA && isNumB)
            {
                int cmpNum = numA.CompareTo(numB);
                if (cmpNum != 0) return cmpNum;
            }
            else if (isNumA != isNumB)
            {
                return isNumA ? -1 : 1;
            }
            else
            {
                int cmpStr = string.Compare(a.Pos, b.Pos, StringComparison.OrdinalIgnoreCase);
                if (cmpStr != 0) return cmpStr;
            }

            return a.OriginalIndex.CompareTo(b.OriginalIndex);
        }

        private static List<MissingBalloonItem> CollectMissingItems(List<BalloonTargetItem> items, HashSet<string> matchedPositions)
        {
            List<MissingBalloonItem> missing = new List<MissingBalloonItem>();
            if (items == null || items.Count == 0) return missing;

            HashSet<string> seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Count; i++)
            {
                BalloonTargetItem it = items[i];
                if (it == null) continue;

                string pos = (it.Pos ?? "").Trim();
                if (string.IsNullOrEmpty(pos)) continue;

                if (matchedPositions != null && matchedPositions.Contains(pos)) continue;

                string desig = (it.Designation ?? "").Trim();
                string name = (it.Name ?? "").Trim();
                string dedupKey = pos + "|" + desig + "|" + name;
                if (!seenKeys.Add(dedupKey)) continue;

                MissingBalloonItem mi = new MissingBalloonItem();
                mi.Pos = pos;
                mi.Designation = desig;
                mi.Name = name;
                mi.OriginalIndex = missing.Count;
                missing.Add(mi);
            }

            if (missing.Count > 1)
            {
                missing.Sort(CompareMissingItemsByPos);
            }

            return missing;
        }

        private static string BuildMissingItemsJson(List<MissingBalloonItem> missingItems)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("[");
            if (missingItems != null)
            {
                for (int i = 0; i < missingItems.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    MissingBalloonItem m = missingItems[i];
                    sb.Append("{\"Pos\":\"");
                    sb.Append(EscapeJson(m.Pos));
                    sb.Append("\",\"Designation\":\"");
                    sb.Append(EscapeJson(m.Designation));
                    sb.Append("\",\"Name\":\"");
                    sb.Append(EscapeJson(m.Name));
                    sb.Append("\"}");
                }
            }
            sb.Append("]");
            return sb.ToString();
        }

        private string UpdateDrawingBalloonsJsonInternal(string payloadJson)
        {
            try
            {
                if (_swApp == null)
                {
                    return "{\"Ok\":false,\"Error\":\"NO_DRAWING\",\"Message\":\"SolidWorks API недоступен.\"}";
                }

                if (string.IsNullOrEmpty(payloadJson))
                {
                    return "{\"Ok\":false,\"Error\":\"INVALID_PAYLOAD\",\"Message\":\"Пустой запрос обновления выносок.\"}";
                }

                UpdateBalloonPayload payload = ParseUpdateBalloonPayload(payloadJson);
                if (payload == null)
                {
                    return "{\"Ok\":false,\"Error\":\"INVALID_PAYLOAD\",\"Message\":\"Некорректный JSON-запрос для обновления выносок.\"}";
                }

                BalloonLookupIndex lookup = BalloonLookupIndex.Build(payload.Items);
                if (lookup.ValidCount == 0)
                {
                    return "{\"Ok\":false,\"Error\":\"NO_ITEMS\",\"Message\":\"В спецификации отсутствуют строки с назначенными номерами позиций.\"}";
                }

                ModelDoc2 drawingModel = FindTargetDrawingDocument(payload.DrawingPath, payload.AssemblyPath);
                if (drawingModel == null || drawingModel.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                {
                    return "{\"Ok\":false,\"Error\":\"NO_DRAWING\",\"Message\":\"В SolidWorks не найден активный или связанный открытый чертеж (.slddrw).\"}";
                }

                return UpdateBalloonsCore(drawingModel, payload, lookup);
            }
            catch (Exception ex)
            {
                AddInLogger.Error("Balloons", "UpdateDrawingBalloonsJsonInternal failed: " + ex.Message, ex);
                return "{\"Ok\":false,\"Error\":\"EXCEPTION\",\"Message\":\"" + EscapeJson(ex.Message) + "\"}";
            }
        }

        private string UpdateBalloonsCore(ModelDoc2 drawingModel, UpdateBalloonPayload payload, BalloonLookupIndex lookup)
        {
            string drawingPath = SafeGetModelPath(drawingModel);
            IDrawingDoc drawingDoc = (IDrawingDoc)drawingModel;
            string originalSheetName = SafeGetCurrentSheetName(drawingDoc);
            List<string> sheetNames = GetDrawingSheetNames(drawingDoc);
            Dictionary<string, CachedCompProps> propCache = new Dictionary<string, CachedCompProps>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> matchedPositions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            int inspected = 0;
            int updated = 0;
            int unchanged = 0;
            int unmatched = 0;

            try
            {
                for (int s = 0; s < sheetNames.Count; s++)
                {
                    string sheetName = sheetNames[s];
                    if (!string.IsNullOrEmpty(sheetName))
                    {
                        string curSheet = SafeGetCurrentSheetName(drawingDoc);
                        if (!string.Equals(curSheet, sheetName, StringComparison.Ordinal))
                        {
                            try
                            {
                                drawingDoc.ActivateSheet(sheetName);
                            }
                            catch (COMException exSheet)
                            {
                                AddInLogger.Warn("Balloons", "Could not activate sheet '" + sheetName + "': " + exSheet.Message);
                                continue;
                            }
                        }
                    }

                    ProcessActiveSheetBalloons(
                        drawingDoc,
                        lookup,
                        propCache,
                        matchedPositions,
                        ref inspected,
                        ref updated,
                        ref unchanged,
                        ref unmatched);
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(originalSheetName))
                {
                    try
                    {
                        string curSheet = SafeGetCurrentSheetName(drawingDoc);
                        if (!string.Equals(curSheet, originalSheetName, StringComparison.Ordinal))
                        {
                            drawingDoc.ActivateSheet(originalSheetName);
                        }
                    }
                    catch { }
                }
            }

            try { drawingModel.GraphicsRedraw2(); } catch { }

            if (payload.FromApp || payload.BringToFront)
            {
                BringSolidWorksToForeground();
            }

            List<MissingBalloonItem> missingItems = CollectMissingItems(payload.Items, matchedPositions);
            string missingJson = BuildMissingItemsJson(missingItems);

            string msg = string.Format(
                "Выноски чертежа обработаны: проверено {0}, обновлено {1}, без изменений {2}, не сопоставлено {3}.",
                inspected, updated, unchanged, unmatched);

            AddInLogger.Info("Balloons", string.Format(
                "UpdateDrawingBalloons completed on '{0}': inspected={1}, updated={2}, unchanged={3}, unmatched={4}, missing={5}",
                drawingPath, inspected, updated, unchanged, unmatched, missingItems.Count));

            return string.Format(
                "{{\"Ok\":true,\"DrawingPath\":\"{0}\",\"Inspected\":{1},\"Updated\":{2},\"Unchanged\":{3},\"Unmatched\":{4},\"MissingItems\":{5},\"Message\":\"{6}\"}}",
                EscapeJson(drawingPath), inspected, updated, unchanged, unmatched, missingJson, EscapeJson(msg));
        }

        private void ProcessActiveSheetBalloons(
            IDrawingDoc drawingDoc,
            BalloonLookupIndex lookup,
            Dictionary<string, CachedCompProps> propCache,
            HashSet<string> matchedPositions,
            ref int inspected,
            ref int updated,
            ref int unchanged,
            ref int unmatched)
        {
            IView currentView = null;
            try { currentView = drawingDoc.GetFirstView() as IView; } catch { }
            bool isSheetFormatView = true;

            while (currentView != null)
            {
                Array rawNotes = null;
                try { rawNotes = currentView.GetNotes() as Array; } catch { }
                if (rawNotes != null)
                {
                    foreach (object noteObj in rawNotes)
                    {
                        INote note = noteObj as INote;
                        if (note == null) continue;

                        bool isBomBalloon = SafeIsBomBalloon(note);
                        bool isManualBalloon = !isBomBalloon && !isSheetFormatView && SafeIsManualBalloon(note);
                        if (!isBomBalloon && !isManualBalloon) continue;

                        inspected++;

                        IComponent2 attachedComp = TryGetAttachedComponent(note, currentView);
                        string targetPosition = ResolveTargetPositionForBalloon(attachedComp, currentView, lookup, propCache);
                        if (string.IsNullOrEmpty(targetPosition))
                        {
                            unmatched++;
                            continue;
                        }

                        if (matchedPositions != null)
                        {
                            matchedPositions.Add(targetPosition.Trim());
                        }

                        if (isBomBalloon)
                        {
                            string currentUpper = SafeGetBomBalloonText(note, true);
                            if (string.Equals(currentUpper, targetPosition, StringComparison.Ordinal))
                            {
                                unchanged++;
                                continue;
                            }

                            int lowerStyle = SafeGetBomBalloonTextStyle(note, false);
                            string lowerText = SafeGetBomBalloonText(note, false);

                            try
                            {
                                bool setOk = note.SetBomBalloonText(
                                    (int)swBalloonTextContent_e.swBalloonTextCustom,
                                    targetPosition,
                                    lowerStyle,
                                    lowerText);

                                if (!setOk && lowerStyle != (int)swBalloonTextContent_e.swBalloonTextCustom && string.IsNullOrEmpty(lowerText))
                                {
                                    setOk = note.SetBomBalloonText(
                                        (int)swBalloonTextContent_e.swBalloonTextCustom,
                                        targetPosition,
                                        (int)swBalloonTextContent_e.swBalloonTextCustom,
                                        "");
                                }

                                if (setOk)
                                {
                                    updated++;
                                }
                                else
                                {
                                    unmatched++;
                                }
                            }
                            catch (COMException exSet)
                            {
                                AddInLogger.Warn("Balloons", "SetBomBalloonText failed for pos '" + targetPosition + "': " + exSet.Message);
                                unmatched++;
                            }
                        }
                        else
                        {
                            string currentText = SafeGetNoteText(note);
                            if (string.Equals(currentText, targetPosition, StringComparison.Ordinal))
                            {
                                unchanged++;
                                continue;
                            }

                            try
                            {
                                if (note.SetText(targetPosition))
                                {
                                    updated++;
                                }
                                else
                                {
                                    unmatched++;
                                }
                            }
                            catch (COMException exNote)
                            {
                                AddInLogger.Warn("Balloons", "SetText failed for manual balloon pos '" + targetPosition + "': " + exNote.Message);
                                unmatched++;
                            }
                        }
                    }
                }

                isSheetFormatView = false;
                try { currentView = currentView.GetNextView() as IView; } catch { currentView = null; }
            }
        }

        private string ResolveTargetPositionForBalloon(
            IComponent2 comp,
            IView view,
            BalloonLookupIndex lookup,
            Dictionary<string, CachedCompProps> propCache)
        {
            string filePath = "";
            string configName = "";
            ModelDoc2 compModel = null;

            if (comp != null)
            {
                filePath = SafeGetComponentPath(comp);
                configName = SafeGetComponentConfiguration(comp);
                compModel = SafeGetComponentModel(comp);
            }
            else if (view != null)
            {
                ModelDoc2 refDoc = null;
                try { refDoc = view.ReferencedDocument as ModelDoc2; } catch { }
                if (refDoc != null && refDoc.GetType() == (int)swDocumentTypes_e.swDocPART)
                {
                    compModel = refDoc;
                    filePath = SafeGetModelPath(refDoc);
                    try { configName = (view.ReferencedConfiguration ?? "").Trim(); } catch { }
                }
            }

            if (string.IsNullOrEmpty(filePath) && compModel == null)
            {
                return "";
            }

            string position;
            if (lookup.TryMatchByFileAndConfig(filePath, configName, out position))
            {
                return position;
            }

            if (lookup.TryMatchByFileOnly(filePath, out position))
            {
                return position;
            }

            if (compModel == null && !string.IsNullOrEmpty(filePath) && _swApp != null)
            {
                try { compModel = _swApp.GetOpenDocumentByName(filePath) as ModelDoc2; } catch { }
            }

            if (compModel != null)
            {
                string cacheKey = NormalizeFsPath(filePath) + "||" + configName;
                CachedCompProps props;
                if (!propCache.TryGetValue(cacheKey, out props))
                {
                    props = ReadComponentProperties(compModel, filePath, configName);
                    propCache[cacheKey] = props;
                }

                string effectiveName = (props.FileNameAsProductName && !string.IsNullOrEmpty(filePath))
                    ? Path.GetFileNameWithoutExtension(filePath)
                    : props.Name;

                if (lookup.TryMatchByDesignationAndName(props.Designation, effectiveName, out position))
                {
                    return position;
                }

                if (!string.Equals(effectiveName, props.Name, StringComparison.Ordinal) &&
                    lookup.TryMatchByDesignationAndName(props.Designation, props.Name, out position))
                {
                    return position;
                }

                if (lookup.TryMatchByDesignationOnly(props.Designation, out position))
                {
                    return position;
                }
            }

            if (lookup.TryMatchByFileNameNoExt(filePath, out position))
            {
                return position;
            }

            return "";
        }

        private ModelDoc2 FindTargetDrawingDocument(string drawingPath, string assemblyPath)
        {
            if (_swApp == null) return null;

            ModelDoc2 active = null;
            try
            {
                active = _swApp.IActiveDoc2;
                if (active == null) active = _swApp.ActiveDoc as ModelDoc2;
            }
            catch { }

            // 1. Active drawing
            if (active != null && active.GetType() == (int)swDocumentTypes_e.swDocDRAWING)
            {
                return active;
            }

            // 2. Explicit drawingPath if supplied & open
            if (!string.IsNullOrEmpty(drawingPath))
            {
                string normDrw = NormalizeFsPath(drawingPath);
                try
                {
                    ModelDoc2 direct = _swApp.GetOpenDocumentByName(drawingPath) as ModelDoc2;
                    if (direct != null && direct.GetType() == (int)swDocumentTypes_e.swDocDRAWING)
                    {
                        return direct;
                    }
                }
                catch { }

                try
                {
                    object[] openDocs = _swApp.GetDocuments() as object[];
                    if (openDocs != null)
                    {
                        string leaf = Path.GetFileName(normDrw);
                        for (int i = 0; i < openDocs.Length; i++)
                        {
                            ModelDoc2 md = openDocs[i] as ModelDoc2;
                            if (md == null || md.GetType() != (int)swDocumentTypes_e.swDocDRAWING) continue;
                            string dp = NormalizeFsPath(SafeGetModelPath(md));
                            string dt = (md.GetTitle() ?? "").Trim();
                            if ((!string.IsNullOrEmpty(dp) && string.Equals(dp, normDrw, StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(dt) && string.Equals(dt, leaf, StringComparison.OrdinalIgnoreCase)))
                            {
                                return md;
                            }
                        }
                    }
                }
                catch { }
            }

            string effectiveAsmPath = !string.IsNullOrEmpty(assemblyPath)
                ? assemblyPath.Trim()
                : (active != null && active.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY ? SafeGetModelPath(active) : "");

            if (string.IsNullOrEmpty(effectiveAsmPath))
            {
                return null;
            }

            // 3. Sibling .slddrw (<asm>.slddrw / <asm> СБ.slddrw / etc.)
            try
            {
                string dir = Path.GetDirectoryName(effectiveAsmPath);
                string fn = Path.GetFileNameWithoutExtension(effectiveAsmPath);
                if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(fn))
                {
                    string[] candidates = new string[]
                    {
                        Path.Combine(dir, fn + ".slddrw"),
                        Path.Combine(dir, fn + " СБ.slddrw"),
                        Path.Combine(dir, fn + "СБ.slddrw"),
                        Path.Combine(dir, fn + " SB.slddrw"),
                        Path.Combine(dir, fn + "SB.slddrw")
                    };
                    for (int i = 0; i < candidates.Length; i++)
                    {
                        try
                        {
                            ModelDoc2 sibDoc = _swApp.GetOpenDocumentByName(candidates[i]) as ModelDoc2;
                            if (sibDoc != null && sibDoc.GetType() == (int)swDocumentTypes_e.swDocDRAWING)
                            {
                                return sibDoc;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            // 4. Any open drawing whose views reference assemblyPath
            try
            {
                object[] openDocs = _swApp.GetDocuments() as object[];
                if (openDocs != null)
                {
                    string normAsm = NormalizeFsPath(effectiveAsmPath);
                    for (int i = 0; i < openDocs.Length; i++)
                    {
                        ModelDoc2 md = openDocs[i] as ModelDoc2;
                        if (md == null || md.GetType() != (int)swDocumentTypes_e.swDocDRAWING) continue;
                        if (DrawingReferencesModel(md, normAsm))
                        {
                            return md;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        private static bool DrawingReferencesModel(ModelDoc2 drawingModel, string normalizedAssemblyPath)
        {
            if (drawingModel == null || string.IsNullOrEmpty(normalizedAssemblyPath)) return false;
            try
            {
                IDrawingDoc drawingDoc = (IDrawingDoc)drawingModel;
                IView view = drawingDoc.GetFirstView() as IView;
                bool isSheetView = true;

                while (view != null)
                {
                    if (!isSheetView)
                    {
                        string refPath = "";
                        try { refPath = view.GetReferencedModelName(); } catch { }
                        if (string.IsNullOrEmpty(refPath))
                        {
                            try
                            {
                                ModelDoc2 refDoc = view.ReferencedDocument as ModelDoc2;
                                if (refDoc != null) refPath = SafeGetModelPath(refDoc);
                            }
                            catch { }
                        }

                        if (!string.IsNullOrEmpty(refPath) &&
                            string.Equals(NormalizeFsPath(refPath), normalizedAssemblyPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }

                    isSheetView = false;
                    view = view.GetNextView() as IView;
                }
            }
            catch { }
            return false;
        }

        private static IComponent2 TryGetAttachedComponent(INote note, IView view)
        {
            if (note == null) return null;
            try
            {
                IAnnotation ann = null;
                try { ann = note.GetAnnotation() as IAnnotation; } catch { }
                if (ann == null)
                {
                    try { ann = note.IGetAnnotation() as IAnnotation; } catch { }
                }

                if (ann != null)
                {
                    Array entities = null;
                    try { entities = ann.GetAttachedEntities3() as Array; } catch { }
                    if (entities == null || entities.Length == 0)
                    {
                        try { entities = ann.GetAttachedEntities2() as Array; } catch { }
                    }
                    if (entities == null || entities.Length == 0)
                    {
                        try { entities = ann.GetAttachedEntities() as Array; } catch { }
                    }

                    if (entities != null)
                    {
                        foreach (object entObj in entities)
                        {
                            if (entObj == null) continue;

                            IComponent2 directComp = entObj as IComponent2;
                            if (directComp != null) return directComp;

                            IDrawingComponent drawComp = entObj as IDrawingComponent;
                            if (drawComp != null)
                            {
                                try
                                {
                                    IComponent2 dcComp = drawComp.Component;
                                    if (dcComp != null) return dcComp;
                                }
                                catch { }
                            }

                            IEntity entity = entObj as IEntity;
                            if (entity != null)
                            {
                                IComponent2 c = null;
                                try { c = entity.GetComponent() as IComponent2; } catch { }
                                if (c == null)
                                {
                                    try { c = entity.IGetComponent2() as IComponent2; } catch { }
                                }
                                if (c == null && view != null)
                                {
                                    try
                                    {
                                        SolidWorks.Interop.sldworks.View swView = view as SolidWorks.Interop.sldworks.View;
                                        if (swView != null)
                                        {
                                            DrawingComponent dc = entity.GetDrawingComponent(swView);
                                            if (dc != null) c = dc.Component;
                                        }
                                    }
                                    catch { }
                                }
                                if (c != null) return c;
                            }
                        }
                    }
                }
            }
            catch { }

            return TryGetSingleVisibleComponent(view);
        }

        private static IComponent2 TryGetSingleVisibleComponent(IView view)
        {
            if (view == null) return null;
            try
            {
                object[] vis = view.GetVisibleComponents() as object[];
                if (vis == null || vis.Length == 0) return null;

                IComponent2 single = null;
                string singleKey = null;
                for (int i = 0; i < vis.Length; i++)
                {
                    IComponent2 c = vis[i] as IComponent2;
                    if (c == null) continue;

                    string p = NormalizeFsPath(SafeGetComponentPath(c));
                    string cfg = SafeGetComponentConfiguration(c);
                    string key = p + "||" + cfg;
                    if (single == null)
                    {
                        single = c;
                        singleKey = key;
                    }
                    else if (!string.Equals(singleKey, key, StringComparison.OrdinalIgnoreCase))
                    {
                        return null;
                    }
                }
                return single;
            }
            catch
            {
                return null;
            }
        }

        private static List<string> GetDrawingSheetNames(IDrawingDoc drawingDoc)
        {
            List<string> list = new List<string>();
            try
            {
                Array rawNames = drawingDoc.GetSheetNames() as Array;
                if (rawNames != null)
                {
                    foreach (object item in rawNames)
                    {
                        string name = item as string;
                        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(name.Trim()))
                        {
                            list.Add(name);
                        }
                    }
                }
            }
            catch { }

            if (list.Count == 0)
            {
                list.Add(SafeGetCurrentSheetName(drawingDoc));
            }
            return list;
        }

        private static string SafeGetCurrentSheetName(IDrawingDoc drawingDoc)
        {
            try
            {
                ISheet sheet = drawingDoc.GetCurrentSheet() as ISheet;
                if (sheet != null)
                {
                    return sheet.GetName() ?? "";
                }
            }
            catch { }
            return "";
        }

        private static bool SafeIsBomBalloon(INote note)
        {
            try { return note.IsBomBalloon(); }
            catch { return false; }
        }

        private static bool SafeIsManualBalloon(INote note)
        {
            try { return note.GetBalloonStyle() != (int)swBalloonStyle_e.swBS_None; }
            catch { return false; }
        }

        private static string SafeGetNoteText(INote note)
        {
            try
            {
                string txt = note.GetText();
                return txt != null ? txt.Trim() : "";
            }
            catch { return ""; }
        }

        private static string SafeGetBomBalloonText(INote note, bool upper)
        {
            try
            {
                string txt = note.GetBomBalloonText(upper);
                return txt != null ? txt.Trim() : "";
            }
            catch { return ""; }
        }

        private static int SafeGetBomBalloonTextStyle(INote note, bool upper)
        {
            try
            {
                int st = note.GetBomBalloonTextStyle(upper);
                return st >= 0 ? st : (int)swBalloonTextContent_e.swBalloonTextCustom;
            }
            catch
            {
                return (int)swBalloonTextContent_e.swBalloonTextCustom;
            }
        }

        private static string SafeGetComponentPath(IComponent2 comp)
        {
            try { return (comp.GetPathName() ?? "").Trim(); }
            catch { return ""; }
        }

        private static string SafeGetComponentConfiguration(IComponent2 comp)
        {
            try { return (comp.ReferencedConfiguration ?? "").Trim(); }
            catch { return ""; }
        }

        private static ModelDoc2 SafeGetComponentModel(IComponent2 comp)
        {
            try { return comp.GetModelDoc2() as ModelDoc2; }
            catch { return null; }
        }

        private static string SafeGetModelPath(ModelDoc2 doc)
        {
            if (doc == null) return "";
            try { return (doc.GetPathName() ?? "").Trim(); }
            catch { return ""; }
        }

        public SwAddin()
        {
            AddInLogger.Info("AddIn", "SwAddin COM instance instantiated. Host Process: " +
                Process.GetCurrentProcess().ProcessName + " (PID: " + Process.GetCurrentProcess().Id + ")");
        }

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            try
            {
                string clsid = t.GUID.ToString("B");
                AddInLogger.Info("Registry", "RegisterFunction invoked for CLSID: " + clsid);

                // 1. SolidWorks CATID_SWAddins Implemented Category
                using (RegistryKey catKey = Registry.ClassesRoot.CreateSubKey(@"CLSID\" + clsid + @"\Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}")) { }

                // 2. SolidWorks AddIns key in HKLM
                try
                {
                    using (RegistryKey hklm = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\SolidWorks\AddIns\" + clsid))
                    {
                        if (hklm != null)
                        {
                            hklm.SetValue("", 1, RegistryValueKind.DWord);
                            hklm.SetValue("Title", "SW-Specification", RegistryValueKind.String);
                            hklm.SetValue("Description", "Редактор и генератор спецификаций ГОСТ", RegistryValueKind.String);
                        }
                    }
                }
                catch (Exception exHklm)
                {
                    AddInLogger.Warn("Registry", "Could not write HKLM AddIns key (non-elevated): " + exHklm.Message);
                }

                // 3. SolidWorks AddIns key in HKCU
                try
                {
                    using (RegistryKey hkcu = Registry.CurrentUser.CreateSubKey(@"Software\SolidWorks\AddIns\" + clsid))
                    {
                        if (hkcu != null)
                        {
                            hkcu.SetValue("", 1, RegistryValueKind.DWord);
                            hkcu.SetValue("Title", "SW-Specification", RegistryValueKind.String);
                            hkcu.SetValue("Description", "Редактор и генератор спецификаций ГОСТ", RegistryValueKind.String);
                        }
                    }
                    using (RegistryKey hkcuStartup = Registry.CurrentUser.CreateSubKey(@"Software\SolidWorks\AddInsStartup\" + clsid))
                    {
                        if (hkcuStartup != null)
                        {
                            hkcuStartup.SetValue("", 1, RegistryValueKind.DWord);
                        }
                    }
                }
                catch (Exception exHkcu)
                {
                    AddInLogger.Warn("Registry", "Could not write HKCU AddIns key: " + exHkcu.Message);
                }

                AddInLogger.Info("Registry", "RegisterFunction completed successfully.");
            }
            catch (Exception ex)
            {
                AddInLogger.Error("Registry", "FATAL error in RegisterFunction", ex);
            }
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            try
            {
                string clsid = t.GUID.ToString("B");
                AddInLogger.Info("Registry", "UnregisterFunction invoked for CLSID: " + clsid);
                try { Registry.ClassesRoot.DeleteSubKeyTree(@"CLSID\" + clsid, false); } catch { }
                try { Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\AddIns\" + clsid, false); } catch { }
                try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\SolidWorks\AddIns\" + clsid, false); } catch { }
                try
                {
                    using (RegistryKey hkcuStartup = Registry.CurrentUser.OpenSubKey(@"Software\SolidWorks\AddInsStartup", true))
                    {
                        if (hkcuStartup != null) hkcuStartup.DeleteValue(clsid, false);
                    }
                }
                catch { }
                AddInLogger.Info("Registry", "UnregisterFunction completed successfully.");
            }
            catch (Exception ex)
            {
                AddInLogger.Error("Registry", "Error in UnregisterFunction", ex);
            }
        }

        public bool ConnectToSW([MarshalAs(UnmanagedType.IDispatch)] object ThisSW, int Cookie)
        {
            AddInLogger.Info("AddIn", ">>> ConnectToSW called. Cookie=" + Cookie + ", ThisSW=" + (ThisSW != null ? "Valid (NonNull)" : "NULL"));
            _swApp = ThisSW as ISldWorks;
            _cookie = Cookie;

            if (_swApp == null)
            {
                AddInLogger.Error("AddIn", "ConnectToSW FAILED: ThisSW is null or cannot be cast to ISldWorks.");
                return false;
            }

            try
            {
                // Диагностика SolidWorks
                try
                {
                    string rev = _swApp.RevisionNumber();
                    AddInLogger.Info("AddIn", "Connected to SolidWorks. RevisionNumber: " + rev);
                }
                catch (Exception exRev)
                {
                    AddInLogger.Warn("AddIn", "Could not query RevisionNumber: " + exRev.Message);
                }

                try
                {
                    ModelDoc2 doc = _swApp.IActiveDoc2;
                    if (doc == null) doc = _swApp.ActiveDoc as ModelDoc2;
                    if (doc != null)
                    {
                        AddInLogger.Info("AddIn", string.Format("Active document at connect: Type={0}, Title='{1}', Path='{2}'",
                            doc.GetType(), doc.GetTitle(), doc.GetPathName()));
                    }
                    else
                    {
                        AddInLogger.Info("AddIn", "Active document at connect: None (no open document).");
                    }
                }
                catch (Exception exDoc)
                {
                    AddInLogger.Warn("AddIn", "Could not query ActiveDoc: " + exDoc.Message);
                }

                // 1. Регистрация интерфейса обратных вызовов (строго типизированный NoPIA COM RCW)
                bool cbSuccess = false;
                try
                {
                    cbSuccess = _swApp.SetAddinCallbackInfo2(0L, this, _cookie);
                    AddInLogger.Info("AddIn", "SetAddinCallbackInfo2 result: " + cbSuccess);
                }
                catch (Exception exCb2)
                {
                    AddInLogger.Warn("AddIn", "SetAddinCallbackInfo2 threw: " + exCb2.Message + ", falling back to SetAddinCallbackInfo(int)...");
                    try
                    {
                        cbSuccess = _swApp.SetAddinCallbackInfo(0, this, _cookie);
                        AddInLogger.Info("AddIn", "SetAddinCallbackInfo result: " + cbSuccess);
                    }
                    catch (Exception exCb1)
                    {
                        AddInLogger.Error("AddIn", "SetAddinCallbackInfo threw: " + exCb1.Message, exCb1);
                    }
                }

                // 2. Получение диспетчера команд
                ICommandManager mgr = null;
                try
                {
                    mgr = (ICommandManager)_swApp.GetCommandManager(_cookie);
                    _cmdMgr = mgr;
                    AddInLogger.Info("AddIn", "GetCommandManager returned: " + (mgr != null ? "Valid (NonNull)" : "NULL"));
                }
                catch (Exception exMgr)
                {
                    AddInLogger.Error("AddIn", "GetCommandManager threw: " + exMgr.Message, exMgr);
                    return false;
                }

                if (mgr != null)
                {
                    // Предварительное удаление старых групп для предотвращения swCreateCommandGroup_AlreadyExists (errors=1)
                    try
                    {
                        mgr.RemoveCommandGroup2(2026, true);
                        mgr.RemoveCommandGroup2(CommandGroupId, true);
                    }
                    catch { }

                    // В SolidWorks API Title задается как "SW-Спецификация".
                    // Свойство HasMenu = true автоматически размещает подменю в системном меню "Инструменты".
                    int errors = 0;
                    ICommandGroup cmdGroup = null;
                    try
                    {
                        cmdGroup = mgr.CreateCommandGroup2(
                            CommandGroupId,
                            "SW-Спецификация",
                            "Редактор и генератор спецификаций",
                            "Редактор и генератор спецификаций ГОСТ",
                            -1,
                            true,
                            ref errors);
                        AddInLogger.Info("AddIn", string.Format("CreateCommandGroup2 returned: {0}, errors={1}",
                            cmdGroup != null ? "Valid" : "NULL", errors));
                    }
                    catch (Exception exGroup)
                    {
                        AddInLogger.Error("AddIn", "CreateCommandGroup2 threw: " + exGroup.Message, exGroup);
                    }

                    if (cmdGroup != null)
                    {
                        cmdGroup.HasMenu = true;
                        cmdGroup.HasToolbar = false;

                        // 0. Передать данные в спецификацию (Главная кнопка интеграции)
                        int c0 = cmdGroup.AddCommandItem2(
                            "Передать данные в спецификацию",
                            -1,
                            "Считать состав и свойства активной модели и передать в спецификацию",
                            "Передать в спецификацию",
                            -1,
                            "TransferDataToSpecification",
                            "", // Без EnableMethod для исключения CHECKS_ENABLE сбоев
                            0,
                            (int)swCommandItemType_e.swMenuItem);
                        AddInLogger.Info("AddIn", "AddCommandItem2(TransferDataToSpecification) returned: " + c0);

                        // 1. Открыть спецификацию
                        int c1 = cmdGroup.AddCommandItem2(
                            "Открыть спецификацию...",
                            -1,
                            "Открыть существующую спецификацию (.swspec) или окно редактора",
                            "Открыть спецификацию",
                            -1,
                            "OpenSpecification",
                            "", // Без EnableMethod для исключения CHECKS_ENABLE сбоев
                            1,
                            (int)swCommandItemType_e.swMenuItem);
                        AddInLogger.Info("AddIn", "AddCommandItem2(OpenSpecification) returned: " + c1);

                        // 2. Обновить позиции в чертеже
                        int c2 = cmdGroup.AddCommandItem2(
                            "Обновить позиции в чертеже",
                            -1,
                            "Расставить или обновить позиции в активном чертеже",
                            "Обновить позиции в чертеже",
                            -1,
                            "UpdateBOMPositions",
                            "", // Без EnableMethod для исключения CHECKS_ENABLE сбоев
                            2,
                            (int)swCommandItemType_e.swMenuItem);
                        AddInLogger.Info("AddIn", "AddCommandItem2(UpdateBOMPositions) returned: " + c2);

                        // 3. Журнал работы (логи)
                        int c3 = cmdGroup.AddCommandItem2(
                            "Журнал работы (логи)...",
                            -1,
                            "Открыть каталог и журнал работы надстройки для диагностики",
                            "Журнал работы (логи)",
                            -1,
                            "OpenDiagnosticLogs",
                            "",
                            3,
                            (int)swCommandItemType_e.swMenuItem);
                        AddInLogger.Info("AddIn", "AddCommandItem2(OpenDiagnosticLogs) returned: " + c3);

                        bool act = cmdGroup.Activate();
                        AddInLogger.Info("AddIn", "cmdGroup.Activate returned: " + act);
                    }
                }

                // 3. Запуск внутрипроцессного Named Pipe сервера для мгновенного IPC с SWSpec.App
                try
                {
                    _uiThreadId = Thread.CurrentThread.ManagedThreadId;
                    _uiDispatcher = new Control();
                    IntPtr dummyHwnd = _uiDispatcher.Handle;
                    StartPipeServer();
                }
                catch (Exception exPipe)
                {
                    AddInLogger.Warn("AddIn", "Could not start Named Pipe server: " + exPipe.Message);
                }

                // Фиксация активного состояния надстройки в реестре и heartbeat-файле
                try
                {
                    using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(@"Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}"))
                    {
                        if (rk != null)
                        {
                            rk.SetValue("RuntimeActive", 1, RegistryValueKind.DWord);
                            rk.SetValue("RuntimePid", Process.GetCurrentProcess().Id, RegistryValueKind.DWord);
                            rk.SetValue("RuntimeVersion", "1.0.0", RegistryValueKind.String);
                            rk.SetValue("RuntimePipe", _activePipeName, RegistryValueKind.String);
                        }
                    }
                    string dir = AddInLogger.PrimaryLogDirectory;
                    if (!string.IsNullOrEmpty(dir))
                    {
                        File.WriteAllText(Path.Combine(dir, "addin.active"), "PID:" + Process.GetCurrentProcess().Id + " PIPE:" + _activePipeName + " TIME:" + DateTime.Now.ToString("o"));
                    }
                }
                catch { }

                AddInLogger.Info("AddIn", "<<< ConnectToSW completed successfully.");
                return true;
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "FATAL EXCEPTION in ConnectToSW", ex);
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            AddInLogger.Info("AddIn", ">>> DisconnectFromSW called.");
            try
            {
                StopPipeServer();

                // Сброс активного состояния
                try
                {
                    using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(@"Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}"))
                    {
                        if (rk != null)
                        {
                            rk.SetValue("RuntimeActive", 0, RegistryValueKind.DWord);
                        }
                    }
                    string dir = AddInLogger.PrimaryLogDirectory;
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string activeFile = Path.Combine(dir, "addin.active");
                        if (File.Exists(activeFile)) File.Delete(activeFile);
                    }
                }
                catch { }

                if (_cmdMgr != null)
                {
                    try
                    {
                        _cmdMgr.RemoveCommandGroup2(CommandGroupId, true);
                        _cmdMgr.RemoveCommandGroup2(2026, true);
                        AddInLogger.Info("AddIn", "RemoveCommandGroup2 succeeded.");
                    }
                    catch (Exception exRm)
                    {
                        AddInLogger.Warn("AddIn", "RemoveCommandGroup2 threw: " + exRm.Message);
                    }
                    _cmdMgr = null;
                }

                if (_uiDispatcher != null)
                {
                    try { _uiDispatcher.Dispose(); } catch { }
                    _uiDispatcher = null;
                }

                _swApp = null;
                GC.Collect();
                AddInLogger.Info("AddIn", "<<< DisconnectFromSW completed successfully.");
                return true;
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "EXCEPTION in DisconnectFromSW", ex);
                return false;
            }
        }

        private void StartPipeServer()
        {
            if (_pipeRunning) return;
            _activePipeName = BasePipeName;
            _pipeRunning = true;
            _pipeThread = new Thread(new ThreadStart(PipeServerLoop));
            _pipeThread.IsBackground = true;
            _pipeThread.Name = "SWSpecAddInPipeServer";
            _pipeThread.Start();
            AddInLogger.Info("Pipe", "Named Pipe server thread started on \\\\.\\pipe\\" + _activePipeName);
        }

        private void StopPipeServer()
        {
            _pipeRunning = false;
            try
            {
                if (!string.IsNullOrEmpty(_activePipeName))
                {
                    using (NamedPipeClientStream wake = new NamedPipeClientStream(".", _activePipeName, PipeDirection.InOut))
                    {
                        wake.Connect(80);
                    }
                }
            }
            catch { }

            try
            {
                if (_pipeThread != null && _pipeThread.IsAlive)
                {
                    _pipeThread.Join(300);
                }
            }
            catch { }
            _pipeThread = null;
        }

        private static PipeSecurity BuildPipeSecurity()
        {
            try
            {
                PipeSecurity ps = new PipeSecurity();
                SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser != null)
                {
                    ps.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
                }
                SecurityIdentifier authUsers = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
                ps.AddAccessRule(new PipeAccessRule(authUsers, PipeAccessRights.ReadWrite, AccessControlType.Allow));
                return ps;
            }
            catch
            {
                return null;
            }
        }

        private void PipeServerLoop()
        {
            PipeSecurity ps = BuildPipeSecurity();
            bool switchedToPidPipe = false;

            while (_pipeRunning)
            {
                NamedPipeServerStream server = null;
                try
                {
                    if (ps != null)
                    {
                        server = new NamedPipeServerStream(
                            _activePipeName,
                            PipeDirection.InOut,
                            4,
                            PipeTransmissionMode.Byte,
                            PipeOptions.None,
                            4096,
                            65536,
                            ps);
                    }
                    else
                    {
                        server = new NamedPipeServerStream(_activePipeName, PipeDirection.InOut, 4);
                    }
                }
                catch (IOException)
                {
                    if (!switchedToPidPipe)
                    {
                        switchedToPidPipe = true;
                        _activePipeName = BasePipeName + "_" + Process.GetCurrentProcess().Id;
                        try
                        {
                            using (RegistryKey rk = Registry.CurrentUser.CreateSubKey(@"Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}"))
                            {
                                if (rk != null) rk.SetValue("RuntimePipe", _activePipeName, RegistryValueKind.String);
                            }
                        }
                        catch { }
                        continue;
                    }
                    Thread.Sleep(250);
                    continue;
                }
                catch (Exception exCreate)
                {
                    AddInLogger.Warn("Pipe", "Pipe creation failed: " + exCreate.Message);
                    Thread.Sleep(500);
                    continue;
                }

                try
                {
                    server.WaitForConnection();
                    if (!_pipeRunning) break;

                    string requestLine = null;
                    using (StreamReader reader = new StreamReader(server, Encoding.UTF8, true, 4096, true))
                    {
                        requestLine = reader.ReadLine();
                    }

                    string responseJson = HandlePipeRequest(requestLine);
                    byte[] payload = Encoding.UTF8.GetBytes(responseJson + "\n");
                    server.Write(payload, 0, payload.Length);
                    server.Flush();
                    try { server.WaitForPipeDrain(); } catch { }
                }
                catch (Exception exReq)
                {
                    if (_pipeRunning)
                    {
                        AddInLogger.Warn("Pipe", "Pipe request handling error: " + exReq.Message);
                    }
                }
                finally
                {
                    try { server.Disconnect(); } catch { }
                    try { server.Dispose(); } catch { }
                }
            }
        }

        private string HandlePipeRequest(string requestLine)
        {
            if (string.IsNullOrEmpty(requestLine))
            {
                return "{\"Ok\":false,\"Error\":\"EMPTY_REQUEST\"}";
            }

            string trimmed = requestLine.Trim().TrimStart('\uFEFF');
            string cmd = "";
            string preferredPath = "";
            List<string> configs = new List<string>();
            string pipePayload = trimmed;

            if (trimmed.StartsWith("{"))
            {
                ParseTopLevelPipeEnvelope(trimmed, out cmd, out preferredPath, out configs);
            }
            else
            {
                string[] parts = trimmed.Split('|');
                cmd = parts[0].Trim();
                if (parts.Length > 1) preferredPath = parts[1].Trim();
                if (parts.Length > 2) configs = SplitCsvConfigs(parts[2]);
                if (parts.Length > 1)
                {
                    int firstBar = trimmed.IndexOf('|');
                    if (firstBar >= 0 && firstBar + 1 < trimmed.Length)
                    {
                        pipePayload = trimmed.Substring(firstBar + 1).Trim();
                    }
                }
            }

            string cmdUpper = (cmd ?? "").ToUpperInvariant();
            if (cmdUpper == "PING")
            {
                return "{\"Ok\":true,\"Version\":\"1.0.0\",\"Pid\":" + Process.GetCurrentProcess().Id + "}";
            }

            if (cmdUpper == "GET_METADATA")
            {
                return ExecuteOnSwUiThread(delegate
                {
                    return GetAssemblyMetadataJsonInternal(preferredPath);
                }, 15000);
            }

            if (cmdUpper == "GET_SNAPSHOT")
            {
                return ExecuteOnSwUiThread(delegate
                {
                    return GetAssemblySnapshotJsonInternal(preferredPath, configs, true);
                }, 45000);
            }

            if (cmdUpper == "UPDATE_BALLOONS")
            {
                return ExecuteOnSwUiThread(delegate
                {
                    return UpdateDrawingBalloonsJsonInternal(pipePayload);
                }, 30000);
            }

            if (cmdUpper == "BRING_TO_FRONT")
            {
                return ExecuteOnSwUiThread(delegate
                {
                    bool brought = BringSolidWorksToForeground();
                    return brought ? "{\"Ok\":true}" : "{\"Ok\":false,\"Error\":\"HWND_NOT_FOUND\"}";
                }, 5000);
            }

            return "{\"Ok\":false,\"Error\":\"UNKNOWN_COMMAND\",\"Message\":\"" + EscapeJson(cmd) + "\"}";
        }

        private delegate string StringAction();

        private string ExecuteOnSwUiThread(StringAction action, int timeoutMs)
        {
            if (Thread.CurrentThread.ManagedThreadId == _uiThreadId || _uiDispatcher == null || _uiDispatcher.IsDisposed || !_uiDispatcher.IsHandleCreated)
            {
                return action();
            }

            string result = null;
            Exception captured = null;
            using (ManualResetEvent done = new ManualResetEvent(false))
            {
                try
                {
                    _uiDispatcher.BeginInvoke(new MethodInvoker(delegate
                    {
                        try
                        {
                            result = action();
                        }
                        catch (Exception ex)
                        {
                            captured = ex;
                        }
                        finally
                        {
                            try { done.Set(); } catch { }
                        }
                    }));

                    if (!done.WaitOne(timeoutMs))
                    {
                        return "{\"Ok\":false,\"Error\":\"SW_BUSY\",\"Message\":\"SolidWorks занят или открыто диалоговое окно.\"}";
                    }
                }
                catch (Exception exInvoke)
                {
                    return "{\"Ok\":false,\"Error\":\"UI_DISPATCH_FAILED\",\"Message\":\"" + EscapeJson(exInvoke.Message) + "\"}";
                }
            }

            if (captured != null)
            {
                return "{\"Ok\":false,\"Error\":\"EXCEPTION\",\"Message\":\"" + EscapeJson(captured.Message) + "\"}";
            }

            return result ?? "{\"Ok\":false,\"Error\":\"EMPTY_RESULT\"}";
        }

        public void TransferDataToSpecification()
        {
            try
            {
                AddInLogger.Info("AddIn", "TransferDataToSpecification command invoked by user.");
                if (_swApp == null)
                {
                    MessageBox.Show("SolidWorks API недоступен.", "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                ModelDoc2 doc = GetTargetAssemblyDoc("", true);

                if (doc == null)
                {
                    MessageBox.Show("В SolidWorks не открыт документ сборки (.sldasm).\nПожалуйста, откройте сборку и повторите попытку.",
                        "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (doc.GetType() != 2) // swDocASSEMBLY = 2
                {
                    MessageBox.Show("Активный документ не является сборкой SolidWorks (.sldasm).\nСпецификация составляется только для сборочных единиц.",
                        "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string localApp = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
                string swspecDir = Path.Combine(localApp, "SWSpec");
                if (!Directory.Exists(swspecDir)) Directory.CreateDirectory(swspecDir);
                string transferPath = Path.Combine(swspecDir, "cad_transfer.json");

                Stopwatch sw = Stopwatch.StartNew();
                string transferJson = ExtractAssemblySnapshotJson(doc, null, false);
                WriteFileAtomic(transferPath, transferJson);
                sw.Stop();
                AddInLogger.Info("AddIn", "Successfully extracted and saved assembly snapshot to: " + transferPath + " (" + sw.ElapsedMilliseconds + " ms)");

                string exe = FindSWSpecExe();
                if (!string.IsNullOrEmpty(exe))
                {
                    string args = "--load-transfer \"" + transferPath + "\"";
                    ProcessStartInfo psi = new ProcessStartInfo(exe, args)
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe)
                    };
                    Process p = Process.Start(psi);
                    AddInLogger.Info("AddIn", "Started SWSpec with " + args + ". PID=" + (p != null ? p.Id : -1));
                }
                else
                {
                    MessageBox.Show("Исполняемый файл SWSpec.exe не найден.\nПроверьте установку программы в C:\\Program Files\\SWSpec",
                        "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "EXCEPTION in TransferDataToSpecification", ex);
                MessageBox.Show("Ошибка передачи данных в спецификацию: " + ex.Message,
                    "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void WriteFileAtomic(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, System.Text.Encoding.UTF8);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch
            {
                File.WriteAllText(path, content, System.Text.Encoding.UTF8);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32)
                        {
                            sb.AppendFormat("\\u{0:X4}", (int)ch);
                        }
                        else
                        {
                            sb.Append(ch);
                        }
                        break;
                }
            }
            return sb.ToString();
        }

        private static string ReadJsonStringProperty(string json, string propName)
        {
            int idx = FindJsonPropertyValueStart(json, propName);
            if (idx < 0 || idx >= json.Length || json[idx] != '"') return "";
            int endIdx;
            return ParseJsonStringAt(json, idx, out endIdx);
        }

        private static List<string> ReadJsonStringArrayProperty(string json, string propName)
        {
            List<string> list = new List<string>();
            int idx = FindJsonPropertyValueStart(json, propName);
            if (idx < 0 || idx >= json.Length || json[idx] != '[') return list;
            int i = idx + 1;
            while (i < json.Length)
            {
                while (i < json.Length && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
                if (i >= json.Length || json[i] == ']') break;
                if (json[i] == '"')
                {
                    int nextIdx;
                    string item = ParseJsonStringAt(json, i, out nextIdx);
                    if (!string.IsNullOrEmpty(item) && !list.Contains(item)) list.Add(item);
                    i = nextIdx;
                }
                else
                {
                    i++;
                }
            }
            return list;
        }

        private static int FindJsonPropertyValueStart(string json, string propName)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(propName)) return -1;
            string needle = "\"" + propName + "\"";
            int pos = 0;
            while (pos < json.Length)
            {
                int found = json.IndexOf(needle, pos, StringComparison.Ordinal);
                if (found < 0) return -1;
                int after = found + needle.Length;
                while (after < json.Length && char.IsWhiteSpace(json[after])) after++;
                if (after < json.Length && json[after] == ':')
                {
                    after++;
                    while (after < json.Length && char.IsWhiteSpace(json[after])) after++;
                    return after;
                }
                pos = found + needle.Length;
            }
            return -1;
        }

        private static string ParseJsonStringAt(string json, int quoteIndex, out int endIndex)
        {
            StringBuilder sb = new StringBuilder();
            int i = quoteIndex + 1;
            while (i < json.Length)
            {
                char c = json[i++];
                if (c == '"')
                {
                    endIndex = i;
                    return sb.ToString();
                }
                if (c == '\\' && i < json.Length)
                {
                    char esc = json[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 <= json.Length)
                            {
                                string hex = json.Substring(i, 4);
                                int code;
                                if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out code))
                                {
                                    sb.Append((char)code);
                                }
                                i += 4;
                            }
                            break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            endIndex = i;
            return sb.ToString();
        }

        private static void SkipJsonWhitespace(string json, ref int pos)
        {
            while (pos < json.Length && char.IsWhiteSpace(json[pos])) pos++;
        }

        private static string ReadJsonTokenString(string json, ref int pos)
        {
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length) return "";
            if (json[pos] == '"')
            {
                int endIdx;
                string s = ParseJsonStringAt(json, pos, out endIdx);
                pos = endIdx;
                return s;
            }
            int start = pos;
            while (pos < json.Length && json[pos] != ',' && json[pos] != '}' && json[pos] != ']' && !char.IsWhiteSpace(json[pos]))
            {
                pos++;
            }
            string raw = json.Substring(start, pos - start);
            if (string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase)) return "";
            return raw;
        }

        private static void SkipJsonValue(string json, ref int pos)
        {
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length) return;

            char c = json[pos];
            if (c == '"')
            {
                int endIdx;
                ParseJsonStringAt(json, pos, out endIdx);
                pos = endIdx;
                return;
            }

            if (c == '{' || c == '[')
            {
                int depth = 0;
                while (pos < json.Length)
                {
                    char ch = json[pos];
                    if (ch == '"')
                    {
                        int endIdx;
                        ParseJsonStringAt(json, pos, out endIdx);
                        pos = endIdx;
                        continue;
                    }
                    if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']')
                    {
                        depth--;
                        pos++;
                        if (depth <= 0) return;
                        continue;
                    }
                    pos++;
                }
                return;
            }

            while (pos < json.Length && json[pos] != ',' && json[pos] != '}' && json[pos] != ']')
            {
                pos++;
            }
        }

        private static List<string> ReadJsonStringArrayAt(string json, ref int pos)
        {
            List<string> list = new List<string>();
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length || json[pos] != '[')
            {
                SkipJsonValue(json, ref pos);
                return list;
            }

            pos++; // '['
            while (pos < json.Length)
            {
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == ']') { pos++; break; }
                if (json[pos] == ',') { pos++; continue; }

                if (json[pos] == '"')
                {
                    string item = ReadJsonTokenString(json, ref pos);
                    if (!string.IsNullOrEmpty(item) && !list.Contains(item)) list.Add(item);
                }
                else
                {
                    SkipJsonValue(json, ref pos);
                }
            }
            return list;
        }

        private static void ParseTopLevelPipeEnvelope(string json, out string cmd, out string preferredPath, out List<string> configs)
        {
            cmd = "";
            preferredPath = "";
            configs = new List<string>();
            if (string.IsNullOrEmpty(json)) return;

            int pos = 0;
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length || json[pos] != '{') return;
            pos++;

            while (pos < json.Length)
            {
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == '}') { pos++; break; }
                if (json[pos] == ',') { pos++; continue; }
                if (json[pos] != '"') { SkipJsonValue(json, ref pos); continue; }

                string key = ReadJsonTokenString(json, ref pos);
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length || json[pos] != ':') break;
                pos++;
                SkipJsonWhitespace(json, ref pos);

                if (string.Equals(key, "cmd", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(key, "action", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(cmd)))
                {
                    cmd = ReadJsonTokenString(json, ref pos);
                }
                else if (string.Equals(key, "preferredPath", StringComparison.OrdinalIgnoreCase))
                {
                    preferredPath = ReadJsonTokenString(json, ref pos);
                }
                else if (string.Equals(key, "configs", StringComparison.OrdinalIgnoreCase))
                {
                    configs = ReadJsonStringArrayAt(json, ref pos);
                }
                else
                {
                    SkipJsonValue(json, ref pos);
                }
            }
        }

        private sealed class BalloonSourceRef
        {
            public string FilePath = "";
            public string Configuration = "";
        }

        private sealed class BalloonTargetItem
        {
            public string Pos = "";
            public string Designation = "";
            public string Name = "";
            public string FilePath = "";
            public string Configuration = "";
        }

        private sealed class UpdateBalloonPayload
        {
            public string DrawingPath = "";
            public string AssemblyPath = "";
            public bool FromApp = false;
            public bool BringToFront = false;
            public List<BalloonTargetItem> Items = new List<BalloonTargetItem>();
        }

        private static List<BalloonSourceRef> ParseBalloonSourcesArray(string json, ref int pos)
        {
            List<BalloonSourceRef> list = new List<BalloonSourceRef>();
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length || json[pos] != '[')
            {
                SkipJsonValue(json, ref pos);
                return list;
            }

            pos++; // '['
            while (pos < json.Length)
            {
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == ']') { pos++; break; }
                if (json[pos] == ',') { pos++; continue; }
                if (json[pos] != '{') { SkipJsonValue(json, ref pos); continue; }

                pos++; // '{'
                BalloonSourceRef src = new BalloonSourceRef();
                while (pos < json.Length)
                {
                    SkipJsonWhitespace(json, ref pos);
                    if (pos >= json.Length) break;
                    if (json[pos] == '}') { pos++; break; }
                    if (json[pos] == ',') { pos++; continue; }
                    if (json[pos] != '"') { SkipJsonValue(json, ref pos); continue; }

                    string k = ReadJsonTokenString(json, ref pos);
                    SkipJsonWhitespace(json, ref pos);
                    if (pos >= json.Length || json[pos] != ':') break;
                    pos++;
                    SkipJsonWhitespace(json, ref pos);

                    if (string.Equals(k, "filePath", StringComparison.OrdinalIgnoreCase))
                        src.FilePath = ReadJsonTokenString(json, ref pos);
                    else if (string.Equals(k, "configuration", StringComparison.OrdinalIgnoreCase))
                        src.Configuration = ReadJsonTokenString(json, ref pos);
                    else
                        SkipJsonValue(json, ref pos);
                }
                if (!string.IsNullOrEmpty(src.FilePath) || !string.IsNullOrEmpty(src.Configuration))
                {
                    list.Add(src);
                }
            }
            return list;
        }

        private static UpdateBalloonPayload ParseUpdateBalloonPayload(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            int pos = 0;
            SkipJsonWhitespace(json, ref pos);
            if (pos >= json.Length || json[pos] != '{') return null;
            pos++;

            UpdateBalloonPayload payload = new UpdateBalloonPayload();
            string fallbackPreferred = "";

            while (pos < json.Length)
            {
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length) break;
                if (json[pos] == '}') { pos++; break; }
                if (json[pos] == ',') { pos++; continue; }
                if (json[pos] != '"') { SkipJsonValue(json, ref pos); continue; }

                string key = ReadJsonTokenString(json, ref pos);
                SkipJsonWhitespace(json, ref pos);
                if (pos >= json.Length || json[pos] != ':') break;
                pos++;
                SkipJsonWhitespace(json, ref pos);

                if (string.Equals(key, "drawingPath", StringComparison.OrdinalIgnoreCase))
                {
                    payload.DrawingPath = ReadJsonTokenString(json, ref pos);
                }
                else if (string.Equals(key, "preferredPath", StringComparison.OrdinalIgnoreCase))
                {
                    fallbackPreferred = ReadJsonTokenString(json, ref pos);
                }
                else if (string.Equals(key, "assemblyPath", StringComparison.OrdinalIgnoreCase))
                {
                    payload.AssemblyPath = ReadJsonTokenString(json, ref pos);
                }
                else if (string.Equals(key, "fromApp", StringComparison.OrdinalIgnoreCase))
                {
                    payload.FromApp = string.Equals(ReadJsonTokenString(json, ref pos), "true", StringComparison.OrdinalIgnoreCase);
                }
                else if (string.Equals(key, "bringToFront", StringComparison.OrdinalIgnoreCase))
                {
                    payload.BringToFront = string.Equals(ReadJsonTokenString(json, ref pos), "true", StringComparison.OrdinalIgnoreCase);
                }
                else if (string.Equals(key, "items", StringComparison.OrdinalIgnoreCase))
                {
                    if (pos < json.Length && json[pos] == '[')
                    {
                        pos++; // '['
                        while (pos < json.Length)
                        {
                            SkipJsonWhitespace(json, ref pos);
                            if (pos >= json.Length) break;
                            if (json[pos] == ']') { pos++; break; }
                            if (json[pos] == ',') { pos++; continue; }
                            if (json[pos] != '{') { SkipJsonValue(json, ref pos); continue; }

                            pos++; // '{'
                            string itemPos = "";
                            string itemDesig = "";
                            string itemName = "";
                            string itemFile = "";
                            string itemCfg = "";
                            List<BalloonSourceRef> extraSources = null;

                            while (pos < json.Length)
                            {
                                SkipJsonWhitespace(json, ref pos);
                                if (pos >= json.Length) break;
                                if (json[pos] == '}') { pos++; break; }
                                if (json[pos] == ',') { pos++; continue; }
                                if (json[pos] != '"') { SkipJsonValue(json, ref pos); continue; }

                                string ik = ReadJsonTokenString(json, ref pos);
                                SkipJsonWhitespace(json, ref pos);
                                if (pos >= json.Length || json[pos] != ':') break;
                                pos++;
                                SkipJsonWhitespace(json, ref pos);

                                if (string.Equals(ik, "pos", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(ik, "position", StringComparison.OrdinalIgnoreCase))
                                {
                                    itemPos = ReadJsonTokenString(json, ref pos);
                                }
                                else if (string.Equals(ik, "designation", StringComparison.OrdinalIgnoreCase))
                                {
                                    itemDesig = ReadJsonTokenString(json, ref pos);
                                }
                                else if (string.Equals(ik, "name", StringComparison.OrdinalIgnoreCase))
                                {
                                    itemName = ReadJsonTokenString(json, ref pos);
                                }
                                else if (string.Equals(ik, "filePath", StringComparison.OrdinalIgnoreCase))
                                {
                                    itemFile = ReadJsonTokenString(json, ref pos);
                                }
                                else if (string.Equals(ik, "configuration", StringComparison.OrdinalIgnoreCase))
                                {
                                    itemCfg = ReadJsonTokenString(json, ref pos);
                                }
                                else if (string.Equals(ik, "sources", StringComparison.OrdinalIgnoreCase))
                                {
                                    extraSources = ParseBalloonSourcesArray(json, ref pos);
                                }
                                else
                                {
                                    SkipJsonValue(json, ref pos);
                                }
                            }

                            if (!string.IsNullOrEmpty(itemFile) || extraSources == null || extraSources.Count == 0)
                            {
                                BalloonTargetItem row = new BalloonTargetItem();
                                row.Pos = itemPos;
                                row.Designation = itemDesig;
                                row.Name = itemName;
                                row.FilePath = itemFile;
                                row.Configuration = itemCfg;
                                payload.Items.Add(row);
                            }

                            if (extraSources != null && extraSources.Count > 0)
                            {
                                for (int s = 0; s < extraSources.Count; s++)
                                {
                                    BalloonTargetItem srcRow = new BalloonTargetItem();
                                    srcRow.Pos = itemPos;
                                    srcRow.Designation = itemDesig;
                                    srcRow.Name = itemName;
                                    srcRow.FilePath = extraSources[s].FilePath;
                                    srcRow.Configuration = extraSources[s].Configuration;
                                    payload.Items.Add(srcRow);
                                }
                            }
                        }
                    }
                    else
                    {
                        SkipJsonValue(json, ref pos);
                    }
                }
                else
                {
                    SkipJsonValue(json, ref pos);
                }
            }

            if (string.IsNullOrEmpty(payload.DrawingPath) && !string.IsNullOrEmpty(fallbackPreferred))
            {
                payload.DrawingPath = fallbackPreferred;
            }
            return payload;
        }

        private static string GetPropVal(ModelDoc2 doc, string configName, string propName)
        {
            if (doc == null || string.IsNullOrEmpty(propName)) return "";
            try
            {
                CustomPropertyManager cpm = null;
                if (!string.IsNullOrEmpty(configName))
                {
                    try { cpm = doc.Extension.get_CustomPropertyManager(configName); } catch { }
                    if (cpm != null)
                    {
                        string val = "", res = "";
                        try { cpm.Get4(propName, false, out val, out res); } catch { }
                        if (!string.IsNullOrEmpty(res)) return res.Trim();
                        if (!string.IsNullOrEmpty(val)) return val.Trim();
                    }
                }
                try { cpm = doc.Extension.get_CustomPropertyManager(""); } catch { }
                if (cpm != null)
                {
                    string val = "", res = "";
                    try { cpm.Get4(propName, false, out val, out res); } catch { }
                    if (!string.IsNullOrEmpty(res)) return res.Trim();
                    if (!string.IsNullOrEmpty(val)) return val.Trim();
                }
            }
            catch { }
            return "";
        }

        private sealed class RootHeaderInfo
        {
            public string Designation = "";
            public string Name = "";
            public string Format = "A3";
        }

        private sealed class CachedCompProps
        {
            public string Format = "";
            public string Designation = "";
            public string Name = "";
            public string Note = "";
            public string SectionRaw = "";
            public bool FileNameAsProductName;
            public bool IsToolbox;
        }

        private sealed class AggregatedCompItem
        {
            public string FilePath = "";
            public string FileNameWithoutExt = "";
            public string Configuration = "";
            public CachedCompProps Props = new CachedCompProps();
            public int Quantity = 1;
        }

        private string DetectDrawingFormatOverride(string asmPath)
        {
            if (string.IsNullOrEmpty(asmPath) || _swApp == null) return "";
            try
            {
                string dir = Path.GetDirectoryName(asmPath);
                string fn = Path.GetFileNameWithoutExtension(asmPath);
                string[] candDrw = new string[] {
                    Path.Combine(dir, fn + ".slddrw"),
                    Path.Combine(dir, fn + " СБ.slddrw"),
                    Path.Combine(dir, fn + "СБ.slddrw")
                };
                for (int cd = 0; cd < candDrw.Length; cd++)
                {
                    if (File.Exists(candDrw[cd]))
                    {
                        ModelDoc2 drw = null;
                        try { drw = _swApp.GetOpenDocumentByName(candDrw[cd]) as ModelDoc2; } catch { }
                        if (drw != null)
                        {
                            string df = GetPropVal(drw, "", "Формат");
                            if (string.IsNullOrEmpty(df)) df = GetPropVal(drw, "", "Format");
                            if (!string.IsNullOrEmpty(df)) return df;
                        }
                    }
                }

                object[] openDocs = _swApp.GetDocuments() as object[];
                if (openDocs != null)
                {
                    for (int od = 0; od < openDocs.Length; od++)
                    {
                        ModelDoc2 d = openDocs[od] as ModelDoc2;
                        if (d != null && d.GetType() == 3)
                        {
                            string dPath = d.GetPathName();
                            string dTitle = d.GetTitle();
                            if ((!string.IsNullOrEmpty(dPath) && dPath.IndexOf(fn, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                (!string.IsNullOrEmpty(dTitle) && dTitle.IndexOf(fn, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                string df = GetPropVal(d, "", "Формат");
                                if (string.IsNullOrEmpty(df)) df = GetPropVal(d, "", "Format");
                                if (!string.IsNullOrEmpty(df)) return df;
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static RootHeaderInfo ReadRootHeader(ModelDoc2 doc, string asmPath, string docTitle, string cfgName, string drwFormatOverride)
        {
            RootHeaderInfo info = new RootHeaderInfo();

            string rootName = GetPropVal(doc, cfgName, "Наименование");
            if (string.IsNullOrEmpty(rootName)) rootName = GetPropVal(doc, cfgName, "Name");

            string rootDesig = GetPropVal(doc, cfgName, "Обозначение");
            if (string.IsNullOrEmpty(rootDesig)) rootDesig = GetPropVal(doc, cfgName, "Designation");
            if (string.IsNullOrEmpty(rootDesig))
            {
                string baseName = !string.IsNullOrEmpty(asmPath) ? Path.GetFileNameWithoutExtension(asmPath) : docTitle;
                if (!string.IsNullOrEmpty(baseName))
                {
                    int spaceIdx = baseName.IndexOf(' ');
                    if (spaceIdx > 0 && spaceIdx < baseName.Length - 1)
                    {
                        rootDesig = baseName.Substring(0, spaceIdx).Trim();
                        if (string.IsNullOrEmpty(rootName)) rootName = baseName.Substring(spaceIdx + 1).Trim();
                    }
                    else
                    {
                        rootDesig = baseName;
                    }
                }
            }
            if (string.IsNullOrEmpty(rootName)) rootName = "Сборочный узел";

            if (!string.IsNullOrEmpty(rootDesig))
            {
                if (rootDesig.EndsWith(" СБ", StringComparison.OrdinalIgnoreCase))
                    rootDesig = rootDesig.Substring(0, rootDesig.Length - 3).Trim();
                else if (rootDesig.EndsWith("СБ", StringComparison.OrdinalIgnoreCase))
                    rootDesig = rootDesig.Substring(0, rootDesig.Length - 2).Trim();
                else if (rootDesig.EndsWith(" SB", StringComparison.OrdinalIgnoreCase))
                    rootDesig = rootDesig.Substring(0, rootDesig.Length - 3).Trim();
                else if (rootDesig.EndsWith("SB", StringComparison.OrdinalIgnoreCase))
                    rootDesig = rootDesig.Substring(0, rootDesig.Length - 2).Trim();
            }

            string rootFormat = GetPropVal(doc, cfgName, "Формат");
            if (string.IsNullOrEmpty(rootFormat)) rootFormat = GetPropVal(doc, cfgName, "Format");
            if ((string.IsNullOrEmpty(rootFormat) || rootFormat == "A3") && !string.IsNullOrEmpty(drwFormatOverride))
            {
                rootFormat = drwFormatOverride;
            }
            if (string.IsNullOrEmpty(rootFormat)) rootFormat = "A3";

            info.Designation = rootDesig;
            info.Name = rootName;
            info.Format = rootFormat;
            return info;
        }

        private string ExtractAssemblyMetadataJson(ModelDoc2 doc, bool compact)
        {
            string rawAsmPath = doc.GetPathName();
            string asmPath = (rawAsmPath != null ? rawAsmPath : "");
            string rawTitle = doc.GetTitle();
            string docTitle = (rawTitle != null ? rawTitle : "");
            string activeCfg = "";
            try { activeCfg = doc.ConfigurationManager.ActiveConfiguration.Name; } catch { }

            List<string> cfgs = new List<string>();
            try
            {
                string[] raw = doc.GetConfigurationNames() as string[];
                if (raw != null)
                {
                    for (int i = 0; i < raw.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(raw[i]) && !cfgs.Contains(raw[i])) cfgs.Add(raw[i]);
                    }
                }
            }
            catch { }
            if (cfgs.Count == 0 && !string.IsNullOrEmpty(activeCfg)) cfgs.Add(activeCfg);

            string drwFmt = DetectDrawingFormatOverride(asmPath);
            RootHeaderInfo hdr = ReadRootHeader(doc, asmPath, docTitle, activeCfg, drwFmt);

            string swVer = "";
            try { swVer = _swApp.RevisionNumber(); } catch { }

            StringBuilder sb = new StringBuilder();
            sb.Append("{");
            sb.Append("\"Ok\":true,");
            sb.AppendFormat("\"FilePath\":\"{0}\",", EscapeJson(asmPath));
            sb.AppendFormat("\"Designation\":\"{0}\",", EscapeJson(hdr.Designation));
            sb.AppendFormat("\"Name\":\"{0}\",", EscapeJson(hdr.Name));
            sb.AppendFormat("\"Format\":\"{0}\",", EscapeJson(hdr.Format));
            sb.AppendFormat("\"ActiveConfiguration\":\"{0}\",", EscapeJson(activeCfg));
            sb.AppendFormat("\"SolidWorksVersion\":\"{0}\",", EscapeJson(swVer));
            sb.Append("\"Configurations\":[");
            for (int i = 0; i < cfgs.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.AppendFormat("\"{0}\"", EscapeJson(cfgs[i]));
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static CachedCompProps ReadComponentProperties(ModelDoc2 cModel, string cPath, string cCfg)
        {
            CachedCompProps p = new CachedCompProps();
            string lowPath = (cPath != null ? cPath : "").ToLowerInvariant();
            bool isTb = (lowPath.Contains("toolbox") || lowPath.Contains("browser data"));

            if (cModel != null)
            {
                p.Format = GetPropVal(cModel, cCfg, "Формат");
                if (string.IsNullOrEmpty(p.Format)) p.Format = GetPropVal(cModel, cCfg, "Format");

                p.Designation = GetPropVal(cModel, cCfg, "Обозначение");
                if (string.IsNullOrEmpty(p.Designation)) p.Designation = GetPropVal(cModel, cCfg, "Designation");

                p.Name = GetPropVal(cModel, cCfg, "Наименование");
                if (string.IsNullOrEmpty(p.Name)) p.Name = GetPropVal(cModel, cCfg, "Name");

                p.Note = GetPropVal(cModel, cCfg, "Примечание");
                if (string.IsNullOrEmpty(p.Note)) p.Note = GetPropVal(cModel, cCfg, "Note");

                p.SectionRaw = GetPropVal(cModel, cCfg, "Раздел");
                if (string.IsNullOrEmpty(p.SectionRaw)) p.SectionRaw = GetPropVal(cModel, cCfg, "Section");

                string fnFlag = GetPropVal(cModel, cCfg, "file_name_as_product_name").ToLowerInvariant();
                p.FileNameAsProductName = (fnFlag == "да" || fnFlag == "yes" || fnFlag == "true" || fnFlag == "1");

                string fastFlag = GetPropVal(cModel, cCfg, "IsFastener").ToLowerInvariant();
                string tbType = GetPropVal(cModel, cCfg, "SwToolboxPartType");
                isTb = (isTb || fastFlag == "1" || fastFlag == "yes" || fastFlag == "true" || fastFlag == "да" ||
                        !string.IsNullOrEmpty(tbType));
            }

            p.IsToolbox = isTb;
            if (string.IsNullOrEmpty(p.SectionRaw))
            {
                if (isTb) p.SectionRaw = "Стандартные изделия";
                else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) p.SectionRaw = "Сборочные единицы";
                else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase)) p.SectionRaw = "Детали";
            }

            return p;
        }

        private static bool GetExcludeFromBomForConfig(Component2 comp, string cfgName, bool isActiveConfig)
        {
            if (!isActiveConfig && !string.IsNullOrEmpty(cfgName))
            {
                try
                {
                    object exObj = comp.GetExcludeFromBOM2((int)swInConfigurationOpts_e.swSpecifyConfiguration, new string[] { cfgName });
                    bool[] boolArr = exObj as bool[];
                    if (boolArr != null && boolArr.Length > 0) return boolArr[0];
                    Array arr = exObj as Array;
                    if (arr != null && arr.Length > 0) return Convert.ToBoolean(arr.GetValue(0));
                }
                catch { }
            }
            try { return comp.ExcludeFromBOM; } catch { return false; }
        }

        private List<AggregatedCompItem> AggregateComponentsFromArray(
            object[] comps,
            string cfgName,
            bool isActiveConfig,
            Dictionary<string, CachedCompProps> propCache)
        {
            List<AggregatedCompItem> result = new List<AggregatedCompItem>();
            if (comps == null || comps.Length == 0) return result;

            Dictionary<string, int> indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < comps.Length; i++)
            {
                Component2 comp = comps[i] as Component2;
                if (comp == null) continue;

                bool isEnv = false;
                try { isEnv = comp.IsEnvelope(); } catch { }
                if (isEnv) continue;

                bool isSupp = false;
                try { isSupp = (comp.GetSuppression2() == 0); } catch { }
                if (isSupp) continue;

                bool isExcl = GetExcludeFromBomForConfig(comp, cfgName, isActiveConfig);
                if (isExcl) continue;

                string cPath = "";
                try { cPath = comp.GetPathName() ?? ""; } catch { }
                string cCfg = "";
                try { cCfg = comp.ReferencedConfiguration ?? ""; } catch { }
                string cName2 = "";
                try { cName2 = comp.Name2 ?? ""; } catch { }

                string cFileNoExt = !string.IsNullOrEmpty(cPath) ? Path.GetFileNameWithoutExtension(cPath) : cName2;
                string identity = !string.IsNullOrEmpty(cPath) ? cPath : cFileNoExt;
                string aggKey = identity + "||" + cCfg;

                int existingIdx;
                if (indexByKey.TryGetValue(aggKey, out existingIdx))
                {
                    result[existingIdx].Quantity++;
                    continue;
                }

                CachedCompProps props;
                if (!propCache.TryGetValue(aggKey, out props))
                {
                    ModelDoc2 cModel = null;
                    try { cModel = comp.GetModelDoc2() as ModelDoc2; } catch { }
                    if (cModel == null && !string.IsNullOrEmpty(cPath) && _swApp != null)
                    {
                        try { cModel = _swApp.GetOpenDocumentByName(cPath) as ModelDoc2; } catch { }
                    }

                    bool openedTemp = false;
                    if (cModel == null && !string.IsNullOrEmpty(cPath) && File.Exists(cPath) && _swApp != null)
                    {
                        try
                        {
                            int docType = cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)
                                ? (int)swDocumentTypes_e.swDocASSEMBLY
                                : (int)swDocumentTypes_e.swDocPART;
                            int openOpts = (int)(swOpenDocOptions_e.swOpenDocOptions_Silent | swOpenDocOptions_e.swOpenDocOptions_ReadOnly);
                            int errs = 0, warns = 0;
                            cModel = _swApp.OpenDoc6(cPath, docType, openOpts, cCfg, ref errs, ref warns);
                            if (cModel != null) openedTemp = true;
                        }
                        catch { }
                    }

                    props = ReadComponentProperties(cModel, cPath, cCfg);
                    propCache[aggKey] = props;

                    if (openedTemp && _swApp != null)
                    {
                        try { _swApp.CloseDoc(cPath); } catch { }
                    }
                }

                AggregatedCompItem item = new AggregatedCompItem();
                item.FilePath = cPath;
                item.FileNameWithoutExt = cFileNoExt;
                item.Configuration = cCfg;
                item.Props = props;
                item.Quantity = 1;

                indexByKey[aggKey] = result.Count;
                result.Add(item);
            }

            return result;
        }

        private List<AggregatedCompItem> ExtractComponentsForConfig(
            ModelDoc2 doc,
            AssemblyDoc asm,
            string cfgName,
            string activeCfg,
            int activeRawCount,
            Dictionary<string, CachedCompProps> propCache)
        {
            if (string.IsNullOrEmpty(cfgName) || string.Equals(cfgName, activeCfg, StringComparison.OrdinalIgnoreCase))
            {
                object[] comps = null;
                try { comps = asm.GetComponents(true) as object[]; } catch { }
                return AggregateComponentsFromArray(comps, cfgName, true, propCache);
            }

            // Попытка 1: быстрый доступ без переключения активной конфигурации (GetRootComponent3)
            object[] children = null;
            try
            {
                Configuration cfgObj = doc.GetConfigurationByName(cfgName) as Configuration;
                if (cfgObj != null)
                {
                    Component2 rootComp = cfgObj.GetRootComponent3(true) as Component2;
                    if (rootComp != null)
                    {
                        children = rootComp.GetChildren() as object[];
                    }
                }
            }
            catch { }

            if (children != null && (children.Length > 0 || activeRawCount == 0))
            {
                return AggregateComponentsFromArray(children, cfgName, false, propCache);
            }

            // Попытка 2 (fallback): временное переключение конфигурации с подавлением перерисовки
            ModelView mv = null;
            bool prevGraphics = true;
            try
            {
                try
                {
                    mv = doc.ActiveView as ModelView;
                    if (mv != null)
                    {
                        prevGraphics = mv.EnableGraphicsUpdate;
                        mv.EnableGraphicsUpdate = false;
                    }
                }
                catch { }

                bool switched = false;
                try { switched = doc.ShowConfiguration2(cfgName); } catch { }
                if (switched)
                {
                    object[] switchedComps = null;
                    try { switchedComps = asm.GetComponents(true) as object[]; } catch { }
                    return AggregateComponentsFromArray(switchedComps, cfgName, true, propCache);
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(activeCfg))
                {
                    try { doc.ShowConfiguration2(activeCfg); } catch { }
                }
                if (mv != null)
                {
                    try { mv.EnableGraphicsUpdate = prevGraphics; } catch { }
                }
            }

            return new List<AggregatedCompItem>();
        }

        private static void AppendComponentArrayJson(StringBuilder sb, List<AggregatedCompItem> items, bool compact, string indent)
        {
            string nl = compact ? "" : "\r\n";
            string sep = compact ? "," : ",\r\n";
            string itemIndent = compact ? "" : indent + "  ";
            string fieldIndent = compact ? "" : indent + "    ";

            sb.Append("[");
            if (items != null && items.Count > 0)
            {
                sb.Append(nl);
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) sb.Append(sep);
                    AggregatedCompItem it = items[i];
                    CachedCompProps p = it.Props ?? new CachedCompProps();
                    sb.Append(itemIndent).Append("{").Append(nl);
                    sb.AppendFormat("{0}\"FilePath\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(it.FilePath), nl);
                    sb.AppendFormat("{0}\"FileNameWithoutExt\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(it.FileNameWithoutExt), nl);
                    sb.AppendFormat("{0}\"Configuration\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(it.Configuration), nl);
                    sb.AppendFormat("{0}\"Format\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(p.Format), nl);
                    sb.AppendFormat("{0}\"Designation\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(p.Designation), nl);
                    sb.AppendFormat("{0}\"Name\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(p.Name), nl);
                    sb.AppendFormat("{0}\"Note\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(p.Note), nl);
                    sb.AppendFormat("{0}\"SectionRaw\":{1}\"{2}\",{3}", fieldIndent, compact ? "" : " ", EscapeJson(p.SectionRaw), nl);
                    sb.AppendFormat("{0}\"Quantity\":{1}{2},{3}", fieldIndent, compact ? "" : " ", it.Quantity, nl);
                    sb.AppendFormat("{0}\"IsEnvelope\":{1}false,{2}", fieldIndent, compact ? "" : " ", nl);
                    sb.AppendFormat("{0}\"IsSuppressed\":{1}false,{2}", fieldIndent, compact ? "" : " ", nl);
                    sb.AppendFormat("{0}\"IsExcludedFromBom\":{1}false,{2}", fieldIndent, compact ? "" : " ", nl);
                    sb.AppendFormat("{0}\"IsToolbox\":{1}{2},{3}", fieldIndent, compact ? "" : " ", p.IsToolbox ? "true" : "false", nl);
                    sb.AppendFormat("{0}\"FileNameAsProductName\":{1}{2}{3}", fieldIndent, compact ? "" : " ", p.FileNameAsProductName ? "true" : "false", nl);
                    sb.Append(itemIndent).Append("}");
                }
                sb.Append(nl).Append(indent);
            }
            sb.Append("]");
        }

        private string ExtractAssemblySnapshotJson(ModelDoc2 doc, IList<string> selectedConfigs, bool compact)
        {
            StringBuilder sb = new StringBuilder(4096);
            string rawAsmPath = doc.GetPathName();
            string asmPath = (rawAsmPath != null ? rawAsmPath : "");
            string rawTitle = doc.GetTitle();
            string docTitle = (rawTitle != null ? rawTitle : "");
            string activeCfg = "";
            try { activeCfg = doc.ConfigurationManager.ActiveConfiguration.Name; } catch { }

            List<string> cfgs = new List<string>();
            try
            {
                string[] raw = doc.GetConfigurationNames() as string[];
                if (raw != null)
                {
                    for (int i = 0; i < raw.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(raw[i]) && !cfgs.Contains(raw[i])) cfgs.Add(raw[i]);
                    }
                }
            }
            catch { }
            if (cfgs.Count == 0 && !string.IsNullOrEmpty(activeCfg)) cfgs.Add(activeCfg);

            List<string> targetConfigs = new List<string>();
            if (selectedConfigs != null && selectedConfigs.Count > 0)
            {
                for (int i = 0; i < selectedConfigs.Count; i++)
                {
                    string sc = selectedConfigs[i];
                    if (!string.IsNullOrEmpty(sc) && !targetConfigs.Contains(sc))
                    {
                        targetConfigs.Add(sc);
                    }
                }
            }
            if (targetConfigs.Count == 0)
            {
                if (!string.IsNullOrEmpty(activeCfg)) targetConfigs.Add(activeCfg);
                else if (cfgs.Count > 0) targetConfigs.Add(cfgs[0]);
            }

            string drwFmt = DetectDrawingFormatOverride(asmPath);
            Dictionary<string, RootHeaderInfo> headersByConfig = new Dictionary<string, RootHeaderInfo>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < targetConfigs.Count; i++)
            {
                string cName = targetConfigs[i];
                headersByConfig[cName] = ReadRootHeader(doc, asmPath, docTitle, cName, drwFmt);
            }

            string primaryCfg = (!string.IsNullOrEmpty(activeCfg) && headersByConfig.ContainsKey(activeCfg))
                ? activeCfg
                : (targetConfigs.Count > 0 ? targetConfigs[0] : activeCfg);
            RootHeaderInfo rootHdr = (primaryCfg != null && headersByConfig.ContainsKey(primaryCfg))
                ? headersByConfig[primaryCfg]
                : ReadRootHeader(doc, asmPath, docTitle, activeCfg, drwFmt);

            string swVer = "";
            try { swVer = _swApp.RevisionNumber(); } catch { }

            AssemblyDoc asm = doc as AssemblyDoc;
            int activeRawCount = 0;
            if (asm != null)
            {
                try
                {
                    object[] activeRaw = asm.GetComponents(true) as object[];
                    if (activeRaw != null) activeRawCount = activeRaw.Length;
                }
                catch { }
            }

            Dictionary<string, CachedCompProps> propCache = new Dictionary<string, CachedCompProps>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, List<AggregatedCompItem>> compsByConfig = new Dictionary<string, List<AggregatedCompItem>>(StringComparer.OrdinalIgnoreCase);
            if (asm != null)
            {
                for (int i = 0; i < targetConfigs.Count; i++)
                {
                    string cName = targetConfigs[i];
                    compsByConfig[cName] = ExtractComponentsForConfig(doc, asm, cName, activeCfg, activeRawCount, propCache);
                }
            }

            List<AggregatedCompItem> primaryComps = (!string.IsNullOrEmpty(primaryCfg) && compsByConfig.ContainsKey(primaryCfg))
                ? compsByConfig[primaryCfg]
                : new List<AggregatedCompItem>();

            string nl = compact ? "" : "\r\n";
            string ind1 = compact ? "" : "  ";
            string ind2 = compact ? "" : "    ";
            string sp = compact ? "" : " ";

            sb.Append("{").Append(nl);
            sb.AppendFormat("{0}\"Ok\":{1}true,{2}", ind1, sp, nl);
            sb.AppendFormat("{0}\"FilePath\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(asmPath), nl);
            sb.AppendFormat("{0}\"Designation\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(rootHdr.Designation), nl);
            sb.AppendFormat("{0}\"Name\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(rootHdr.Name), nl);
            sb.AppendFormat("{0}\"Format\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(rootHdr.Format), nl);
            sb.AppendFormat("{0}\"ActiveConfiguration\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(activeCfg), nl);
            sb.AppendFormat("{0}\"SolidWorksVersion\":{1}\"{2}\",{3}", ind1, sp, EscapeJson(swVer), nl);

            sb.Append(ind1).Append("\"Configurations\":").Append(sp).Append("[");
            for (int i = 0; i < cfgs.Count; i++)
            {
                if (i > 0) sb.Append(compact ? "," : ", ");
                sb.AppendFormat("\"{0}\"", EscapeJson(cfgs[i]));
            }
            sb.Append("],").Append(nl);

            sb.Append(ind1).Append("\"SelectedConfigurations\":").Append(sp).Append("[");
            for (int i = 0; i < targetConfigs.Count; i++)
            {
                if (i > 0) sb.Append(compact ? "," : ", ");
                sb.AppendFormat("\"{0}\"", EscapeJson(targetConfigs[i]));
            }
            sb.Append("],").Append(nl);

            sb.Append(ind1).Append("\"Components\":").Append(sp);
            AppendComponentArrayJson(sb, primaryComps, compact, ind1);
            sb.Append(",").Append(nl);

            sb.Append(ind1).Append("\"HeadersByConfig\":").Append(sp).Append("{").Append(nl);
            for (int i = 0; i < targetConfigs.Count; i++)
            {
                if (i > 0) sb.Append(",").Append(nl);
                string cName = targetConfigs[i];
                RootHeaderInfo h = headersByConfig[cName];
                sb.AppendFormat("{0}\"{1}\":{2}{{\"Designation\":{2}\"{3}\",{2}\"Name\":{2}\"{4}\",{2}\"Format\":{2}\"{5}\"}}",
                    ind2, EscapeJson(cName), sp, EscapeJson(h.Designation), EscapeJson(h.Name), EscapeJson(h.Format));
            }
            sb.Append(nl).Append(ind1).Append("},").Append(nl);

            sb.Append(ind1).Append("\"ComponentsByConfig\":").Append(sp).Append("{").Append(nl);
            for (int i = 0; i < targetConfigs.Count; i++)
            {
                if (i > 0) sb.Append(",").Append(nl);
                string cName = targetConfigs[i];
                List<AggregatedCompItem> cList = compsByConfig.ContainsKey(cName) ? compsByConfig[cName] : new List<AggregatedCompItem>();
                sb.AppendFormat("{0}\"{1}\":{2}", ind2, EscapeJson(cName), sp);
                AppendComponentArrayJson(sb, cList, compact, ind2);
            }
            sb.Append(nl).Append(ind1).Append("}").Append(nl);

            sb.Append("}");
            return sb.ToString();
        }

        public void OpenSpecification()
        {
            try
            {
                AddInLogger.Info("AddIn", "OpenSpecification command invoked by user.");
                string activeDocPath = "";
                try
                {
                    if (_swApp != null)
                    {
                        ModelDoc2 doc = _swApp.IActiveDoc2;
                        if (doc == null) doc = _swApp.ActiveDoc as ModelDoc2;
                        if (doc != null)
                        {
                            activeDocPath = doc.GetPathName();
                            AddInLogger.Info("AddIn", "ActiveDoc before launch: '" + activeDocPath + "' (Type=" + doc.GetType() + ")");
                        }
                    }
                }
                catch (Exception exDoc)
                {
                    AddInLogger.Warn("AddIn", "Error querying ActiveDoc before launch: " + exDoc.Message);
                }

                string exe = FindSWSpecExe();
                AddInLogger.Info("AddIn", "SWSpec.exe path: " + (exe != null ? exe : "NOT FOUND"));

                if (!string.IsNullOrEmpty(exe))
                {
                    string args = "";
                    if (!string.IsNullOrEmpty(activeDocPath))
                    {
                        args = "\"" + activeDocPath + "\"";
                    }

                    ProcessStartInfo psi = new ProcessStartInfo(exe, args)
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe)
                    };
                    Process p = Process.Start(psi);
                    AddInLogger.Info("AddIn", "Process started successfully. PID=" + (p != null ? p.Id : -1));
                }
                else
                {
                    AddInLogger.Error("AddIn", "SWSpec.exe not found on system.");
                    MessageBox.Show(
                        "Исполняемый файл SWSpec.exe не найден.\nПроверьте установку программы в C:\\Program Files\\SWSpec",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "EXCEPTION in OpenSpecification", ex);
                MessageBox.Show(
                    "Ошибка открытия спецификации: " + ex.Message,
                    "SW-Спецификация",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        public void UpdateBOMPositions()
        {
            try
            {
                AddInLogger.Info("AddIn", "UpdateBOMPositions command invoked by user.");
                if (_swApp == null)
                {
                    AddInLogger.Warn("AddIn", "UpdateBOMPositions aborted: _swApp is null.");
                    return;
                }

                ModelDoc2 doc = null;
                try
                {
                    doc = _swApp.IActiveDoc2;
                    if (doc == null) doc = _swApp.ActiveDoc as ModelDoc2;
                }
                catch (Exception exDoc)
                {
                    AddInLogger.Warn("AddIn", "Failed to get ActiveDoc: " + exDoc.Message);
                }

                if (doc == null)
                {
                    AddInLogger.Info("AddIn", "UpdateBOMPositions: ActiveDoc is null.");
                    MessageBox.Show(
                        "Для расстановки позиций переключитесь на окно чертежа SolidWorks (.slddrw).",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                string drawingPath = "";
                if (doc.GetType() == (int)swDocumentTypes_e.swDocDRAWING)
                {
                    drawingPath = doc.GetPathName() ?? "";
                }
                else if (doc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
                {
                    ModelDoc2 linkedDrw = FindTargetDrawingDocument("", doc.GetPathName());
                    if (linkedDrw != null)
                    {
                        drawingPath = linkedDrw.GetPathName() ?? "";
                    }
                }

                if (doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING && string.IsNullOrEmpty(drawingPath))
                {
                    AddInLogger.Info("AddIn", "ActiveDoc is not a drawing (.slddrw) and no linked drawing is open. Type=" + doc.GetType());
                    MessageBox.Show(
                        "Для расстановки позиций переключитесь на окно чертежа SolidWorks (.slddrw).",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                AddInLogger.Info("AddIn", "Target drawing for BOM positions: " + drawingPath);

                string exe = FindSWSpecExe();
                AddInLogger.Info("AddIn", "SWSpec.exe path: " + (exe != null ? exe : "NOT FOUND"));

                if (!string.IsNullOrEmpty(exe))
                {
                    string args = !string.IsNullOrEmpty(drawingPath) ? "--sync-drawing \"" + drawingPath + "\"" : "--sync-drawing";
                    ProcessStartInfo psi = new ProcessStartInfo(exe, args)
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe),
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true
                    };
                    Process p = Process.Start(psi);
                    AddInLogger.Info("AddIn", "Started SWSpec.exe with " + args + " (single-instance launcher handles IPC or fresh start). PID=" + (p != null ? p.Id : -1));
                }
                else
                {
                    AddInLogger.Error("AddIn", "SWSpec.exe not found on system.");
                    MessageBox.Show(
                        "Исполняемый файл SWSpec.exe не найден.\nПроверьте установку программы в C:\\Program Files\\SWSpec",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "EXCEPTION in UpdateBOMPositions", ex);
                MessageBox.Show(
                    "Ошибка расстановки позиций: " + ex.Message,
                    "SW-Спецификация",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        public void OpenDiagnosticLogs()
        {
            try
            {
                AddInLogger.Info("AddIn", "OpenDiagnosticLogs clicked by user.");
                string logFile = AddInLogger.PrimaryLogFile;
                string logDir = AddInLogger.PrimaryLogDirectory;

                // 1. Открытие файла журнала в блокноте
                if (!string.IsNullOrEmpty(logFile) && File.Exists(logFile))
                {
                    Process.Start(new ProcessStartInfo("notepad.exe", "\"" + logFile + "\"") { UseShellExecute = true });
                }
                else
                {
                    string pdFile = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData), "SWSpec", "logs", "addin.log");
                    if (File.Exists(pdFile))
                    {
                        Process.Start(new ProcessStartInfo("notepad.exe", "\"" + pdFile + "\"") { UseShellExecute = true });
                    }
                }

                // 2. Открытие каталога журналов в Проводнике
                if (!string.IsNullOrEmpty(logDir) && Directory.Exists(logDir))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + logDir + "\"") { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "Failed to open diagnostic logs", ex);
                MessageBox.Show("Не удалось открыть журнал работы: " + ex.Message, "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public int EnableForAssemblyOrDrawing()
        {
            return 1;
        }

        public int EnableForDrawing()
        {
            return 1;
        }

        private static string FindSWSpecExe()
        {
            try
            {
                string asmLoc = typeof(SwAddin).Assembly.Location;
                if (!string.IsNullOrEmpty(asmLoc))
                {
                    string dir = Path.GetDirectoryName(asmLoc);
                    string direct = Path.Combine(dir, "SWSpec.exe");
                    if (File.Exists(direct)) return direct;
                }
            }
            catch { }

            try
            {
                string pf = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles);
                string path = Path.Combine(pf, "SWSpec", "SWSpec.exe");
                if (File.Exists(path)) return path;
            }
            catch { }

            try
            {
                string local = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "SWSpec", "SWSpec.exe");
                if (File.Exists(local)) return local;
            }
            catch { }

            return null;
        }
    }
}
