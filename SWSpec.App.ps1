# ==============================================================================
# SW-Specification: Core Application & GOST 2.106 / 2.104 Editor (WPF)
# Pure ASCII script with JSON localization (ru-RU / en-US)
# Unified 1:1 WYSIWYG Editor & PDF Export (Canonical GOST 2.106 / 2.104 Engine)
# ==============================================================================

# Сохранение аргументов командной строки на уровне скрипта до локального переопределения в обработчиках событий
$script:CommandLineArgs = @($args)
$script:TargetAssemblyPath = ""
$script:TargetDrawingPath = ""
$script:RunSyncDrawingOnLoad = $false

for ($i = 0; $i -lt $script:CommandLineArgs.Count; $i++) {
    $a = [string]$script:CommandLineArgs[$i]
    if ($a -eq "--read-assembly" -or $a -eq "-read-assembly" -or $a -eq "/read-assembly" -or $a -eq "--assembly" -or $a -eq "--transfer") {
        if ($i + 1 -lt $script:CommandLineArgs.Count) {
            $rem = @()
            for ($j = $i + 1; $j -lt $script:CommandLineArgs.Count; $j++) {
                $rj = [string]$script:CommandLineArgs[$j]
                if ($rj.StartsWith("-")) { break }
                $rem += $rj
            }
            if ($rem.Count -gt 0) {
                $script:TargetAssemblyPath = ($rem -join ' ').Trim('"', "'")
            }
        }
    } elseif ($a -eq "--sync-drawing" -or $a -eq "-sync-drawing" -or $a -eq "/sync-drawing") {
        $script:RunSyncDrawingOnLoad = $true
        if ($i + 1 -lt $script:CommandLineArgs.Count) {
            $rem = @()
            for ($j = $i + 1; $j -lt $script:CommandLineArgs.Count; $j++) {
                $rj = [string]$script:CommandLineArgs[$j]
                if ($rj.StartsWith("-")) { break }
                $rem += $rj
            }
            if ($rem.Count -gt 0) {
                $script:TargetDrawingPath = ($rem -join ' ').Trim('"', "'")
            }
        }
    }
}

$script:IsSyncDrawingOnlyStartup = (
    $script:RunSyncDrawingOnLoad -and
    -not ($script:CommandLineArgs -contains "--load-transfer") -and
    -not ($script:CommandLineArgs -contains "--read-assembly") -and
    -not ($script:CommandLineArgs -contains "-read-assembly") -and
    -not ($script:CommandLineArgs -contains "/read-assembly") -and
    -not ($script:CommandLineArgs -contains "--from-cad") -and
    -not ($script:CommandLineArgs -contains "--transfer") -and
    -not $script:TargetAssemblyPath
)

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

# Native Windows Dark/Light Title Bar Helper (Windows 10 20H1+ & Windows 11 DWM)
if (-not ([System.Management.Automation.PSTypeName]"SWSpecDwmHelper").Type) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class SWSpecDwmHelper
{
    [DllImport("shell32.dll", SetLastError = true)]
    public static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyTitleBar(IntPtr hwnd, bool isDark, int captionColorRef, int textColorRef)
    {
        if (hwnd == IntPtr.Zero) return;
        int darkVal = isDark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE: 20 (Win10 20H1+/Win11), fallback 19 (older Win10)
        if (DwmSetWindowAttribute(hwnd, 20, ref darkVal, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(hwnd, 19, ref darkVal, sizeof(int));
        }
        // Windows 11 custom caption & text color (ignored cleanly on Win10)
        DwmSetWindowAttribute(hwnd, 35, ref captionColorRef, sizeof(int));
        DwmSetWindowAttribute(hwnd, 36, ref textColorRef, sizeof(int));
    }
}
"@
}

try { [SWSpecDwmHelper]::SetCurrentProcessExplicitAppUserModelID("SWSpec.Application") } catch {}

# Native SolidWorks COM Helper for Safe Invocation & Document Inspection
if (-not ([System.Management.Automation.PSTypeName]"SWSpecCadHelper").Type) {
    Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

public delegate void CadProgressCallback(int current, int total, string name);

public class CadComponentDto
{
    public string FilePath;
    public string FileNameWithoutExt;
    public string Configuration;
    public string Format;
    public string Designation;
    public string Name;
    public string Note;
    public string SectionRaw;
    public int Quantity;
    public bool IsEnvelope;
    public bool IsSuppressed;
    public bool IsExcludedFromBom;
    public bool IsToolbox;
    public bool FileNameAsProductName;
}

public class CadMetadataDto
{
    public string FilePath;
    public string Title;
    public string ActiveConfiguration;
    public string SolidWorksVersion;
    public string[] Configurations;
}

public class CadBalloonItemDto
{
    public string Pos;
    public string Designation;
    public string Name;
    public string FilePath;
    public string Configuration;
}

public class CadMissingBalloonItemDto
{
    public string Pos;
    public string Designation;
    public string Name;
}

public class CadBalloonUpdateResultDto
{
    public bool Ok;
    public string Error;
    public string DrawingPath;
    public int Inspected;
    public int Updated;
    public int Unchanged;
    public int Unmatched;
    public string Message;
    public CadMissingBalloonItemDto[] MissingItems;
}

public static class SWSpecCadHelper
{
    [DllImport("ole32.dll")]
    private static extern int CreateBindCtx(uint reserved, out IBindCtx ppbc);

    [DllImport("ole32.dll")]
    private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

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

    public static bool ActivateSolidWorksWindow(object swApp)
    {
        IntPtr hwnd = IntPtr.Zero;
        if (swApp != null)
        {
            try
            {
                object frame = null;
                try { frame = swApp.GetType().InvokeMember("IFrame", BindingFlags.InvokeMethod, null, swApp, null); } catch { }
                if (frame == null)
                {
                    try { frame = swApp.GetType().InvokeMember("Frame", BindingFlags.InvokeMethod, null, swApp, null); } catch { }
                }
                if (frame != null)
                {
                    object hVal = null;
                    try { hVal = frame.GetType().InvokeMember("GetHWndx64", BindingFlags.InvokeMethod, null, frame, null); } catch { }
                    if (hVal == null)
                    {
                        try { hVal = frame.GetType().InvokeMember("GetHWnd", BindingFlags.InvokeMethod, null, frame, null); } catch { }
                    }
                    if (hVal != null)
                    {
                        long raw = Convert.ToInt64(hVal);
                        if (raw != 0) hwnd = new IntPtr(raw);
                    }
                }
            }
            catch { }
        }

        if (hwnd == IntPtr.Zero)
        {
            try
            {
                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        if (procs[i].ProcessName.IndexOf("sldworks", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            procs[i].MainWindowHandle != IntPtr.Zero)
                        {
                            hwnd = procs[i].MainWindowHandle;
                            break;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        if (hwnd == IntPtr.Zero) return false;

        try
        {
            if (IsIconic(hwnd))
            {
                ShowWindow(hwnd, 9);
            }
            else
            {
                ShowWindow(hwnd, 5);
            }

            IntPtr fg = GetForegroundWindow();
            uint curTid = GetCurrentThreadId();
            uint fgPid;
            uint fgTid = (fg != IntPtr.Zero) ? GetWindowThreadProcessId(fg, out fgPid) : 0;
            bool attached = false;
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

    private static readonly string[] CandidateProgIds = new string[]
    {
        "SldWorks.Application",
        "SldWorks.Application.34",
        "SldWorks.Application.33",
        "SldWorks.Application.32",
        "SldWorks.Application.31",
        "SldWorks.Application.30",
        "SldWorks.Application.29",
        "SldWorks.Application.28"
    };

    public static object GetSolidWorks()
    {
        for (int retry = 0; retry < 3; retry++)
        {
            for (int i = 0; i < CandidateProgIds.Length; i++)
            {
                try
                {
                    object sw = Marshal.GetActiveObject(CandidateProgIds[i]);
                    if (sw != null) return sw;
                }
                catch { }
            }

            // Fallback: Running Object Table (ROT) Moniker Enumeration
            try
            {
                IRunningObjectTable rot;
                if (GetRunningObjectTable(0, out rot) == 0 && rot != null)
                {
                    IEnumMoniker enumMoniker;
                    rot.EnumRunning(out enumMoniker);
                    if (enumMoniker != null)
                    {
                        IMoniker[] monikers = new IMoniker[1];
                        IntPtr fetched = IntPtr.Zero;
                        IBindCtx bindCtx;
                        if (CreateBindCtx(0, out bindCtx) == 0 && bindCtx != null)
                        {
                            object appFromDoc = null;
                            while (enumMoniker.Next(1, monikers, fetched) == 0)
                            {
                                try
                                {
                                    string name;
                                    monikers[0].GetDisplayName(bindCtx, null, out name);
                                    if (!string.IsNullOrEmpty(name))
                                    {
                                        if (name.IndexOf("sldworks", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            name.IndexOf("solidworks", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            object obj;
                                            if (rot.GetObject(monikers[0], out obj) == 0 && obj != null)
                                            {
                                                return obj;
                                            }
                                        }

                                        if (name.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase))
                                        {
                                            object docObj;
                                            if (rot.GetObject(monikers[0], out docObj) == 0 && docObj != null)
                                            {
                                                try
                                                {
                                                    object app = docObj.GetType().InvokeMember("GetApplication",
                                                        BindingFlags.InvokeMethod, null, docObj, null);
                                                    if (app != null) appFromDoc = app;
                                                }
                                                catch { }
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                            if (appFromDoc != null) return appFromDoc;
                        }
                    }
                }
            }
            catch { }

            if (retry < 2)
            {
                System.Threading.Thread.Sleep(150);
            }
        }
        return null;
    }

    public static int GetDocType(object doc)
    {
        if (doc == null) return 0;
        try
        {
            object res = doc.GetType().InvokeMember("GetType", 
                BindingFlags.InvokeMethod | BindingFlags.GetProperty, null, doc, null);
            if (res != null) return Convert.ToInt32(res);
        }
        catch { }
        return 0;
    }

    public static string GetDocTitle(object doc)
    {
        if (doc == null) return string.Empty;
        try
        {
            object res = doc.GetType().InvokeMember("GetTitle", 
                BindingFlags.InvokeMethod, null, doc, null);
            return (res != null) ? res.ToString() : string.Empty;
        }
        catch { return string.Empty; }
    }

    public static string GetDocPathName(object doc)
    {
        if (doc == null) return string.Empty;
        try
        {
            object res = doc.GetType().InvokeMember("GetPathName", 
                BindingFlags.InvokeMethod, null, doc, null);
            return (res != null) ? res.ToString() : string.Empty;
        }
        catch { return string.Empty; }
    }

    public static bool IsAssemblyDoc(object doc)
    {
        if (doc == null) return false;
        try
        {
            int t = GetDocType(doc);
            if (t == 2) return true; // swDocASSEMBLY == 2
            string p = GetDocPathName(doc);
            if (!string.IsNullOrEmpty(p) && p.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) return true;
            string tit = GetDocTitle(doc);
            if (!string.IsNullOrEmpty(tit) && tit.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) return true;

            try
            {
                object testComps = GetAssemblyComponents(doc);
                if (testComps != null && ((object[])testComps).Length > 0) return true;
            }
            catch { }
        }
        catch { }
        return false;
    }

    private static readonly Guid IID_IAssemblyDoc = new Guid("83A33D35-27C5-11CE-BFD4-00400513BB57");

    public static object[] GetAssemblyComponents(object doc)
    {
        if (doc == null) return new object[0];

        IntPtr pUnk = IntPtr.Zero;
        IntPtr pAsm = IntPtr.Zero;
        try
        {
            pUnk = Marshal.GetIUnknownForObject(doc);
            if (pUnk != IntPtr.Zero)
            {
                Guid iid = IID_IAssemblyDoc;
                int hr = Marshal.QueryInterface(pUnk, ref iid, out pAsm);
                if (hr == 0 && pAsm != IntPtr.Zero)
                {
                    object asmDoc = Marshal.GetObjectForIUnknown(pAsm);
                    if (asmDoc != null)
                    {
                        object res = asmDoc.GetType().InvokeMember("GetComponents",
                            BindingFlags.InvokeMethod, null, asmDoc, new object[] { true });
                        if (res is object[]) return (object[])res;
                        if (res is Array)
                        {
                            Array arr = (Array)res;
                            object[] outArr = new object[arr.Length];
                            for (int i = 0; i < arr.Length; i++) outArr[i] = arr.GetValue(i);
                            return outArr;
                        }
                    }
                }
            }
        }
        catch { }
        finally
        {
            if (pAsm != IntPtr.Zero) Marshal.Release(pAsm);
            if (pUnk != IntPtr.Zero) Marshal.Release(pUnk);
        }

        try
        {
            object res = doc.GetType().InvokeMember("GetComponents",
                BindingFlags.InvokeMethod, null, doc, new object[] { true });
            if (res is object[]) return (object[])res;
            if (res is Array)
            {
                Array arr = (Array)res;
                object[] outArr = new object[arr.Length];
                for (int i = 0; i < arr.Length; i++) outArr[i] = arr.GetValue(i);
                return outArr;
            }
        }
        catch { }

        return new object[0];
    }

    public static object GetActiveOrOpenAssembly(object swApp, string preferredPath)
    {
        if (swApp == null) return null;
        Type t = swApp.GetType();

        // 1. If preferredPath is specified, search for open doc with that name/path
        if (!string.IsNullOrEmpty(preferredPath))
        {
            try
            {
                object doc = t.InvokeMember("GetOpenDocumentByName",
                    BindingFlags.InvokeMethod, null, swApp, new object[] { preferredPath });
                if (doc != null && IsAssemblyDoc(doc)) return doc;
            }
            catch { }
        }

        // 2. ActiveDoc
        try
        {
            object doc = t.InvokeMember("ActiveDoc", BindingFlags.GetProperty, null, swApp, null);
            if (doc != null && IsAssemblyDoc(doc)) return doc;
        }
        catch { }

        // 3. IActiveDoc2
        try
        {
            object doc = t.InvokeMember("IActiveDoc2", BindingFlags.GetProperty, null, swApp, null);
            if (doc != null && IsAssemblyDoc(doc)) return doc;
        }
        catch { }

        // 4. GetDocuments() collection
        try
        {
            object docsObj = t.InvokeMember("GetDocuments", BindingFlags.InvokeMethod, null, swApp, null);
            object[] arr = docsObj as object[];
            if (arr != null)
            {
                if (!string.IsNullOrEmpty(preferredPath))
                {
                    string prefNorm = System.IO.Path.GetFileName(preferredPath);
                    for (int i = 0; i < arr.Length; i++)
                    {
                        object d = arr[i];
                        if (d == null) continue;
                        string dp = GetDocPathName(d);
                        string dt = GetDocTitle(d);
                        if ((!string.IsNullOrEmpty(dp) && string.Equals(dp, preferredPath, StringComparison.OrdinalIgnoreCase)) ||
                            (!string.IsNullOrEmpty(dt) && string.Equals(dt, prefNorm, StringComparison.OrdinalIgnoreCase)))
                        {
                            if (IsAssemblyDoc(d)) return d;
                        }
                    }
                }

                for (int i = 0; i < arr.Length; i++)
                {
                    object d = arr[i];
                    if (d != null && IsAssemblyDoc(d)) return d;
                }
            }
        }
        catch { }

        // 5. GetFirstDocument() linked list iteration
        try
        {
            object doc = t.InvokeMember("GetFirstDocument", BindingFlags.InvokeMethod, null, swApp, null);
            while (doc != null)
            {
                if (IsAssemblyDoc(doc)) return doc;
                doc = doc.GetType().InvokeMember("GetNext", BindingFlags.InvokeMethod, null, doc, null);
            }
        }
        catch { }

        return null;
    }

    public static string GetCustomProperty(object doc, string configName, string propName)
    {
        if (doc == null || string.IsNullOrEmpty(propName)) return string.Empty;
        try
        {
            Type docType = doc.GetType();

            // 1. Direct GetCustomInfoValue(config, prop)
            if (!string.IsNullOrEmpty(configName))
            {
                try
                {
                    object v = docType.InvokeMember("GetCustomInfoValue",
                        BindingFlags.InvokeMethod, null, doc, new object[] { configName, propName });
                    if (v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString().Trim();
                }
                catch { }
            }

            // Global GetCustomInfoValue("", prop)
            try
            {
                object g = docType.InvokeMember("GetCustomInfoValue",
                    BindingFlags.InvokeMethod, null, doc, new object[] { "", propName });
                if (g != null && !string.IsNullOrEmpty(g.ToString())) return g.ToString().Trim();
            }
            catch { }

            // 2. CustomInfo2[config, prop] / CustomInfo[prop]
            try
            {
                if (!string.IsNullOrEmpty(configName))
                {
                    object v = docType.InvokeMember("CustomInfo2",
                        BindingFlags.GetProperty, null, doc, new object[] { configName, propName });
                    if (v != null && !string.IsNullOrEmpty(v.ToString())) return v.ToString().Trim();
                }
                object g = docType.InvokeMember("CustomInfo",
                    BindingFlags.GetProperty, null, doc, new object[] { propName });
                if (g != null && !string.IsNullOrEmpty(g.ToString())) return g.ToString().Trim();
            }
            catch { }

            // 3. Extension.CustomPropertyManager
            object ext = null;
            try
            {
                ext = docType.InvokeMember("Extension", BindingFlags.GetProperty, null, doc, null);
            }
            catch { }

            if (ext != null)
            {
                if (!string.IsNullOrEmpty(configName))
                {
                    string v = ReadPropFromExtension(ext, configName, propName);
                    if (!string.IsNullOrEmpty(v)) return v;
                }
                string g = ReadPropFromExtension(ext, "", propName);
                if (!string.IsNullOrEmpty(g)) return g;
            }
        }
        catch { }
        return string.Empty;
    }

    private static string ReadPropFromExtension(object ext, string configName, string propName)
    {
        try
        {
            Type extType = ext.GetType();
            object cpm = null;
            try
            {
                cpm = extType.InvokeMember("CustomPropertyManager",
                    BindingFlags.GetProperty, null, ext, new object[] { configName });
            }
            catch
            {
                try
                {
                    cpm = extType.InvokeMember("get_CustomPropertyManager",
                        BindingFlags.InvokeMethod, null, ext, new object[] { configName });
                }
                catch { }
            }

            if (cpm == null) return string.Empty;
            Type cpmType = cpm.GetType();

            try
            {
                object[] args4 = new object[] { propName, false, string.Empty, string.Empty };
                ParameterModifier pm = new ParameterModifier(4);
                pm[2] = true;
                pm[3] = true;
                cpmType.InvokeMember("Get4",
                    BindingFlags.InvokeMethod, null, cpm, args4, new ParameterModifier[] { pm }, null, null);
                string res = args4[3] as string;
                if (!string.IsNullOrEmpty(res)) return res.Trim();
                string val = args4[2] as string;
                if (!string.IsNullOrEmpty(val)) return val.Trim();
            }
            catch { }

            try
            {
                object[] args2 = new object[] { propName, string.Empty, string.Empty };
                ParameterModifier pm = new ParameterModifier(3);
                pm[1] = true;
                pm[2] = true;
                cpmType.InvokeMember("Get2",
                    BindingFlags.InvokeMethod, null, cpm, args2, new ParameterModifier[] { pm }, null, null);
                string res = args2[2] as string;
                if (!string.IsNullOrEmpty(res)) return res.Trim();
                string val = args2[1] as string;
                if (!string.IsNullOrEmpty(val)) return val.Trim();
            }
            catch { }

            try
            {
                object val = cpmType.InvokeMember("Get",
                    BindingFlags.InvokeMethod, null, cpm, new object[] { propName });
                if (val != null && !string.IsNullOrEmpty(val.ToString())) return val.ToString().Trim();
            }
            catch { }
        }
        catch { }
        return string.Empty;
    }

    public static string InvokeAddInPipe(string pipeName, string requestJson, int connectTimeoutMs)
    {
        if (string.IsNullOrEmpty(pipeName) || string.IsNullOrEmpty(requestJson)) return string.Empty;
        try
        {
            using (NamedPipeClientStream pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut))
            {
                pipe.Connect(Math.Max(100, connectTimeoutMs));
                UTF8Encoding utf8NoBom = new UTF8Encoding(false);
                using (StreamWriter writer = new StreamWriter(pipe, utf8NoBom, 4096, true))
                {
                    writer.WriteLine(requestJson);
                    writer.Flush();
                }
                using (StreamReader reader = new StreamReader(pipe, Encoding.UTF8, true, 4096, true))
                {
                    string resp = reader.ReadLine();
                    return resp ?? string.Empty;
                }
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    public static CadMetadataDto GetAssemblyMetadata(object swApp, object doc)
    {
        if (doc == null) return null;
        CadMetadataDto meta = new CadMetadataDto();
        meta.FilePath = GetDocPathName(doc);
        meta.Title = GetDocTitle(doc);
        meta.ActiveConfiguration = string.Empty;
        meta.SolidWorksVersion = string.Empty;

        if (swApp != null)
        {
            try
            {
                object rev = swApp.GetType().InvokeMember("RevisionNumber", BindingFlags.InvokeMethod, null, swApp, null);
                if (rev != null) meta.SolidWorksVersion = rev.ToString();
            }
            catch { }
        }

        try
        {
            object cfgMgr = doc.GetType().InvokeMember("ConfigurationManager", BindingFlags.GetProperty, null, doc, null);
            if (cfgMgr != null)
            {
                object actCfg = cfgMgr.GetType().InvokeMember("ActiveConfiguration", BindingFlags.GetProperty, null, cfgMgr, null);
                if (actCfg != null)
                {
                    object nm = actCfg.GetType().InvokeMember("Name", BindingFlags.GetProperty, null, actCfg, null);
                    if (nm != null) meta.ActiveConfiguration = nm.ToString();
                }
            }
        }
        catch { }

        List<string> cfgList = new List<string>();
        try
        {
            object rawCfgs = doc.GetType().InvokeMember("GetConfigurationNames", BindingFlags.InvokeMethod, null, doc, null);
            Array arr = rawCfgs as Array;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    object v = arr.GetValue(i);
                    if (v != null && !string.IsNullOrEmpty(v.ToString())) cfgList.Add(v.ToString());
                }
            }
        }
        catch { }
        if (cfgList.Count == 0 && !string.IsNullOrEmpty(meta.ActiveConfiguration))
        {
            cfgList.Add(meta.ActiveConfiguration);
        }
        meta.Configurations = cfgList.ToArray();
        return meta;
    }

    private sealed class CachedComProps
    {
        public string Format = string.Empty;
        public string Designation = string.Empty;
        public string Name = string.Empty;
        public string Note = string.Empty;
        public string SectionRaw = string.Empty;
        public bool FileNameAsProductName;
        public bool IsToolbox;
    }

    private static string ReadCpmGet4(object cpm, string propName)
    {
        if (cpm == null || string.IsNullOrEmpty(propName)) return string.Empty;
        Type cpmType = cpm.GetType();
        try
        {
            object[] args4 = new object[] { propName, false, string.Empty, string.Empty };
            ParameterModifier pm = new ParameterModifier(4);
            pm[2] = true;
            pm[3] = true;
            cpmType.InvokeMember("Get4", BindingFlags.InvokeMethod, null, cpm, args4, new ParameterModifier[] { pm }, null, null);
            string res = args4[3] as string;
            if (!string.IsNullOrEmpty(res)) return res.Trim();
            string val = args4[2] as string;
            if (!string.IsNullOrEmpty(val)) return val.Trim();
            return string.Empty;
        }
        catch { }
        try
        {
            object[] args2 = new object[] { propName, string.Empty, string.Empty };
            ParameterModifier pm = new ParameterModifier(3);
            pm[1] = true;
            pm[2] = true;
            cpmType.InvokeMember("Get2", BindingFlags.InvokeMethod, null, cpm, args2, new ParameterModifier[] { pm }, null, null);
            string res = args2[2] as string;
            if (!string.IsNullOrEmpty(res)) return res.Trim();
            string val = args2[1] as string;
            if (!string.IsNullOrEmpty(val)) return val.Trim();
        }
        catch { }
        return string.Empty;
    }

    private static object GetCpmSafe(object ext, string cfg)
    {
        if (ext == null) return null;
        Type extType = ext.GetType();
        try
        {
            return extType.InvokeMember("CustomPropertyManager", BindingFlags.GetProperty, null, ext, new object[] { cfg });
        }
        catch
        {
            try
            {
                return extType.InvokeMember("get_CustomPropertyManager", BindingFlags.InvokeMethod, null, ext, new object[] { cfg });
            }
            catch { return null; }
        }
    }

    private static string ReadFastProp(object cpmCfg, object cpmGlobal, string propRu, string propEn)
    {
        string v = string.Empty;
        if (cpmCfg != null)
        {
            if (!string.IsNullOrEmpty(propRu)) v = ReadCpmGet4(cpmCfg, propRu);
            if (string.IsNullOrEmpty(v) && !string.IsNullOrEmpty(propEn)) v = ReadCpmGet4(cpmCfg, propEn);
            if (!string.IsNullOrEmpty(v)) return v;
        }
        if (cpmGlobal != null)
        {
            if (!string.IsNullOrEmpty(propRu)) v = ReadCpmGet4(cpmGlobal, propRu);
            if (string.IsNullOrEmpty(v) && !string.IsNullOrEmpty(propEn)) v = ReadCpmGet4(cpmGlobal, propEn);
        }
        return v;
    }

    private static CachedComProps ReadModelPropsFast(object cModel, string cPath, string cFileNoExt, string cCfg)
    {
        CachedComProps p = new CachedComProps();
        string lowPath = (cPath != null ? cPath : string.Empty).ToLowerInvariant();
        p.IsToolbox = (lowPath.Contains("toolbox") || lowPath.Contains("browser data"));

        if (cModel != null)
        {
            object ext = null;
            try { ext = cModel.GetType().InvokeMember("Extension", BindingFlags.GetProperty, null, cModel, null); } catch { }
            object cpmCfg = (!string.IsNullOrEmpty(cCfg)) ? GetCpmSafe(ext, cCfg) : null;
            object cpmGlobal = GetCpmSafe(ext, string.Empty);

            p.Format      = ReadFastProp(cpmCfg, cpmGlobal, "\u0424\u043E\u0440\u043C\u0430\u0442", "Format");
            p.Designation = ReadFastProp(cpmCfg, cpmGlobal, "\u041E\u0431\u043E\u0437\u043D\u0430\u0447\u0435\u043D\u0438\u0435", "Designation");
            p.Name        = ReadFastProp(cpmCfg, cpmGlobal, "\u041D\u0430\u0438\u043C\u0435\u043D\u043E\u0432\u0430\u043D\u0438\u0435", "Name");
            p.Note        = ReadFastProp(cpmCfg, cpmGlobal, "\u041F\u0440\u0438\u043C\u0435\u0447\u0430\u043D\u0438\u0435", "Note");
            p.SectionRaw  = ReadFastProp(cpmCfg, cpmGlobal, "\u0420\u0430\u0437\u0434\u0435\u043B", "Section");

            string fnFlag = ReadFastProp(cpmCfg, cpmGlobal, "file_name_as_product_name", "").ToLowerInvariant();
            p.FileNameAsProductName = (fnFlag == "\u0434\u0430" || fnFlag == "yes" || fnFlag == "true" || fnFlag == "1");

            string fastFlag = ReadFastProp(cpmCfg, cpmGlobal, "IsFastener", "").ToLowerInvariant();
            string tbType = ReadFastProp(cpmCfg, cpmGlobal, "SwToolboxPartType", "");
            p.IsToolbox = p.IsToolbox || (fastFlag == "1" || fastFlag == "yes" || fastFlag == "true" || fastFlag == "\u0434\u0430" || !string.IsNullOrEmpty(tbType));
        }

        if (string.IsNullOrEmpty(p.SectionRaw))
        {
            if (p.IsToolbox) p.SectionRaw = "\u0421\u0442\u0430\u043D\u0434\u0430\u0440\u0442\u043D\u044B\u0435 \u0438\u0437\u0434\u0435\u043B\u0438\u044F";
            else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) p.SectionRaw = "\u0421\u0431\u043E\u0440\u043E\u0447\u043D\u044B\u0435 \u0435\u0434\u0438\u043D\u0438\u0446\u044B";
            else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase)) p.SectionRaw = "\u0414\u0435\u0442\u0430\u043B\u0438";
        }

        if (string.IsNullOrEmpty(p.Designation) && !string.IsNullOrEmpty(cFileNoExt))
        {
            int spaceIdx = cFileNoExt.IndexOf(' ');
            if (spaceIdx > 0 && spaceIdx < cFileNoExt.Length - 1)
            {
                string candDesig = cFileNoExt.Substring(0, spaceIdx).Trim();
                bool hasDigit = false;
                for (int ch = 0; ch < candDesig.Length; ch++)
                {
                    if (char.IsDigit(candDesig[ch])) { hasDigit = true; break; }
                }
                if (hasDigit && (candDesig.IndexOf('.') >= 0 || candDesig.IndexOf('-') >= 0))
                {
                    p.Designation = candDesig;
                    if (string.IsNullOrEmpty(p.Name))
                    {
                        p.Name = cFileNoExt.Substring(spaceIdx + 1).Trim();
                    }
                }
            }
            if (string.IsNullOrEmpty(p.Name))
            {
                p.Name = cFileNoExt;
            }
        }
        return p;
    }

    private static bool GetExcludeFromBomSafe(object comp, Type compType, string cfgName, bool isActiveConfig)
    {
        if (!isActiveConfig && !string.IsNullOrEmpty(cfgName))
        {
            try
            {
                object res = compType.InvokeMember("GetExcludeFromBOM2", BindingFlags.InvokeMethod, null, comp, new object[] { 1, new string[] { cfgName } });
                Array arr = res as Array;
                if (arr != null && arr.Length > 0) return Convert.ToBoolean(arr.GetValue(0));
            }
            catch { }
        }
        try
        {
            object excl = compType.InvokeMember("ExcludeFromBOM", BindingFlags.GetProperty, null, comp, null);
            if (excl != null) return Convert.ToBoolean(excl);
        }
        catch { }
        return false;
    }

    private static CadComponentDto[] AggregateCompsFast(object swApp, object[] rawComps, string cfgName, bool isActiveConfig, Dictionary<string, CachedComProps> propCache, CadProgressCallback onProgress)
    {
        if (rawComps == null || rawComps.Length == 0) return new CadComponentDto[0];
        List<CadComponentDto> list = new List<CadComponentDto>(rawComps.Length);
        Dictionary<string, int> idxMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int total = rawComps.Length;

        for (int i = 0; i < total; i++)
        {
            object comp = rawComps[i];
            if (comp == null) continue;
            Type compType = comp.GetType();

            bool isEnv = false;
            try { object env = compType.InvokeMember("IsEnvelope", BindingFlags.InvokeMethod, null, comp, null); if (env != null) isEnv = Convert.ToBoolean(env); } catch { }
            if (isEnv) continue;

            bool isSupp = false;
            try { object supp = compType.InvokeMember("GetSuppression2", BindingFlags.InvokeMethod, null, comp, null); if (supp != null) isSupp = (Convert.ToInt32(supp) == 0); } catch { }
            if (isSupp) continue;

            bool isExcl = GetExcludeFromBomSafe(comp, compType, cfgName, isActiveConfig);
            if (isExcl) continue;

            string cPath = string.Empty;
            try { object p = compType.InvokeMember("GetPathName", BindingFlags.InvokeMethod, null, comp, null); if (p != null) cPath = p.ToString(); } catch { }
            string cCfg = string.Empty;
            try { object cfg = compType.InvokeMember("ReferencedConfiguration", BindingFlags.GetProperty, null, comp, null); if (cfg != null) cCfg = cfg.ToString(); } catch { }
            string cName2 = string.Empty;
            try { object n2 = compType.InvokeMember("Name2", BindingFlags.GetProperty, null, comp, null); if (n2 != null) cName2 = n2.ToString(); } catch { }

            string cFileNoExt = !string.IsNullOrEmpty(cPath) ? Path.GetFileNameWithoutExtension(cPath) : cName2;
            string identity = !string.IsNullOrEmpty(cPath) ? cPath : cFileNoExt;
            string aggKey = identity + "||" + cCfg;

            int existingIdx;
            if (idxMap.TryGetValue(aggKey, out existingIdx))
            {
                list[existingIdx].Quantity++;
                continue;
            }

            if (onProgress != null && (i == 0 || i == total - 1 || (i % 5) == 0))
            {
                try { onProgress(i + 1, total, cFileNoExt); } catch { }
            }

            CachedComProps props;
            if (!propCache.TryGetValue(aggKey, out props))
            {
                object cModel = null;
                try { cModel = compType.InvokeMember("GetModelDoc2", BindingFlags.InvokeMethod, null, comp, null); } catch { }
                if (cModel == null && !string.IsNullOrEmpty(cPath) && swApp != null)
                {
                    try { cModel = swApp.GetType().InvokeMember("GetOpenDocumentByName", BindingFlags.InvokeMethod, null, swApp, new object[] { cPath }); } catch { }
                }

                bool openedTemp = false;
                if (cModel == null && !string.IsNullOrEmpty(cPath) && File.Exists(cPath) && swApp != null)
                {
                    try
                    {
                        int docType = cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
                        object[] openArgs = new object[] { cPath, docType, 3, cCfg, 0, 0 };
                        ParameterModifier pm = new ParameterModifier(6);
                        pm[4] = true;
                        pm[5] = true;
                        cModel = swApp.GetType().InvokeMember("OpenDoc6", BindingFlags.InvokeMethod, null, swApp, openArgs, new ParameterModifier[] { pm }, null, null);
                        if (cModel != null) openedTemp = true;
                    }
                    catch { }
                }

                props = ReadModelPropsFast(cModel, cPath, cFileNoExt, cCfg);
                propCache[aggKey] = props;

                if (openedTemp && swApp != null)
                {
                    try { swApp.GetType().InvokeMember("CloseDoc", BindingFlags.InvokeMethod, null, swApp, new object[] { cPath }); } catch { }
                }
            }

            CadComponentDto dto = new CadComponentDto();
            dto.FilePath = cPath;
            dto.FileNameWithoutExt = cFileNoExt;
            dto.Configuration = cCfg;
            dto.Format = props.Format;
            dto.Designation = props.Designation;
            dto.Name = props.Name;
            dto.Note = props.Note;
            dto.SectionRaw = props.SectionRaw;
            dto.Quantity = 1;
            dto.IsEnvelope = false;
            dto.IsSuppressed = false;
            dto.IsExcludedFromBom = false;
            dto.IsToolbox = props.IsToolbox;
            dto.FileNameAsProductName = props.FileNameAsProductName;

            idxMap[aggKey] = list.Count;
            list.Add(dto);
        }

        return list.ToArray();
    }

    public static CadComponentDto[] ExtractAllComponentsInfo(object doc, CadProgressCallback onProgress)
    {
        return ExtractComponentsForConfig(null, doc, string.Empty, string.Empty, onProgress);
    }

    public static CadComponentDto[] ExtractComponentsForConfig(object swApp, object doc, string targetConfig, string activeConfig, CadProgressCallback onProgress)
    {
        if (doc == null) return new CadComponentDto[0];
        Dictionary<string, CachedComProps> propCache = new Dictionary<string, CachedComProps>(StringComparer.OrdinalIgnoreCase);
        bool isActive = string.IsNullOrEmpty(targetConfig) || string.Equals(targetConfig, activeConfig, StringComparison.OrdinalIgnoreCase);

        if (isActive)
        {
            object[] rawComps = GetAssemblyComponents(doc);
            return AggregateCompsFast(swApp, rawComps, targetConfig, true, propCache, onProgress);
        }

        // Fast non-switching traversal via Configuration.GetRootComponent3(true)
        object[] children = null;
        try
        {
            object cfgObj = doc.GetType().InvokeMember("GetConfigurationByName", BindingFlags.InvokeMethod, null, doc, new object[] { targetConfig });
            if (cfgObj != null)
            {
                object rootComp = cfgObj.GetType().InvokeMember("GetRootComponent3", BindingFlags.InvokeMethod, null, cfgObj, new object[] { true });
                if (rootComp != null)
                {
                    object rawCh = rootComp.GetType().InvokeMember("GetChildren", BindingFlags.InvokeMethod, null, rootComp, null);
                    Array arr = rawCh as Array;
                    if (arr != null)
                    {
                        children = new object[arr.Length];
                        for (int i = 0; i < arr.Length; i++) children[i] = arr.GetValue(i);
                    }
                }
            }
        }
        catch { }

        if (children != null && children.Length > 0)
        {
            return AggregateCompsFast(swApp, children, targetConfig, false, propCache, onProgress);
        }

        // Graphics-suppressed fallback ShowConfiguration2
        object mv = null;
        bool prevGraphics = true;
        try
        {
            try
            {
                mv = doc.GetType().InvokeMember("ActiveView", BindingFlags.GetProperty, null, doc, null);
                if (mv != null)
                {
                    object pg = mv.GetType().InvokeMember("EnableGraphicsUpdate", BindingFlags.GetProperty, null, mv, null);
                    if (pg != null) prevGraphics = Convert.ToBoolean(pg);
                    mv.GetType().InvokeMember("EnableGraphicsUpdate", BindingFlags.SetProperty, null, mv, new object[] { false });
                }
            }
            catch { }

            bool switched = false;
            try
            {
                object swRes = doc.GetType().InvokeMember("ShowConfiguration2", BindingFlags.InvokeMethod, null, doc, new object[] { targetConfig });
                if (swRes != null) switched = Convert.ToBoolean(swRes);
            }
            catch { }

            if (switched)
            {
                object[] switchedComps = GetAssemblyComponents(doc);
                return AggregateCompsFast(swApp, switchedComps, targetConfig, true, propCache, onProgress);
            }
        }
        finally
        {
            if (!string.IsNullOrEmpty(activeConfig))
            {
                try { doc.GetType().InvokeMember("ShowConfiguration2", BindingFlags.InvokeMethod, null, doc, new object[] { activeConfig }); } catch { }
            }
            if (mv != null)
            {
                try { mv.GetType().InvokeMember("EnableGraphicsUpdate", BindingFlags.SetProperty, null, mv, new object[] { prevGraphics }); } catch { }
            }
        }

        return new CadComponentDto[0];
    }

    private static string ResolveDrawingBalloonTargetPos(
        object comp,
        Dictionary<string, string> byFileAndCfg,
        Dictionary<string, string> byFileOnly,
        Dictionary<string, string> byDesigAndName,
        Dictionary<string, string> byDesigOnly,
        Dictionary<string, string> byFileNoExt)
    {
        if (comp == null) return string.Empty;
        Type compType = comp.GetType();
        string cPath = string.Empty;
        string cCfg = string.Empty;
        try { object p = compType.InvokeMember("GetPathName", BindingFlags.InvokeMethod, null, comp, null); if (p != null) cPath = p.ToString().Trim(); } catch { }
        try { object cfg = compType.InvokeMember("ReferencedConfiguration", BindingFlags.GetProperty, null, comp, null); if (cfg != null) cCfg = cfg.ToString().Trim(); } catch { }

        string pos;
        if (!string.IsNullOrEmpty(cPath))
        {
            string fcKey = cPath + "||" + cCfg;
            if (byFileAndCfg.TryGetValue(fcKey, out pos) && !string.IsNullOrEmpty(pos)) return pos;
            if (byFileOnly.TryGetValue(cPath, out pos) && !string.IsNullOrEmpty(pos)) return pos;
        }

        object cModel = null;
        try { cModel = compType.InvokeMember("GetModelDoc2", BindingFlags.InvokeMethod, null, comp, null); } catch { }
        string cFileNoExt = !string.IsNullOrEmpty(cPath) ? Path.GetFileNameWithoutExtension(cPath) : string.Empty;
        if (cModel != null)
        {
            CachedComProps props = ReadModelPropsFast(cModel, cPath, cFileNoExt, cCfg);
            string effName = (props.FileNameAsProductName && !string.IsNullOrEmpty(cFileNoExt)) ? cFileNoExt : (props.Name ?? string.Empty).Trim();
            string desig = (props.Designation ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(desig) || !string.IsNullOrEmpty(effName))
            {
                string dnKey = desig + "||" + effName;
                if (byDesigAndName.TryGetValue(dnKey, out pos) && !string.IsNullOrEmpty(pos)) return pos;
            }
            if (!string.IsNullOrEmpty(desig) && byDesigOnly.TryGetValue(desig, out pos) && !string.IsNullOrEmpty(pos))
            {
                return pos;
            }
        }

        if (!string.IsNullOrEmpty(cFileNoExt) && byFileNoExt.TryGetValue(cFileNoExt, out pos) && !string.IsNullOrEmpty(pos))
        {
            return pos;
        }

        return string.Empty;
    }

    private static bool DrawingReferencesAssembly(object drwDoc, string assemblyPath)
    {
        if (drwDoc == null || string.IsNullOrEmpty(assemblyPath)) return false;
        try
        {
            object view = drwDoc.GetType().InvokeMember("GetFirstView", BindingFlags.InvokeMethod, null, drwDoc, null);
            bool isSheetFormat = true;
            while (view != null)
            {
                if (!isSheetFormat)
                {
                    try
                    {
                        object refObj = view.GetType().InvokeMember("GetReferencedModelName", BindingFlags.InvokeMethod, null, view, null);
                        string refPath = refObj != null ? refObj.ToString().Trim() : string.Empty;
                        if (!string.IsNullOrEmpty(refPath) && string.Equals(refPath, assemblyPath, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch { }
                }
                isSheetFormat = false;
                view = view.GetType().InvokeMember("GetNextView", BindingFlags.InvokeMethod, null, view, null);
            }
        }
        catch { }
        return false;
    }

    private static object FindTargetDrawingDocCom(object swApp, string drawingPath, string assemblyPath)
    {
        if (swApp == null) return null;
        Type swType = swApp.GetType();

        try
        {
            object active = swType.InvokeMember("IActiveDoc2", BindingFlags.GetProperty, null, swApp, null);
            if (active == null) active = swType.InvokeMember("ActiveDoc", BindingFlags.GetProperty, null, swApp, null);
            if (active != null && GetDocType(active) == 3) return active;
        }
        catch { }

        if (!string.IsNullOrEmpty(drawingPath))
        {
            try
            {
                object d = swType.InvokeMember("GetOpenDocumentByName", BindingFlags.InvokeMethod, null, swApp, new object[] { drawingPath });
                if (d != null && GetDocType(d) == 3) return d;
            }
            catch { }
        }

        if (!string.IsNullOrEmpty(assemblyPath))
        {
            try
            {
                string dir = Path.GetDirectoryName(assemblyPath) ?? string.Empty;
                string fn = Path.GetFileNameWithoutExtension(assemblyPath) ?? string.Empty;
                string[] cands = new string[]
                {
                    Path.Combine(dir, fn + ".slddrw"),
                    Path.Combine(dir, fn + " \u0421\u0411.slddrw"),
                    Path.Combine(dir, fn + "\u0421\u0411.slddrw")
                };
                for (int i = 0; i < cands.Length; i++)
                {
                    try
                    {
                        object d = swType.InvokeMember("GetOpenDocumentByName", BindingFlags.InvokeMethod, null, swApp, new object[] { cands[i] });
                        if (d != null && GetDocType(d) == 3) return d;
                    }
                    catch { }
                }
            }
            catch { }
        }

        try
        {
            object docsObj = swType.InvokeMember("GetDocuments", BindingFlags.InvokeMethod, null, swApp, null);
            Array docsArr = docsObj as Array;
            if (docsArr != null)
            {
                string drwLeaf = !string.IsNullOrEmpty(drawingPath) ? Path.GetFileName(drawingPath) : string.Empty;
                object firstDrawing = null;
                for (int i = 0; i < docsArr.Length; i++)
                {
                    object d = docsArr.GetValue(i);
                    if (d == null || GetDocType(d) != 3) continue;
                    if (firstDrawing == null) firstDrawing = d;

                    string dp = GetDocPathName(d);
                    string dt = GetDocTitle(d);
                    if (!string.IsNullOrEmpty(drawingPath) &&
                        ((!string.IsNullOrEmpty(dp) && string.Equals(dp, drawingPath, StringComparison.OrdinalIgnoreCase)) ||
                         (!string.IsNullOrEmpty(dt) && string.Equals(dt, drwLeaf, StringComparison.OrdinalIgnoreCase))))
                    {
                        return d;
                    }
                    if (!string.IsNullOrEmpty(assemblyPath) && DrawingReferencesAssembly(d, assemblyPath))
                    {
                        return d;
                    }
                }
                if (string.IsNullOrEmpty(drawingPath) && string.IsNullOrEmpty(assemblyPath)) return firstDrawing;
            }
        }
        catch { }

        return null;
    }

    public static CadBalloonUpdateResultDto UpdateDrawingBalloonsDirect(
        object swApp,
        string drawingPath,
        string assemblyPath,
        CadBalloonItemDto[] items)
    {
        CadBalloonUpdateResultDto res = new CadBalloonUpdateResultDto();
        res.Ok = false;
        res.DrawingPath = string.Empty;
        res.Error = string.Empty;
        res.Message = string.Empty;
        res.MissingItems = new CadMissingBalloonItemDto[0];

        if (swApp == null)
        {
            res.Error = "NO_SOLIDWORKS";
            res.Message = "SolidWorks is not connected.";
            return res;
        }
        if (items == null || items.Length == 0)
        {
            res.Error = "NO_ITEMS";
            res.Message = "No numbered items supplied.";
            return res;
        }

        object drwDoc = FindTargetDrawingDocCom(swApp, drawingPath, assemblyPath);
        if (drwDoc == null)
        {
            res.Error = "NO_DRAWING";
            res.Message = "No open drawing document (.slddrw) found.";
            return res;
        }

        res.DrawingPath = GetDocPathName(drwDoc);
        if (string.IsNullOrEmpty(res.DrawingPath)) res.DrawingPath = GetDocTitle(drwDoc);

        Dictionary<string, string> byFileAndCfg = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> byFileOnly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> byDesigAndName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> byDesigOnly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> byFileNoExt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < items.Length; i++)
        {
            CadBalloonItemDto it = items[i];
            if (it == null || string.IsNullOrEmpty(it.Pos)) continue;
            string pos = it.Pos.Trim();
            string fp = (it.FilePath ?? string.Empty).Trim();
            string cfg = (it.Configuration ?? string.Empty).Trim();
            string desig = (it.Designation ?? string.Empty).Trim();
            string nm = (it.Name ?? string.Empty).Trim();

            if (!string.IsNullOrEmpty(fp))
            {
                string fcKey = fp + "||" + cfg;
                if (!byFileAndCfg.ContainsKey(fcKey)) byFileAndCfg[fcKey] = pos;

                string existingFilePos;
                if (!byFileOnly.TryGetValue(fp, out existingFilePos)) byFileOnly[fp] = pos;
                else if (!string.Equals(existingFilePos, pos, StringComparison.Ordinal)) byFileOnly[fp] = string.Empty;

                string fnNoExt = Path.GetFileNameWithoutExtension(fp) ?? string.Empty;
                if (!string.IsNullOrEmpty(fnNoExt))
                {
                    string exFnPos;
                    if (!byFileNoExt.TryGetValue(fnNoExt, out exFnPos)) byFileNoExt[fnNoExt] = pos;
                    else if (!string.Equals(exFnPos, pos, StringComparison.Ordinal)) byFileNoExt[fnNoExt] = string.Empty;
                }
            }

            if (!string.IsNullOrEmpty(desig) || !string.IsNullOrEmpty(nm))
            {
                string dnKey = desig + "||" + nm;
                if (!byDesigAndName.ContainsKey(dnKey)) byDesigAndName[dnKey] = pos;
            }
            if (!string.IsNullOrEmpty(desig))
            {
                string exDesigPos;
                if (!byDesigOnly.TryGetValue(desig, out exDesigPos)) byDesigOnly[desig] = pos;
                else if (!string.Equals(exDesigPos, pos, StringComparison.Ordinal)) byDesigOnly[desig] = string.Empty;
            }
        }

        Type drwType = drwDoc.GetType();
        string originalSheetName = string.Empty;
        try
        {
            object curSheet = drwType.InvokeMember("GetCurrentSheet", BindingFlags.InvokeMethod, null, drwDoc, null);
            if (curSheet != null)
            {
                object sn = curSheet.GetType().InvokeMember("GetName", BindingFlags.InvokeMethod, null, curSheet, null);
                if (sn != null) originalSheetName = sn.ToString();
            }
        }
        catch { }

        List<string> sheetNames = new List<string>();
        HashSet<string> matchedPositions = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            object rawSheets = drwType.InvokeMember("GetSheetNames", BindingFlags.InvokeMethod, null, drwDoc, null);
            Array sArr = rawSheets as Array;
            if (sArr != null)
            {
                for (int i = 0; i < sArr.Length; i++)
                {
                    object sv = sArr.GetValue(i);
                    if (sv != null && !string.IsNullOrEmpty(sv.ToString())) sheetNames.Add(sv.ToString());
                }
            }
        }
        catch { }
        if (sheetNames.Count == 0) sheetNames.Add(originalSheetName);

        try
        {
            for (int si = 0; si < sheetNames.Count; si++)
            {
                string sName = sheetNames[si];
                if (!string.IsNullOrEmpty(sName))
                {
                    try { drwType.InvokeMember("ActivateSheet", BindingFlags.InvokeMethod, null, drwDoc, new object[] { sName }); }
                    catch { continue; }
                }

                object view = null;
                try { view = drwType.InvokeMember("GetFirstView", BindingFlags.InvokeMethod, null, drwDoc, null); } catch { }
                bool isSheetFormat = true;

                while (view != null)
                {
                    Type viewType = view.GetType();
                    if (!isSheetFormat)
                    {
                        try
                        {
                            object rawNotes = viewType.InvokeMember("GetNotes", BindingFlags.InvokeMethod, null, view, null);
                            Array notesArr = rawNotes as Array;
                            if (notesArr != null)
                            {
                                for (int ni = 0; ni < notesArr.Length; ni++)
                                {
                                    object note = notesArr.GetValue(ni);
                                    if (note == null) continue;
                                    Type noteType = note.GetType();

                                    bool isBalloon = false;
                                    try
                                    {
                                        object bRes = noteType.InvokeMember("IsBomBalloon", BindingFlags.InvokeMethod, null, note, null);
                                        if (bRes != null) isBalloon = Convert.ToBoolean(bRes);
                                    }
                                    catch { }
                                    if (!isBalloon) continue;

                                    res.Inspected++;
                                    object attachedComp = null;
                                    try
                                    {
                                        object ann = noteType.InvokeMember("GetAnnotation", BindingFlags.InvokeMethod, null, note, null);
                                        if (ann != null)
                                        {
                                            Type annType = ann.GetType();
                                            object rawEnts = null;
                                            try { rawEnts = annType.InvokeMember("GetAttachedEntities3", BindingFlags.InvokeMethod, null, ann, null); }
                                            catch
                                            {
                                                try { rawEnts = annType.InvokeMember("GetAttachedEntities2", BindingFlags.InvokeMethod, null, ann, null); } catch { }
                                            }
                                            Array entArr = rawEnts as Array;
                                            if (entArr != null)
                                            {
                                                for (int ei = 0; ei < entArr.Length; ei++)
                                                {
                                                    object ent = entArr.GetValue(ei);
                                                    if (ent == null) continue;
                                                    try
                                                    {
                                                        attachedComp = ent.GetType().InvokeMember("GetComponent", BindingFlags.InvokeMethod, null, ent, null);
                                                        if (attachedComp != null) break;
                                                    }
                                                    catch { }
                                                }
                                            }
                                        }
                                    }
                                    catch { }

                                    if (attachedComp == null)
                                    {
                                        res.Unmatched++;
                                        continue;
                                    }

                                    string targetPos = ResolveDrawingBalloonTargetPos(attachedComp, byFileAndCfg, byFileOnly, byDesigAndName, byDesigOnly, byFileNoExt);
                                    if (string.IsNullOrEmpty(targetPos))
                                    {
                                        res.Unmatched++;
                                        continue;
                                    }

                                    string curUpper = string.Empty;
                                    try
                                    {
                                        object uTxt = noteType.InvokeMember("GetBomBalloonText", BindingFlags.InvokeMethod, null, note, new object[] { true });
                                        if (uTxt != null) curUpper = uTxt.ToString().Trim();
                                    }
                                    catch { }

                                    if (string.Equals(curUpper, targetPos, StringComparison.Ordinal))
                                    {
                                        res.Unchanged++;
                                        matchedPositions.Add(targetPos);
                                        continue;
                                    }

                                    int lowerStyle = 0; // swBalloonTextCustom
                                    string lowerText = string.Empty;
                                    try
                                    {
                                        object ls = noteType.InvokeMember("GetBomBalloonTextStyle", BindingFlags.InvokeMethod, null, note, new object[] { false });
                                        if (ls != null) lowerStyle = Convert.ToInt32(ls);
                                    }
                                    catch { }
                                    try
                                    {
                                        object lt = noteType.InvokeMember("GetBomBalloonText", BindingFlags.InvokeMethod, null, note, new object[] { false });
                                        if (lt != null) lowerText = lt.ToString().Trim();
                                    }
                                    catch { }

                                    try
                                    {
                                        object setRes = noteType.InvokeMember("SetBomBalloonText", BindingFlags.InvokeMethod, null, note, new object[] { 0, targetPos, lowerStyle, lowerText });
                                        if (setRes != null && Convert.ToBoolean(setRes))
                                        {
                                            res.Updated++;
                                            matchedPositions.Add(targetPos);
                                        }
                                        else
                                        {
                                            res.Unmatched++;
                                        }
                                    }
                                    catch
                                    {
                                        res.Unmatched++;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    isSheetFormat = false;
                    try { view = viewType.InvokeMember("GetNextView", BindingFlags.InvokeMethod, null, view, null); }
                    catch { view = null; }
                }
            }

            if (res.Updated > 0)
            {
                try { drwType.InvokeMember("GraphicsRedraw2", BindingFlags.InvokeMethod, null, drwDoc, null); } catch { }
            }

            List<CadMissingBalloonItemDto> missingList = new List<CadMissingBalloonItemDto>();
            HashSet<string> seenMissingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Length; i++)
            {
                CadBalloonItemDto it = items[i];
                if (it == null || string.IsNullOrEmpty(it.Pos)) continue;
                string pos = it.Pos.Trim();
                if (string.IsNullOrEmpty(pos) || matchedPositions.Contains(pos)) continue;

                string desig = (it.Designation ?? string.Empty).Trim();
                string nm = (it.Name ?? string.Empty).Trim();
                string mKey = pos + "|" + desig + "|" + nm;
                if (!seenMissingKeys.Add(mKey)) continue;

                CadMissingBalloonItemDto mDto = new CadMissingBalloonItemDto();
                mDto.Pos = pos;
                mDto.Designation = desig;
                mDto.Name = nm;
                missingList.Add(mDto);
            }
            missingList.Sort(delegate(CadMissingBalloonItemDto a, CadMissingBalloonItemDto b)
            {
                int pa, pb;
                bool oka = int.TryParse(a.Pos, out pa);
                bool okb = int.TryParse(b.Pos, out pb);
                if (oka && okb && pa != pb) return pa.CompareTo(pb);
                if (oka && !okb) return -1;
                if (!oka && okb) return 1;
                return string.Compare(a.Pos, b.Pos, StringComparison.OrdinalIgnoreCase);
            });
            res.MissingItems = missingList.ToArray();

            res.Ok = true;
            return res;
        }
        catch (Exception ex)
        {
            res.Ok = false;
            res.Error = "EXCEPTION";
            res.Message = ex.Message;
            return res;
        }
        finally
        {
            if (!string.IsNullOrEmpty(originalSheetName))
            {
                try { drwType.InvokeMember("ActivateSheet", BindingFlags.InvokeMethod, null, drwDoc, new object[] { originalSheetName }); } catch { }
            }
        }
    }
}
"@
}

# ==============================================================================
# Centralized Diagnostic Logger (Writes to %LOCALAPPDATA%\SWSpec\logs\app.log and %PROGRAMDATA%\SWSpec\logs\app.log)
# ==============================================================================
$script:LogDir = Join-Path $env:LOCALAPPDATA "SWSpec\logs"
if (-not (Test-Path $script:LogDir)) { try { New-Item -ItemType Directory -Path $script:LogDir -Force | Out-Null } catch {} }
$script:AppLogPath = Join-Path $script:LogDir "app.log"

$script:SharedLogDir = Join-Path $env:ProgramData "SWSpec\logs"
if (-not (Test-Path $script:SharedLogDir)) { try { New-Item -ItemType Directory -Path $script:SharedLogDir -Force | Out-Null } catch {} }
$script:SharedAppLogPath = Join-Path $script:SharedLogDir "app.log"

function Write-AppLog([string]$level, [string]$cat, [string]$msg) {
    try {
        $ts = [DateTime]::Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
        $line = "[$ts] [$($level.PadRight(5))] [P:$PID] [$cat] $msg"
        if ($script:AppLogPath) {
            [System.IO.File]::AppendAllText($script:AppLogPath, $line + [System.Environment]::NewLine, [System.Text.Encoding]::UTF8)
        }
        if ($script:SharedAppLogPath) {
            [System.IO.File]::AppendAllText($script:SharedAppLogPath, $line + [System.Environment]::NewLine, [System.Text.Encoding]::UTF8)
        }
    } catch {}
}

function Show-DiagnosticLogs() {
    try {
        Write-AppLog "INFO " "UI" "Opening diagnostic logs..."
        if (Test-Path $script:LogDir) {
            Start-Process explorer.exe "`"$script:LogDir`""
        } elseif (Test-Path $script:SharedLogDir) {
            Start-Process explorer.exe "`"$script:SharedLogDir`""
        }
        
        $candidateLogs = @(
            (Join-Path $script:LogDir "addin.log"),
            (Join-Path $script:SharedLogDir "addin.log"),
            $script:AppLogPath,
            $script:SharedAppLogPath,
            (Join-Path $script:LogDir "launcher.log"),
            (Join-Path $script:SharedLogDir "launcher.log")
        )
        foreach ($cl in $candidateLogs) {
            if (Test-Path $cl) {
                Start-Process notepad.exe "`"$cl`""
                break
            }
        }
    } catch {
        Write-AppLog "ERROR" "UI" "Failed to show diagnostic logs: $_"
    }
}

Write-AppLog "INFO " "App" "SWSpec application session initialized. PID: $PID, Args: $($args -join ' ')"


function Set-NativeTitleBarTheme($win, [bool]$dark) {
    if ($null -eq $win) { return }
    try {
        $hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($win)).Handle
        if ($hwnd -ne [IntPtr]::Zero) {
            # COLORREF is 0x00BBGGRR: Dark caption #21242B -> 0x002B2421, Dark text #F1F5F9 -> 0x00F9F5F1
            # Light caption #FFFFFF -> 0x00FFFFFF, Light text #0F172A -> 0x002A170F
            $capColor = if ($dark) { 0x002B2421 } else { 0x00FFFFFF }
            $txtColor = if ($dark) { 0x00F9F5F1 } else { 0x002A170F }
            [SWSpecDwmHelper]::ApplyTitleBar($hwnd, $dark, $capColor, $txtColor)
        }
    } catch {}
}

function Set-ModalWindowChrome($dlgWin, [bool]$setOwner = $true) {
    if ($null -eq $dlgWin) { return }
    if ($setOwner -and $null -ne $window -and $window.IsLoaded -and $window.IsVisible) {
        try { $dlgWin.Owner = $window } catch {}
    } elseif (-not $setOwner) {
        try { $dlgWin.Owner = $null } catch {}
    }
    if ($null -ne $window -and $null -ne $window.Icon) {
        $dlgWin.Icon = $window.Icon
    } elseif ($script:icoPath -and (Test-Path $script:icoPath)) {
        try {
            $uri = New-Object System.Uri(([System.IO.Path]::GetFullPath($script:icoPath)), [System.UriKind]::Absolute)
            $dlgWin.Icon = [System.Windows.Media.Imaging.BitmapFrame]::Create($uri)
        } catch {}
    }
    if ($null -ne $window -and $null -ne $window.Resources) {
        if (-not $dlgWin.Resources.MergedDictionaries.Contains($window.Resources)) {
            $dlgWin.Resources.MergedDictionaries.Add($window.Resources)
        }
    }
    $dlgWin.Add_SourceInitialized({
        param($s, $e)
        Set-NativeTitleBarTheme $s ([bool]$script:isDark)
        try {
            $hwndDlg = (New-Object System.Windows.Interop.WindowInteropHelper($s)).Handle
            if ($hwndDlg -ne [IntPtr]::Zero -and $script:icoPath -and (Test-Path $script:icoPath)) {
                $fullIco = [System.IO.Path]::GetFullPath($script:icoPath)
                $icoBig = New-Object System.Drawing.Icon($fullIco, 32, 32)
                $icoSmall = New-Object System.Drawing.Icon($fullIco, 16, 16)
                [SWSpecDwmHelper]::SendMessage($hwndDlg, 0x0080, [IntPtr]1, $icoBig.Handle)
                [SWSpecDwmHelper]::SendMessage($hwndDlg, 0x0080, [IntPtr]0, $icoSmall.Handle)
            }
        } catch {}
    })
}

# Native WPF Pure-Vector GOST 2.106-96 / 2.104-2006 Sheet Renderer (Zero Rasterization at 25%..400%!)
if (-not ([System.Management.Automation.PSTypeName]"SWSpecVectorSheetCanvas").Type) {
    Add-Type -ReferencedAssemblies PresentationFramework, PresentationCore, WindowsBase, System.Xaml -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

public sealed class SWSpecVecLine
{
    public double X1;
    public double Y1;
    public double X2;
    public double Y2;
}

public sealed class SWSpecVecLabel
{
    public string Text;
    public double X;
    public double Y;
    public double Size;
    public bool Rotated;
}

public sealed class SWSpecVecRow
{
    public string Type;
    public string Format;
    public string Zone;
    public string Pos;
    public string Designation;
    public string Name;
    public string Qty;
    public string Note;
}

public sealed class SWSpecVecStamp
{
    public string Designation = "";
    public string Name = "";
    public string Organization = "";
    public string Developer = "";
    public string Checker = "";
    public string TechChecker = "";
    public string NormControl = "";
    public string Approver = "";
    public string Letter1 = "";
    public string Letter2 = "";
    public string Letter3 = "";
}

public sealed class SWSpecVecPageTemplate
{
    public List<SWSpecVecLine> ThinLines = new List<SWSpecVecLine>();
    public List<SWSpecVecLine> ThickLines = new List<SWSpecVecLine>();
    public List<SWSpecVecLabel> Labels = new List<SWSpecVecLabel>();
}

public class SWSpecVectorSheetCanvas : FrameworkElement
{
    private const double PtToDipBase = 96.0 / 72.0;
    private const double ItalicAngleDeg = -15.0;
    private const double WrapSafetyMarginPt = 4.5;
    private static readonly double OverhangRatio = 0.64 * Math.Tan(15.0 * Math.PI / 180.0);

    public double PageWidthPt = 595.22;
    public double PageHeightPt = 842.0;
    public double RowY0 = 56.3;
    public double RowH = 22.52;
    public double BaselineOffset = 16.04;
    public double UnderlineOffset = 2.19;
    public double SzTable = 13.52;
    public double SzStampDesig = 30.15;
    public double SzStampName = 24.96;
    public double SzStampComp = 15.60;
    public double SzStampSmall = 11.44;

    public SWSpecVecPageTemplate Page1Template = new SWSpecVecPageTemplate();
    public SWSpecVecPageTemplate Page2Template = new SWSpecVecPageTemplate();
    public List<SWSpecVecRow> PageRows = new List<SWSpecVecRow>();
    public SWSpecVecStamp Stamp = new SWSpecVecStamp();

    private double _zoom = 1.0;
    private int _sheetNumber = 1;
    private int _totalSheets = 1;
    private Typeface _gostTypeface;
    private DrawingGroup _cachedTemplateDrawing;
    private int _cachedTemplateSheet = -1;
    private double _cachedTemplateZoom = -1;

    public SWSpecVectorSheetCanvas()
    {
        this.SnapsToDevicePixels = true;
        this.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        _gostTypeface = new Typeface(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    }

    public void LoadFontDirectory(string fontDirPath)
    {
        try
        {
            if (!string.IsNullOrEmpty(fontDirPath))
            {
                string norm = fontDirPath.Replace('\\', '/');
                if (!norm.EndsWith("/")) norm += "/";
                Uri uri = new Uri("file:///" + norm);
                foreach (FontFamily ff in Fonts.GetFontFamilies(uri))
                {
                    _gostTypeface = new Typeface(ff, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                    break;
                }
            }
        }
        catch { }
    }

    public double Zoom
    {
        get { return _zoom; }
        set
        {
            double clamped = Math.Max(0.25, Math.Min(4.0, value));
            if (Math.Abs(_zoom - clamped) > 0.0001)
            {
                _zoom = clamped;
                InvalidateMeasure();
                InvalidateVisual();
            }
        }
    }

    public void SetSheetData(int sheetNumber, int totalSheets, List<SWSpecVecRow> rows, SWSpecVecStamp stamp)
    {
        _sheetNumber = Math.Max(1, sheetNumber);
        _totalSheets = Math.Max(1, totalSheets);
        PageRows = rows ?? new List<SWSpecVecRow>();
        Stamp = stamp ?? new SWSpecVecStamp();
        InvalidateVisual();
    }

    public bool IsPointInStamp(Point pt)
    {
        double scale = PtToDipBase * _zoom;
        if (scale <= 0.001) return false;
        double yPt = pt.Y / scale;
        return (_sheetNumber == 1) ? (yPt >= 709.0) : (yPt >= 779.0);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = PtToDipBase * _zoom;
        return new Size(Math.Round(PageWidthPt * scale), Math.Round(PageHeightPt * scale));
    }

    private static double SnapCoord(double dip, double dpi, double pxWidth)
    {
        bool odd = (((int)Math.Round(pxWidth)) % 2) != 0;
        return odd ? (Math.Floor(dip * dpi) + 0.5) / dpi : Math.Round(dip * dpi) / dpi;
    }

    private static void DrawLines(DrawingContext dc, List<SWSpecVecLine> lines, Pen pen, double pxWidth, double scale, double dpiX, double dpiY)
    {
        if (lines == null) return;
        for (int i = 0; i < lines.Count; i++)
        {
            SWSpecVecLine ln = lines[i];
            bool isHoriz = Math.Abs(ln.Y1 - ln.Y2) <= 0.15;
            bool isVert = Math.Abs(ln.X1 - ln.X2) <= 0.15;
            double x1 = ln.X1 * scale;
            double y1 = ln.Y1 * scale;
            double x2 = ln.X2 * scale;
            double y2 = ln.Y2 * scale;

            if (isHoriz)
            {
                double sy = SnapCoord((y1 + y2) * 0.5, dpiY, pxWidth);
                double sx1 = Math.Round(x1 * dpiX) / dpiX;
                double sx2 = Math.Round(x2 * dpiX) / dpiX;
                dc.DrawLine(pen, new Point(sx1, sy), new Point(sx2, sy));
            }
            else if (isVert)
            {
                double sx = SnapCoord((x1 + x2) * 0.5, dpiX, pxWidth);
                double sy1 = Math.Round(y1 * dpiY) / dpiY;
                double sy2 = Math.Round(y2 * dpiY) / dpiY;
                dc.DrawLine(pen, new Point(sx, sy1), new Point(sx, sy2));
            }
            else
            {
                dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
            }
        }
    }

    private FormattedText CreateText(string text, double sizePt, double scale, double dpiX)
    {
        double emSize = Math.Max(1.0, sizePt * scale);
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            _gostTypeface,
            emSize,
            Brushes.Black,
            null,
            TextFormattingMode.Ideal,
            dpiX);
    }

    public double MeasureTableTextPt(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0.0;
        return CreateText(text, SzTable, 1.0, 1.0).WidthIncludingTrailingWhitespace;
    }

    public double GetEffectiveWrapWidthPt(double colLeft, double colRight, double padLeft, double padRight)
    {
        double avail = (colRight - colLeft) - padLeft - padRight - (SzTable * OverhangRatio) - WrapSafetyMarginPt;
        return Math.Max(12.0, avail);
    }

    private void DrawItalicText(DrawingContext dc, string text, double xPt, double yBasePt, double sizePt, bool rotated, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;
        FormattedText ft = CreateText(text, sizePt, scale, dpiX);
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

    private void DrawCentered(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double pad, double scale, double dpiX, out double outXPt, out double outWidthPt)
    {
        outXPt = colLeft;
        outWidthPt = 0.0;
        if (string.IsNullOrEmpty(text)) return;

        double colW = colRight - colLeft;
        double avail = colW - 2.0 * pad;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double totalVisualW = tLenPt + sz * OverhangRatio;

        if (totalVisualW > avail && totalVisualW > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / totalVisualW));
            ft = CreateText(text, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        }

        double cx = (colLeft + colRight - tLenPt) * 0.5;
        if (colW < 25.0)
        {
            cx = Math.Max(colLeft + 1.0, cx - (sz * OverhangRatio) * 0.4);
        }

        double ox = cx * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();

        outXPt = cx;
        outWidthPt = tLenPt;
    }

    private void DrawLeft(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double padLeft, double padRight, double scale, double dpiX, bool allowShrink = false)
    {
        if (string.IsNullOrEmpty(text)) return;
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        if (allowShrink && (tLenPt + sz * OverhangRatio) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + sz * OverhangRatio)));
            ft = CreateText(text, sz, scale, dpiX);
        }

        double ox = (colLeft + padLeft) * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();
    }

    private void DrawRight(DrawingContext dc, string text, double colLeft, double colRight, double yBasePt, double sizePt, double padLeft, double padRight, double scale, double dpiX)
    {
        if (string.IsNullOrEmpty(text)) return;
        double avail = (colRight - colLeft) - padLeft - padRight;
        double sz = sizePt;

        FormattedText ft = CreateText(text, sz, scale, dpiX);
        double tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
        double overhang = sz * OverhangRatio;
        if ((tLenPt + overhang) > avail && tLenPt > 0.001)
        {
            sz = Math.Max(7.5, sz * (avail / (tLenPt + overhang)));
            ft = CreateText(text, sz, scale, dpiX);
            tLenPt = ft.WidthIncludingTrailingWhitespace / scale;
            overhang = sz * OverhangRatio;
        }

        double xPt = colRight - padRight - tLenPt - (overhang * 0.75);
        double ox = xPt * scale;
        double oy = yBasePt * scale;
        dc.PushTransform(new SkewTransform(ItalicAngleDeg, 0.0, ox, oy));
        dc.DrawText(ft, new Point(ox, oy - ft.Baseline));
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double dpiX = dpi.DpiScaleX > 0.1 ? dpi.DpiScaleX : 1.0;
        double dpiY = dpi.DpiScaleY > 0.1 ? dpi.DpiScaleY : 1.0;

        double scale = PtToDipBase * _zoom;
        double sheetW = Math.Round(PageWidthPt * scale);
        double sheetH = Math.Round(PageHeightPt * scale);

        // Crisp pure white paper fill
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, sheetW, sheetH));

        // Exact integer physical pixel stroke widths (GOST 2.303 S vs S/3 contrast at EVERY zoom 25%..400%!)
        double thinPx = Math.Max(1.0, Math.Round(0.55 * scale * dpiX));
        double thickPx = Math.Max(2.0, Math.Round(1.45 * scale * dpiX));
        double ulPx = Math.Max(1.0, Math.Round(0.85 * scale * dpiX));

        Pen thinPen = new Pen(Brushes.Black, thinPx / dpiX) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thinPen.Freeze();
        Pen thickPen = new Pen(Brushes.Black, thickPx / dpiX) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        thickPen.Freeze();
        Pen ulPen = new Pen(Brushes.Black, ulPx / dpiX);
        ulPen.Freeze();

        SWSpecVecPageTemplate tmpl = (_sheetNumber == 1) ? Page1Template : Page2Template;

        // 1. Draw cached template vector lines and static labels
        if (_cachedTemplateDrawing == null || _cachedTemplateSheet != _sheetNumber || Math.Abs(_cachedTemplateZoom - _zoom) > 0.001)
        {
            DrawingGroup group = new DrawingGroup();
            using (DrawingContext gdc = group.Open())
            {
                DrawLines(gdc, tmpl.ThinLines, thinPen, thinPx, scale, dpiX, dpiY);
                DrawLines(gdc, tmpl.ThickLines, thickPen, thickPx, scale, dpiX, dpiY);
                if (tmpl.Labels != null)
                {
                    for (int i = 0; i < tmpl.Labels.Count; i++)
                    {
                        SWSpecVecLabel lb = tmpl.Labels[i];
                        DrawItalicText(gdc, lb.Text, lb.X, lb.Y, lb.Size, lb.Rotated, scale, dpiX);
                    }
                }
            }
            group.Freeze();
            _cachedTemplateDrawing = group;
            _cachedTemplateSheet = _sheetNumber;
            _cachedTemplateZoom = _zoom;
        }
        dc.DrawDrawing(_cachedTemplateDrawing);

        // 3. Draw specification rows
        int maxRows = (_sheetNumber == 1) ? 26 : 30;
        if (PageRows != null)
        {
            int count = Math.Min(maxRows, PageRows.Count);
            double dummyX, dummyW;
            for (int idx = 0; idx < count; idx++)
            {
                SWSpecVecRow r = PageRows[idx];
                if (r == null || r.Type == "empty") continue;

                double yBase = RowY0 + idx * RowH + BaselineOffset;
                if (r.Type == "section")
                {
                    if (!string.IsNullOrEmpty(r.Name))
                    {
                        double cx, tw;
                        DrawCentered(dc, r.Name, 308.7, 485.5, yBase, SzTable, 2.0, scale, dpiX, out cx, out tw);
                        double yUl = SnapCoord((yBase + UnderlineOffset) * scale, dpiY, ulPx);
                        dc.DrawLine(ulPen, new Point(cx * scale, yUl), new Point((cx + tw) * scale, yUl));
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(r.Format))
                        DrawCentered(dc, r.Format, 56.1, 73.0, yBase, SzTable, 1.0, scale, dpiX, out dummyX, out dummyW);
                    if (!string.IsNullOrEmpty(r.Zone))
                        DrawCentered(dc, r.Zone, 73.0, 89.8, yBase, SzTable, 1.0, scale, dpiX, out dummyX, out dummyW);
                    if (!string.IsNullOrEmpty(r.Pos))
                        DrawCentered(dc, r.Pos, 89.8, 112.2, yBase, SzTable, 1.0, scale, dpiX, out dummyX, out dummyW);
                    if (!string.IsNullOrEmpty(r.Designation))
                        DrawLeft(dc, r.Designation, 112.2, 308.7, yBase, SzTable, 3.1, 2.5, scale, dpiX);
                    if (!string.IsNullOrEmpty(r.Name))
                        DrawLeft(dc, r.Name, 308.7, 485.5, yBase, SzTable, 3.1, 2.5, scale, dpiX);
                    if (!string.IsNullOrEmpty(r.Qty))
                        DrawCentered(dc, r.Qty, 485.5, 513.5, yBase, SzTable, 1.0, scale, dpiX, out dummyX, out dummyW);
                    if (!string.IsNullOrEmpty(r.Note))
                        DrawLeft(dc, r.Note, 513.5, 575.3, yBase, SzTable, 2.5, 2.5, scale, dpiX);
                }
            }
        }

        // 4. Draw title block (GOST 2.104 Form 2 / Form 2a)
        double dx, dw;
        if (Stamp != null)
        {
            if (_sheetNumber == 1)
            {
                if (!string.IsNullOrEmpty(Stamp.Designation))
                    DrawRight(dc, Stamp.Designation, 238.5, 575.3, 741.36, SzStampDesig, 3.0, 3.1, scale, dpiX);
                if (!string.IsNullOrEmpty(Stamp.Name))
                    DrawCentered(dc, Stamp.Name, 238.5, 434.9, 795.78, SzStampName, 4.0, scale, dpiX, out dx, out dw);
                if (!string.IsNullOrEmpty(Stamp.Organization))
                    DrawCentered(dc, Stamp.Organization, 434.9, 575.3, 805.0, SzStampComp, 3.0, scale, dpiX, out dx, out dw);

                if (!string.IsNullOrEmpty(Stamp.Developer))
                    DrawLeft(dc, Stamp.Developer, 103.8, 168.4, 762.84, SzStampSmall, 3.0, 2.0, scale, dpiX, true);
                if (!string.IsNullOrEmpty(Stamp.Checker))
                    DrawLeft(dc, Stamp.Checker, 103.8, 168.4, 776.88, SzStampSmall, 3.0, 2.0, scale, dpiX, true);
                if (!string.IsNullOrEmpty(Stamp.TechChecker))
                    DrawLeft(dc, Stamp.TechChecker, 103.8, 168.4, 790.98, SzStampSmall, 3.0, 2.0, scale, dpiX, true);
                if (!string.IsNullOrEmpty(Stamp.NormControl))
                    DrawLeft(dc, Stamp.NormControl, 103.8, 168.4, 805.08, SzStampSmall, 3.0, 2.0, scale, dpiX, true);
                if (!string.IsNullOrEmpty(Stamp.Approver))
                    DrawLeft(dc, Stamp.Approver, 103.8, 168.4, 819.12, SzStampSmall, 3.0, 2.0, scale, dpiX, true);

                if (!string.IsNullOrEmpty(Stamp.Letter1))
                    DrawCentered(dc, Stamp.Letter1, 434.9, 449.0, 776.88, SzStampSmall, 0.5, scale, dpiX, out dx, out dw);
                if (!string.IsNullOrEmpty(Stamp.Letter2))
                    DrawCentered(dc, Stamp.Letter2, 449.0, 463.0, 776.88, SzStampSmall, 0.5, scale, dpiX, out dx, out dw);
                if (!string.IsNullOrEmpty(Stamp.Letter3))
                    DrawCentered(dc, Stamp.Letter3, 463.0, 477.0, 776.88, SzStampSmall, 0.5, scale, dpiX, out dx, out dw);

                DrawCentered(dc, "1", 477.0, 519.2, 776.88, SzStampSmall, 1.0, scale, dpiX, out dx, out dw);
                DrawCentered(dc, _totalSheets.ToString(CultureInfo.InvariantCulture), 519.2, 575.3, 776.88, SzStampSmall, 1.0, scale, dpiX, out dx, out dw);
            }
            else
            {
                if (!string.IsNullOrEmpty(Stamp.Designation))
                    DrawRight(dc, Stamp.Designation, 238.5, 547.2, 811.74, SzStampDesig, 3.0, 3.0, scale, dpiX);
                DrawCentered(dc, _sheetNumber.ToString(CultureInfo.InvariantCulture), 547.2, 575.3, 814.92, SzStampSmall, 1.0, scale, dpiX, out dx, out dw);
            }
        }
    }
}
"@
}

# 1. Paths, User Settings & Localization Loader
$scriptDir = $PSScriptRoot
if (-not $scriptDir) { $scriptDir = (Get-Location).Path }
$script:scriptDir = $scriptDir

if (Test-Path (Join-Path $scriptDir "config\i18n")) {
    $i18nDir            = Join-Path $scriptDir "config\i18n"
    $profilesDir        = Join-Path $scriptDir "config\profiles"
    $vectorTemplatePath = Join-Path $scriptDir "config\templates\gost_2_106_a4_vector.json"
    $gostFontsDir       = if (Test-Path (Join-Path $scriptDir "Fonts")) { Join-Path $scriptDir "Fonts" } else { Join-Path $scriptDir "src\SWSpec.UI\Fonts" }
    $userSettingsPath   = Join-Path $scriptDir "config\user_settings.json"
    $icoPath            = if (Test-Path (Join-Path $scriptDir "SWSpec.ico")) { Join-Path $scriptDir "SWSpec.ico" } else { Join-Path $scriptDir "src\SWSpec.UI\Assets\Icons\SWSpec.ico" }
    $pyScript           = if (Test-Path (Join-Path $scriptDir "tools\export_pdf.py")) { Join-Path $scriptDir "tools\export_pdf.py" } else { Join-Path $scriptDir "export_pdf.py" }
} else {
    $i18nDir            = Join-Path $scriptDir "sw-spec\config\i18n"
    $profilesDir        = Join-Path $scriptDir "sw-spec\config\profiles"
    $vectorTemplatePath = Join-Path $scriptDir "sw-spec\config\templates\gost_2_106_a4_vector.json"
    $gostFontsDir       = Join-Path $scriptDir "sw-spec\src\SWSpec.UI\Fonts"
    $userSettingsPath   = Join-Path $scriptDir "sw-spec\config\user_settings.json"
    $icoPath            = Join-Path $scriptDir "sw-spec\src\SWSpec.UI\Assets\Icons\SWSpec.ico"
    $pyScript           = Join-Path $scriptDir "sw-spec\tools\export_pdf.py"
}

$script:i18nDir            = $i18nDir
$script:profilesDir        = $profilesDir
$script:vectorTemplatePath = $vectorTemplatePath
$script:gostFontsDir       = $gostFontsDir
$script:userSettingsPath   = $userSettingsPath
$script:icoPath            = $icoPath
$script:pyScript           = $pyScript
$previewTempDir            = Join-Path ([System.IO.Path]::GetTempPath()) "swspec_preview_render"

$currentLangCode      = "ru-RU"
$currentPage          = 1
$totalPages           = 1
$zoomLevel            = 1.0
$isDark               = $true
$autoCheckUpdates     = $true
$defaultStampProfile  = "default"
$updateAvailable        = $false
$availableUpdateVersion = "0.2.0-alpha"
$currentAppVersion      = "0.2.0-alpha"
$daemonProc           = $null
$daemonReady          = $false
$activeSettingsWindow = $null
$activeStampWindow    = $null
$activeUpdateWindow   = $null
$activeMessageWindow  = $null
$currentFilePath      = ""
$isDirty              = $false
$isLoadingDoc         = $false
$docCreatedAt         = [DateTime]::Now.ToString("yyyy-MM-ddTHH:mm:ss")
$docMeta              = $null
$docLayout            = $null
$docCadSource         = $null
$docConfigs           = $null
$lastCadSnapshot      = $null
$selectedAssemblyConfigs = @()
$isSyncingConfigCombo = $false
$undoStack            = New-Object System.Collections.Generic.List[object]
$redoStack            = New-Object System.Collections.Generic.List[object]
$allRows              = New-Object System.Collections.ObjectModel.ObservableCollection[object]
$unclassifiedComponents = New-Object System.Collections.ArrayList

function New-UnicodeString([int[]]$codes) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($c in $codes) { [void]$sb.Append([char]$c) }
    return $sb.ToString()
}

# Built-in swTemplates property names & GOST literals (Pure ASCII via Unicode code points)
$script:SwPropFormat      = New-UnicodeString @(0x0424,0x043E,0x0440,0x043C,0x0430,0x0442)
$script:SwPropDesignation = New-UnicodeString @(0x041E,0x0431,0x043E,0x0437,0x043D,0x0430,0x0447,0x0435,0x043D,0x0438,0x0435)
$script:SwPropName        = New-UnicodeString @(0x041D,0x0430,0x0438,0x043C,0x0435,0x043D,0x043E,0x0432,0x0430,0x043D,0x0438,0x0435)
$script:SwPropNote        = New-UnicodeString @(0x041F,0x0440,0x0438,0x043C,0x0435,0x0447,0x0430,0x043D,0x0438,0x0435)
$script:SwPropSection     = New-UnicodeString @(0x0420,0x0430,0x0437,0x0434,0x0435,0x043B)
$script:SwRuYes           = New-UnicodeString @(0x0414,0x0430)
$script:SwRuSbSuffix      = New-UnicodeString @(0x0421,0x0411)
$script:SwRuAssemblyDrw   = New-UnicodeString @(0x0421,0x0431,0x043E,0x0440,0x043E,0x0447,0x043D,0x044B,0x0439,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436)

function Load-UserSettings() {
    if (Test-Path $script:userSettingsPath) {
        try {
            $raw = [System.IO.File]::ReadAllText($script:userSettingsPath, [System.Text.Encoding]::UTF8)
            $cfg = ConvertFrom-Json $raw
            if ($cfg) {
                if ($cfg.theme -eq "light") { $script:isDark = $false }
                elseif ($cfg.theme -eq "dark") { $script:isDark = $true }
                if ($cfg.language -eq "ru-RU" -or $cfg.language -eq "en-US") {
                    $script:currentLangCode = [string]$cfg.language
                }
                if ($null -ne $cfg.autoCheckUpdates) {
                    $script:autoCheckUpdates = [bool]$cfg.autoCheckUpdates
                }
                if ($cfg.PSObject.Properties["defaultStampProfile"] -and -not [string]::IsNullOrWhiteSpace([string]$cfg.defaultStampProfile)) {
                    $script:defaultStampProfile = [string]$cfg.defaultStampProfile
                }
            }
        } catch {}
    }
}

function Save-UserSettings() {
    try {
        $dir = [System.IO.Path]::GetDirectoryName($script:userSettingsPath)
        if ($dir -and -not (Test-Path $dir)) {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
        }
        $payload = [ordered]@{
            theme               = if ($script:isDark) { "dark" } else { "light" }
            language            = $script:currentLangCode
            autoCheckUpdates    = [bool]$script:autoCheckUpdates
            defaultStampProfile = if ($script:defaultStampProfile) { [string]$script:defaultStampProfile } else { "default" }
        }
        $json = $payload | ConvertTo-Json -Depth 4
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($script:userSettingsPath, $json, $utf8NoBom)
    } catch {}
}

function Get-AvailableStampProfiles() {
    $list = New-Object System.Collections.ArrayList
    if (Test-Path $script:profilesDir) {
        Get-ChildItem -Path $script:profilesDir -Filter "*.json" | Sort-Object Name | ForEach-Object {
            [void]$list.Add([System.IO.Path]::GetFileNameWithoutExtension($_.Name))
        }
    }
    if ($list.Count -eq 0) { [void]$list.Add("default") }
    return @($list.ToArray())
}

function Apply-StampProfileToDocMeta([string]$profileName, [bool]$applyEmpty = $false) {
    if (-not $profileName) { $profileName = "default" }
    if ($null -eq $script:docMeta) { return $false }
    $ppath = Join-Path $script:profilesDir "$profileName.json"
    if (-not (Test-Path $ppath)) { return $false }
    try {
        $pobj = ConvertFrom-Json ([System.IO.File]::ReadAllText($ppath, [System.Text.Encoding]::UTF8))
        if ($pobj -and $pobj.Stamp) {
            $s = $pobj.Stamp
            $map = @(
                @("DevelopedBy",   "developer"),
                @("CheckedBy",     "checker"),
                @("TechControlBy", "tech_checker"),
                @("NormControlBy", "norm_checker"),
                @("ApprovedBy",    "approver"),
                @("Organization",  "company"),
                @("Department",    "department"),
                @("Letter1",       "letter1"),
                @("Letter2",       "letter2"),
                @("Letter3",       "letter3")
            )
            foreach ($pair in $map) {
                $srcKey = $pair[0]; $dstKey = $pair[1]
                $val = if ($s.PSObject.Properties[$srcKey] -and $null -ne $s.$srcKey) { [string]$s.$srcKey } else { "" }
                if ($applyEmpty -or $val -ne "") {
                    $script:docMeta[$dstKey] = $val
                }
            }
            if ($null -ne $script:docLayout) {
                $script:docLayout.profile_name = $profileName
            }
            return $true
        }
    } catch {}
    return $false
}

function Load-LanguageDictionary([string]$code) {
    $path = Join-Path $i18nDir "$code.json"
    if (Test-Path $path) {
        $raw = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
        return (ConvertFrom-Json $raw)
    }
    return $null
}

function Get-LocStr($obj, [string]$prop, [string]$fallback) {
    if ($null -ne $obj -and $obj.PSObject.Properties[$prop]) {
        $val = $obj.$prop
        if ($null -ne $val -and ([string]$val) -ne "") {
            return [string]$val
        }
    }
    return $fallback
}

Load-UserSettings

$lang = Load-LanguageDictionary $currentLangCode
if (-not $lang) {
    $currentLangCode = "ru-RU"
    $lang = Load-LanguageDictionary $currentLangCode
}
if (-not $lang) {
    Write-Error "Localization file not found in: $i18nDir"
    exit 1
}

# 2. Font Configuration (Embedded Project Font)
$fontCandidates = @(
    (Join-Path $scriptDir "Fonts\GOST-TypeA.ttf"),
    (Join-Path $scriptDir "GOST-TypeA.ttf"),
    (Join-Path $scriptDir "sw-spec\src\SWSpec.UI\Fonts\GOST-TypeA.ttf"),
    (Join-Path $scriptDir "sw-spec\templates\fonts\GOST-TypeA.ttf")
)
$fontFile = $fontCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1

$gostFontFamily = if ($fontFile) {
    $dirName = [System.IO.Path]::GetDirectoryName($fontFile)
    $folderUri = "file:///" + ($dirName -replace '\\', '/') + "/"
    New-Object System.Windows.Media.FontFamily($folderUri + "#" + $lang.FontGostName + ", Arial, Consolas")
} else {
    New-Object System.Windows.Media.FontFamily("Arial, Consolas")
}

# 3. Semantic Theme Palettes (Dark & Light)
$darkPalette = [ordered]@{
    BrushWindowBg        = "#181A1F"
    BrushSurfaceBg       = "#21242B"
    BrushToolbarBg       = "#21242B"
    BrushBorder          = "#323642"
    BrushTextPrimary     = "#F1F5F9"
    BrushTextSecondary   = "#94A3B8"
    BrushAccent          = "#2563EB"
    BrushAccentHover     = "#3B82F6"
    BrushButtonHover     = "#2E3340"
    BrushTabActiveBg     = "#1C1F26"
    BrushTabActiveFg     = "#FFFFFF"
    BrushTabInactiveBg   = "#181A1F"
    BrushTabInactiveFg   = "#94A3B8"
    BrushComboBg         = "#2A2E39"
    BrushComboFg         = "#F1F5F9"
    BrushComboPopupBg    = "#252932"
    BrushTableBg         = "#1C1F26"
    BrushTableAltBg      = "#22262F"
    BrushTableHeaderBg   = "#272B36"
    BrushTableHeaderFg   = "#E2E8F0"
    BrushTableGrid       = "#333846"
    BrushTableRowHover   = "#2A2F3D"
    BrushTableSelectedBg = "#1E3A5F"
    BrushTableSelectedFg = "#FFFFFF"
    BrushSectionRowBg    = "#263047"
    BrushSectionRowFg    = "#93C5FD"
    BrushRowNumBg        = "#232732"
    BrushRowNumFg        = "#94A3B8"
    BrushStatusBg        = "#1E293B"
    BrushStatusFg        = "#E2E8F0"
    BrushSuccess         = "#22C55E"
    BrushDanger          = "#EF4444"
}

$lightPalette = [ordered]@{
    BrushWindowBg        = "#EAEEF3"
    BrushSurfaceBg       = "#F8FAFC"
    BrushToolbarBg       = "#FFFFFF"
    BrushBorder          = "#CBD5E1"
    BrushTextPrimary     = "#0F172A"
    BrushTextSecondary   = "#475569"
    BrushAccent          = "#2563EB"
    BrushAccentHover     = "#1D4ED8"
    BrushButtonHover     = "#E2E8F0"
    BrushTabActiveBg     = "#FFFFFF"
    BrushTabActiveFg     = "#0F172A"
    BrushTabInactiveBg   = "#E2E8F0"
    BrushTabInactiveFg   = "#475569"
    BrushComboBg         = "#FFFFFF"
    BrushComboFg         = "#0F172A"
    BrushComboPopupBg    = "#FFFFFF"
    BrushTableBg         = "#FFFFFF"
    BrushTableAltBg      = "#F8FAFC"
    BrushTableHeaderBg   = "#E2E8F0"
    BrushTableHeaderFg   = "#0F172A"
    BrushTableGrid       = "#CBD5E1"
    BrushTableRowHover   = "#F1F5F9"
    BrushTableSelectedBg = "#DBEAFE"
    BrushTableSelectedFg = "#0F172A"
    BrushSectionRowBg    = "#E0ECFF"
    BrushSectionRowFg    = "#1E3A8A"
    BrushRowNumBg        = "#F1F5F9"
    BrushRowNumFg        = "#475569"
    BrushStatusBg        = "#1E3A5F"
    BrushStatusFg        = "#FFFFFF"
    BrushSuccess         = "#16A34A"
    BrushDanger          = "#DC2626"
}

# 4. Main Window XAML (100% DynamicResource Theme System, Pure ASCII)
[xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="SW-Specification"
        Width="1320" Height="860"
        MinWidth="1060" MinHeight="640"
        WindowState="Maximized"
        WindowStartupLocation="CenterScreen"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">

    <Window.Resources>
        <!-- Semantic Brushes (Default Dark, Swapped Dynamically at Runtime) -->
        <SolidColorBrush x:Key="BrushWindowBg" Color="#181A1F" />
        <SolidColorBrush x:Key="BrushSurfaceBg" Color="#21242B" />
        <SolidColorBrush x:Key="BrushToolbarBg" Color="#21242B" />
        <SolidColorBrush x:Key="BrushBorder" Color="#323642" />
        <SolidColorBrush x:Key="BrushTextPrimary" Color="#F1F5F9" />
        <SolidColorBrush x:Key="BrushTextSecondary" Color="#94A3B8" />
        <SolidColorBrush x:Key="BrushAccent" Color="#2563EB" />
        <SolidColorBrush x:Key="BrushAccentHover" Color="#3B82F6" />
        <SolidColorBrush x:Key="BrushButtonHover" Color="#2E3340" />
        <SolidColorBrush x:Key="BrushTabActiveBg" Color="#1C1F26" />
        <SolidColorBrush x:Key="BrushTabActiveFg" Color="#FFFFFF" />
        <SolidColorBrush x:Key="BrushTabInactiveBg" Color="#181A1F" />
        <SolidColorBrush x:Key="BrushTabInactiveFg" Color="#94A3B8" />
        <SolidColorBrush x:Key="BrushComboBg" Color="#2A2E39" />
        <SolidColorBrush x:Key="BrushComboFg" Color="#F1F5F9" />
        <SolidColorBrush x:Key="BrushComboPopupBg" Color="#252932" />
        <SolidColorBrush x:Key="BrushTableBg" Color="#1C1F26" />
        <SolidColorBrush x:Key="BrushTableAltBg" Color="#22262F" />
        <SolidColorBrush x:Key="BrushTableHeaderBg" Color="#272B36" />
        <SolidColorBrush x:Key="BrushTableHeaderFg" Color="#E2E8F0" />
        <SolidColorBrush x:Key="BrushTableGrid" Color="#333846" />
        <SolidColorBrush x:Key="BrushTableRowHover" Color="#2A2F3D" />
        <SolidColorBrush x:Key="BrushTableSelectedBg" Color="#1E3A5F" />
        <SolidColorBrush x:Key="BrushTableSelectedFg" Color="#FFFFFF" />
        <SolidColorBrush x:Key="BrushSectionRowBg" Color="#263047" />
        <SolidColorBrush x:Key="BrushSectionRowFg" Color="#93C5FD" />
        <SolidColorBrush x:Key="BrushRowNumBg" Color="#232732" />
        <SolidColorBrush x:Key="BrushRowNumFg" Color="#94A3B8" />
        <SolidColorBrush x:Key="BrushStatusBg" Color="#1E293B" />
        <SolidColorBrush x:Key="BrushStatusFg" Color="#E2E8F0" />
        <SolidColorBrush x:Key="BrushSuccess" Color="#22C55E" />
        <SolidColorBrush x:Key="BrushDanger" Color="#EF4444" />

        <!-- Shared Modern CAD Stroked Toolbar Icon Style (24x24 Canvas, uniform 1.8px rounded stroke) -->
        <Style x:Key="ToolbarIconPath" TargetType="Path">
            <Setter Property="Stroke" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="StrokeThickness" Value="1.8" />
            <Setter Property="StrokeStartLineCap" Value="Round" />
            <Setter Property="StrokeEndLineCap" Value="Round" />
            <Setter Property="StrokeLineJoin" Value="Round" />
            <Setter Property="Fill" Value="Transparent" />
        </Style>

        <!-- Icon-Only Toolbar Button (Uniform 34x34, CornerRadius=6, Padding=0) -->
        <Style x:Key="IconToolbarButton" TargetType="Button">
            <Setter Property="Width" Value="34" />
            <Setter Property="Height" Value="34" />
            <Setter Property="Margin" Value="2,0" />
            <Setter Property="Padding" Value="0" />
            <Setter Property="Background" Value="Transparent" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="Transparent" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                CornerRadius="6"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.4" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Accent Icon-Only Toolbar Button (Primary CAD Action, Uniform 34x34) -->
        <Style x:Key="AccentIconToolbarButton" TargetType="Button">
            <Setter Property="Width" Value="34" />
            <Setter Property="Height" Value="34" />
            <Setter Property="Margin" Value="2,0" />
            <Setter Property="Padding" Value="0" />
            <Setter Property="Background" Value="{DynamicResource BrushAccent}" />
            <Setter Property="Foreground" Value="#FFFFFF" />
            <Setter Property="BorderBrush" Value="Transparent" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                CornerRadius="6"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushAccentHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Opacity" Value="0.85" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.4" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Compact Theme-Aware Secondary Button (Sheet Nav / Zoom) -->
        <Style x:Key="SmallActionButton" TargetType="Button">
            <Setter Property="Height" Value="28" />
            <Setter Property="Padding" Value="10,0" />
            <Setter Property="Margin" Value="2,0" />
            <Setter Property="Background" Value="{DynamicResource BrushComboBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                CornerRadius="5"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.4" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Accent Action Button (e.g. Update Banner) -->
        <Style x:Key="AccentActionButton" TargetType="Button">
            <Setter Property="Height" Value="26" />
            <Setter Property="Padding" Value="12,0" />
            <Setter Property="Background" Value="{DynamicResource BrushAccent}" />
            <Setter Property="Foreground" Value="#FFFFFF" />
            <Setter Property="BorderThickness" Value="0" />
            <Setter Property="FontWeight" Value="SemiBold" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                CornerRadius="5"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushAccentHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Opacity" Value="0.85" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Unified Fluent Modal Dialog Buttons & CheckBox (Inherited by all dialogs via MergedDictionaries) -->
        <Style x:Key="ModalPrimaryButton" TargetType="Button">
            <Setter Property="Background" Value="{DynamicResource BrushAccent}" />
            <Setter Property="Foreground" Value="#FFFFFF" />
            <Setter Property="BorderThickness" Value="0" />
            <Setter Property="Padding" Value="16,7" />
            <Setter Property="FontSize" Value="12.5" />
            <Setter Property="FontWeight" Value="SemiBold" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                CornerRadius="6"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushAccentHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Opacity" Value="0.85" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.45" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="ModalSecondaryButton" TargetType="Button">
            <Setter Property="Background" Value="{DynamicResource BrushComboBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Padding" Value="14,6" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Button">
                        <Border x:Name="Bd"
                                Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                CornerRadius="6"
                                Padding="{TemplateBinding Padding}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                            </Trigger>
                            <Trigger Property="IsPressed" Value="True">
                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.45" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key="ModalCheckBox" TargetType="CheckBox">
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="VerticalContentAlignment" Value="Center" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="CheckBox">
                        <StackPanel Orientation="Horizontal" Background="Transparent" VerticalAlignment="Center">
                            <Border x:Name="CheckBoxBorder"
                                    Width="17" Height="17"
                                    CornerRadius="4"
                                    Background="{DynamicResource BrushComboBg}"
                                    BorderBrush="{DynamicResource BrushBorder}"
                                    BorderThickness="1.3"
                                    VerticalAlignment="Center"
                                    SnapsToDevicePixels="True">
                                <Path x:Name="CheckMark"
                                      Data="M 3.5,8.5 L 6.8,11.8 L 12.8,4.8"
                                      Stroke="#FFFFFF"
                                      StrokeThickness="2"
                                      StrokeStartLineCap="Round"
                                      StrokeEndLineCap="Round"
                                      StrokeLineJoin="Round"
                                      Visibility="Collapsed" />
                            </Border>
                            <ContentPresenter Margin="8,0,0,0"
                                              VerticalAlignment="Center"
                                              RecognizesAccessKey="True" />
                        </StackPanel>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="CheckBoxBorder" Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
                            </Trigger>
                            <Trigger Property="IsChecked" Value="True">
                                <Setter TargetName="CheckBoxBorder" Property="Background" Value="{DynamicResource BrushAccent}" />
                                <Setter TargetName="CheckBoxBorder" Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
                                <Setter TargetName="CheckMark" Property="Visibility" Value="Visible" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.45" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom TabControl Template -->
        <Style TargetType="TabControl">
            <Setter Property="Background" Value="{DynamicResource BrushWindowBg}" />
            <Setter Property="BorderThickness" Value="0" />
            <Setter Property="Padding" Value="0" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="TabControl">
                        <Grid KeyboardNavigation.TabNavigation="Local">
                            <Grid.RowDefinitions>
                                <RowDefinition Height="Auto" />
                                <RowDefinition Height="*" />
                            </Grid.RowDefinitions>
                            <Border Grid.Row="0"
                                    Background="{DynamicResource BrushSurfaceBg}"
                                    BorderBrush="{DynamicResource BrushBorder}"
                                    BorderThickness="0,0,0,1">
                                <TabPanel x:Name="HeaderPanel"
                                          IsItemsHost="True"
                                          Margin="8,4,8,0"
                                          Panel.ZIndex="1" />
                            </Border>
                            <Border Grid.Row="1"
                                    Background="{DynamicResource BrushWindowBg}"
                                    BorderThickness="0">
                                <ContentPresenter x:Name="PART_SelectedContentHost"
                                                  ContentSource="SelectedContent"
                                                  Margin="0" />
                            </Border>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom TabItem ControlTemplate -->
        <Style TargetType="TabItem">
            <Setter Property="Foreground" Value="{DynamicResource BrushTabInactiveFg}" />
            <Setter Property="Background" Value="{DynamicResource BrushTabInactiveBg}" />
            <Setter Property="FontSize" Value="12.5" />
            <Setter Property="FontWeight" Value="Normal" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="TabItem">
                        <Border x:Name="TabBorder"
                                Background="{DynamicResource BrushTabInactiveBg}"
                                BorderBrush="Transparent"
                                BorderThickness="0,0,0,2"
                                CornerRadius="6,6,0,0"
                                Padding="14,8"
                                Margin="0,0,4,0"
                                SnapsToDevicePixels="True">
                            <ContentPresenter x:Name="ContentSite"
                                              ContentSource="Header"
                                              HorizontalAlignment="Center"
                                              VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                                <Setter TargetName="TabBorder" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                            </Trigger>
                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="TabBorder" Property="Background" Value="{DynamicResource BrushTabActiveBg}" />
                                <Setter TargetName="TabBorder" Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
            <Style.Triggers>
                <Trigger Property="IsMouseOver" Value="True">
                    <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
                </Trigger>
                <Trigger Property="IsSelected" Value="True">
                    <Setter Property="Foreground" Value="{DynamicResource BrushTabActiveFg}" />
                    <Setter Property="FontWeight" Value="SemiBold" />
                </Trigger>
            </Style.Triggers>
        </Style>

        <!-- Custom ComboBoxItem Style (Unified Modern CAD Dropdown) -->
        <Style TargetType="ComboBoxItem">
            <Setter Property="Background" Value="Transparent" />
            <Setter Property="Foreground" Value="{DynamicResource BrushComboFg}" />
            <Setter Property="Padding" Value="10,6" />
            <Setter Property="Margin" Value="0,1" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ComboBoxItem">
                        <Border x:Name="ItemBorder"
                                Background="{TemplateBinding Background}"
                                Padding="{TemplateBinding Padding}"
                                CornerRadius="5"
                                SnapsToDevicePixels="True">
                            <ContentPresenter HorizontalAlignment="Left" VerticalAlignment="Center" />
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property="IsHighlighted" Value="True">
                                <Setter TargetName="ItemBorder" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                            </Trigger>
                            <Trigger Property="IsSelected" Value="True">
                                <Setter TargetName="ItemBorder" Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                                <Setter Property="Foreground" Value="{DynamicResource BrushTableSelectedFg}" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom ComboBox ControlTemplate (Dark & Light Unified CAD Popup) -->
        <Style TargetType="ComboBox">
            <Setter Property="Background" Value="{DynamicResource BrushComboBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushComboFg}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Padding" Value="8,6" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="SnapsToDevicePixels" Value="True" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ComboBox">
                        <Grid>
                            <ToggleButton x:Name="ToggleButton"
                                          Focusable="False"
                                          ClickMode="Press"
                                          Cursor="Hand"
                                          IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
                                <ToggleButton.Template>
                                    <ControlTemplate TargetType="ToggleButton">
                                        <Border x:Name="ComboBorder"
                                                Background="{DynamicResource BrushComboBg}"
                                                BorderBrush="{DynamicResource BrushBorder}"
                                                BorderThickness="1"
                                                CornerRadius="6"
                                                SnapsToDevicePixels="True">
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width="*" />
                                                    <ColumnDefinition Width="26" />
                                                </Grid.ColumnDefinitions>
                                                <Viewbox Grid.Column="1" Width="12" Height="12" HorizontalAlignment="Center" VerticalAlignment="Center">
                                                    <Canvas Width="24" Height="24">
                                                        <Path x:Name="ComboChevron"
                                                              Data="M 6,9 L 12,15 L 18,9"
                                                              Stroke="{DynamicResource BrushTextSecondary}"
                                                              StrokeThickness="2"
                                                              StrokeStartLineCap="Round"
                                                              StrokeEndLineCap="Round"
                                                              StrokeLineJoin="Round"
                                                              Fill="Transparent" />
                                                    </Canvas>
                                                </Viewbox>
                                            </Grid>
                                        </Border>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property="IsMouseOver" Value="True">
                                                <Setter TargetName="ComboBorder" Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
                                                <Setter TargetName="ComboChevron" Property="Stroke" Value="{DynamicResource BrushTextPrimary}" />
                                            </Trigger>
                                            <Trigger Property="IsChecked" Value="True">
                                                <Setter TargetName="ComboBorder" Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
                                                <Setter TargetName="ComboChevron" Property="Stroke" Value="{DynamicResource BrushTextPrimary}" />
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </ToggleButton.Template>
                            </ToggleButton>

                            <ContentPresenter x:Name="ContentSite"
                                              IsHitTestVisible="False"
                                              Content="{TemplateBinding SelectionBoxItem}"
                                              ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                                              ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"
                                              Margin="10,5,28,5"
                                              VerticalAlignment="Center"
                                              HorizontalAlignment="Left" />

                            <Popup x:Name="Popup"
                                   Placement="Bottom"
                                   HorizontalOffset="-8"
                                   VerticalOffset="-4"
                                   IsOpen="{TemplateBinding IsDropDownOpen}"
                                   AllowsTransparency="True"
                                   Focusable="False"
                                   PopupAnimation="Fade">
                                <Grid x:Name="DropDown"
                                      SnapsToDevicePixels="True"
                                      MinWidth="{TemplateBinding ActualWidth}"
                                      MaxHeight="{TemplateBinding MaxDropDownHeight}"
                                      Margin="8,8,8,10">
                                    <Border Background="{DynamicResource BrushComboPopupBg}"
                                            BorderBrush="{DynamicResource BrushBorder}"
                                            BorderThickness="1"
                                            CornerRadius="8"
                                            Padding="4">
                                        <Border.Effect>
                                            <DropShadowEffect BlurRadius="14" ShadowDepth="4" Opacity="0.34" Color="#000000" />
                                        </Border.Effect>
                                        <ScrollViewer VerticalScrollBarVisibility="Auto" SnapsToDevicePixels="True">
                                            <StackPanel IsItemsHost="True" KeyboardNavigation.DirectionalNavigation="Contained" />
                                        </ScrollViewer>
                                    </Border>
                                </Grid>
                            </Popup>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom ContextMenu Style (Dark & Light Unified CAD Dropdown Menu) -->
        <Style TargetType="ContextMenu">
            <Setter Property="Background" Value="{DynamicResource BrushComboPopupBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="HasDropShadow" Value="False" />
            <Setter Property="SnapsToDevicePixels" Value="True" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="ContextMenu">
                        <Border Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                CornerRadius="8"
                                Padding="4"
                                Margin="8,8,10,10"
                                MinWidth="185"
                                SnapsToDevicePixels="True">
                            <Border.Effect>
                                <DropShadowEffect BlurRadius="14" ShadowDepth="4" Opacity="0.36" Color="#000000" />
                            </Border.Effect>
                            <ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle" />
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom MenuItem Style (Leaf Items + Themed Submenu Popup) -->
        <Style TargetType="MenuItem">
            <Setter Property="Background" Value="Transparent" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="Padding" Value="10,7" />
            <Setter Property="Margin" Value="0,1" />
            <Setter Property="FontSize" Value="12.5" />
            <Setter Property="Cursor" Value="Hand" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="MenuItem">
                        <Grid SnapsToDevicePixels="True">
                            <Border x:Name="ItemBorder"
                                    Background="{TemplateBinding Background}"
                                    CornerRadius="5"
                                    Padding="{TemplateBinding Padding}"
                                    SnapsToDevicePixels="True">
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="Auto" />
                                    </Grid.ColumnDefinitions>
                                    <ContentPresenter Grid.Column="0"
                                                      ContentSource="Header"
                                                      RecognizesAccessKey="True"
                                                      VerticalAlignment="Center"
                                                      HorizontalAlignment="Left" />
                                    <Viewbox x:Name="SubmenuArrow"
                                             Grid.Column="1"
                                             Width="12" Height="12"
                                             Margin="14,0,0,0"
                                             VerticalAlignment="Center"
                                             Visibility="Collapsed">
                                        <Canvas Width="24" Height="24">
                                            <Path x:Name="SubmenuChevron"
                                                  Data="M 9,6 L 15,12 L 9,18"
                                                  Stroke="{DynamicResource BrushTextSecondary}"
                                                  StrokeThickness="2"
                                                  StrokeStartLineCap="Round"
                                                  StrokeEndLineCap="Round"
                                                  StrokeLineJoin="Round"
                                                  Fill="Transparent" />
                                        </Canvas>
                                    </Viewbox>
                                </Grid>
                            </Border>

                            <Popup x:Name="PART_Popup"
                                   Placement="Right"
                                   HorizontalOffset="-2"
                                   VerticalOffset="-12"
                                   IsOpen="{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}"
                                   AllowsTransparency="True"
                                   Focusable="False"
                                   PopupAnimation="Fade">
                                <Border Background="{DynamicResource BrushComboPopupBg}"
                                        BorderBrush="{DynamicResource BrushBorder}"
                                        BorderThickness="1"
                                        CornerRadius="8"
                                        Padding="4"
                                        Margin="8,8,10,10"
                                        MinWidth="175"
                                        SnapsToDevicePixels="True">
                                    <Border.Effect>
                                        <DropShadowEffect BlurRadius="14" ShadowDepth="4" Opacity="0.36" Color="#000000" />
                                    </Border.Effect>
                                    <ItemsPresenter x:Name="ItemsPresenter" KeyboardNavigation.DirectionalNavigation="Cycle" />
                                </Border>
                            </Popup>
                        </Grid>
                        <ControlTemplate.Triggers>
                            <Trigger Property="Role" Value="SubmenuHeader">
                                <Setter TargetName="SubmenuArrow" Property="Visibility" Value="Visible" />
                            </Trigger>
                            <Trigger Property="IsHighlighted" Value="True">
                                <Setter TargetName="ItemBorder" Property="Background" Value="{DynamicResource BrushButtonHover}" />
                                <Setter TargetName="SubmenuChevron" Property="Stroke" Value="{DynamicResource BrushTextPrimary}" />
                            </Trigger>
                            <Trigger Property="IsEnabled" Value="False">
                                <Setter Property="Opacity" Value="0.45" />
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom Menu Separator Style (Overrides WPF MenuItem.SeparatorStyleKey to remove 30px Aero gutter!) -->
        <Style x:Key="{x:Static MenuItem.SeparatorStyleKey}" TargetType="Separator">
            <Setter Property="Height" Value="1" />
            <Setter Property="Margin" Value="8,4" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="Separator">
                        <Border Height="1"
                                Background="{DynamicResource BrushBorder}"
                                SnapsToDevicePixels="True" />
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <!-- Custom DataGridCell ControlTemplate (No Default Ugly Blue Focus Box) -->
        <Style TargetType="DataGridCell">
            <Setter Property="Background" Value="Transparent" />
            <Setter Property="BorderThickness" Value="0" />
            <Setter Property="FocusVisualStyle" Value="{x:Null}" />
            <Setter Property="Padding" Value="0" />
            <Setter Property="Template">
                <Setter.Value>
                    <ControlTemplate TargetType="DataGridCell">
                        <Border Background="{TemplateBinding Background}"
                                BorderBrush="{TemplateBinding BorderBrush}"
                                BorderThickness="{TemplateBinding BorderThickness}"
                                SnapsToDevicePixels="True">
                            <ContentPresenter VerticalAlignment="Center" SnapsToDevicePixels="True" />
                        </Border>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
            <Style.Triggers>
                <Trigger Property="IsSelected" Value="True">
                    <Setter Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                    <Setter Property="Foreground" Value="{DynamicResource BrushTableSelectedFg}" />
                </Trigger>
            </Style.Triggers>
        </Style>

        <!-- DataGrid Editing TextBox Style (Theme-Aware Dark & Light) -->
        <Style x:Key="GridEditTextBoxStyle" TargetType="TextBox">
            <Setter Property="Background" Value="{DynamicResource BrushComboBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="CaretBrush" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushAccent}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Padding" Value="4,0" />
            <Setter Property="VerticalContentAlignment" Value="Center" />
        </Style>

        <!-- Centered Cell Text Style -->
        <Style x:Key="GridCellCenteredStyle" TargetType="TextBlock">
            <Setter Property="HorizontalAlignment" Value="Center" />
            <Setter Property="VerticalAlignment" Value="Center" />
            <Setter Property="TextTrimming" Value="CharacterEllipsis" />
        </Style>

        <!-- Left-Aligned Cell Text Style -->
        <Style x:Key="GridCellLeftStyle" TargetType="TextBlock">
            <Setter Property="HorizontalAlignment" Value="Left" />
            <Setter Property="VerticalAlignment" Value="Center" />
            <Setter Property="Padding" Value="6,0" />
            <Setter Property="TextTrimming" Value="CharacterEllipsis" />
        </Style>

        <!-- Name Column Style (Centers and Underlines Section Headers) -->
        <Style x:Key="GridCellNameStyle" TargetType="TextBlock">
            <Setter Property="HorizontalAlignment" Value="Left" />
            <Setter Property="VerticalAlignment" Value="Center" />
            <Setter Property="Padding" Value="6,0" />
            <Setter Property="TextTrimming" Value="CharacterEllipsis" />
            <Style.Triggers>
                <DataTrigger Binding="{Binding IsSection}" Value="True">
                    <Setter Property="HorizontalAlignment" Value="Center" />
                    <Setter Property="TextDecorations" Value="Underline" />
                    <Setter Property="FontWeight" Value="SemiBold" />
                </DataTrigger>
            </Style.Triggers>
        </Style>

        <!-- Row Number Column Cell & Text Styles -->
        <Style x:Key="RowNumTextStyle" TargetType="TextBlock">
            <Setter Property="FontFamily" Value="Segoe UI" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="FontStyle" Value="Normal" />
            <Setter Property="HorizontalAlignment" Value="Center" />
            <Setter Property="VerticalAlignment" Value="Center" />
            <Setter Property="Foreground" Value="{DynamicResource BrushRowNumFg}" />
        </Style>

        <Style x:Key="RowNumCellStyle" TargetType="DataGridCell" BasedOn="{StaticResource {x:Type DataGridCell}}">
            <Setter Property="Background" Value="{DynamicResource BrushRowNumBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushRowNumFg}" />
            <Setter Property="IsTabStop" Value="False" />
        </Style>
    </Window.Resources>

    <Grid x:Name="RootGrid" Background="{DynamicResource BrushWindowBg}">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="26" />
        </Grid.RowDefinitions>

        <!-- ICON-ONLY TOP TOOLBAR (Unified 34x34 buttons, 18x18 stroked 24x24 CAD icons, semantic green=Add / red=Delete) -->
        <Border Grid.Row="0"
                x:Name="TopRibbonBorder"
                Background="{DynamicResource BrushToolbarBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="0,0,0,1"
                Padding="8,5">
            <DockPanel LastChildFill="False">
                <!-- Left Group: File & Stamp -->
                <StackPanel Orientation="Horizontal" DockPanel.Dock="Left" VerticalAlignment="Center">
                    <Button x:Name="BtnNew" Style="{StaticResource IconToolbarButton}" ToolTip="New">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M14,2 H6 A2,2 0 0,0 4,4 V20 A2,2 0 0,0 6,22 H18 A2,2 0 0,0 20,20 V8 Z M14,2 V8 H20 M12,11 V17 M9,14 H15" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnOpen" Style="{StaticResource IconToolbarButton}" ToolTip="Open">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M3,7 A2,2 0 0,1 5,5 H9.5 L11.5,7.5 H19 A2,2 0 0,1 21,9.5 V18 A2,2 0 0,1 19,20 H5 A2,2 0 0,1 3,18 Z" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnSave" Style="{StaticResource IconToolbarButton}" Width="44" ToolTip="Save">
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                            <Viewbox Width="18" Height="18">
                                <Canvas Width="24" Height="24">
                                    <Path Style="{StaticResource ToolbarIconPath}"
                                          Data="M19,21 H5 A2,2 0 0,1 3,19 V5 A2,2 0 0,1 5,3 H16 L21,8 V19 A2,2 0 0,1 19,21 Z M7,3 V8 H15 V3 M7,21 V14 H17 V21" />
                                </Canvas>
                            </Viewbox>
                            <Viewbox Width="10" Height="10" Margin="2,1,0,0">
                                <Canvas Width="24" Height="24">
                                    <Path Style="{StaticResource ToolbarIconPath}" Stroke="{DynamicResource BrushTextSecondary}" StrokeThickness="2.2"
                                          Data="M6,9 L12,15 L18,9" />
                                </Canvas>
                            </Viewbox>
                        </StackPanel>
                    </Button>
                    <Button x:Name="BtnPdf" Style="{StaticResource IconToolbarButton}" ToolTip="Export PDF">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M14,2 H6 A2,2 0 0,0 4,4 V20 A2,2 0 0,0 6,22 H18 A2,2 0 0,0 20,20 V8 Z M14,2 V8 H20 M12,11 V18 M9,15 L12,18 L15,15" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnStamp" Style="{StaticResource IconToolbarButton}" ToolTip="Title Block (Stamp)">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M3,5 A2,2 0 0,1 5,3 H19 A2,2 0 0,1 21,5 V19 A2,2 0 0,1 19,21 H5 A2,2 0 0,1 3,19 Z M9,14 H21 M9,14 V21 M15,14 V21 M9,17.5 H21" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                </StackPanel>

                <Rectangle DockPanel.Dock="Left" Width="1" Height="20" Fill="{DynamicResource BrushBorder}" Margin="7,0" />

                <!-- CAD Group (Read from Assembly + Refresh Drawing Balloons) -->
                <StackPanel Orientation="Horizontal" DockPanel.Dock="Left" VerticalAlignment="Center">
                    <Button x:Name="BtnReadSw" Style="{StaticResource AccentIconToolbarButton}" ToolTip="Read from Assembly">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}" Stroke="#FFFFFF"
                                      Data="M12,3 L20,7.5 V16.5 L12,21 L4,16.5 V7.5 Z M12,12 L20,7.5 M12,12 L4,7.5 M12,12 V21" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnRefreshDrw" Style="{StaticResource IconToolbarButton}" ToolTip="Update Balloons">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M20,12 A8,8 0 0,1 6.3,17.7 M4,12 A8,8 0 0,1 17.7,6.3 M18,3 V7 H14 M6,21 V17 H10" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                </StackPanel>

                <Rectangle DockPanel.Dock="Left" Width="1" Height="20" Fill="{DynamicResource BrushBorder}" Margin="7,0" />

                <!-- Single-Row Editing Group (Insert Dropdown + Delete + Move + Unified Format + Undo/Redo) -->
                <StackPanel Orientation="Horizontal" DockPanel.Dock="Left" VerticalAlignment="Center">
                    <Button x:Name="BtnAddRow" Style="{StaticResource IconToolbarButton}" Width="44" ToolTip="Insert...">
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                            <Viewbox Width="18" Height="18">
                                <Canvas Width="24" Height="24">
                                    <Path Style="{StaticResource ToolbarIconPath}" Stroke="{DynamicResource BrushSuccess}" StrokeThickness="2.1"
                                          Data="M12,5 V19 M5,12 H19" />
                                </Canvas>
                            </Viewbox>
                            <Viewbox Width="10" Height="10" Margin="2,1,0,0">
                                <Canvas Width="24" Height="24">
                                    <Path Style="{StaticResource ToolbarIconPath}" Stroke="{DynamicResource BrushTextSecondary}" StrokeThickness="2.2"
                                          Data="M6,9 L12,15 L18,9" />
                                </Canvas>
                            </Viewbox>
                        </StackPanel>
                    </Button>
                    <Button x:Name="BtnDeleteRow" Style="{StaticResource IconToolbarButton}" ToolTip="Delete Row">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}" Stroke="{DynamicResource BrushDanger}"
                                      Data="M3,6 H21 M8,6 V4 A1,1 0 0,1 9,3 H15 A1,1 0 0,1 16,4 V6 M6,6 L7,20 A1,1 0 0,0 8,21 H16 A1,1 0 0,0 17,20 L18,6 M10,10 V17 M14,10 V17" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnMoveUp" Style="{StaticResource IconToolbarButton}" ToolTip="Move Up (Alt+Up)">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M12,19 V5 M6,11 L12,5 L18,11" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnMoveDown" Style="{StaticResource IconToolbarButton}" ToolTip="Move Down (Alt+Down)">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M12,5 V19 M6,13 L12,19 L18,13" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnFormatAll" Style="{StaticResource IconToolbarButton}" ToolTip="Clean blanks -> Sort -> Renumber -> Auto-wrap">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M11,6 H20 M11,12 H18 M11,18 H15 M6,5 V19 M3.5,16.5 L6,19 L8.5,16.5" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Rectangle Width="1" Height="20" Fill="{DynamicResource BrushBorder}" Margin="7,0" />
                    <Button x:Name="BtnUndo" Style="{StaticResource IconToolbarButton}" ToolTip="Undo (Ctrl+Z)" IsEnabled="False">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M9,14 L4,9 L9,4 M4,9 H14.5 A5.5,5.5 0 0,1 14.5,20 H11" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnRedo" Style="{StaticResource IconToolbarButton}" ToolTip="Redo (Ctrl+Y)" IsEnabled="False">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M15,14 L20,9 L15,4 M20,9 H9.5 A5.5,5.5 0 0,0 9.5,20 H13" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                </StackPanel>

                <!-- Right Group: Help / Updates + Settings -->
                <StackPanel Orientation="Horizontal" DockPanel.Dock="Right" VerticalAlignment="Center">
                    <Button x:Name="BtnCheckUpdates" Style="{StaticResource IconToolbarButton}" ToolTip="Check for Updates" Margin="0,0,4,0">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Fill="{DynamicResource BrushTextPrimary}"
                                      Data="M12 2A10 10 0 0 0 2 12A10 10 0 0 0 12 22A10 10 0 0 0 22 12A10 10 0 0 0 12 2M11 16.5L6.5 12L7.91 10.59L11 13.67L16.59 8.09L18 9.5L11 16.5Z" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                    <Button x:Name="BtnSettings" Style="{StaticResource IconToolbarButton}" ToolTip="Settings">
                        <Viewbox Width="18" Height="18">
                            <Canvas Width="24" Height="24">
                                <Path Style="{StaticResource ToolbarIconPath}"
                                      Data="M15,12 A3,3 0 1,1 9,12 A3,3 0 1,1 15,12 M19.4,15 A1.65,1.65 0 0,0 19.73,16.82 L19.79,16.88 A2,2 0 0,1 16.96,19.71 L16.9,19.65 A1.65,1.65 0 0,0 15.08,19.32 A1.65,1.65 0 0,0 14.08,20.83 V21 A2,2 0 0,1 10.08,21 V20.91 A1.65,1.65 0 0,0 9,19.4 A1.65,1.65 0 0,0 7.18,19.73 L7.12,19.79 A2,2 0 0,1 4.29,16.96 L4.35,16.9 A1.65,1.65 0 0,0 4.68,15.08 A1.65,1.65 0 0,0 3.17,14.08 H3 A2,2 0 0,1 3,10.08 H3.09 A1.65,1.65 0 0,0 4.6,9 A1.65,1.65 0 0,0 4.27,7.18 L4.21,7.12 A2,2 0 0,1 7.04,4.29 L7.1,4.35 A1.65,1.65 0 0,0 8.92,4.68 H9 A1.65,1.65 0 0,0 10,3.17 V3 A2,2 0 0,1 14,3 V3.09 A1.65,1.65 0 0,0 15,4.6 A1.65,1.65 0 0,0 16.82,4.27 L16.88,4.21 A2,2 0 0,1 19.71,7.04 L19.65,7.1 A1.65,1.65 0 0,0 19.32,8.92 V9 A1.65,1.65 0 0,0 20.83,10 H21 A2,2 0 0,1 21,14 H20.91 A1.65,1.65 0 0,0 19.4,15 Z" />
                            </Canvas>
                        </Viewbox>
                    </Button>
                </StackPanel>
            </DockPanel>
        </Border>

        <!-- UPDATE NOTIFICATION BANNER BAR -->
        <Border Grid.Row="1"
                x:Name="UpdateBannerBorder"
                Visibility="Collapsed"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="0,0,0,1"
                Padding="16,6">
            <Border Background="{DynamicResource BrushComboBg}"
                    BorderBrush="{DynamicResource BrushAccent}"
                    BorderThickness="1"
                    CornerRadius="6"
                    Padding="12,6">
                <DockPanel LastChildFill="True">
                    <StackPanel Orientation="Horizontal" DockPanel.Dock="Right" VerticalAlignment="Center">
                        <Button x:Name="BtnBannerUpdate"
                                Style="{StaticResource AccentActionButton}"
                                Height="26"
                                Padding="12,0"
                                Margin="0,0,8,0" />
                        <Button x:Name="BtnBannerDismiss"
                                Style="{StaticResource IconToolbarButton}"
                                ToolTip="Dismiss"
                                Width="26" Height="26"
                                Padding="0">
                            <Path Fill="{DynamicResource BrushTextSecondary}"
                                  Width="10" Height="10"
                                  Stretch="Uniform"
                                  Data="M19 6.41L17.59 5L12 10.59L6.41 5L5 6.41L10.59 12L5 17.59L6.41 19L12 13.41L17.59 19L19 17.59L13.41 12L19 6.41Z" />
                        </Button>
                    </StackPanel>
                    <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                        <Path Fill="#F59E0B"
                              Width="14" Height="14"
                              Margin="0,0,8,0"
                              Stretch="Uniform"
                              VerticalAlignment="Center"
                              Data="M12,2 L14.5,9.5 L22,12 L14.5,14.5 L12,22 L9.5,14.5 L2,12 L9.5,9.5 Z" />
                        <TextBlock x:Name="TxtBannerMessage"
                                   VerticalAlignment="Center"
                                   FontSize="12.5"
                                   Foreground="{DynamicResource BrushTextPrimary}" />
                    </StackPanel>
                </DockPanel>
            </Border>
        </Border>

        <!-- MAIN WORKSPACE -->
        <Grid Grid.Row="2">
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="264" MinWidth="200" MaxWidth="380" />
                <ColumnDefinition Width="4" />
                <ColumnDefinition Width="*" />
            </Grid.ColumnDefinitions>

            <!-- LEFT SIDEBAR -->
            <Border Grid.Column="0"
                    x:Name="SidebarBorder"
                    Background="{DynamicResource BrushSurfaceBg}"
                    BorderBrush="{DynamicResource BrushBorder}"
                    BorderThickness="0,0,1,0">
                <DockPanel LastChildFill="True">
                    <Border DockPanel.Dock="Top"
                            Background="{DynamicResource BrushToolbarBg}"
                            Padding="12,8"
                            BorderBrush="{DynamicResource BrushBorder}"
                            BorderThickness="0,0,0,1">
                        <TextBlock x:Name="TxtSidebarHeader"
                                   FontWeight="Bold"
                                   Foreground="{DynamicResource BrushTextSecondary}"
                                   FontSize="11" />
                    </Border>

                    <StackPanel DockPanel.Dock="Top" Margin="10,10,10,6">
                        <TextBlock x:Name="TxtConfLabel"
                                   Foreground="{DynamicResource BrushTextSecondary}"
                                   FontSize="11"
                                   Margin="0,0,0,5" />
                        <Grid>
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*" />
                                <ColumnDefinition Width="Auto" />
                            </Grid.ColumnDefinitions>
                            <ComboBox x:Name="CmbConfig" SelectedIndex="0" Grid.Column="0" />
                            <Button x:Name="BtnSelectConfigs" Grid.Column="1" Margin="5,0,0,0" Width="26" Height="26"
                                    Style="{StaticResource IconToolbarButton}" ToolTip="Select Configurations / Executions">
                                <Viewbox Width="14" Height="14">
                                    <Canvas Width="24" Height="24">
                                        <Path Style="{StaticResource ToolbarIconPath}"
                                              Data="M3,5 H21 M3,12 H21 M3,19 H21 M7,5 L7,5.01 M7,12 L7,12.01 M7,19 L7,19.01" />
                                    </Canvas>
                                </Viewbox>
                            </Button>
                        </Grid>
                    </StackPanel>

                    <!-- Document Information Card (Clickable to Open Stamp Editor) -->
                    <Border DockPanel.Dock="Bottom"
                            x:Name="CardBorder"
                            Background="{DynamicResource BrushWindowBg}"
                            Margin="10"
                            Padding="10"
                            CornerRadius="6"
                            BorderBrush="{DynamicResource BrushBorder}"
                            BorderThickness="1"
                            Cursor="Hand">
                        <StackPanel>
                            <DockPanel Margin="0,0,0,5">
                                <TextBlock x:Name="TxtCardEditLink" DockPanel.Dock="Right" Foreground="{DynamicResource BrushAccent}" FontSize="10.5" Text="Edit stamp" />
                                <TextBlock x:Name="TxtCardTitle" FontWeight="SemiBold" Foreground="{DynamicResource BrushAccent}" FontSize="11.5" />
                            </DockPanel>
                            <TextBlock x:Name="TxtCardDesig" Foreground="{DynamicResource BrushTextPrimary}" FontSize="11" Margin="0,1" />
                            <TextBlock x:Name="TxtCardName" Foreground="{DynamicResource BrushTextPrimary}" FontSize="11" Margin="0,1" />
                            <TextBlock x:Name="TxtCardSheets" Foreground="{DynamicResource BrushTextSecondary}" FontSize="10.5" Margin="0,4,0,0" />
                        </StackPanel>
                    </Border>

                    <!-- Sections Tree -->
                    <TreeView x:Name="TreeSections"
                              Background="Transparent"
                              BorderThickness="0"
                              Foreground="{DynamicResource BrushTextPrimary}"
                              Margin="6,4">
                        <TreeView.Resources>
                            <SolidColorBrush x:Key="{x:Static SystemColors.HighlightBrushKey}" Color="#2563EB" />
                            <SolidColorBrush x:Key="{x:Static SystemColors.HighlightTextBrushKey}" Color="#FFFFFF" />
                            <SolidColorBrush x:Key="{x:Static SystemColors.InactiveSelectionHighlightBrushKey}" Color="#323642" />
                            <SolidColorBrush x:Key="{x:Static SystemColors.InactiveSelectionHighlightTextBrushKey}" Color="#F1F5F9" />
                        </TreeView.Resources>
                    </TreeView>
                </DockPanel>
            </Border>

            <!-- SPLITTER -->
            <GridSplitter Grid.Column="1" HorizontalAlignment="Stretch" Background="{DynamicResource BrushBorder}" />

            <!-- CENTRAL TABS -->
            <TabControl Grid.Column="2" x:Name="MainTabs">

                <!-- TAB 1: LOCKED 1:1 FIXED-WIDTH TABLE EDITOR (No redundant 2nd button row!) -->
                <TabItem x:Name="TabEditor">
                    <TabItem.Header>
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                            <Path Width="13" Height="13" Stretch="Uniform" Fill="{DynamicResource BrushTabFg}" Data="M3,3H21A2,2 0 0,1 23,5V19A2,2 0 0,1 21,21H3A2,2 0 0,1 1,19V5A2,2 0 0,1 3,3M3,5V9H10V5H3M12,5V9H21V5H12M3,11V15H10V11H3M12,11V15H21V11H12M3,17V19H10V17H3M12,17V19H21V17H12Z" Margin="0,0,6,0" VerticalAlignment="Center" />
                            <TextBlock x:Name="TxtTabEditor" Text="Табличный редактор" VerticalAlignment="Center" />
                        </StackPanel>
                    </TabItem.Header>
                    <Grid Background="{DynamicResource BrushWindowBg}">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>

                        <!-- Fixed-Width 820px Table Workspace (26 Lock + 36 RowNum + 739 GOST + 19 Scroll) -->
                        <Border Grid.Row="0"
                                Background="{DynamicResource BrushWindowBg}"
                                Padding="14,12">
                            <DataGrid x:Name="GridSpec"
                                      HorizontalAlignment="Left"
                                      Width="820"
                                      AutoGenerateColumns="False"
                                      CanUserAddRows="False"
                                      CanUserDeleteRows="False"
                                      CanUserResizeColumns="False"
                                      CanUserReorderColumns="False"
                                      CanUserSortColumns="False"
                                      RowHeight="30"
                                      AlternationCount="2"
                                      GridLinesVisibility="All"
                                      HorizontalGridLinesBrush="{DynamicResource BrushTableGrid}"
                                      VerticalGridLinesBrush="{DynamicResource BrushTableGrid}"
                                      Background="{DynamicResource BrushTableBg}"
                                      Foreground="{DynamicResource BrushTextPrimary}"
                                      RowBackground="{DynamicResource BrushTableBg}"
                                      AlternatingRowBackground="{DynamicResource BrushTableAltBg}"
                                      BorderBrush="{DynamicResource BrushBorder}"
                                      BorderThickness="1"
                                      FontSize="18"
                                      FontStyle="Italic"
                                      HeadersVisibility="Column"
                                      SelectionMode="Single"
                                      SelectionUnit="FullRow"
                                      ScrollViewer.HorizontalScrollBarVisibility="Disabled"
                                      ScrollViewer.VerticalScrollBarVisibility="Auto">

                                <DataGrid.ColumnHeaderStyle>
                                    <Style TargetType="DataGridColumnHeader">
                                        <Setter Property="Background" Value="{DynamicResource BrushTableHeaderBg}" />
                                        <Setter Property="Foreground" Value="{DynamicResource BrushTableHeaderFg}" />
                                        <Setter Property="BorderBrush" Value="{DynamicResource BrushTableGrid}" />
                                        <Setter Property="BorderThickness" Value="0,0,1,1" />
                                        <Setter Property="FontFamily" Value="Segoe UI" />
                                        <Setter Property="FontSize" Value="11" />
                                        <Setter Property="FontStyle" Value="Normal" />
                                        <Setter Property="FontWeight" Value="SemiBold" />
                                        <Setter Property="MinHeight" Value="34" />
                                        <Setter Property="Padding" Value="2,4" />
                                        <Setter Property="HorizontalContentAlignment" Value="Center" />
                                        <Setter Property="VerticalContentAlignment" Value="Center" />
                                        <Setter Property="Template">
                                            <Setter.Value>
                                                <ControlTemplate TargetType="DataGridColumnHeader">
                                                    <Border Background="{TemplateBinding Background}"
                                                            BorderBrush="{TemplateBinding BorderBrush}"
                                                            BorderThickness="{TemplateBinding BorderThickness}"
                                                            Padding="{TemplateBinding Padding}"
                                                            SnapsToDevicePixels="True">
                                                        <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                                                                          VerticalAlignment="{TemplateBinding VerticalContentAlignment}">
                                                            <ContentPresenter.ContentTemplate>
                                                                <DataTemplate>
                                                                    <TextBlock Text="{Binding}"
                                                                               TextAlignment="Center"
                                                                               TextWrapping="Wrap"
                                                                               LineHeight="13" />
                                                                </DataTemplate>
                                                            </ContentPresenter.ContentTemplate>
                                                        </ContentPresenter>
                                                    </Border>
                                                </ControlTemplate>
                                            </Setter.Value>
                                        </Setter>
                                    </Style>
                                </DataGrid.ColumnHeaderStyle>

                                <DataGrid.RowStyle>
                                    <Style TargetType="DataGridRow">
                                        <Setter Property="Background" Value="{DynamicResource BrushTableBg}" />
                                        <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
                                        <Setter Property="BorderThickness" Value="0" />
                                        <Style.Triggers>
                                            <Trigger Property="AlternationIndex" Value="1">
                                                <Setter Property="Background" Value="{DynamicResource BrushTableAltBg}" />
                                            </Trigger>
                                            <DataTrigger Binding="{Binding IsSection}" Value="True">
                                                <Setter Property="Background" Value="{DynamicResource BrushSectionRowBg}" />
                                                <Setter Property="Foreground" Value="{DynamicResource BrushSectionRowFg}" />
                                            </DataTrigger>
                                            <Trigger Property="IsMouseOver" Value="True">
                                                <Setter Property="Background" Value="{DynamicResource BrushTableRowHover}" />
                                            </Trigger>
                                            <Trigger Property="IsSelected" Value="True">
                                                <Setter Property="Background" Value="{DynamicResource BrushTableSelectedBg}" />
                                                <Setter Property="Foreground" Value="{DynamicResource BrushTableSelectedFg}" />
                                            </Trigger>
                                        </Style.Triggers>
                                    </Style>
                                </DataGrid.RowStyle>

                                <DataGrid.Columns>
                                    <DataGridTemplateColumn x:Name="ColLock" Width="26" IsReadOnly="True" Header="" CellStyle="{StaticResource RowNumCellStyle}">
                                        <DataGridTemplateColumn.HeaderStyle>
                                            <Style TargetType="DataGridColumnHeader">
                                                <Setter Property="Background" Value="{DynamicResource BrushTableHeaderBg}" />
                                                <Setter Property="BorderBrush" Value="{DynamicResource BrushTableGrid}" />
                                                <Setter Property="BorderThickness" Value="0,0,1,1" />
                                                <Setter Property="MinHeight" Value="34" />
                                                <Setter Property="Template">
                                                    <Setter.Value>
                                                        <ControlTemplate TargetType="DataGridColumnHeader">
                                                            <Border Background="{TemplateBinding Background}"
                                                                    BorderBrush="{TemplateBinding BorderBrush}"
                                                                    BorderThickness="{TemplateBinding BorderThickness}"
                                                                    SnapsToDevicePixels="True">
                                                                <Path Width="11" Height="11" Stretch="Uniform"
                                                                      HorizontalAlignment="Center" VerticalAlignment="Center"
                                                                      Fill="{DynamicResource BrushTableHeaderFg}"
                                                                      Data="M12,17A2,2 0 0,0 14,15C14,13.89 13.1,13 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6A2,2 0 0,1 4,20V10C4,8.89 4.9,8 6,8H7V6A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,3A3,3 0 0,0 9,6V8H15V6A3,3 0 0,0 12,3Z" />
                                                            </Border>
                                                        </ControlTemplate>
                                                    </Setter.Value>
                                                </Setter>
                                            </Style>
                                        </DataGridTemplateColumn.HeaderStyle>
                                        <DataGridTemplateColumn.CellTemplate>
                                            <DataTemplate>
                                                <CheckBox IsChecked="{Binding IsRowLocked, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"
                                                          HorizontalAlignment="Center"
                                                          VerticalAlignment="Center"
                                                          Cursor="Hand"
                                                          FocusVisualStyle="{x:Null}">
                                                    <CheckBox.Template>
                                                        <ControlTemplate TargetType="CheckBox">
                                                            <Border Background="Transparent" Padding="4">
                                                                <Path x:Name="LockIcon" Width="12" Height="12" Stretch="Uniform"
                                                                      Fill="{DynamicResource BrushRowNumFg}" Opacity="0.22"
                                                                      Data="M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6A2,2 0 0,1 4,20V10A2,2 0 0,1 6,8H15V6A3,3 0 0,0 12,3A3,3 0 0,0 9,6H7A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,17A2,2 0 0,0 14,15A2,2 0 0,0 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17Z" />
                                                            </Border>
                                                            <ControlTemplate.Triggers>
                                                                <Trigger Property="IsMouseOver" Value="True">
                                                                    <Setter TargetName="LockIcon" Property="Opacity" Value="0.80" />
                                                                </Trigger>
                                                                <Trigger Property="IsChecked" Value="True">
                                                                    <Setter TargetName="LockIcon" Property="Data" Value="M12,17A2,2 0 0,0 14,15C14,13.89 13.1,13 12,13A2,2 0 0,0 10,15A2,2 0 0,0 12,17M18,8A2,2 0 0,1 20,10V20A2,2 0 0,1 18,22H6A2,2 0 0,1 4,20V10C4,8.89 4.9,8 6,8H7V6A5,5 0 0,1 12,1A5,5 0 0,1 17,6V8H18M12,3A3,3 0 0,0 9,6V8H15V6A3,3 0 0,0 12,3Z" />
                                                                    <Setter TargetName="LockIcon" Property="Fill" Value="#F59E0B" />
                                                                    <Setter TargetName="LockIcon" Property="Opacity" Value="1.0" />
                                                                </Trigger>
                                                            </ControlTemplate.Triggers>
                                                        </ControlTemplate>
                                                    </CheckBox.Template>
                                                </CheckBox>
                                            </DataTemplate>
                                        </DataGridTemplateColumn.CellTemplate>
                                    </DataGridTemplateColumn>
                                    <DataGridTextColumn x:Name="ColRowNum" Header="#" Binding="{Binding RowNum}" Width="36" IsReadOnly="True"
                                                        CellStyle="{StaticResource RowNumCellStyle}"
                                                        ElementStyle="{StaticResource RowNumTextStyle}" />
                                    <DataGridTextColumn x:Name="ColFormat" Header="Format" Binding="{Binding Format}" Width="46"
                                                        ElementStyle="{StaticResource GridCellCenteredStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColZone" Header="Zone" Binding="{Binding Zone}" Width="36"
                                                        ElementStyle="{StaticResource GridCellCenteredStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColPos" Header="Pos." Binding="{Binding Pos}" Width="38"
                                                        ElementStyle="{StaticResource GridCellCenteredStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColDesig" Header="Designation" Binding="{Binding Designation}" Width="262"
                                                        ElementStyle="{StaticResource GridCellLeftStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColName" Header="Name" Binding="{Binding Name}" Width="236"
                                                        ElementStyle="{StaticResource GridCellNameStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColQty" Header="Qty" Binding="{Binding Qty}" Width="38"
                                                        ElementStyle="{StaticResource GridCellCenteredStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                    <DataGridTextColumn x:Name="ColNote" Header="Note" Binding="{Binding Note}" Width="83"
                                                        ElementStyle="{StaticResource GridCellLeftStyle}"
                                                        EditingElementStyle="{StaticResource GridEditTextBoxStyle}" />
                                </DataGrid.Columns>
                            </DataGrid>
                        </Border>
                    </Grid>
                </TabItem>

                <!-- TAB 2: 1:1 SPECIFICATION SHEET PREVIEW -->
                <TabItem x:Name="TabSheet">
                    <TabItem.Header>
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                            <Path Width="13" Height="13" Stretch="Uniform" Fill="{DynamicResource BrushTabFg}" Data="M14,2H6A2,2 0 0,0 4,4V20A2,2 0 0,0 6,22H18A2,2 0 0,0 20,20V8L14,2M18,20H6V4H13V9H18V20Z" Margin="0,0,6,0" VerticalAlignment="Center" />
                            <TextBlock x:Name="TxtTabSheet" Text="Бланк спецификации 1:1" VerticalAlignment="Center" />
                        </StackPanel>
                    </TabItem.Header>
                    <Grid Background="{DynamicResource BrushWindowBg}">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>

                        <!-- Sheet Navigation & Zoom Toolbar -->
                        <Border Grid.Row="0"
                                Background="{DynamicResource BrushSurfaceBg}"
                                Padding="10,6"
                                BorderBrush="{DynamicResource BrushBorder}"
                                BorderThickness="0,0,0,1">
                            <DockPanel LastChildFill="False">
                                <StackPanel Orientation="Horizontal" DockPanel.Dock="Left" VerticalAlignment="Center">
                                    <Button x:Name="BtnPrevPage" Style="{StaticResource SmallActionButton}" />
                                    <TextBlock x:Name="TxtPageCounter"
                                               Foreground="{DynamicResource BrushTextPrimary}"
                                               VerticalAlignment="Center"
                                               Margin="10,0"
                                               FontSize="12"
                                               FontWeight="SemiBold" />
                                    <Button x:Name="BtnNextPage" Style="{StaticResource SmallActionButton}" />
                                </StackPanel>

                                <StackPanel Orientation="Horizontal" DockPanel.Dock="Right" VerticalAlignment="Center">
                                    <Button x:Name="BtnZoomOut" Style="{StaticResource SmallActionButton}" MinWidth="30" Padding="8,4" FontWeight="Bold" />
                                    <Button x:Name="BtnZoom100" Style="{StaticResource SmallActionButton}" MinWidth="56" Margin="4,0" FontWeight="SemiBold" Content="100%" />
                                    <Button x:Name="BtnZoomIn" Style="{StaticResource SmallActionButton}" MinWidth="30" Padding="8,4" FontWeight="Bold" />
                                    <Rectangle Width="1" Height="18" Fill="{DynamicResource BrushBorder}" Margin="8,0" />
                                    <Button x:Name="BtnZoomFit" Style="{StaticResource SmallActionButton}" Padding="10,4" />
                                </StackPanel>
                            </DockPanel>
                        </Border>

                        <!-- Drawing Sheet Canvas (A4 1:1 native WPF vector, razor-sharp 25%..400%) -->
                        <ScrollViewer Grid.Row="1"
                                      x:Name="SheetScrollViewer"
                                      HorizontalScrollBarVisibility="Auto"
                                      VerticalScrollBarVisibility="Auto"
                                      Background="{DynamicResource BrushWindowBg}">
                            <Grid HorizontalAlignment="Center" VerticalAlignment="Center" Margin="24" UseLayoutRounding="True">
                                <!-- Sibling shadow border behind PaperSheet so vector canvas is NEVER rasterized through a shader -->
                                <Border Width="{Binding ActualWidth, ElementName=PaperSheet}"
                                        Height="{Binding ActualHeight, ElementName=PaperSheet}"
                                        Background="#FFFFFF"
                                        IsHitTestVisible="False">
                                    <Border.Effect>
                                        <DropShadowEffect BlurRadius="14" ShadowDepth="4" Opacity="0.32" Color="#000000" />
                                    </Border.Effect>
                                </Border>
                                <Border x:Name="PaperSheet"
                                        Background="#FFFFFF"
                                        BorderBrush="{DynamicResource BrushBorder}"
                                        BorderThickness="1"
                                        UseLayoutRounding="True"
                                        SnapsToDevicePixels="True">
                                    <Grid x:Name="VectorSheetHost" Background="#FFFFFF" UseLayoutRounding="True">
                                        <TextBlock x:Name="TxtPreviewFallback"
                                                   Foreground="#444444"
                                                   FontSize="14"
                                                   HorizontalAlignment="Center"
                                                   VerticalAlignment="Center"
                                                   Visibility="Collapsed"
                                                   Text="Loading vector template..." />
                                    </Grid>
                                </Border>
                            </Grid>
                        </ScrollViewer>
                    </Grid>
                </TabItem>
            </TabControl>
        </Grid>

        <!-- BOTTOM STATUS BAR -->
        <Border Grid.Row="3" Background="{DynamicResource BrushStatusBg}" Padding="10,4">
            <DockPanel LastChildFill="False">
                <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                    <Border x:Name="PnlSwStatus" Background="Transparent" Padding="4,2" CornerRadius="3" ToolTip="Состояние SolidWorks">
                        <TextBlock x:Name="TxtSwStatus" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Text="○ SolidWorks не запущен" />
                    </Border>
                    <TextBlock Text="•" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" Margin="4,0" Opacity="0.5" />
                    <Border x:Name="PnlAddinStatus" Background="Transparent" Padding="4,2" CornerRadius="3" ToolTip="Состояние надстройки SWSpec">
                        <TextBlock x:Name="TxtAddinStatus" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Text="○ Аддон не активен" />
                    </Border>
                    <Border x:Name="BtnRefreshStatus" Margin="6,0,0,0" Padding="3,2" Background="Transparent" Cursor="Hand" CornerRadius="3" BorderThickness="0" ToolTip="Обновить статус подключения к SolidWorks (клик)">
                        <Path Width="12" Height="12" Stretch="Uniform" Fill="{DynamicResource BrushStatusFg}" Data="M17.65,6.35C16.2,4.9 14.21,4 12,4A8,8 0 0,0 4,12A8,8 0 0,0 12,20C15.73,20 18.84,17.45 19.73,14H17.65C16.83,16.33 14.61,18 12,18A6,6 0 0,1 6,12A6,6 0 0,1 12,6C13.66,6 15.14,6.69 16.22,7.78L13,11H20V4L17.65,6.35Z" VerticalAlignment="Center" />
                    </Border>
                    <TextBlock Text="|" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" Margin="8,0" Opacity="0.3" />
                    <TextBlock x:Name="TxtCadStatus" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Margin="2,0" Text="" />
                </StackPanel>
                <StackPanel Orientation="Horizontal" VerticalAlignment="Center" Margin="10,0" DockPanel.Dock="Right">
                    <ProgressBar x:Name="PbCadProgress" Width="140" Height="13" Minimum="0" Maximum="100" Value="0" Visibility="Collapsed" Margin="0,0,8,0" VerticalAlignment="Center" />
                    <TextBlock x:Name="TxtProgressPercent" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Visibility="Collapsed" Margin="0,0,8,0" />
                </StackPanel>
                <TextBlock x:Name="TxtThemeStatus" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Margin="8,0" DockPanel.Dock="Right" />
                <TextBlock x:Name="TxtStatusSummary" Foreground="{DynamicResource BrushStatusFg}" VerticalAlignment="Center" FontSize="11" Margin="8,0" DockPanel.Dock="Right" />
            </DockPanel>
        </Border>
    </Grid>
</Window>
"@

# 5. Parse XAML & Apply App Icon + Font
$reader = New-Object System.Xml.XmlNodeReader $xaml
$window = [System.Windows.Markup.XamlReader]::Load($reader)

if ($script:IsSyncDrawingOnlyStartup) {
    $window.ShowInTaskbar = $false
    $window.WindowState = [System.Windows.WindowState]::Normal
    $window.Width = 1
    $window.Height = 1
    $window.Left = -32000
    $window.Top = -32000
    $window.ShowActivated = $false
    $window.WindowStyle = [System.Windows.WindowStyle]::ToolWindow
}

if (Test-Path $icoPath) {
    try {
        $fullIco = [System.IO.Path]::GetFullPath($icoPath)
        $uri = New-Object System.Uri($fullIco, [System.UriKind]::Absolute)
        $window.Icon = [System.Windows.Media.Imaging.BitmapFrame]::Create($uri)
    } catch {}
}

$window.Add_SourceInitialized({
    try {
        $hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($window)).Handle
        if ($hwnd -ne [IntPtr]::Zero -and (Test-Path $icoPath)) {
            $fullIco = [System.IO.Path]::GetFullPath($icoPath)
            $iconBig = New-Object System.Drawing.Icon($fullIco, 32, 32)
            $iconSmall = New-Object System.Drawing.Icon($fullIco, 16, 16)
            [SWSpecDwmHelper]::SendMessage($hwnd, 0x0080, [IntPtr]1, $iconBig.Handle)
            [SWSpecDwmHelper]::SendMessage($hwnd, 0x0080, [IntPtr]0, $iconSmall.Handle)
        }
    } catch {}
})

# 6. Find Controls
$mainTabs           = $window.FindName("MainTabs")
$gridSpec           = $window.FindName("GridSpec")
$txtThemeStatus     = $window.FindName("TxtThemeStatus")
$btnZoomIn          = $window.FindName("BtnZoomIn")
$btnZoomOut         = $window.FindName("BtnZoomOut")
$btnZoom100         = $window.FindName("BtnZoom100")
$btnZoomFit         = $window.FindName("BtnZoomFit")
$sheetScrollViewer  = $window.FindName("SheetScrollViewer")
$paperSheet         = $window.FindName("PaperSheet")
$vectorSheetHost    = $window.FindName("VectorSheetHost")
$txtPreviewFallback = $window.FindName("TxtPreviewFallback")

# Instantiate Native WPF Pure-Vector GOST 2.106-96 Sheet Canvas
$script:vectorSheetCanvas = New-Object SWSpecVectorSheetCanvas
$script:vectorSheetCanvas.LoadFontDirectory($gostFontsDir)
$vectorSheetHost.Children.Insert(0, $script:vectorSheetCanvas) | Out-Null

function Load-VectorSheetTemplate([string]$jsonPath) {
    if (-not (Test-Path $jsonPath)) { return $false }
    try {
        $raw = [System.IO.File]::ReadAllText($jsonPath, [System.Text.Encoding]::UTF8)
        $tpl = ConvertFrom-Json $raw
        if (-not $tpl) { return $false }

        $script:vectorSheetCanvas.PageWidthPt  = [double]$tpl.page_width_pt
        $script:vectorSheetCanvas.PageHeightPt = [double]$tpl.page_height_pt
        if ($tpl.metrics) {
            $script:vectorSheetCanvas.RowY0           = [double]$tpl.metrics.row_y0
            $script:vectorSheetCanvas.RowH            = [double]$tpl.metrics.row_h
            $script:vectorSheetCanvas.BaselineOffset  = [double]$tpl.metrics.baseline_offset
            $script:vectorSheetCanvas.UnderlineOffset = [double]$tpl.metrics.underline_offset
            $script:vectorSheetCanvas.SzTable         = [double]$tpl.metrics.sz_table
            $script:vectorSheetCanvas.SzStampDesig    = [double]$tpl.metrics.sz_stamp_desig
            $script:vectorSheetCanvas.SzStampName     = [double]$tpl.metrics.sz_stamp_name
            $script:vectorSheetCanvas.SzStampComp     = [double]$tpl.metrics.sz_stamp_comp
            $script:vectorSheetCanvas.SzStampSmall    = [double]$tpl.metrics.sz_stamp_small
        }

        $fillPage = {
            param($src, $dst)
            $dst.ThinLines.Clear()
            $dst.ThickLines.Clear()
            $dst.Labels.Clear()
            foreach ($seg in $src.thin_lines) {
                $ln = New-Object SWSpecVecLine
                $ln.X1 = [double]$seg[0]; $ln.Y1 = [double]$seg[1]; $ln.X2 = [double]$seg[2]; $ln.Y2 = [double]$seg[3]
                $dst.ThinLines.Add($ln)
            }
            foreach ($seg in $src.thick_lines) {
                $ln = New-Object SWSpecVecLine
                $ln.X1 = [double]$seg[0]; $ln.Y1 = [double]$seg[1]; $ln.X2 = [double]$seg[2]; $ln.Y2 = [double]$seg[3]
                $dst.ThickLines.Add($ln)
            }
            foreach ($lb in $src.labels) {
                $vl = New-Object SWSpecVecLabel
                $vl.Text    = [string]$lb.text
                $vl.X       = [double]$lb.x
                $vl.Y       = [double]$lb.y
                $vl.Size    = [double]$lb.size
                $vl.Rotated = [bool]$lb.rotated
                $dst.Labels.Add($vl)
            }
        }
        & $fillPage $tpl.page1 $script:vectorSheetCanvas.Page1Template
        & $fillPage $tpl.page2 $script:vectorSheetCanvas.Page2Template
        return $true
    } catch {
        return $false
    }
}

$script:vectorTemplateLoaded = Load-VectorSheetTemplate $vectorTemplatePath
$script:vectorSheetCanvas.Add_MouseLeftButtonDown({
    param($sender, $e)
    if ($e.ClickCount -eq 2) {
        $pt = $e.GetPosition($script:vectorSheetCanvas)
        if ($script:vectorSheetCanvas.IsPointInStamp($pt)) {
            $e.Handled = $true
            Show-StampEditorDialog
        }
    }
})
$treeSections       = $window.FindName("TreeSections")
$cmbConfig          = $window.FindName("CmbConfig")
$btnSelectConfigs   = $window.FindName("BtnSelectConfigs")

# Toolbar Buttons (Single-Row Unified Toolbar)
$btnNew        = $window.FindName("BtnNew")
$btnOpen       = $window.FindName("BtnOpen")
$btnSave       = $window.FindName("BtnSave")
$btnPdf        = $window.FindName("BtnPdf")
$btnStamp      = $window.FindName("BtnStamp")
$btnReadSw     = $window.FindName("BtnReadSw")
$btnRefreshDrw = $window.FindName("BtnRefreshDrw")
$btnAddRow     = $window.FindName("BtnAddRow")
$btnDeleteRow  = $window.FindName("BtnDeleteRow")
$btnMoveUp     = $window.FindName("BtnMoveUp")
$btnMoveDown   = $window.FindName("BtnMoveDown")
$btnFormatAll  = $window.FindName("BtnFormatAll")
$btnUndo       = $window.FindName("BtnUndo")
$btnRedo            = $window.FindName("BtnRedo")
$btnSettings        = $window.FindName("BtnSettings")
$btnCheckUpdates    = $window.FindName("BtnCheckUpdates")
$updateBannerBorder = $window.FindName("UpdateBannerBorder")
$btnBannerUpdate    = $window.FindName("BtnBannerUpdate")
$btnBannerDismiss   = $window.FindName("BtnBannerDismiss")
$txtBannerMessage   = $window.FindName("TxtBannerMessage")

# Sheet Toolbar Controls
$btnPrevPage    = $window.FindName("BtnPrevPage")
$btnNextPage    = $window.FindName("BtnNextPage")
$txtPageCounter = $window.FindName("TxtPageCounter")

# Labels & Columns
$cardBorder       = $window.FindName("CardBorder")
$txtCardEditLink  = $window.FindName("TxtCardEditLink")
$txtSidebarHeader = $window.FindName("TxtSidebarHeader")
$txtConfLabel     = $window.FindName("TxtConfLabel")
$txtCardTitle     = $window.FindName("TxtCardTitle")
$txtCardDesig     = $window.FindName("TxtCardDesig")
$txtCardName      = $window.FindName("TxtCardName")
$txtCardSheets    = $window.FindName("TxtCardSheets")
$tabEditor        = $window.FindName("TabEditor")
$txtTabEditor     = $window.FindName("TxtTabEditor")
if ($null -eq $txtTabEditor -and $tabEditor -and ($tabEditor.Header -is [System.Windows.Controls.StackPanel])) {
    $txtTabEditor = $tabEditor.Header.Children | Where-Object { $_ -is [System.Windows.Controls.TextBlock] } | Select-Object -First 1
}
$tabSheet         = $window.FindName("TabSheet")
$txtTabSheet      = $window.FindName("TxtTabSheet")
if ($null -eq $txtTabSheet -and $tabSheet -and ($tabSheet.Header -is [System.Windows.Controls.StackPanel])) {
    $txtTabSheet = $tabSheet.Header.Children | Where-Object { $_ -is [System.Windows.Controls.TextBlock] } | Select-Object -First 1
}
$colRowNum        = $window.FindName("ColRowNum")
$colFormat        = $window.FindName("ColFormat")
$colZone          = $window.FindName("ColZone")
$colPos           = $window.FindName("ColPos")
$colDesig         = $window.FindName("ColDesig")
$colName          = $window.FindName("ColName")
$colQty           = $window.FindName("ColQty")
$colNote          = $window.FindName("ColNote")
$pnlSwStatus      = $window.FindName("PnlSwStatus")
$txtSwStatus      = $window.FindName("TxtSwStatus")
$pnlAddinStatus   = $window.FindName("PnlAddinStatus")
$txtAddinStatus   = $window.FindName("TxtAddinStatus")
$btnRefreshStatus = $window.FindName("BtnRefreshStatus")
$txtCadStatus     = $window.FindName("TxtCadStatus")
$txtStatusSummary = $window.FindName("TxtStatusSummary")
$pbCadProgress      = $window.FindName("PbCadProgress")
$txtProgressPercent = $window.FindName("TxtProgressPercent")

function Update-CadProgress([double]$percent, [string]$statusText = "") {
    if ($null -ne $pbCadProgress) {
        $pbCadProgress.Visibility = [System.Windows.Visibility]::Visible
        if ($percent -lt 0) {
            $pbCadProgress.IsIndeterminate = $true
        } else {
            $pbCadProgress.IsIndeterminate = $false
            $pbCadProgress.Value = [math]::Min(100.0, [math]::Max(0.0, $percent))
        }
    }
    if ($null -ne $txtProgressPercent) {
        if ($percent -ge 0) {
            $txtProgressPercent.Visibility = [System.Windows.Visibility]::Visible
            $txtProgressPercent.Text = "$([int]$percent)%"
        } else {
            $txtProgressPercent.Visibility = [System.Windows.Visibility]::Collapsed
        }
    }
    if ($statusText -and $null -ne $txtCadStatus) {
        $txtCadStatus.Text = $statusText
    }
    try {
        [System.Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action]{}, [System.Windows.Threading.DispatcherPriority]::Render)
    } catch {}
}

function Hide-CadProgress() {
    if ($null -ne $pbCadProgress) {
        $pbCadProgress.Visibility = [System.Windows.Visibility]::Collapsed
        $pbCadProgress.IsIndeterminate = $false
        $pbCadProgress.Value = 0
    }
    if ($null -ne $txtProgressPercent) {
        $txtProgressPercent.Visibility = [System.Windows.Visibility]::Collapsed
        $txtProgressPercent.Text = ""
    }
    try {
        [System.Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action]{}, [System.Windows.Threading.DispatcherPriority]::Render)
    } catch {}
}

$gridSpec.FontFamily = $gostFontFamily

# 7. Row Classification, Undo/Redo, Live Tree & .swspec v2.0 State Helpers
function Test-IsEmptyRow($row) {
    $fmt   = if ($null -ne $row.Format)      { ([string]$row.Format).Trim() }      else { "" }
    $zone  = if ($null -ne $row.Zone)        { ([string]$row.Zone).Trim() }        else { "" }
    $pos   = if ($null -ne $row.Pos)         { ([string]$row.Pos).Trim() }         else { "" }
    $desig = if ($null -ne $row.Designation) { ([string]$row.Designation).Trim() } else { "" }
    $name  = if ($null -ne $row.Name)        { ([string]$row.Name).Trim() }        else { "" }
    $qty   = if ($null -ne $row.Qty)         { ([string]$row.Qty).Trim() }         else { "" }
    $note  = if ($null -ne $row.Note)        { ([string]$row.Note).Trim() }        else { "" }
    return ($fmt -eq "" -and $zone -eq "" -and $pos -eq "" -and $desig -eq "" -and $name -eq "" -and $qty -eq "" -and $note -eq "")
}

function Test-IsSectionRow($row) {
    if ($row.PSObject.Properties["Kind"] -and $row.Kind -eq "WrappedContinuation") { return $false }
    $fmt   = if ($null -ne $row.Format)      { ([string]$row.Format).Trim() }      else { "" }
    $zone  = if ($null -ne $row.Zone)        { ([string]$row.Zone).Trim() }        else { "" }
    $pos   = if ($null -ne $row.Pos)         { ([string]$row.Pos).Trim() }         else { "" }
    $desig = if ($null -ne $row.Designation) { ([string]$row.Designation).Trim() } else { "" }
    $name  = if ($null -ne $row.Name)        { ([string]$row.Name).Trim() }        else { "" }
    $qty   = if ($null -ne $row.Qty)         { ([string]$row.Qty).Trim() }         else { "" }
    $note  = if ($null -ne $row.Note)        { ([string]$row.Note).Trim() }        else { "" }
    return ($name -ne "" -and $fmt -eq "" -and $zone -eq "" -and $pos -eq "" -and $desig -eq "" -and $qty -eq "" -and $note -eq "")
}

function Try-ResolveSectionEnumName([string]$title) {
    if ([string]::IsNullOrWhiteSpace($title)) { return $null }
    $low = $title.Trim().ToLowerInvariant()
    if ($low.Contains("doc") -or $low.StartsWith(([string][char]0x0434 + [char]0x043E + [char]0x043A))) { return "Documentation" }
    if ($low.Contains("complex") -or $low.Contains(([string][char]0x043A + [char]0x043E + [char]0x043C + [char]0x043F + [char]0x043B + [char]0x0435 + [char]0x043A + [char]0x0441))) { return "Complexes" }
    if ($low.Contains("assembl") -or $low.Contains(([string][char]0x0441 + [char]0x0431 + [char]0x043E + [char]0x0440))) { return "AssemblyUnits" }
    if ($low -eq "parts" -or $low.Contains(([string][char]0x0434 + [char]0x0435 + [char]0x0442 + [char]0x0430 + [char]0x043B))) { return "Parts" }
    if ($low.Contains("standard") -or $low.Contains(([string][char]0x0441 + [char]0x0442 + [char]0x0430 + [char]0x043D + [char]0x0434 + [char]0x0430 + [char]0x0440 + [char]0x0442))) { return "StandardProducts" }
    if ($low.Contains("other") -or $low.Contains(([string][char]0x043F + [char]0x0440 + [char]0x043E + [char]0x0447))) { return "OtherProducts" }
    if ($low.Contains("material") -or $low.Contains(([string][char]0x043C + [char]0x0430 + [char]0x0442 + [char]0x0435 + [char]0x0440 + [char]0x0438 + [char]0x0430 + [char]0x043B))) { return "Materials" }
    if ($low.Contains("kit") -or $low.Contains(([string][char]0x043A + [char]0x043E + [char]0x043C + [char]0x043F + [char]0x043B + [char]0x0435 + [char]0x043A + [char]0x0442))) { return "Kits" }
    return $null
}

function Resolve-SectionEnumName([string]$title) {
    $res = Try-ResolveSectionEnumName $title
    if ($null -ne $res) { return $res }
    return "Parts"
}

function Get-LocalizedSectionTitle([string]$secEnum) {
    $order = @("Documentation","Complexes","AssemblyUnits","Parts","StandardProducts","OtherProducts","Materials","Kits")
    $idx = [Array]::IndexOf($order, $secEnum)
    if ($idx -lt 0) { $idx = 3 }
    $ed = if ($script:lang -and $script:lang.PSObject.Properties["Editor"]) { $script:lang.Editor } else { $null }
    if ($ed -and $ed.Sections -and $idx -lt $ed.Sections.Count) {
        return [string]$ed.Sections[$idx]
    }
    $fallback = @("Documentation","Complexes","Assembly Units","Parts","Standard Parts","Other Parts","Materials","Kits")
    return $fallback[$idx]
}

function New-SpecRow(
    [string]$fmt, [string]$zone, [string]$pos, [string]$desig,
    [string]$name, [string]$qty, [string]$note, [int]$rowNum = 0,
    [string]$kind = "", [string]$section = "", [string]$id = "",
    [string]$directive = "", [bool]$locked = $false, [string]$unit = "",
    [bool]$rowLocked = $false, [string]$cadKey = "", [object[]]$sourceComponents = $null
) {
    $srcArr = if ($null -ne $sourceComponents -and $sourceComponents.Count -gt 0) {
        @($sourceComponents | ForEach-Object {
            [PSCustomObject]@{
                FilePath      = if ($_.PSObject.Properties["FilePath"])      { [string]$_.FilePath }      else { "" }
                Configuration = if ($_.PSObject.Properties["Configuration"]) { [string]$_.Configuration } else { "" }
            }
        })
    } else { $null }
    $obj = [PSCustomObject]@{
        Id                = if ($id) { $id } else { [Guid]::NewGuid().ToString("N").Substring(0, 8) }
        RowNum            = $rowNum
        Format            = $fmt
        Zone              = $zone
        Pos               = $pos
        Designation       = $desig
        Name              = $name
        Qty               = $qty
        Note              = $note
        Kind              = $kind
        Section           = $section
        PositionDirective = $directive
        IsPositionLocked  = $locked
        IsRowLocked       = $rowLocked
        Unit              = $unit
        CadKey            = $cadKey
        SourceComponents  = $srcArr
        IsSection         = $false
    }
    $obj.IsSection = (Test-IsSectionRow $obj)
    if (-not $obj.Kind) {
        if ($obj.IsSection) { $obj.Kind = "SectionHeader" }
        elseif (Test-IsEmptyRow $obj) { $obj.Kind = "Blank" }
        else { $obj.Kind = "Component" }
    }
    return $obj
}

function Clone-SpecRow($r) {
    $rl = if ($r.PSObject.Properties["IsRowLocked"]) { [bool]$r.IsRowLocked } else { $false }
    $ck = if ($r.PSObject.Properties["CadKey"]) { [string]$r.CadKey } else { "" }
    $sc = if ($r.PSObject.Properties["SourceComponents"]) { $r.SourceComponents } else { $null }
    return (New-SpecRow `
        ([string]$r.Format) ([string]$r.Zone) ([string]$r.Pos) ([string]$r.Designation) `
        ([string]$r.Name) ([string]$r.Qty) ([string]$r.Note) ([int]$r.RowNum) `
        ([string]$r.Kind) ([string]$r.Section) ([string]$r.Id) `
        ([string]$r.PositionDirective) ([bool]$r.IsPositionLocked) ([string]$r.Unit) $rl $ck $sc)
}

function Get-BlankGostRows([int]$count = 29) {
    $rows = New-Object System.Collections.ObjectModel.ObservableCollection[Object]
    for ($i = 1; $i -le $count; $i++) {
        $r = New-SpecRow "" "" "" "" "" "" "" $i "Blank" "" "" "" $false "" $false ""
        $rows.Add($r)
    }
    return $rows
}

function Clone-DocMeta($m) {
    $copy = [ordered]@{}
    if ($null -ne $m) {
        foreach ($k in $m.Keys) { $copy[$k] = $m[$k] }
    }
    return $copy
}

function Update-WindowTitle() {
    $star = if ($script:isDirty) { "*" } else { "" }
    $desig = if ($script:docMeta -and $script:docMeta.designation) { [string]$script:docMeta.designation } else { "" }
    $name  = if ($script:docMeta -and $script:docMeta.name) { [string]$script:docMeta.name } else { "" }
    $docTitle = if ($desig -and $name) { "сп_${desig}_${name}" } elseif ($desig) { "сп_$desig" } elseif ($name) { "сп_$name" } else { "" }
    if ($script:currentFilePath) {
        $leaf = [System.IO.Path]::GetFileName($script:currentFilePath)
        $window.Title = "SW-Specification - [$leaf$star]"
    } elseif ($docTitle) {
        $window.Title = "SW-Specification - [$docTitle$star]"
    } else {
        $window.Title = "SW-Specification$star"
    }
}

function Update-DocumentCard() {
    if ($null -eq $script:docMeta) { return }
    $totalRows = $script:allRows.Count
    $sheetsEst = if ($totalRows -le 26) { 1 } else { 1 + [int][math]::Ceiling(($totalRows - 26) / 30.0) }
    $desig = [string]$script:docMeta.designation
    $name  = [string]$script:docMeta.name
    $txtCardDesig.Text  = if (-not [string]::IsNullOrWhiteSpace($desig)) { $desig } else { "[Новый документ]" }
    $txtCardName.Text   = if (-not [string]::IsNullOrWhiteSpace($name))  { $name }  else { "" }
    $fmtStr = if ($script:docMeta.sheet_format) { [string]$script:docMeta.sheet_format } else { "A4" }
    $st = if ($script:lang -and $script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $cardFmt = Get-LocStr $st "CardSheetsFmt" "Format: {0} | Sheets: {1}"
    $sumFmt  = Get-LocStr $st "SummaryFmt"    " | Rows: {0} | Sheets: {1}"
    $txtCardSheets.Text    = [string]::Format($cardFmt, $fmtStr, $sheetsEst)
    $txtStatusSummary.Text = [string]::Format($sumFmt, $totalRows, $sheetsEst)
}

function Update-CadStatus() {
    if ($null -eq $txtSwStatus -or $null -eq $txtAddinStatus) { return }
    $swObj = $null
    $swConnected = $false
    $swVersion = ""
    $addinActive = $false
    $swProcFound = $false

    # 1. Проверяем наличие процесса SLDWORKS в операционной системе
    try {
        $swProcs = @(Get-Process -Name "*sldworks*" -ErrorAction SilentlyContinue)
        if ($swProcs.Count -gt 0) {
            $swProcFound = $true
        }
    } catch {}

    # 2. Получаем COM-объект SolidWorks через безопасный SWSpecCadHelper с перебором версионных ProgID
    try {
        $swObj = [SWSpecCadHelper]::GetSolidWorks()
        if ($null -ne $swObj) {
            $swConnected = $true
            try {
                $rev = [string]$swObj.RevisionNumber()
                $major = [int]($rev.Split('.')[0])
                $swYear = 1992 + $major
                $swVersion = "$swYear"
            } catch {
                $swVersion = "2020+"
            }

            # 2a. Попытка получить через COM API GetAddInObject (по ProgID и GUID)
            try {
                $addin = $swObj.GetAddInObject("SWSpec.AddIn")
                if ($null -eq $addin) { $addin = $swObj.GetAddInObject("{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}") }
                if ($null -eq $addin) { $addin = $swObj.GetAddInObject("4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10") }
                if ($null -ne $addin) {
                    $addinActive = $true
                }
            } catch {}
        }
    } catch {}

    # 3. Проверка активного сеанса надстройки в реестре HKCU
    if (-not $addinActive) {
        try {
            $regKey = "HKCU:\Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}"
            $val = Get-ItemPropertyValue -Path $regKey -Name "RuntimeActive" -ErrorAction SilentlyContinue
            $pidVal = Get-ItemPropertyValue -Path $regKey -Name "RuntimePid" -ErrorAction SilentlyContinue
            if ([int]$val -eq 1) {
                if ($pidVal) {
                    $swProc = Get-Process -Id ([int]$pidVal) -ErrorAction SilentlyContinue
                    if ($swProc -and $swProc.ProcessName -like "*sldworks*") {
                        $addinActive = $true
                        if (-not $swConnected) { $swConnected = $true; $swVersion = "2020+" }
                    }
                } else {
                    $addinActive = $true
                    if (-not $swConnected) { $swConnected = $true; $swVersion = "2020+" }
                }
            }
        } catch {}
    }

    # 4. Проверка heartbeat-файла активности addin.active
    if (-not $addinActive) {
        try {
            $flagCandidates = @(
                (Join-Path $script:LogDir "addin.active"),
                (Join-Path $script:SharedLogDir "addin.active")
            )
            foreach ($fc in $flagCandidates) {
                if (Test-Path $fc) {
                    $content = Get-Content $fc -ErrorAction SilentlyContinue
                    if ($content -match "PID:(\d+)") {
                        $swProc = Get-Process -Id ([int]$matches[1]) -ErrorAction SilentlyContinue
                        if ($swProc -and $swProc.ProcessName -like "*sldworks*") {
                            $addinActive = $true
                            if (-not $swConnected) { $swConnected = $true; $swVersion = "2020+" }
                            break
                        }
                    }
                }
            }
        } catch {}
    }

    # 5. Если процесс SolidWorks запущен в ОС, но COM временно занят/не ответил
    if (-not $swConnected -and $swProcFound) {
        $swConnected = $true
        if (-not $swVersion) { $swVersion = "2020+" }
    }

    if ($swConnected) {
        Write-AppLog "INFO " "CAD" "SolidWorks $swVersion detected (Addin active: $addinActive)"
        $txtSwStatus.Text = "● SolidWorks $swVersion открыт"
        $txtSwStatus.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#4ADE80")
        $pnlSwStatus.ToolTip = "SolidWorks $swVersion запущен и подключен"

        if ($addinActive) {
            $txtAddinStatus.Text = "● Аддон активен"
            $txtAddinStatus.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#4ADE80")
            $pnlAddinStatus.ToolTip = "Надстройка SW-Specification загружена и готова к работе в SolidWorks"
        } else {
            $txtAddinStatus.Text = "● Аддон не загружен"
            $txtAddinStatus.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#FACC15")
            $pnlAddinStatus.ToolTip = "SolidWorks запущен, но надстройка не активна. Включите надстройку в меню 'Инструменты -> Добавления'"
        }
    } else {
        $txtSwStatus.Text = "○ SolidWorks не запущен"
        $txtSwStatus.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#94A3B8")
        $pnlSwStatus.ToolTip = "SolidWorks не обнаружен среди запущенных процессов"

        $txtAddinStatus.Text = "○ Аддон не активен"
        $txtAddinStatus.Foreground = [System.Windows.Media.BrushConverter]::new().ConvertFromString("#94A3B8")
        $pnlAddinStatus.ToolTip = "Аддон активируется автоматически при открытии SolidWorks"
    }
}

function Update-BannerVisibility() {
    if ($null -eq $updateBannerBorder) { return }
    if ($script:updateAvailable) {
        $updateBannerBorder.Visibility = [System.Windows.Visibility]::Visible
        $upObj = if ($script:lang -and $script:lang.PSObject.Properties["Update"]) { $script:lang.Update } else { $null }
        $fmt = Get-LocStr $upObj "BannerText" "Update {0} is available"
        $txtBannerMessage.Text = [string]::Format($fmt, $script:availableUpdateVersion)
        $btnBannerUpdate.Content = Get-LocStr $upObj "ViewAndInstall" "View and update"
    } else {
        $updateBannerBorder.Visibility = [System.Windows.Visibility]::Collapsed
    }
}

function New-TreeStatusItemHeader([string]$label, [string]$dotBrushKey, [string]$textBrushKey, [bool]$isBold = $false) {
    $sp = New-Object System.Windows.Controls.StackPanel
    $sp.Orientation = [System.Windows.Controls.Orientation]::Horizontal
    $sp.Margin = New-Object System.Windows.Thickness(0, 1, 0, 1)

    $dot = New-Object System.Windows.Shapes.Ellipse
    $dot.Width = 8
    $dot.Height = 8
    $dot.Margin = New-Object System.Windows.Thickness(0, 0, 7, 0)
    $dot.VerticalAlignment = [System.Windows.VerticalAlignment]::Center
    $dot.SetResourceReference([System.Windows.Shapes.Shape]::FillProperty, $dotBrushKey)
    [void]$sp.Children.Add($dot)

    $tb = New-Object System.Windows.Controls.TextBlock
    $tb.Text = $label
    $tb.FontSize = 12
    $tb.VerticalAlignment = [System.Windows.VerticalAlignment]::Center
    if ($isBold) { $tb.FontWeight = [System.Windows.FontWeights]::SemiBold }
    $tb.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, $textBrushKey)
    [void]$sp.Children.Add($tb)

    return $sp
}

$script:TreeDebounceTimer = New-Object System.Windows.Threading.DispatcherTimer
$script:TreeDebounceTimer.Interval = [TimeSpan]::FromMilliseconds(250)
$script:TreeDebounceTimer.Add_Tick({
    $script:TreeDebounceTimer.Stop()
    Invoke-RebuildLiveDocumentTreeInternal
})

function Rebuild-LiveDocumentTree([bool]$immediate = $false) {
    if ($immediate -or $script:isLoadingDoc) {
        if ($null -ne $script:TreeDebounceTimer) { $script:TreeDebounceTimer.Stop() }
        Invoke-RebuildLiveDocumentTreeInternal
    } else {
        if ($null -ne $script:TreeDebounceTimer) {
            $script:TreeDebounceTimer.Stop()
            $script:TreeDebounceTimer.Start()
        } else {
            Invoke-RebuildLiveDocumentTreeInternal
        }
    }
}

function Invoke-RebuildLiveDocumentTreeInternal() {
    $treeSections.Items.Clear()
    $currentTi = $null
    $currentTitle = ""
    $currentCount = 0
    $currentItems = New-Object System.Collections.ArrayList

    $flushNode = {
        if ($null -ne $currentTi) {
            $currentTi.Header = "$currentTitle ($currentCount)"
            foreach ($entry in $currentItems) {
                $subTi = New-Object System.Windows.Controls.TreeViewItem
                $subTi.Header = New-TreeStatusItemHeader $entry.Label "BrushSuccess" "BrushTextPrimary" $false
                $subTi.Tag = $entry.RowIndex
                $subTi.Margin = New-Object System.Windows.Thickness(0, 1, 0, 1)
                $currentTi.Items.Add($subTi) | Out-Null
            }
            $treeSections.Items.Add($currentTi) | Out-Null
        }
    }

    for ($i = 0; $i -lt $script:allRows.Count; $i++) {
        $r = $script:allRows[$i]
        if (Test-IsSectionRow $r) {
            & $flushNode
            $currentTitle = ([string]$r.Name).Trim()
            $currentCount = 0
            $currentItems.Clear()
            $currentTi = New-Object System.Windows.Controls.TreeViewItem
            $currentTi.Tag = $i
            $currentTi.IsExpanded = $true
            $currentTi.Margin = New-Object System.Windows.Thickness(0, 2, 0, 2)
            $currentTi.SetResourceReference([System.Windows.Controls.Control]::ForegroundProperty, "BrushTextPrimary")
        } elseif (-not (Test-IsEmptyRow $r) -and $r.Kind -ne "WrappedContinuation") {
            if ($null -ne $currentTi) {
                $currentCount++
                $label = ([string]$r.Name).Trim()
                if (-not $label) { $label = ([string]$r.Designation).Trim() }
                if ($label) {
                    [void]$currentItems.Add([PSCustomObject]@{ Label = $label; RowIndex = $i })
                }
            }
        }
    }
    & $flushNode

    # Red "Unclassified" root node for assembly components missing the Section property
    if ($null -ne $script:unclassifiedComponents -and $script:unclassifiedComponents.Count -gt 0) {
        $trObj = if ($script:lang -and $script:lang.PSObject.Properties["Tree"]) { $script:lang.Tree } else { $null }
        $unclTitle = Get-LocStr $trObj "Unclassified" "Unclassified"

        $redRoot = New-Object System.Windows.Controls.TreeViewItem
        $redRoot.Header = New-TreeStatusItemHeader "$unclTitle ($($script:unclassifiedComponents.Count))" "BrushDanger" "BrushDanger" $true
        $redRoot.IsExpanded = $true
        $redRoot.Margin = New-Object System.Windows.Thickness(0, 6, 0, 2)
        $redRoot.Tag = "UNCLASSIFIED_ROOT"

        foreach ($u in $script:unclassifiedComponents) {
            $qtySuffix = if ($u.Qty -gt 1) { " (x$($u.Qty))" } else { "" }
            $uItem = New-Object System.Windows.Controls.TreeViewItem
            $uItem.Header = New-TreeStatusItemHeader "$($u.DisplayName)$qtySuffix" "BrushDanger" "BrushDanger" $false
            $uItem.ToolTip = [string]$u.Reason
            $uItem.Margin = New-Object System.Windows.Thickness(0, 1, 0, 1)
            $uItem.Tag = "UNCLASSIFIED_ITEM"
            $redRoot.Items.Add($uItem) | Out-Null
        }
        $treeSections.Items.Add($redRoot) | Out-Null
    }
}

function Update-UndoRedoButtons() {
    $btnUndo.IsEnabled = ($script:undoStack.Count -gt 0)
    $btnRedo.IsEnabled = ($script:redoStack.Count -gt 0)
    $btnUndo.Opacity   = if ($btnUndo.IsEnabled) { 1.0 } else { 0.4 }
    $btnRedo.Opacity   = if ($btnRedo.IsEnabled) { 1.0 } else { 0.4 }
}

function Push-UndoSnapshot() {
    $snapRows = New-Object System.Collections.ArrayList
    foreach ($r in $script:allRows) {
        $snapRows.Add((Clone-SpecRow $r)) | Out-Null
    }
    $snap = [PSCustomObject]@{
        Rows = $snapRows
        Meta = (Clone-DocMeta $script:docMeta)
    }
    $script:undoStack.Add($snap)
    if ($script:undoStack.Count -gt 50) {
        $script:undoStack.RemoveAt(0)
    }
    $script:redoStack.Clear()
    Update-UndoRedoButtons
}

function Restore-Snapshot($snap) {
    $script:allRows.Clear()
    foreach ($r in $snap.Rows) {
        $script:allRows.Add((Clone-SpecRow $r)) | Out-Null
    }
    if ($snap.Meta) {
        $script:docMeta = Clone-DocMeta $snap.Meta
    }
    Sync-GridMetadata $true
}

function Invoke-Undo() {
    if ($script:undoStack.Count -eq 0) { return }
    Commit-GridEdits
    $curRows = New-Object System.Collections.ArrayList
    foreach ($r in $script:allRows) { $curRows.Add((Clone-SpecRow $r)) | Out-Null }
    $script:redoStack.Add([PSCustomObject]@{ Rows = $curRows; Meta = (Clone-DocMeta $script:docMeta) })
    $lastIdx = $script:undoStack.Count - 1
    $snap = $script:undoStack[$lastIdx]
    $script:undoStack.RemoveAt($lastIdx)
    Restore-Snapshot $snap
    Update-UndoRedoButtons
    $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $txtCadStatus.Text = Get-LocStr $st "UndoDone" "Undone"
}

function Invoke-Redo() {
    if ($script:redoStack.Count -eq 0) { return }
    Commit-GridEdits
    $curRows = New-Object System.Collections.ArrayList
    foreach ($r in $script:allRows) { $curRows.Add((Clone-SpecRow $r)) | Out-Null }
    $script:undoStack.Add([PSCustomObject]@{ Rows = $curRows; Meta = (Clone-DocMeta $script:docMeta) })
    $lastIdx = $script:redoStack.Count - 1
    $snap = $script:redoStack[$lastIdx]
    $script:redoStack.RemoveAt($lastIdx)
    Restore-Snapshot $snap
    Update-UndoRedoButtons
    $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $txtCadStatus.Text = Get-LocStr $st "RedoDone" "Redone"
}

function Sync-GridMetadata([bool]$markDirty = $false) {
    $idx = 1
    $curSection = "Documentation"
    foreach ($r in $script:allRows) {
        $r.RowNum = $idx
        $r.IsSection = (Test-IsSectionRow $r)
        if ($r.IsSection) {
            $curSection = Resolve-SectionEnumName ([string]$r.Name)
            $r.Section = $curSection
            $r.Kind = "SectionHeader"
        } elseif (Test-IsEmptyRow $r) {
            $r.Section = $curSection
            if ($r.Kind -ne "Reserve") { $r.Kind = "Blank" }
        } else {
            $r.Section = $curSection
            if ($r.Kind -ne "WrappedContinuation") { $r.Kind = "Component" }
        }
        $idx++
    }
    $gridSpec.Items.Refresh()
    Rebuild-LiveDocumentTree
    Update-DocumentCard
    if ($markDirty -and -not $script:isLoadingDoc) {
        $script:isDirty = $true
        Update-WindowTitle
    }
}

function Commit-GridEdits() {
    try {
        $gridSpec.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Cell, $true) | Out-Null
        $gridSpec.CommitEdit([System.Windows.Controls.DataGridEditingUnit]::Row, $true) | Out-Null
    } catch {}
}

function Init-DocMetaFromLang($l) {
    $st = if ($l -and $l.Sheet -and $l.Sheet.Stamp) { $l.Sheet.Stamp } else { $null }
    $script:docMeta = [ordered]@{
        designation         = if ($st -and $st.Designation)     { [string]$st.Designation }     else { "" }
        name                = if ($st -and $st.Name)            { [string]$st.Name }            else { "" }
        company             = if ($st -and $st.Organization)    { [string]$st.Organization }    else { "" }
        department          = ""
        developer           = if ($st -and $st.DeveloperName)   { [string]$st.DeveloperName }   else { "" }
        developed_date      = ""
        checker             = if ($st -and $st.CheckerName)     { [string]$st.CheckerName }     else { "" }
        checked_date        = ""
        tech_checker        = if ($st -and $st.TechControlName) { [string]$st.TechControlName } else { "" }
        tech_checked_date   = ""
        norm_checker        = if ($st -and $st.NormControlName) { [string]$st.NormControlName } else { "" }
        norm_checked_date   = ""
        approver            = if ($st -and $st.ApproverName)    { [string]$st.ApproverName }    else { "" }
        approved_date       = ""
        letter1             = ""
        letter2             = ""
        letter3             = ""
        primary_application = ""
        reference_number    = ""
        inv_num_orig        = ""
        inv_num_repl        = ""
        inv_num_dup         = ""
        sheet_format        = "A4"
    }
    $script:docLayout = [ordered]@{
        max_lines_first_page         = 26
        max_lines_subsequent_pages   = 30
        empty_lines_after_header     = 1
        empty_lines_between_sections = 1
        auto_wrap                    = $true
        profile_name                 = "default"
        reserves_by_section          = [ordered]@{
            Documentation    = 0
            Complexes        = 2
            AssemblyUnits    = 2
            Parts            = 5
            StandardProducts = 3
            OtherProducts    = 2
            Materials        = 1
            Kits             = 0
        }
    }
    $script:docCadSource = [ordered]@{
        assembly_path        = ""
        active_configuration = "00"
        solidworks_version   = ""
        last_synced_at       = $null
    }
    $script:docConfigs = @(
        [ordered]@{ name = "00"; suffix = "00"; designation = $script:docMeta.designation; is_base = $true; include = $true }
    )
    Apply-StampProfileToDocMeta $script:defaultStampProfile $false | Out-Null
}

# 8. Helper: Export & Import .swspec v2.0 (Atomic Save + Optional .bak + v1.0 Migration)
function Export-LiveSpecJson([string]$jsonPath, [bool]$atomic = $false, [bool]$createBackup = $false) {
    Commit-GridEdits
    if ($null -eq $script:docMeta) { Init-DocMetaFromLang $script:lang }

    $rowsList = New-Object System.Collections.ArrayList
    if ($gridSpec.ItemsSource) {
        foreach ($item in $gridSpec.ItemsSource) {
            if ($null -eq $item) { continue }
            $fmt   = if ($null -ne $item.Format)      { [string]$item.Format }      else { "" }
            $zone  = if ($null -ne $item.Zone)        { [string]$item.Zone }        else { "" }
            $pos   = if ($null -ne $item.Pos)         { [string]$item.Pos }         else { "" }
            $desig = if ($null -ne $item.Designation) { [string]$item.Designation } else { "" }
            $name  = if ($null -ne $item.Name)        { [string]$item.Name }        else { "" }
            $qty   = if ($null -ne $item.Qty)         { [string]$item.Qty }         else { "" }
            $note  = if ($null -ne $item.Note)        { [string]$item.Note }        else { "" }
            $sec   = if ($item.Section)               { [string]$item.Section }     else { "Parts" }
            $id    = if ($item.Id)                    { [string]$item.Id }          else { [Guid]::NewGuid().ToString("N").Substring(0, 8) }

            $isEmpty = ($fmt -eq "" -and $zone -eq "" -and $pos -eq "" -and $desig -eq "" -and $name -eq "" -and $qty -eq "" -and $note -eq "")
            $isCont  = ($item.PSObject.Properties["Kind"] -and $item.Kind -eq "WrappedContinuation")
            $isSection = (-not $isEmpty -and -not $isCont -and $fmt -eq "" -and $zone -eq "" -and $pos -eq "" -and $desig -eq "" -and $qty -eq "" -and $note -eq "" -and $name -ne "")

            $isRowLocked = ($item.PSObject.Properties["IsRowLocked"] -and [bool]$item.IsRowLocked)

            if ($isEmpty) {
                $k = if ($item.Kind -eq "Reserve") { "Reserve" } else { "Blank" }
                $eObj = [ordered]@{ id = $id; type = "empty"; kind = $k; section = $sec }
                if ($isRowLocked) { $eObj["is_row_locked"] = $true }
                $rowsList.Add($eObj) | Out-Null
            } elseif ($isSection) {
                $sObj = [ordered]@{ id = $id; type = "section"; kind = "SectionHeader"; section = $sec; name = $name }
                if ($isRowLocked) { $sObj["is_row_locked"] = $true }
                $rowsList.Add($sObj) | Out-Null
            } else {
                $k = if ($item.Kind -eq "WrappedContinuation") { "WrappedContinuation" } else { "Component" }
                $rowObj = [ordered]@{
                    id          = $id
                    type        = "row"
                    kind        = $k
                    section     = $sec
                    format      = $fmt
                    zone        = $zone
                    pos         = $pos
                    designation = $desig
                    name        = $name
                    qty         = $qty
                    note        = $note
                }
                if ($item.PositionDirective) { $rowObj["position_directive"] = [string]$item.PositionDirective }
                if ($item.IsPositionLocked)  { $rowObj["is_position_locked"] = $true }
                if ($isRowLocked)            { $rowObj["is_row_locked"] = $true }
                if ($item.Unit)              { $rowObj["unit"] = [string]$item.Unit }
                if ($item.PSObject.Properties["CadKey"] -and $item.CadKey) { $rowObj["cad_key"] = [string]$item.CadKey }
                if ($item.PSObject.Properties["SourceComponents"] -and $item.SourceComponents -and $item.SourceComponents.Count -gt 0) {
                    $rowObj["source_components"] = @($item.SourceComponents | ForEach-Object {
                        [ordered]@{
                            file_path     = [string]$_.FilePath
                            configuration = [string]$_.Configuration
                        }
                    })
                }
                $rowsList.Add($rowObj) | Out-Null
            }
        }
    }

    $totalRows = $rowsList.Count
    $pagesEst = if ($totalRows -le 26) { 1 } else { 1 + [int][math]::Ceiling(($totalRows - 26) / 30.0) }

    $payload = [ordered]@{
        format         = "swspec"
        schema_version = "2.0"
        app_version    = "1.0.0"
        created_at     = $script:docCreatedAt
        saved_at       = [DateTime]::Now.ToString("yyyy-MM-ddTHH:mm:ss")
        language       = $script:currentLangCode
        form_type      = "Single"
        min_pages      = $pagesEst
        cad_source     = $script:docCadSource
        layout         = $script:docLayout
        document       = (Clone-DocMeta $script:docMeta)
        configurations = $script:docConfigs
        rows           = @($rowsList.ToArray())
    }

    $dir = [System.IO.Path]::GetDirectoryName($jsonPath)
    if ($dir -and -not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
    }
    $jsonText = $payload | ConvertTo-Json -Depth 8
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    if ($atomic) {
        $tmpPath = "$jsonPath." + [Guid]::NewGuid().ToString("N").Substring(0, 8) + ".tmp"
        try {
            [System.IO.File]::WriteAllText($tmpPath, $jsonText, $utf8NoBom)
            if ($createBackup -and (Test-Path $jsonPath)) {
                [System.IO.File]::Copy($jsonPath, "$jsonPath.bak", $true)
            }
            if (Test-Path $jsonPath) {
                try {
                    [System.IO.File]::Replace($tmpPath, $jsonPath, "$jsonPath.bak")
                } catch {
                    [System.IO.File]::Copy($tmpPath, $jsonPath, $true)
                    Remove-Item $tmpPath -Force -ErrorAction SilentlyContinue
                }
            } else {
                [System.IO.File]::Move($tmpPath, $jsonPath)
            }
        } catch {
            if (Test-Path $tmpPath) { Remove-Item $tmpPath -Force -ErrorAction SilentlyContinue }
            throw
        }
    } else {
        [System.IO.File]::WriteAllText($jsonPath, $jsonText, $utf8NoBom)
    }
    return $jsonText
}

function Import-SwSpecFile([string]$filePath) {
    $raw = [System.IO.File]::ReadAllText($filePath, [System.Text.Encoding]::UTF8)
    $doc = ConvertFrom-Json $raw
    if (-not $doc -or $null -eq $doc.rows) {
        throw "Invalid .swspec file: missing rows array."
    }

    $script:isLoadingDoc = $true
    try {
        if ($doc.PSObject.Properties["created_at"] -and $doc.created_at) {
            $script:docCreatedAt = [string]$doc.created_at
        }
        if ($doc.PSObject.Properties["document"] -and $doc.document) {
            $d = $doc.document
            if ($null -eq $script:docMeta) { Init-DocMetaFromLang $script:lang }
            foreach ($key in @("designation","name","company","department","developer","developed_date","checker","checked_date","tech_checker","tech_checked_date","norm_checker","norm_checked_date","approver","approved_date","letter1","letter2","letter3","primary_application","reference_number","inv_num_orig","inv_num_repl","inv_num_dup","sheet_format")) {
                if ($d.PSObject.Properties[$key] -and $null -ne $d.$key) {
                    $script:docMeta[$key] = [string]$d.$key
                } else {
                    $script:docMeta[$key] = ""
                }
            }
            if (-not $script:docMeta.sheet_format) { $script:docMeta.sheet_format = "A4" }
        }
        if ($doc.PSObject.Properties["cad_source"] -and $doc.cad_source) {
            $cs = $doc.cad_source
            $script:docCadSource = [ordered]@{
                assembly_path        = if ($cs.PSObject.Properties["assembly_path"])        { [string]$cs.assembly_path }        else { "" }
                active_configuration = if ($cs.PSObject.Properties["active_configuration"]) { [string]$cs.active_configuration } else { "00" }
                solidworks_version   = if ($cs.PSObject.Properties["solidworks_version"])   { [string]$cs.solidworks_version }   else { "" }
                last_synced_at       = if ($cs.PSObject.Properties["last_synced_at"])       { $cs.last_synced_at }               else { $null }
            }
        }
        if ($doc.PSObject.Properties["layout"] -and $doc.layout) {
            $ly = $doc.layout
            if ($ly.PSObject.Properties["profile_name"] -and $ly.profile_name) {
                $script:docLayout.profile_name = [string]$ly.profile_name
            }
        }

        $script:allRows.Clear()
        $script:unclassifiedComponents.Clear()
        $idx = 1
        foreach ($row in $doc.rows) {
            $rId   = if ($row.PSObject.Properties["id"] -and $row.id) { [string]$row.id } else { "" }
            $rKind = if ($row.PSObject.Properties["kind"] -and $row.kind) { [string]$row.kind } else { "" }
            $rSec  = if ($row.PSObject.Properties["section"] -and $row.section) { [string]$row.section } else { "" }
            $rDir  = if ($row.PSObject.Properties["position_directive"] -and $row.position_directive) { [string]$row.position_directive } else { "" }
            $rLock = if ($row.PSObject.Properties["is_position_locked"] -and $row.is_position_locked) { [bool]$row.is_position_locked } else { $false }
            $rRowLock = if ($row.PSObject.Properties["is_row_locked"] -and $row.is_row_locked) { [bool]$row.is_row_locked } else { $false }
            $rUnit = if ($row.PSObject.Properties["unit"] -and $row.unit) { [string]$row.unit } else { "" }

            if ($row.type -eq "empty") {
                $k = if ($rKind -eq "Reserve") { "Reserve" } else { "Blank" }
                $script:allRows.Add((New-SpecRow "" "" "" "" "" "" "" $idx $k $rSec $rId "" $false "" $rRowLock)) | Out-Null
            } elseif ($row.type -eq "section") {
                $script:allRows.Add((New-SpecRow "" "" "" "" ([string]$row.name) "" "" $idx "SectionHeader" $rSec $rId "" $false "" $rRowLock)) | Out-Null
            } else {
                $fmt   = if ($row.PSObject.Properties["format"])      { [string]$row.format }      else { "" }
                $zone  = if ($row.PSObject.Properties["zone"])        { [string]$row.zone }        else { "" }
                $pos   = if ($row.PSObject.Properties["pos"])         { [string]$row.pos }         else { "" }
                $desig = if ($row.PSObject.Properties["designation"]) { [string]$row.designation } else { "" }
                $name  = if ($row.PSObject.Properties["name"])        { [string]$row.name }        else { "" }
                $qty   = if ($row.PSObject.Properties["qty"])         { [string]$row.qty }         else { "" }
                $note  = if ($row.PSObject.Properties["note"])        { [string]$row.note }        else { "" }
                $rCk   = if ($row.PSObject.Properties["cad_key"])     { [string]$row.cad_key }     else { "" }
                $rSrc  = $null
                if ($row.PSObject.Properties["source_components"] -and $row.source_components) {
                    $rSrc = @($row.source_components | ForEach-Object {
                        [PSCustomObject]@{
                            FilePath      = if ($_.PSObject.Properties["file_path"])     { [string]$_.file_path }     else { "" }
                            Configuration = if ($_.PSObject.Properties["configuration"]) { [string]$_.configuration } else { "" }
                        }
                    })
                }
                $script:allRows.Add((New-SpecRow $fmt $zone $pos $desig $name $qty $note $idx $rKind $rSec $rId $rDir $rLock $rUnit $rRowLock $rCk $rSrc)) | Out-Null
            }
            $idx++
        }

        $script:undoStack.Clear()
        $script:redoStack.Clear()
        Update-UndoRedoButtons
        $script:currentFilePath = $filePath
        $script:isDirty = $false
        Sync-GridMetadata $false
        Update-WindowTitle
    } finally {
        $script:isLoadingDoc = $false
    }
}

function Show-ThemedMessageDialog(
    [string]$Message,
    [string]$Title = "SW-Specification",
    [string]$Buttons = "OK",
    [string]$Kind = "Info",
    [bool]$ShowOverExternal = $false
) {
    $isRu = ($script:currentLangCode -eq "ru-RU")
    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }

    $fbOk       = "OK"
    $fbCancel   = if ($isRu) { New-UnicodeString @(0x041E,0x0442,0x043C,0x0435,0x043D,0x0430) } else { "Cancel" }
    $fbYes      = if ($isRu) { New-UnicodeString @(0x0414,0x0430) } else { "Yes" }
    $fbNo       = if ($isRu) { New-UnicodeString @(0x041D,0x0435,0x0442) } else { "No" }
    $fbSave     = if ($isRu) { New-UnicodeString @(0x0421,0x043E,0x0445,0x0440,0x0430,0x043D,0x0438,0x0442,0x044C) } else { "Save" }
    $fbDontSave = if ($isRu) { New-UnicodeString @(0x041D,0x0435,0x0020,0x0441,0x043E,0x0445,0x0440,0x0430,0x043D,0x044F,0x0442,0x044C) } else { "Don't Save" }

    $strOk       = Get-LocStr $dl "OkBtn"       $fbOk
    $strCancel   = Get-LocStr $dl "CancelBtn"   $fbCancel
    $strYes      = Get-LocStr $dl "YesBtn"      $fbYes
    $strNo       = Get-LocStr $dl "NoBtn"       $fbNo
    $strSave     = Get-LocStr $dl "SaveBtn"     $fbSave
    $strDontSave = Get-LocStr $dl "DontSaveBtn" $fbDontSave

    $badgeBgHex = "#1E3A5F"
    $iconFgHex  = "#60A5FA"
    $iconPath   = "M12,2 A10,10 0 1,1 11.99,2 Z M12,11 V16 M12,8 H12.01"
    if ($Kind -eq "Question") {
        $badgeBgHex = if ($script:isDark) { "#1E3A5F" } else { "#DBEAFE" }
        $iconFgHex  = if ($script:isDark) { "#60A5FA" } else { "#2563EB" }
        $iconPath   = "M12,2 A10,10 0 1,1 11.99,2 Z M9.5,9.2 A2.6,2.6 0 0,1 14.4,10.2 C14.4,12 12,12.2 12,14 M12,17 H12.01"
    } elseif ($Kind -eq "Warning") {
        $badgeBgHex = if ($script:isDark) { "#3B2F13" } else { "#FEF3C7" }
        $iconFgHex  = if ($script:isDark) { "#FBBF24" } else { "#D97706" }
        $iconPath   = "M12,3 L21.5,19.5 H2.5 Z M12,9.5 V13.5 M12,16.5 H12.01"
    } elseif ($Kind -eq "Error") {
        $badgeBgHex = if ($script:isDark) { "#3F1D24" } else { "#FEE2E2" }
        $iconFgHex  = if ($script:isDark) { "#F87171" } else { "#DC2626" }
        $iconPath   = "M12,2 A10,10 0 1,1 11.99,2 Z M9,9 L15,15 M15,9 L9,15"
    } else {
        $badgeBgHex = if ($script:isDark) { "#1E3A5F" } else { "#DBEAFE" }
        $iconFgHex  = if ($script:isDark) { "#60A5FA" } else { "#2563EB" }
        $iconPath   = "M12,2 A10,10 0 1,1 11.99,2 Z M12,11 V16 M12,8 H12.01"
    }

    [xml]$msgXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="SW-Specification"
        Width="456"
        MinWidth="380"
        MaxWidth="560"
        SizeToContent="Height"
        ResizeMode="NoResize"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">
    <Grid Margin="20">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <Border Grid.Row="0"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="16,15"
                Margin="0,0,0,16">
            <Grid>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="Auto" />
                    <ColumnDefinition Width="*" />
                </Grid.ColumnDefinitions>
                <Border x:Name="IconBadge"
                        Grid.Column="0"
                        Width="38" Height="38"
                        CornerRadius="19"
                        Margin="0,0,14,0"
                        VerticalAlignment="Top">
                    <Viewbox Width="20" Height="20" HorizontalAlignment="Center" VerticalAlignment="Center">
                        <Canvas Width="24" Height="24">
                            <Path x:Name="IconGlyph"
                                  StrokeThickness="2"
                                  StrokeStartLineCap="Round"
                                  StrokeEndLineCap="Round"
                                  StrokeLineJoin="Round"
                                  Fill="Transparent" />
                        </Canvas>
                    </Viewbox>
                </Border>
                <StackPanel Grid.Column="1" VerticalAlignment="Center">
                    <TextBlock x:Name="TxtDialogTitle"
                               FontSize="14"
                               FontWeight="SemiBold"
                               Foreground="{DynamicResource BrushTextPrimary}"
                               TextWrapping="Wrap"
                               Margin="0,0,0,4" />
                    <TextBlock x:Name="TxtDialogMessage"
                               FontSize="12.5"
                               LineHeight="19"
                               Foreground="{DynamicResource BrushTextSecondary}"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Grid>
        </Border>

        <StackPanel x:Name="ButtonsPanel"
                    Grid.Row="1"
                    Orientation="Horizontal"
                    HorizontalAlignment="Right" />
    </Grid>
</Window>
"@

    $mReader = New-Object System.Xml.XmlNodeReader $msgXaml
    $msgWin = [System.Windows.Markup.XamlReader]::Load($mReader)
    if ($ShowOverExternal) {
        $msgWin.WindowStartupLocation = [System.Windows.WindowStartupLocation]::CenterScreen
        $msgWin.ShowInTaskbar = $true
        $msgWin.Topmost = $true
        Set-ModalWindowChrome $msgWin $false
    } else {
        Set-ModalWindowChrome $msgWin $true
    }
    $msgWin.Title = if ($Title) { $Title } else { "SW-Specification" }

    $bc = New-Object System.Windows.Media.BrushConverter
    $badge = $msgWin.FindName("IconBadge")
    $glyph = $msgWin.FindName("IconGlyph")
    $badge.Background = $bc.ConvertFromString($badgeBgHex)
    $glyph.Stroke     = $bc.ConvertFromString($iconFgHex)
    $glyph.Data       = [System.Windows.Media.Geometry]::Parse($iconPath)

    $msgWin.FindName("TxtDialogTitle").Text   = if ($Title) { $Title } else { "SW-Specification" }
    $msgWin.FindName("TxtDialogMessage").Text = $Message

    $panel = $msgWin.FindName("ButtonsPanel")
    $resultHolder = [PSCustomObject]@{ Result = [System.Windows.MessageBoxResult]::Cancel }

    $addBtn = {
        param([string]$text, [System.Windows.MessageBoxResult]$resVal, [bool]$isPrimary, [bool]$isDef, [bool]$isCanc, [bool]$isLast)
        $b = New-Object System.Windows.Controls.Button
        $b.Content = $text
        $b.MinWidth = if ($isPrimary) { 108 } else { 96 }
        $b.Height = 32
        $b.Margin = if ($isLast) { New-Object System.Windows.Thickness(0) } else { New-Object System.Windows.Thickness(0, 0, 8, 0) }
        $b.IsDefault = $isDef
        $b.IsCancel = $isCanc
        $styleKey = if ($isPrimary) { "ModalPrimaryButton" } else { "ModalSecondaryButton" }
        $b.SetResourceReference([System.Windows.FrameworkElement]::StyleProperty, $styleKey)
        $b.Tag = [PSCustomObject]@{
            Result = $resVal
            Holder = $resultHolder
            Win    = $msgWin
        }
        $b.Add_Click({
            param($sender, $e)
            if ($null -ne $sender -and $null -ne $sender.Tag) {
                $sender.Tag.Holder.Result = $sender.Tag.Result
                $sender.Tag.Win.Close()
            }
        })
        [void]$panel.Children.Add($b)
    }

    if ($Buttons -eq "SaveDontSaveCancel") {
        $resultHolder.Result = [System.Windows.MessageBoxResult]::Cancel
        & $addBtn $strDontSave ([System.Windows.MessageBoxResult]::No)     $false $false $false $false
        & $addBtn $strCancel   ([System.Windows.MessageBoxResult]::Cancel) $false $false $true  $false
        & $addBtn $strSave     ([System.Windows.MessageBoxResult]::Yes)    $true  $true  $false $true
    } elseif ($Buttons -eq "YesNoCancel") {
        $resultHolder.Result = [System.Windows.MessageBoxResult]::Cancel
        & $addBtn $strNo     ([System.Windows.MessageBoxResult]::No)     $false $false $false $false
        & $addBtn $strCancel ([System.Windows.MessageBoxResult]::Cancel) $false $false $true  $false
        & $addBtn $strYes    ([System.Windows.MessageBoxResult]::Yes)    $true  $true  $false $true
    } elseif ($Buttons -eq "YesNo") {
        $resultHolder.Result = [System.Windows.MessageBoxResult]::No
        & $addBtn $strNo  ([System.Windows.MessageBoxResult]::No)  $false $false $true  $false
        & $addBtn $strYes ([System.Windows.MessageBoxResult]::Yes) $true  $true  $false $true
    } else {
        $resultHolder.Result = [System.Windows.MessageBoxResult]::OK
        & $addBtn $strOk ([System.Windows.MessageBoxResult]::OK) $true $true $true $true
    }

    $script:activeMessageWindow = $msgWin
    $msgWin.Add_Closed({ $script:activeMessageWindow = $null })
    $msgWin.ShowDialog() | Out-Null
    return $resultHolder.Result
}

function Show-MissingPositionsDialog(
    [object[]]$MissingItems,
    [string]$DrawingName = "",
    [int]$Inspected = 0,
    [int]$Updated = 0,
    [int]$Unchanged = 0,
    [bool]$ShowOverExternal = $false
) {
    $isRu = ($script:currentLangCode -eq "ru-RU")
    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }

    $fbTitle = if ($isRu) {
        New-UnicodeString @(0x041D,0x0435,0x043F,0x0440,0x043E,0x0441,0x0442,0x0430,0x0432,0x043B,0x0435,0x043D,0x043D,0x044B,0x0435,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0438,0x0020,0x043D,0x0430,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436,0x0435)
    } else { "Unplaced Drawing Positions" }
    $fbHeader = if ($isRu) {
        New-UnicodeString @(0x041D,0x0435,0x0020,0x0432,0x0441,0x0435,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0438,0x0020,0x043F,0x0440,0x043E,0x0441,0x0442,0x0430,0x0432,0x043B,0x0435,0x043D,0x044B,0x0020,0x043D,0x0430,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436,0x0435)
    } else { "Not all positions are placed on the drawing" }
    $fbSubFmt = if ($isRu) {
        (New-UnicodeString @(0x0427,0x0435,0x0440,0x0442,0x0451,0x0436,0x003A,0x0020)) + "{0} " + [char]0x2014 + " " + (New-UnicodeString @(0x043E,0x0442,0x0441,0x0443,0x0442,0x0441,0x0442,0x0432,0x0443,0x044E,0x0442,0x0020,0x0432,0x044B,0x043D,0x043E,0x0441,0x043A,0x0438,0x0020,0x0434,0x043B,0x044F,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0439,0x0020,0x0028)) + "{1}):"
    } else { "Drawing: {0} - missing balloons for positions ({1}):" }
    $fbPosPrefix = if ($isRu) { New-UnicodeString @(0x041F,0x043E,0x0437,0x002E) } else { "Pos." }
    $fbUnnamed   = if ($isRu) { New-UnicodeString @(0x0028,0x0411,0x0435,0x0437,0x0020,0x043D,0x0430,0x0438,0x043C,0x0435,0x043D,0x043E,0x0432,0x0430,0x043D,0x0438,0x044F,0x0029) } else { "(Unnamed part)" }
    $fbSumFmt = if ($isRu) {
        (New-UnicodeString @(0x0412,0x044B,0x043D,0x043E,0x0441,0x043E,0x043A,0x0020,0x043F,0x0440,0x043E,0x0432,0x0435,0x0440,0x0435,0x043D,0x043E,0x003A,0x0020)) + "{0} | " +
        (New-UnicodeString @(0x041E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x043E,0x003A,0x0020)) + "{1} | " +
        (New-UnicodeString @(0x0411,0x0435,0x0437,0x0020,0x0438,0x0437,0x043C,0x0435,0x043D,0x0435,0x043D,0x0438,0x0439,0x003A,0x0020)) + "{2} | " +
        (New-UnicodeString @(0x041D,0x0435,0x0020,0x043F,0x0440,0x043E,0x0441,0x0442,0x0430,0x0432,0x043B,0x0435,0x043D,0x043E,0x0020,0x043F,0x043E,0x0437,0x002E,0x003A,0x0020)) + "{3}"
    } else { "Balloons inspected: {0} | Updated: {1} | Unchanged: {2} | Missing positions: {3}" }
    $fbClose = if ($isRu) { New-UnicodeString @(0x0417,0x0430,0x043A,0x0440,0x044B,0x0442,0x044C) } else { "Close" }

    $strTitle     = Get-LocStr $dl "MissingPosTitle"       $fbTitle
    $strHeader    = Get-LocStr $dl "MissingPosHeader"      $fbHeader
    $strSubFmt    = Get-LocStr $dl "MissingPosSubtitleFmt" $fbSubFmt
    $strPosPrefix = Get-LocStr $dl "MissingPosPrefix"      $fbPosPrefix
    $strUnnamed   = Get-LocStr $dl "MissingPosUnnamed"     $fbUnnamed
    $strSumFmt    = Get-LocStr $dl "MissingPosSummaryFmt"  $fbSumFmt
    $strClose     = Get-LocStr $dl "CloseBtn"              $fbClose

    $badgeBgHex = if ($script:isDark) { "#3B2F13" } else { "#FEF3C7" }
    $iconFgHex  = if ($script:isDark) { "#FBBF24" } else { "#D97706" }
    $iconPath   = "M12,3 L21.5,19.5 H2.5 Z M12,9.5 V13.5 M12,16.5 H12.01"

    [xml]$missXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="SW-Specification"
        Width="580" Height="460"
        MinWidth="460" MinHeight="340"
        ResizeMode="CanResizeWithGrip"
        WindowStartupLocation="CenterScreen"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">
    <Grid Margin="20">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <Border Grid.Row="0"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14,12"
                Margin="0,0,0,12">
            <Grid>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="Auto" />
                    <ColumnDefinition Width="*" />
                </Grid.ColumnDefinitions>
                <Border x:Name="IconBadge"
                        Grid.Column="0"
                        Width="38" Height="38"
                        CornerRadius="19"
                        Margin="0,0,14,0"
                        VerticalAlignment="Center">
                    <Viewbox Width="20" Height="20" HorizontalAlignment="Center" VerticalAlignment="Center">
                        <Canvas Width="24" Height="24">
                            <Path x:Name="IconGlyph"
                                  StrokeThickness="2"
                                  StrokeStartLineCap="Round"
                                  StrokeEndLineCap="Round"
                                  StrokeLineJoin="Round"
                                  Fill="Transparent" />
                        </Canvas>
                    </Viewbox>
                </Border>
                <StackPanel Grid.Column="1" VerticalAlignment="Center">
                    <TextBlock x:Name="TxtDlgHeader"
                               FontSize="14.5"
                               FontWeight="SemiBold"
                               Foreground="{DynamicResource BrushTextPrimary}"
                               TextWrapping="Wrap" />
                    <TextBlock x:Name="TxtDlgSubtitle"
                               FontSize="12"
                               Foreground="{DynamicResource BrushTextSecondary}"
                               Margin="0,3,0,0"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Grid>
        </Border>

        <Border Grid.Row="1"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="8">
            <ScrollViewer VerticalScrollBarVisibility="Auto">
                <StackPanel x:Name="MissingItemsPanel" />
            </ScrollViewer>
        </Border>

        <Border Grid.Row="2"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="12,9"
                Margin="0,10,0,14">
            <TextBlock x:Name="TxtDlgSummary"
                       FontSize="12"
                       FontWeight="Medium"
                       Foreground="{DynamicResource BrushTextSecondary}"
                       TextWrapping="Wrap" />
        </Border>

        <StackPanel Grid.Row="3" Orientation="Horizontal" HorizontalAlignment="Right">
            <Button x:Name="BtnCloseMissing"
                    Style="{DynamicResource ModalPrimaryButton}"
                    MinWidth="112"
                    Height="32"
                    IsDefault="True"
                    IsCancel="True" />
        </StackPanel>
    </Grid>
</Window>
"@

    $xReader = New-Object System.Xml.XmlNodeReader $missXaml
    $missWin = [System.Windows.Markup.XamlReader]::Load($xReader)
    if ($ShowOverExternal) {
        $missWin.WindowStartupLocation = [System.Windows.WindowStartupLocation]::CenterScreen
        $missWin.ShowInTaskbar = $true
        $missWin.Topmost = $true
        Set-ModalWindowChrome $missWin $false
    } else {
        $missWin.WindowStartupLocation = [System.Windows.WindowStartupLocation]::CenterOwner
        $missWin.ShowInTaskbar = $false
        $missWin.Topmost = $false
        Set-ModalWindowChrome $missWin $true
    }
    $missWin.Title = $strTitle

    $bc = New-Object System.Windows.Media.BrushConverter
    $badge = $missWin.FindName("IconBadge")
    $glyph = $missWin.FindName("IconGlyph")
    $badge.Background = $bc.ConvertFromString($badgeBgHex)
    $glyph.Stroke     = $bc.ConvertFromString($iconFgHex)
    $glyph.Data       = [System.Windows.Media.Geometry]::Parse($iconPath)

    $drwDisplay = if (-not [string]::IsNullOrWhiteSpace($DrawingName)) { $DrawingName } else { "drawing.slddrw" }
    $missCount = if ($null -ne $MissingItems) { @($MissingItems).Count } else { 0 }

    $missWin.FindName("TxtDlgHeader").Text   = $strHeader
    $missWin.FindName("TxtDlgSubtitle").Text = [string]::Format($strSubFmt, $drwDisplay, $missCount)
    $missWin.FindName("TxtDlgSummary").Text  = [string]::Format($strSumFmt, $Inspected, $Updated, $Unchanged, $missCount)
    $btnClose = $missWin.FindName("BtnCloseMissing")
    $btnClose.Content = $strClose
    $btnClose.Add_Click({ $missWin.Close() })

    $itemsPanel = $missWin.FindName("MissingItemsPanel")
    if ($null -ne $MissingItems) {
        foreach ($mi in $MissingItems) {
            if ($null -eq $mi) { continue }
            $pVal = if ($mi.PSObject.Properties["Pos"])         { ([string]$mi.Pos).Trim() }         elseif ($mi.PSObject.Properties["pos"])         { ([string]$mi.pos).Trim() }         else { "" }
            $dVal = if ($mi.PSObject.Properties["Designation"]) { ([string]$mi.Designation).Trim() } elseif ($mi.PSObject.Properties["designation"]) { ([string]$mi.designation).Trim() } else { "" }
            $nVal = if ($mi.PSObject.Properties["Name"])        { ([string]$mi.Name).Trim() }        elseif ($mi.PSObject.Properties["name"])        { ([string]$mi.name).Trim() }        else { "" }

            $rowCard = New-Object System.Windows.Controls.Border
            $rowCard.CornerRadius = New-Object System.Windows.CornerRadius(6)
            $rowCard.Padding = New-Object System.Windows.Thickness(10, 8, 10, 8)
            $rowCard.Margin = New-Object System.Windows.Thickness(0, 1, 0, 4)
            $rowCard.BorderThickness = New-Object System.Windows.Thickness(1)
            $rowCard.SetResourceReference([System.Windows.Controls.Border]::BackgroundProperty, "BrushWindowBg")
            $rowCard.SetResourceReference([System.Windows.Controls.Border]::BorderBrushProperty, "BrushBorder")

            $rowGrid = New-Object System.Windows.Controls.Grid
            $c1 = New-Object System.Windows.Controls.ColumnDefinition
            $c1.Width = [System.Windows.GridLength]::Auto
            $c2 = New-Object System.Windows.Controls.ColumnDefinition
            $c2.Width = New-Object System.Windows.GridLength(1, [System.Windows.GridUnitType]::Star)
            $rowGrid.ColumnDefinitions.Add($c1) | Out-Null
            $rowGrid.ColumnDefinitions.Add($c2) | Out-Null

            $posBadge = New-Object System.Windows.Controls.Border
            $posBadge.SetResourceReference([System.Windows.Controls.Border]::BackgroundProperty, "BrushSectionRowBg")
            $posBadge.CornerRadius = New-Object System.Windows.CornerRadius(4)
            $posBadge.Padding = New-Object System.Windows.Thickness(8, 3, 8, 3)
            $posBadge.Margin = New-Object System.Windows.Thickness(0, 0, 10, 0)
            $posBadge.MinWidth = 64
            $posBadge.VerticalAlignment = [System.Windows.VerticalAlignment]::Center

            $posTxt = New-Object System.Windows.Controls.TextBlock
            $posTxt.Text = if ($pVal) { "$strPosPrefix $pVal" } else { $strPosPrefix }
            $posTxt.FontSize = 11.5
            $posTxt.FontWeight = [System.Windows.FontWeights]::Bold
            $posTxt.HorizontalAlignment = [System.Windows.HorizontalAlignment]::Center
            $posTxt.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, "BrushSectionRowFg")
            $posBadge.Child = $posTxt
            [System.Windows.Controls.Grid]::SetColumn($posBadge, 0)
            $rowGrid.Children.Add($posBadge) | Out-Null

            $infoStack = New-Object System.Windows.Controls.StackPanel
            $infoStack.VerticalAlignment = [System.Windows.VerticalAlignment]::Center
            if ($dVal) {
                $desigTxt = New-Object System.Windows.Controls.TextBlock
                $desigTxt.Text = $dVal
                $desigTxt.FontSize = 11.5
                $desigTxt.FontWeight = [System.Windows.FontWeights]::SemiBold
                $desigTxt.TextWrapping = [System.Windows.TextWrapping]::Wrap
                $desigTxt.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, "BrushTextSecondary")
                $infoStack.Children.Add($desigTxt) | Out-Null
            }
            $nameTxt = New-Object System.Windows.Controls.TextBlock
            $nameTxt.Text = if ($nVal) { $nVal } else { $strUnnamed }
            $nameTxt.FontSize = 12.5
            $nameTxt.FontWeight = [System.Windows.FontWeights]::Medium
            $nameTxt.TextWrapping = [System.Windows.TextWrapping]::Wrap
            $nameTxt.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, "BrushTextPrimary")
            $infoStack.Children.Add($nameTxt) | Out-Null

            [System.Windows.Controls.Grid]::SetColumn($infoStack, 1)
            $rowGrid.Children.Add($infoStack) | Out-Null

            $rowCard.Child = $rowGrid
            $itemsPanel.Children.Add($rowCard) | Out-Null
        }
    }

    $script:activeMissingWindow = $missWin
    $missWin.Add_Closed({ $script:activeMissingWindow = $null })
    $missWin.ShowDialog() | Out-Null
}

function Confirm-DiscardChanges() {
    if (-not $script:isDirty) { return $true }
    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
    $fbTitle = if ($script:currentLangCode -eq "ru-RU") {
        New-UnicodeString @(0x041D,0x0435,0x0441,0x043E,0x0445,0x0440,0x0430,0x043D,0x0435,0x043D,0x043D,0x044B,0x0435,0x0020,0x0438,0x0437,0x043C,0x0435,0x043D,0x0435,0x043D,0x0438,0x044F)
    } else { "Unsaved Changes" }
    $fbMsg = if ($script:currentLangCode -eq "ru-RU") {
        New-UnicodeString @(0x0412,0x0020,0x0442,0x0435,0x043A,0x0443,0x0449,0x0435,0x0439,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x0438,0x0020,0x0435,0x0441,0x0442,0x044C,0x0020,0x043D,0x0435,0x0441,0x043E,0x0445,0x0440,0x0430,0x043D,0x0435,0x043D,0x043D,0x044B,0x0435,0x0020,0x0438,0x0437,0x043C,0x0435,0x043D,0x0435,0x043D,0x0438,0x044F,0x002E,0x0020,0x0421,0x043E,0x0445,0x0440,0x0430,0x043D,0x0438,0x0442,0x044C,0x0020,0x043F,0x0435,0x0440,0x0435,0x0434,0x0020,0x043F,0x0440,0x043E,0x0434,0x043E,0x043B,0x0436,0x0435,0x043D,0x0438,0x0435,0x043C,0x003F)
    } else { "The current specification has unsaved changes. Save before continuing?" }
    $title = Get-LocStr $dl "UnsavedTitle"  $fbTitle
    $msg   = Get-LocStr $dl "UnsavedPrompt" $fbMsg
    $res = Show-ThemedMessageDialog -Message $msg -Title $title -Buttons "SaveDontSaveCancel" -Kind "Question"
    if ($res -eq [System.Windows.MessageBoxResult]::Cancel) { return $false }
    if ($res -eq [System.Windows.MessageBoxResult]::Yes) {
        return [bool](Invoke-SaveDocument $false)
    }
    return $true
}

function Get-DefaultDocFileName([string]$extension) {
    $desig = if ($script:docMeta -and $script:docMeta.designation) { [string]$script:docMeta.designation } else { "" }
    $name  = if ($script:docMeta -and $script:docMeta.name) { [string]$script:docMeta.name } else { "" }
    
    $baseName = if ($desig -and $name) {
        "сп_${desig}_${name}"
    } elseif ($desig) {
        "сп_${desig}"
    } elseif ($name) {
        "сп_${name}"
    } else {
        "сп_Спецификация"
    }
    $clean = ($baseName -replace '[\\/:*?"<>|]', '_').Trim()
    return "$clean$extension"
}

function Get-AssemblyInitialDirectory() {
    if ($script:currentFilePath -and (Test-Path $script:currentFilePath)) {
        return [System.IO.Path]::GetDirectoryName($script:currentFilePath)
    }
    if ($script:docCadSource -and $script:docCadSource.assembly_path -and (Test-Path $script:docCadSource.assembly_path)) {
        return [System.IO.Path]::GetDirectoryName($script:docCadSource.assembly_path)
    }
    if ($script:TargetAssemblyPath -and (Test-Path $script:TargetAssemblyPath)) {
        return [System.IO.Path]::GetDirectoryName($script:TargetAssemblyPath)
    }
    return ""
}

$script:cachedPython = $null
function Get-PythonExecutable() {
    if ($script:cachedPython -and (Test-Path $script:cachedPython)) {
        return $script:cachedPython
    }
    $localPyDir = Join-Path $env:LOCALAPPDATA "Programs\Python"
    if (Test-Path $localPyDir) {
        $found = Get-ChildItem -Path $localPyDir -Filter "python.exe" -Recurse -Depth 2 -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -notmatch "WindowsApps" } |
            Sort-Object -Property LastWriteTime -Descending | Select-Object -First 1
        if ($found) {
            $script:cachedPython = $found.FullName
            return $script:cachedPython
        }
    }
    $cmd = Get-Command python -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -and (Test-Path $cmd.Source) -and $cmd.Source -notmatch "WindowsApps") {
        $script:cachedPython = $cmd.Source
        return $script:cachedPython
    }
    $pfCandidates = @(
        "C:\Program Files\Python313\python.exe",
        "C:\Program Files\Python312\python.exe",
        "C:\Program Files\Python311\python.exe",
        "C:\Program Files\Python310\python.exe",
        "C:\Python313\python.exe",
        "C:\Python312\python.exe",
        "C:\Python311\python.exe"
    )
    foreach ($cand in $pfCandidates) {
        if (Test-Path $cand) {
            $script:cachedPython = $cand
            return $script:cachedPython
        }
    }
    return "python"
}

function Invoke-SaveDocument([bool]$forceDialog = $false) {
    Commit-GridEdits
    $targetPath = $script:currentFilePath
    if ($forceDialog -or -not $targetPath) {
        $sfd = New-Object Microsoft.Win32.SaveFileDialog
        $sfd.Filter = "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|All Files (*.*)|*.*"
        $sfd.DefaultExt = ".swspec"
        $initDir = Get-AssemblyInitialDirectory
        if ($initDir) { $sfd.InitialDirectory = $initDir }
        $sfd.FileName = if ($targetPath) { [System.IO.Path]::GetFileName($targetPath) } else { Get-DefaultDocFileName ".swspec" }
        $sfd.Title = "Save Specification (.swspec)"
        if ($sfd.ShowDialog() -ne $true) { return $false }
        $targetPath = $sfd.FileName
    }
    try {
        Export-LiveSpecJson $targetPath $true $true | Out-Null
        $script:currentFilePath = $targetPath
        $script:isDirty = $false
        Update-WindowTitle
        $leaf = [System.IO.Path]::GetFileName($targetPath)
        $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
        $txtCadStatus.Text = [string]::Format((Get-LocStr $st "SavedFmt" "Saved: {0}"), $leaf)
        return $true
    } catch {
        $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
        $errTitle = Get-LocStr $dl "SaveErrorTitle" "Save"
        $errMsg = [string]::Format((Get-LocStr $dl "SaveErrorFmt" "Failed to save specification file: {0}"), $_.Exception.Message)
        Show-ThemedMessageDialog -Message $errMsg -Title $errTitle -Buttons "OK" -Kind "Error" | Out-Null
        return $false
    }
}

# 9. Persistent Python PDF Export Daemon
function Start-PreviewDaemon() {
    if ($script:daemonProc -and -not $script:daemonProc.HasExited) { return $true }
    if (-not (Test-Path $script:pyScript)) { return $false }
    try {
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = Get-PythonExecutable
        $psi.Arguments = "`"$($script:pyScript)`" --daemon"
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $psi.StandardOutputEncoding = [System.Text.Encoding]::ASCII
        $p = New-Object System.Diagnostics.Process
        $p.StartInfo = $psi
        $p.Start() | Out-Null
        $script:daemonProc = $p
        $script:daemonReady = $false
        return $true
    } catch {
        $script:daemonProc = $null
        $script:daemonReady = $false
        return $false
    }
}

function Invoke-DaemonRequest([hashtable]$req) {
    if (-not (Start-PreviewDaemon)) { return $null }
    try {
        if (-not $script:daemonReady) {
            $readyLine = $script:daemonProc.StandardOutput.ReadLine()
            if (-not ($readyLine -and $readyLine.Contains("ready"))) {
                throw "Daemon did not report ready"
            }
            $script:daemonReady = $true
        }
        $line = ($req | ConvertTo-Json -Compress)
        $script:daemonProc.StandardInput.WriteLine($line)
        $script:daemonProc.StandardInput.Flush()
        $respLine = $script:daemonProc.StandardOutput.ReadLine()
        if ($respLine) {
            return ($respLine | ConvertFrom-Json)
        }
    } catch {
        try { if ($script:daemonProc -and -not $script:daemonProc.HasExited) { $script:daemonProc.Kill() } } catch {}
        $script:daemonProc = $null
        $script:daemonReady = $false
    }
    return $null
}

function Stop-PreviewDaemon() {
    if ($script:daemonProc -and -not $script:daemonProc.HasExited) {
        try {
            $script:daemonProc.StandardInput.WriteLine('{"cmd":"exit"}')
            $script:daemonProc.StandardInput.Flush()
            if (-not $script:daemonProc.WaitForExit(400)) {
                $script:daemonProc.Kill()
            }
        } catch {
            try { $script:daemonProc.Kill() } catch {}
        }
    }
    $script:daemonProc = $null
    $script:daemonReady = $false
}

function Update-SheetView([bool]$rerender = $false) {
    $l = $script:lang

    # Pure Native WPF Vector Pagination (1:1 identical to export_pdf.py: 26 rows Sheet 1, 30 rows Sheet 2+)
    $rowCount = $script:allRows.Count
    if ($rowCount -le 26) {
        $script:totalPages = 1
    } else {
        $script:totalPages = 1 + [int][math]::Ceiling(($rowCount - 26) / 30.0)
    }

    if ($script:currentPage -gt $script:totalPages) { $script:currentPage = $script:totalPages }
    if ($script:currentPage -lt 1) { $script:currentPage = 1 }

    if ($script:vectorTemplateLoaded -and $null -ne $script:vectorSheetCanvas) {
        $startIdx = if ($script:currentPage -eq 1) { 0 } else { 26 + ($script:currentPage - 2) * 30 }
        $maxOnPage = if ($script:currentPage -eq 1) { 26 } else { 30 }
        $endIdx = [math]::Min($rowCount, $startIdx + $maxOnPage)

        $vecRows = New-Object 'System.Collections.Generic.List[SWSpecVecRow]'
        for ($i = $startIdx; $i -lt $endIdx; $i++) {
            $r = $script:allRows[$i]
            $vr = New-Object SWSpecVecRow
            if ($r.Kind -eq "SectionHeader" -or $r.IsSection) {
                $vr.Type = "section"
                $vr.Name = [string]$r.Name
            } elseif ($r.Kind -eq "Blank" -or $r.Kind -eq "Reserve" -or (
                [string]::IsNullOrWhiteSpace($r.Format) -and
                [string]::IsNullOrWhiteSpace($r.Zone) -and
                [string]::IsNullOrWhiteSpace($r.Pos) -and
                [string]::IsNullOrWhiteSpace($r.Designation) -and
                [string]::IsNullOrWhiteSpace($r.Name) -and
                [string]::IsNullOrWhiteSpace($r.Qty) -and
                [string]::IsNullOrWhiteSpace($r.Note)
            )) {
                $vr.Type = "empty"
            } else {
                $vr.Type        = "row"
                $vr.Format      = [string]$r.Format
                $vr.Zone        = [string]$r.Zone
                $vr.Pos         = [string]$r.Pos
                $vr.Designation = [string]$r.Designation
                $vr.Name        = [string]$r.Name
                $vr.Qty         = [string]$r.Qty
                $vr.Note        = [string]$r.Note
            }
            $vecRows.Add($vr)
        }

        $vs = New-Object SWSpecVecStamp
        if ($null -ne $script:docMeta) {
            $vs.Designation  = [string]$script:docMeta.designation
            $vs.Name         = [string]$script:docMeta.name
            $vs.Organization = [string]$script:docMeta.company
            $vs.Developer    = [string]$script:docMeta.developer
            $vs.Checker      = [string]$script:docMeta.checker
            $vs.TechChecker  = [string]$script:docMeta.tech_checker
            $vs.NormControl  = [string]$script:docMeta.norm_checker
            $vs.Approver     = [string]$script:docMeta.approver
            $vs.Letter1      = [string]$script:docMeta.letter1
            $vs.Letter2      = [string]$script:docMeta.letter2
            $vs.Letter3      = [string]$script:docMeta.letter3
        }

        $script:vectorSheetCanvas.SetSheetData($script:currentPage, $script:totalPages, $vecRows, $vs)
        $txtPreviewFallback.Visibility = [System.Windows.Visibility]::Collapsed
    } else {
        $txtPreviewFallback.Visibility = [System.Windows.Visibility]::Visible
    }

    if ($script:currentPage -eq 1) {
        $fmt = Get-LocStr $l.Sheet "Page1Fmt" "Sheet {0} of {1} (Form 2)"
        $txtPageCounter.Text = [string]::Format($fmt, $script:currentPage, $script:totalPages)
    } else {
        $fmt = Get-LocStr $l.Sheet "Page2Fmt" "Sheet {0} of {1} (Form 2a)"
        $txtPageCounter.Text = [string]::Format($fmt, $script:currentPage, $script:totalPages)
    }

    $btnPrevPage.IsEnabled = ($script:currentPage -gt 1)
    $btnNextPage.IsEnabled = ($script:currentPage -lt $script:totalPages)
}

# 10. Apply Theme Function (Updates All DynamicResource Brushes Live)
function Apply-Theme([bool]$dark) {
    $pal = if ($dark) { $script:darkPalette } else { $script:lightPalette }
    $bc = New-Object System.Windows.Media.BrushConverter

    foreach ($key in $pal.Keys) {
        $brush = $bc.ConvertFromString($pal[$key])
        $brush.Freeze()
        $window.Resources[$key] = $brush
        if ($null -ne $script:activeSettingsWindow) {
            $script:activeSettingsWindow.Resources[$key] = $brush
        }
        if ($null -ne $script:activeStampWindow) {
            $script:activeStampWindow.Resources[$key] = $brush
        }
        if ($null -ne $script:activeUpdateWindow) {
            $script:activeUpdateWindow.Resources[$key] = $brush
        }
        if ($null -ne $script:activeMessageWindow) {
            $script:activeMessageWindow.Resources[$key] = $brush
        }
        if ($null -ne $script:activeMissingWindow) {
            $script:activeMissingWindow.Resources[$key] = $brush
        }
    }

    # Keep TreeView selection highlight brushes harmonized with active theme
    $treeSections.Resources[[System.Windows.SystemColors]::HighlightBrushKey] = $window.Resources["BrushTableSelectedBg"]
    $treeSections.Resources[[System.Windows.SystemColors]::HighlightTextBrushKey] = $window.Resources["BrushTableSelectedFg"]
    $treeSections.Resources[[System.Windows.SystemColors]::InactiveSelectionHighlightBrushKey] = $window.Resources["BrushButtonHover"]
    $treeSections.Resources[[System.Windows.SystemColors]::InactiveSelectionHighlightTextBrushKey] = $window.Resources["BrushTextPrimary"]

    # Sync TreeViewItem foreground references (preserve Red status on Unclassified node)
    foreach ($ti in $treeSections.Items) {
        if ($ti -is [System.Windows.Controls.TreeViewItem] -and $ti.Tag -ne "UNCLASSIFIED_ROOT") {
            $ti.SetResourceReference([System.Windows.Controls.Control]::ForegroundProperty, "BrushTextPrimary")
        }
    }

    $txtThemeStatus.Text = if ($dark) {
        Get-LocStr $script:lang.Status "ThemeDark" "Theme: Dark"
    } else {
        Get-LocStr $script:lang.Status "ThemeLight" "Theme: Light"
    }

    # Sync native Windows title bar (Dark/Light + exact Win11 caption color)
    Set-NativeTitleBarTheme $window $dark
    if ($null -ne $script:activeSettingsWindow) {
        Set-NativeTitleBarTheme $script:activeSettingsWindow $dark
    }
    if ($null -ne $script:activeStampWindow) {
        Set-NativeTitleBarTheme $script:activeStampWindow $dark
    }
    if ($null -ne $script:activeUpdateWindow) {
        Set-NativeTitleBarTheme $script:activeUpdateWindow $dark
    }
    if ($null -ne $script:activeMessageWindow) {
        Set-NativeTitleBarTheme $script:activeMessageWindow $dark
    }
    if ($null -ne $script:activeMissingWindow) {
        Set-NativeTitleBarTheme $script:activeMissingWindow $dark
    }
}

# 11. Apply Localization Function
function Apply-Language($l, [bool]$deferRender = $false) {
    $preserveLoaded = ($script:currentFilePath -ne "" -and $script:allRows.Count -gt 0)
    if (-not $preserveLoaded) {
        Init-DocMetaFromLang $l
    }

    # Icon-only toolbar tooltips (prefer Tooltips.*, fallback to Buttons.*, fallback to ASCII)
    $tt = if ($l.PSObject.Properties["Tooltips"]) { $l.Tooltips } else { $null }
    $bt = if ($l.PSObject.Properties["Buttons"])  { $l.Buttons }  else { $null }
    $se = if ($l.PSObject.Properties["StampEditor"]) { $l.StampEditor } else { $null }

    $btnNew.ToolTip        = Get-LocStr $tt "New"        (Get-LocStr $bt "New"        "New")
    $btnOpen.ToolTip       = Get-LocStr $tt "Open"       (Get-LocStr $bt "Open"       "Open")
    $btnSave.ToolTip       = Get-LocStr $tt "Save"       (Get-LocStr $bt "Save"       "Save")
    $btnStamp.ToolTip      = Get-LocStr $tt "Stamp"      "Title Block (Stamp)"
    $btnPdf.ToolTip        = Get-LocStr $tt "Pdf"        (Get-LocStr $bt "Pdf"        "Export PDF")
    $btnReadSw.ToolTip     = Get-LocStr $tt "ReadSw"     (Get-LocStr $bt "ReadSw"     "Read from Assembly")
    $btnRefreshDrw.ToolTip = Get-LocStr $tt "RefreshDrw" (Get-LocStr $bt "RefreshDrw" "Update Balloons")
    $btnAddRow.ToolTip     = Get-LocStr $tt "AddRow"     "Insert..."
    $btnDeleteRow.ToolTip  = Get-LocStr $tt "DeleteRow"  (Get-LocStr $bt "DeleteRow"  "Delete Row")
    $btnMoveUp.ToolTip     = Get-LocStr $tt "MoveUp"     "Move Up (Alt+Up)"
    $btnMoveDown.ToolTip   = Get-LocStr $tt "MoveDown"   "Move Down (Alt+Down)"
    $btnFormatAll.ToolTip  = Get-LocStr $tt "FormatAll"  "Clean blanks -> Sort -> Renumber -> Auto-wrap"
    $btnUndo.ToolTip       = Get-LocStr $tt "Undo"       "Undo (Ctrl+Z)"
    $btnRedo.ToolTip       = Get-LocStr $tt "Redo"       "Redo (Ctrl+Y)"
    $btnSettings.ToolTip   = Get-LocStr $tt "Settings"   (Get-LocStr $bt "Settings"   "Settings")
    if ($btnCheckUpdates) {
        $btnCheckUpdates.ToolTip = Get-LocStr $tt "CheckUpdates" "Check for updates..."
    }
    if ($btnSelectConfigs) {
        $btnSelectConfigs.ToolTip = Get-LocStr $tt "SelectConfigs" "Select Configurations / Executions"
    }
    $txtCardEditLink.Text  = Get-LocStr $se "EditLink"   "Edit stamp"

    # Sheet preview toolbar labels & tooltips
    $btnPrevPage.Content = Get-LocStr $bt "PrevPage" "< Prev"
    $btnNextPage.Content = Get-LocStr $bt "NextPage" "Next >"
    $btnZoomOut.Content  = Get-LocStr $bt "ZoomOut"  "-"
    $btnZoom100.Content  = "$([int]([math]::Round($script:zoomLevel * 100)))%"
    $btnZoomIn.Content   = Get-LocStr $bt "ZoomIn"   "+"
    $btnZoomFit.Content  = Get-LocStr $bt "ZoomFit"  "Fit width"

    $btnPrevPage.ToolTip = Get-LocStr $tt "PrevPage" "Previous sheet"
    $btnNextPage.ToolTip = Get-LocStr $tt "NextPage" "Next sheet"
    $btnZoomOut.ToolTip  = Get-LocStr $tt "ZoomOut"  "Zoom out"
    $btnZoom100.ToolTip  = Get-LocStr $tt "Zoom100"  "Reset zoom to 100%"
    $btnZoomIn.ToolTip   = Get-LocStr $tt "ZoomIn"   "Zoom in"
    $btnZoomFit.ToolTip  = Get-LocStr $tt "ZoomFit"  "Fit sheet to window width"

    $txtThemeStatus.Text = if ($script:isDark) {
        Get-LocStr $l.Status "ThemeDark" "Theme: Dark"
    } else {
        Get-LocStr $l.Status "ThemeLight" "Theme: Light"
    }

    # Sidebar
    $txtSidebarHeader.Text = Get-LocStr $l.Sidebar "Header" "DOCUMENT STRUCTURE"
    $txtConfLabel.Text     = Get-LocStr $l.Sidebar "ConfigLabel" "Configuration:"

    $hasLoadedCadConfigs = ($null -ne $script:docCadSource -and -not [string]::IsNullOrWhiteSpace([string]$script:docCadSource.assembly_path) -and $cmbConfig.Items.Count -gt 0)
    if (-not $hasLoadedCadConfigs) {
        $script:isSyncingConfigCombo = $true
        try {
            $prevCfgIdx = if ($cmbConfig.SelectedIndex -ge 0) { $cmbConfig.SelectedIndex } else { 0 }
            $cmbConfig.Items.Clear()
            if ($l.Sidebar.Configs) {
                foreach ($cfg in $l.Sidebar.Configs) {
                    $cmbConfig.Items.Add($cfg) | Out-Null
                }
            }
            if ($cmbConfig.Items.Count -gt 0) {
                $cmbConfig.SelectedIndex = [math]::Min($prevCfgIdx, $cmbConfig.Items.Count - 1)
            }
        } finally {
            $script:isSyncingConfigCombo = $false
        }
    }

    $txtCardTitle.Text  = Get-LocStr $l.Sidebar "CardTitle"  (Get-LocStr $l.Sidebar "DocCardTitle"  "Document")

    # Tabs & Table Headers
    if ($null -ne $txtTabEditor) { 
        $txtTabEditor.Text = Get-LocStr $l.Tabs "Editor" "Table Editor" 
    } elseif ($tabEditor.Header -is [System.Windows.Controls.StackPanel]) {
        $tb = $tabEditor.Header.Children | Where-Object { $_ -is [System.Windows.Controls.TextBlock] } | Select-Object -First 1
        if ($tb) { $tb.Text = Get-LocStr $l.Tabs "Editor" "Table Editor" }
    }
    if ($null -ne $txtTabSheet) { 
        $txtTabSheet.Text  = Get-LocStr $l.Tabs "Sheet"  "Sheet Preview" 
    } elseif ($tabSheet.Header -is [System.Windows.Controls.StackPanel]) {
        $tb = $tabSheet.Header.Children | Where-Object { $_ -is [System.Windows.Controls.TextBlock] } | Select-Object -First 1
        if ($tb) { $tb.Text = Get-LocStr $l.Tabs "Sheet" "Sheet Preview" }
    }

    $colRowNum.Header = Get-LocStr $l.Table "ColRowNum" "#"
    $colFormat.Header = Get-LocStr $l.Table "ColFormat" "Format"
    $colZone.Header   = Get-LocStr $l.Table "ColZone" "Zone"
    $colPos.Header    = Get-LocStr $l.Table "ColPos" "Pos."
    $colDesig.Header  = Get-LocStr $l.Table "ColDesignation" "Designation"
    $colName.Header   = Get-LocStr $l.Table "ColName" "Name"
    $colQty.Header    = Get-LocStr $l.Table "ColQty" "Qty"
    $colNote.Header   = Get-LocStr $l.Table "ColNoteTwoLine" (Get-LocStr $l.Table "ColNote" "Note")

    $txtCadStatus.Text = ""
    Update-CadStatus

    # Blank start: table filled with 29 blank GOST specification rows if no user file is loaded
    if (-not $preserveLoaded) {
        $script:isLoadingDoc = $true
        try {
            $script:allRows.Clear()
            $blanks = Get-BlankGostRows 29
            foreach ($b in $blanks) { $script:allRows.Add($b) }
            $script:isDirty = $false
        } finally {
            $script:isLoadingDoc = $false
        }
    }

    $gridSpec.ItemsSource = $script:allRows
    Sync-GridMetadata $false
    Build-GridContextMenu
    Update-WindowTitle
    Update-BannerVisibility

    if (-not $deferRender) {
        Update-SheetView $true
    }
}

# 12. Dedicated Settings Modal Window (Live Theme & Language Sync)
function Show-SettingsDialog() {
    [xml]$settingsXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Settings"
        Width="440"
        SizeToContent="Height"
        ResizeMode="NoResize"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">

    <StackPanel Margin="20">
        <!-- Appearance Section -->
        <Border Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14"
                Margin="0,0,0,12">
            <StackPanel>
                <TextBlock x:Name="TxtAppearanceSection"
                           FontWeight="Bold"
                           FontSize="13"
                           Foreground="{DynamicResource BrushTextPrimary}"
                           Margin="0,0,0,10" />

                <TextBlock x:Name="TxtThemeLabel"
                           FontSize="12"
                           Foreground="{DynamicResource BrushTextSecondary}"
                           Margin="0,0,0,6" />
                <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                    <RadioButton x:Name="RbThemeDark"
                                 GroupName="ThemeGroup"
                                 Foreground="{DynamicResource BrushTextPrimary}"
                                 FontSize="12.5"
                                 Margin="0,0,24,0"
                                 Cursor="Hand" />
                    <RadioButton x:Name="RbThemeLight"
                                 GroupName="ThemeGroup"
                                 Foreground="{DynamicResource BrushTextPrimary}"
                                 FontSize="12.5"
                                 Cursor="Hand" />
                </StackPanel>

                <TextBlock x:Name="TxtLanguageLabel"
                           FontSize="12"
                           Foreground="{DynamicResource BrushTextSecondary}"
                           Margin="0,0,0,6" />
                <StackPanel Orientation="Horizontal">
                    <RadioButton x:Name="RbLangRu"
                                 GroupName="LangGroup"
                                 Foreground="{DynamicResource BrushTextPrimary}"
                                 FontSize="12.5"
                                 Margin="0,0,24,0"
                                 Cursor="Hand" />
                    <RadioButton x:Name="RbLangEn"
                                 GroupName="LangGroup"
                                 Foreground="{DynamicResource BrushTextPrimary}"
                                 FontSize="12.5"
                                 Cursor="Hand" />
                </StackPanel>
            </StackPanel>
        </Border>

        <!-- Default Stamp Profile Section -->
        <Border Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14"
                Margin="0,0,0,12">
            <StackPanel>
                <TextBlock x:Name="TxtStampProfileHeader"
                           FontWeight="Bold"
                           FontSize="13"
                           Foreground="{DynamicResource BrushTextPrimary}"
                           Margin="0,0,0,4" />

                <TextBlock x:Name="TxtStampProfileHint"
                           FontSize="11"
                           Foreground="{DynamicResource BrushTextSecondary}"
                           TextWrapping="Wrap"
                           Margin="0,0,0,10" />

                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <ComboBox x:Name="CmbDefaultStampProfile"
                              Grid.Column="0"
                              Height="30"
                              Margin="0,0,8,0" />
                    <Button x:Name="BtnEditStampProfile"
                            Grid.Column="1"
                            Style="{DynamicResource ModalSecondaryButton}" />
                </Grid>
            </StackPanel>
        </Border>

        <!-- Updates Section -->
        <Border Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14"
                Margin="0,0,0,16">
            <StackPanel>
                <TextBlock x:Name="TxtUpdatesSection"
                           FontWeight="Bold"
                           FontSize="13"
                           Foreground="{DynamicResource BrushTextPrimary}"
                           Margin="0,0,0,8" />

                <TextBlock x:Name="TxtCurrentVersion"
                           FontSize="12"
                           Foreground="{DynamicResource BrushTextSecondary}"
                           Margin="0,0,0,10" />

                <CheckBox x:Name="ChkAutoUpdates"
                          Style="{DynamicResource ModalCheckBox}"
                          Margin="0,0,0,12" />

                <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                    <Button x:Name="BtnCheckNow" Style="{DynamicResource ModalSecondaryButton}" />
                </StackPanel>

                <TextBlock x:Name="TxtUpdateStatus"
                           FontSize="11.5"
                           Foreground="{DynamicResource BrushAccent}"
                           Margin="0,8,0,0"
                           Visibility="Collapsed" />
            </StackPanel>
        </Border>

        <!-- Footer -->
        <DockPanel LastChildFill="False">
            <Button x:Name="BtnCloseSettings"
                    DockPanel.Dock="Right"
                    Style="{DynamicResource ModalPrimaryButton}"
                    MinWidth="96" />
        </DockPanel>
    </StackPanel>
</Window>
"@

    $sReader = New-Object System.Xml.XmlNodeReader $settingsXaml
    $settingsWin = [System.Windows.Markup.XamlReader]::Load($sReader)
    Set-ModalWindowChrome $settingsWin
    $script:activeSettingsWindow = $settingsWin

    # Find settings controls
    $txtAppearanceSection   = $settingsWin.FindName("TxtAppearanceSection")
    $txtThemeLabel          = $settingsWin.FindName("TxtThemeLabel")
    $rbThemeDark            = $settingsWin.FindName("RbThemeDark")
    $rbThemeLight           = $settingsWin.FindName("RbThemeLight")
    $txtLanguageLabel       = $settingsWin.FindName("TxtLanguageLabel")
    $rbLangRu               = $settingsWin.FindName("RbLangRu")
    $rbLangEn               = $settingsWin.FindName("RbLangEn")
    $txtStampProfileHeader  = $settingsWin.FindName("TxtStampProfileHeader")
    $txtStampProfileHint    = $settingsWin.FindName("TxtStampProfileHint")
    $cmbDefaultStampProfile = $settingsWin.FindName("CmbDefaultStampProfile")
    $btnEditStampProfile    = $settingsWin.FindName("BtnEditStampProfile")
    $txtUpdatesSection      = $settingsWin.FindName("TxtUpdatesSection")
    $txtCurrentVersion      = $settingsWin.FindName("TxtCurrentVersion")
    $chkAutoUpdates         = $settingsWin.FindName("ChkAutoUpdates")
    $btnCheckNow            = $settingsWin.FindName("BtnCheckNow")
    $txtUpdateStatus        = $settingsWin.FindName("TxtUpdateStatus")
    $btnCloseSettings       = $settingsWin.FindName("BtnCloseSettings")

    $syncSettingsLabels = {
        $st = if ($script:lang.PSObject.Properties["Settings"]) { $script:lang.Settings } else { $null }
        $settingsWin.Title          = Get-LocStr $st "Title"              "Settings"
        $txtAppearanceSection.Text  = Get-LocStr $st "AppearanceSection"  "Appearance"
        $txtThemeLabel.Text         = Get-LocStr $st "ThemeLabel"         "Theme:"
        $rbThemeDark.Content        = Get-LocStr $st "ThemeDark"          "Dark"
        $rbThemeLight.Content       = Get-LocStr $st "ThemeLight"         "Light"
        $txtLanguageLabel.Text      = Get-LocStr $st "LanguageLabel"      "Interface language:"
        $rbLangRu.Content           = Get-LocStr $st "LangRu"             "Russian"
        $rbLangEn.Content           = Get-LocStr $st "LangEn"             "English"
        $txtStampProfileHeader.Text = Get-LocStr $st "StampProfileHeader" "Default Title Block Profile"
        $txtStampProfileHint.Text   = Get-LocStr $st "StampProfileHint"   "Used automatically for signers and organization"
        $btnEditStampProfile.Content = Get-LocStr $st "EditStampProfile"  "Edit stamp..."
        $txtUpdatesSection.Text     = Get-LocStr $st "UpdatesSection"     "Updates"
        $txtCurrentVersion.Text     = Get-LocStr $st "CurrentVersion"     "Current version: v1.0.0"
        $chkAutoUpdates.Content     = Get-LocStr $st "AutoCheckUpdates"   "Check for updates on startup"
        $btnCheckNow.Content        = Get-LocStr $st "CheckNow"           "Check for updates"
        $btnCloseSettings.Content   = Get-LocStr $st "Close"              "Close"
        if ($txtUpdateStatus.Visibility -eq [System.Windows.Visibility]::Visible) {
            $txtUpdateStatus.Text = Get-LocStr $st "UpToDate" "You are on the latest version (v1.0.0)"
        }
    }

    & $syncSettingsLabels

    $isSyncingProfiles = $false
    $populateStampProfiles = {
        $isSyncingProfiles = $true
        try {
            $cmbDefaultStampProfile.Items.Clear()
            $profiles = Get-AvailableStampProfiles
            foreach ($p in $profiles) {
                $cmbDefaultStampProfile.Items.Add($p) | Out-Null
            }
            if ($cmbDefaultStampProfile.Items.Contains($script:defaultStampProfile)) {
                $cmbDefaultStampProfile.SelectedItem = $script:defaultStampProfile
            } elseif ($cmbDefaultStampProfile.Items.Count -gt 0) {
                $cmbDefaultStampProfile.SelectedIndex = 0
            }
        } finally {
            $isSyncingProfiles = $false
        }
    }
    & $populateStampProfiles

    $cmbDefaultStampProfile.Add_SelectionChanged({
        if ($isSyncingProfiles) { return }
        $sel = [string]$cmbDefaultStampProfile.SelectedItem
        if (-not [string]::IsNullOrWhiteSpace($sel)) {
            $script:defaultStampProfile = $sel
            Save-UserSettings
            Apply-StampProfileToDocMeta $sel $true | Out-Null
            Update-DocumentCard
            if ($mainTabs.SelectedItem -eq $tabSheet) { Update-SheetView $true }
        }
    })

    $btnEditStampProfile.Add_Click({
        Show-StampEditorDialog
        & $populateStampProfiles
    })

    $rbThemeDark.IsChecked    = $script:isDark
    $rbThemeLight.IsChecked   = (-not $script:isDark)
    $rbLangRu.IsChecked       = ($script:currentLangCode -eq "ru-RU")
    $rbLangEn.IsChecked       = ($script:currentLangCode -eq "en-US")
    $chkAutoUpdates.IsChecked = $script:autoCheckUpdates

    $rbThemeDark.Add_Click({
        if (-not $script:isDark) {
            $script:isDark = $true
            Apply-Theme $true
            Save-UserSettings
        }
    })

    $rbThemeLight.Add_Click({
        if ($script:isDark) {
            $script:isDark = $false
            Apply-Theme $false
            Save-UserSettings
        }
    })

    $rbLangRu.Add_Click({
        if ($script:currentLangCode -ne "ru-RU") {
            $script:currentLangCode = "ru-RU"
            $script:lang = Load-LanguageDictionary "ru-RU"
            Apply-Language $script:lang
            Apply-Theme $script:isDark
            & $syncSettingsLabels
            Save-UserSettings
        }
    })

    $rbLangEn.Add_Click({
        if ($script:currentLangCode -ne "en-US") {
            $script:currentLangCode = "en-US"
            $script:lang = Load-LanguageDictionary "en-US"
            Apply-Language $script:lang
            Apply-Theme $script:isDark
            & $syncSettingsLabels
            Save-UserSettings
        }
    })

    $chkAutoUpdates.Add_Click({
        $script:autoCheckUpdates = [bool]$chkAutoUpdates.IsChecked
        Save-UserSettings
    })

    $btnCheckNow.Add_Click({
        $st = if ($script:lang.PSObject.Properties["Settings"]) { $script:lang.Settings } else { $null }
        $up = if ($script:lang.PSObject.Properties["Update"])   { $script:lang.Update }   else { $null }
        $txtUpdateStatus.Text = Get-LocStr $up "UpToDate" (Get-LocStr $st "UpToDate" "You are on the latest version (v1.0.0)")
        $txtUpdateStatus.Visibility = [System.Windows.Visibility]::Visible
        Show-UpdateAvailableDialog
    })

    $btnCloseSettings.Add_Click({
        $settingsWin.Close()
    })

    $settingsWin.Add_Closed({
        $script:activeSettingsWindow = $null
    })

    $settingsWin.ShowDialog() | Out-Null
}

# 12A. Configuration / Execution Selector Modal Window (Localized + Icon + Returns Selected Configs)
function Show-ConfigurationSelectorDialog(
    [string[]]$Configurations = $null,
    [string]$ActiveConfiguration = "",
    [string[]]$PreselectedConfigurations = $null,
    [bool]$IsLoadPrompt = $false
) {
    $isRu = ($script:currentLangCode -eq "ru-RU")
    $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }

    $fbTitle = if ($isRu) {
        New-UnicodeString @(0x041A,0x043E,0x043D,0x0444,0x0438,0x0433,0x0443,0x0440,0x0430,0x0446,0x0438,0x0438,0x0020,0x0438,0x0020,0x0438,0x0441,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x0438,0x044F)
    } else { "Configurations & Executions" }
    $fbHeader = if ($isRu) {
        New-UnicodeString @(0x041A,0x043E,0x043D,0x0444,0x0438,0x0433,0x0443,0x0440,0x0430,0x0446,0x0438,0x0438,0x0020,0x0441,0x0431,0x043E,0x0440,0x043A,0x0438)
    } else { "Assembly Configurations" }
    $fbSubtitle = if ($isRu) {
        New-UnicodeString @(0x0412,0x044B,0x0431,0x0435,0x0440,0x0438,0x0442,0x0435,0x0020,0x043A,0x043E,0x043D,0x0444,0x0438,0x0433,0x0443,0x0440,0x0430,0x0446,0x0438,0x0438,0x0020,0x0434,0x043B,0x044F,0x0020,0x0432,0x043A,0x043B,0x044E,0x0447,0x0435,0x043D,0x0438,0x044F,0x0020,0x0432,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x044E,0x003A)
    } else { "Select configurations to include in the specification:" }
    $fbActiveOnly = if ($isRu) {
        New-UnicodeString @(0x0422,0x043E,0x043B,0x044C,0x043A,0x043E,0x0020,0x0430,0x043A,0x0442,0x0438,0x0432,0x043D,0x0430,0x044F)
    } else { "Active Only" }
    $fbSelectAll = if ($isRu) {
        New-UnicodeString @(0x0412,0x044B,0x0431,0x0440,0x0430,0x0442,0x044C,0x0020,0x0432,0x0441,0x0435)
    } else { "Select All" }
    $fbUnselectAll = if ($isRu) {
        New-UnicodeString @(0x0421,0x043D,0x044F,0x0442,0x044C,0x0020,0x0432,0x0441,0x0435)
    } else { "Unselect All" }
    $fbActiveBadge = if ($isRu) {
        New-UnicodeString @(0x0410,0x043A,0x0442,0x0438,0x0432,0x043D,0x0430,0x044F)
    } else { "Active" }
    $fbSelectOne = if ($isRu) {
        New-UnicodeString @(0x0412,0x044B,0x0431,0x0435,0x0440,0x0438,0x0442,0x0435,0x0020,0x0445,0x043E,0x0442,0x044F,0x0020,0x0431,0x044B,0x0020,0x043E,0x0434,0x043D,0x0443,0x0020,0x043A,0x043E,0x043D,0x0444,0x0438,0x0433,0x0443,0x0440,0x0430,0x0446,0x0438,0x044E)
    } else { "Please select at least one configuration" }
    $fbSingle = if ($isRu) {
        New-UnicodeString @(0x0422,0x0438,0x043F,0x003A,0x0020,0x0415,0x0434,0x0438,0x043D,0x0438,0x0447,0x043D,0x0430,0x044F,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x044F,0x0020,0x0028,0x0031,0x0020,0x0438,0x0441,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x0438,0x0435,0x0029)
    } else { "Type: Single specification (1 execution)" }
    $fbGroupFmt = if ($isRu) {
        (New-UnicodeString @(0x0422,0x0438,0x043F,0x003A,0x0020,0x0413,0x0440,0x0443,0x043F,0x043F,0x043E,0x0432,0x0430,0x044F,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x044F,0x0020,0x0028,0x0438,0x0441,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x0438,0x0439,0x003A,0x0020)) + "{0})"
    } else { "Type: Group specification ({0} executions)" }
    $fbCancel = if ($isRu) {
        New-UnicodeString @(0x041E,0x0442,0x043C,0x0435,0x043D,0x0430)
    } else { "Cancel" }
    $fbApply = if ($isRu) {
        New-UnicodeString @(0x041F,0x0440,0x0438,0x043C,0x0435,0x043D,0x0438,0x0442,0x044C)
    } else { "Apply" }
    $fbLoad = if ($isRu) {
        New-UnicodeString @(0x0417,0x0430,0x0433,0x0440,0x0443,0x0437,0x0438,0x0442,0x044C)
    } else { "Load" }
    $fbDefaultCfg = if ($isRu) {
        New-UnicodeString @(0x041F,0x043E,0x0020,0x0443,0x043C,0x043E,0x043B,0x0447,0x0430,0x043D,0x0438,0x044E)
    } else { "Default" }

    $strTitle       = Get-LocStr $cs "Title"            $fbTitle
    $strHeader      = Get-LocStr $cs "Header"           $fbHeader
    $strSubtitle    = Get-LocStr $cs "Subtitle"         $fbSubtitle
    $strActiveOnly  = Get-LocStr $cs "ActiveOnly"       $fbActiveOnly
    $strSelectAll   = Get-LocStr $cs "SelectAll"        $fbSelectAll
    $strUnselectAll = Get-LocStr $cs "UnselectAll"      $fbUnselectAll
    $strActiveBadge = Get-LocStr $cs "ActiveBadge"      $fbActiveBadge
    $strSelectOne   = Get-LocStr $cs "SelectAtLeastOne" $fbSelectOne
    $strSingle      = Get-LocStr $cs "SummarySingle"    $fbSingle
    $strGroupFmt    = Get-LocStr $cs "SummaryGroupFmt"  $fbGroupFmt
    $strCancel      = Get-LocStr $cs "Cancel"           $fbCancel
    $strConfirm     = if ($IsLoadPrompt) { Get-LocStr $cs "Load" $fbLoad } else { Get-LocStr $cs "Apply" $fbApply }

    [xml]$configXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Configurations"
        Width="500" Height="460"
        MinWidth="440" MinHeight="380"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">
    <Grid Margin="20">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <StackPanel Grid.Row="0" Margin="0,0,0,12">
            <TextBlock x:Name="TxtDlgTitle" FontSize="15" FontWeight="SemiBold" Foreground="{DynamicResource BrushTextPrimary}" />
            <TextBlock x:Name="TxtDlgSubtitle" FontSize="12" Foreground="{DynamicResource BrushTextSecondary}" Margin="0,4,0,0" TextWrapping="Wrap" />
        </StackPanel>

        <StackPanel Grid.Row="1" Orientation="Horizontal" Margin="0,0,0,10">
            <Button x:Name="BtnDlgActiveOnly" Style="{DynamicResource ModalSecondaryButton}" Padding="11,5" FontSize="11.5" Margin="0,0,6,0" />
            <Button x:Name="BtnDlgSelectAll" Style="{DynamicResource ModalSecondaryButton}" Padding="11,5" FontSize="11.5" Margin="0,0,6,0" />
            <Button x:Name="BtnDlgUnselectAll" Style="{DynamicResource ModalSecondaryButton}" Padding="11,5" FontSize="11.5" />
        </StackPanel>

        <Border Grid.Row="2" Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="8" Padding="8">
            <ScrollViewer VerticalScrollBarVisibility="Auto">
                <StackPanel x:Name="ConfigItemsPanel" />
            </ScrollViewer>
        </Border>

        <Border Grid.Row="3" Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="8" Padding="12,9" Margin="0,10,0,14">
            <TextBlock x:Name="TxtDlgSummary" FontSize="12" FontWeight="Medium" Foreground="{DynamicResource BrushTextPrimary}" />
        </Border>

        <StackPanel Grid.Row="4" Orientation="Horizontal" HorizontalAlignment="Right">
            <Button x:Name="BtnDlgCancel" Style="{DynamicResource ModalSecondaryButton}" MinWidth="96" Height="32" Margin="0,0,8,0" IsCancel="True" />
            <Button x:Name="BtnDlgConfirm" Style="{DynamicResource ModalPrimaryButton}" MinWidth="112" Height="32" IsDefault="True" />
        </StackPanel>
    </Grid>
</Window>
"@

    $configNodeReader = New-Object System.Xml.XmlNodeReader $configXaml
    $configWin = [System.Windows.Markup.XamlReader]::Load($configNodeReader)
    Set-ModalWindowChrome $configWin
    $configWin.Title = $strTitle

    $txtDlgTitle    = $configWin.FindName("TxtDlgTitle")
    $txtDlgSubtitle = $configWin.FindName("TxtDlgSubtitle")
    $itemsPanel     = $configWin.FindName("ConfigItemsPanel")
    $txtSummary     = $configWin.FindName("TxtDlgSummary")
    $btnActiveOnly  = $configWin.FindName("BtnDlgActiveOnly")
    $btnSelectAll   = $configWin.FindName("BtnDlgSelectAll")
    $btnUnselectAll = $configWin.FindName("BtnDlgUnselectAll")
    $btnConfirm     = $configWin.FindName("BtnDlgConfirm")
    $btnCancel      = $configWin.FindName("BtnDlgCancel")

    $txtDlgTitle.Text       = $strHeader
    $txtDlgSubtitle.Text    = $strSubtitle
    $btnActiveOnly.Content  = $strActiveOnly
    $btnSelectAll.Content   = $strSelectAll
    $btnUnselectAll.Content = $strUnselectAll
    $btnCancel.Content      = $strCancel
    $btnConfirm.Content     = $strConfirm

    $cbList = New-Object System.Collections.ArrayList

    $updateSummary = {
        $selCount = 0
        foreach ($cb in $cbList) {
            if ($cb.IsChecked) { $selCount++ }
        }
        if ($selCount -eq 0) {
            $txtSummary.Text = $strSelectOne
            $btnConfirm.IsEnabled = $false
        } elseif ($selCount -eq 1) {
            $txtSummary.Text = $strSingle
            $btnConfirm.IsEnabled = $true
        } else {
            $txtSummary.Text = [string]::Format($strGroupFmt, $selCount)
            $btnConfirm.IsEnabled = $true
        }
    }

    # Populate configurations
    $availableConfigs = New-Object System.Collections.ArrayList
    if ($null -ne $Configurations -and $Configurations.Count -gt 0) {
        foreach ($c in $Configurations) {
            $s = ([string]$c).Trim()
            if ($s -and -not $availableConfigs.Contains($s)) { [void]$availableConfigs.Add($s) }
        }
    } elseif ($cmbConfig.Items.Count -gt 0) {
        foreach ($c in $cmbConfig.Items) {
            $s = ([string]$c).Trim()
            if ($s -and -not $availableConfigs.Contains($s)) { [void]$availableConfigs.Add($s) }
        }
    }
    if ($availableConfigs.Count -eq 0) {
        [void]$availableConfigs.Add($fbDefaultCfg)
    }

    $activeItem = if (-not [string]::IsNullOrWhiteSpace($ActiveConfiguration) -and $availableConfigs.Contains($ActiveConfiguration)) {
        $ActiveConfiguration
    } elseif ($cmbConfig.SelectedItem -and $availableConfigs.Contains([string]$cmbConfig.SelectedItem)) {
        [string]$cmbConfig.SelectedItem
    } else {
        [string]$availableConfigs[0]
    }

    $preselectedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    if ($null -ne $PreselectedConfigurations -and $PreselectedConfigurations.Count -gt 0) {
        foreach ($pc in $PreselectedConfigurations) {
            if (-not [string]::IsNullOrWhiteSpace($pc)) { [void]$preselectedSet.Add($pc) }
        }
    }
    if ($preselectedSet.Count -eq 0) {
        [void]$preselectedSet.Add($activeItem)
    }

    foreach ($cfg in $availableConfigs) {
        $cfgStr = [string]$cfg
        $isActive = [string]::Equals($cfgStr, $activeItem, [System.StringComparison]::OrdinalIgnoreCase)
        $isCheckedInit = $preselectedSet.Contains($cfgStr)

        $itemCard = New-Object System.Windows.Controls.Border
        $itemCard.CornerRadius = New-Object System.Windows.CornerRadius(6)
        $itemCard.Padding = New-Object System.Windows.Thickness(8, 6, 8, 6)
        $itemCard.Margin = New-Object System.Windows.Thickness(0, 1, 0, 2)
        $itemCard.Background = [System.Windows.Media.Brushes]::Transparent
        $itemCard.Cursor = [System.Windows.Input.Cursors]::Hand

        $rowGrid = New-Object System.Windows.Controls.Grid

        $col1 = New-Object System.Windows.Controls.ColumnDefinition
        $col1.Width = [System.Windows.GridLength]::Auto
        $col2 = New-Object System.Windows.Controls.ColumnDefinition
        $col2.Width = New-Object System.Windows.GridLength(1, [System.Windows.GridUnitType]::Star)
        $col3 = New-Object System.Windows.Controls.ColumnDefinition
        $col3.Width = [System.Windows.GridLength]::Auto

        $rowGrid.ColumnDefinitions.Add($col1) | Out-Null
        $rowGrid.ColumnDefinitions.Add($col2) | Out-Null
        $rowGrid.ColumnDefinitions.Add($col3) | Out-Null

        $chk = New-Object System.Windows.Controls.CheckBox
        $chk.SetResourceReference([System.Windows.FrameworkElement]::StyleProperty, "ModalCheckBox")
        $chk.IsChecked = $isCheckedInit
        $chk.VerticalAlignment = [System.Windows.VerticalAlignment]::Center
        $chk.Margin = New-Object System.Windows.Thickness(0, 0, 2, 0)
        [System.Windows.Controls.Grid]::SetColumn($chk, 0)
        $rowGrid.Children.Add($chk) | Out-Null
        $cbList.Add($chk) | Out-Null

        $txt = New-Object System.Windows.Controls.TextBlock
        $txt.Text = $cfgStr
        $txt.FontSize = 12.5
        $txt.FontWeight = [System.Windows.FontWeights]::Medium
        $txt.VerticalAlignment = [System.Windows.VerticalAlignment]::Center
        $txt.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, "BrushTextPrimary")
        [System.Windows.Controls.Grid]::SetColumn($txt, 1)
        $rowGrid.Children.Add($txt) | Out-Null

        if ($isActive) {
            $badgeBorder = New-Object System.Windows.Controls.Border
            $badgeBorder.SetResourceReference([System.Windows.Controls.Border]::BackgroundProperty, "BrushSectionRowBg")
            $badgeBorder.CornerRadius = New-Object System.Windows.CornerRadius(4)
            $badgeBorder.Padding = New-Object System.Windows.Thickness(7, 2, 7, 2)
            $badgeBorder.VerticalAlignment = [System.Windows.VerticalAlignment]::Center

            $badgeTxt = New-Object System.Windows.Controls.TextBlock
            $badgeTxt.Text = $strActiveBadge
            $badgeTxt.FontSize = 10.5
            $badgeTxt.FontWeight = [System.Windows.FontWeights]::SemiBold
            $badgeTxt.SetResourceReference([System.Windows.Controls.TextBlock]::ForegroundProperty, "BrushSectionRowFg")
            $badgeBorder.Child = $badgeTxt

            [System.Windows.Controls.Grid]::SetColumn($badgeBorder, 2)
            $rowGrid.Children.Add($badgeBorder) | Out-Null
        }

        $chk.Add_Checked({ & $updateSummary })
        $chk.Add_Unchecked({ & $updateSummary })
        $itemCard.Add_MouseEnter({
            param($s, $e)
            $s.SetResourceReference([System.Windows.Controls.Border]::BackgroundProperty, "BrushButtonHover")
        })
        $itemCard.Add_MouseLeave({
            param($s, $e)
            $s.Background = [System.Windows.Media.Brushes]::Transparent
        })
        $itemCard.Tag = $chk
        $itemCard.Add_MouseLeftButtonUp({
            param($s, $e)
            if (-not ($e.OriginalSource -is [System.Windows.Controls.CheckBox]) -and $null -ne $s -and $null -ne $s.Tag) {
                $s.Tag.IsChecked = -not [bool]$s.Tag.IsChecked
            }
        })

        $itemCard.Child = $rowGrid
        $itemsPanel.Children.Add($itemCard) | Out-Null
    }

    & $updateSummary

    $btnActiveOnly.Add_Click({
        for ($i = 0; $i -lt $cbList.Count; $i++) {
            $isCurActive = [string]::Equals([string]$availableConfigs[$i], $activeItem, [System.StringComparison]::OrdinalIgnoreCase)
            $cbList[$i].IsChecked = $isCurActive
        }
        & $updateSummary
    })

    $btnSelectAll.Add_Click({
        foreach ($cb in $cbList) { $cb.IsChecked = $true }
        & $updateSummary
    })

    $btnUnselectAll.Add_Click({
        foreach ($cb in $cbList) { $cb.IsChecked = $false }
        & $updateSummary
    })

    $dlgResult = [PSCustomObject]@{ Confirmed = $false; Selected = $null }

    $btnCancel.Add_Click({
        $dlgResult.Confirmed = $false
        $configWin.Close()
    })

    $btnConfirm.Add_Click({
        $selConfigs = New-Object System.Collections.ArrayList
        for ($i = 0; $i -lt $cbList.Count; $i++) {
            if ($cbList[$i].IsChecked) {
                $selConfigs.Add([string]$availableConfigs[$i]) | Out-Null
            }
        }
        if ($selConfigs.Count -gt 0) {
            $dlgResult.Confirmed = $true
            $dlgResult.Selected = @($selConfigs.ToArray())
            $configWin.Close()
        }
    })

    $configWin.ShowDialog() | Out-Null
    if ($dlgResult.Confirmed -and $null -ne $dlgResult.Selected -and $dlgResult.Selected.Count -gt 0) {
        return @($dlgResult.Selected)
    }
    return $null
}

# 12B. Update Available Modal Window (Release Notes & Version Diff)
function Show-UpdateAvailableDialog() {
    [xml]$updateXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Update Available"
        Width="520" Height="480"
        MinWidth="460" MinHeight="400"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">

    <Grid Margin="18">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <!-- Top Header Card -->
        <Border Grid.Row="0"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14,12"
                Margin="0,0,0,12">
            <DockPanel LastChildFill="True">
                <Path DockPanel.Dock="Left"
                      Fill="#F59E0B"
                      Width="28" Height="28"
                      Margin="0,0,12,0"
                      Stretch="Uniform"
                      VerticalAlignment="Center"
                      Data="M12,2 L14.5,9.5 L22,12 L14.5,14.5 L12,22 L9.5,14.5 L2,12 L9.5,9.5 Z" />
                <StackPanel VerticalAlignment="Center">
                    <TextBlock x:Name="TxtDlgHeader"
                               FontSize="15"
                               FontWeight="Bold"
                               Foreground="{DynamicResource BrushTextPrimary}" />
                    <TextBlock x:Name="TxtDlgVersionDiff"
                               FontSize="12"
                               Foreground="{DynamicResource BrushTextSecondary}"
                               Margin="0,3,0,0" />
                </StackPanel>
            </DockPanel>
        </Border>

        <!-- Center: Scrollable Release Notes -->
        <Border Grid.Row="1"
                Background="{DynamicResource BrushSurfaceBg}"
                BorderBrush="{DynamicResource BrushBorder}"
                BorderThickness="1"
                CornerRadius="8"
                Padding="14"
                Margin="0,0,0,14">
            <DockPanel LastChildFill="True">
                <TextBlock x:Name="TxtNotesTitle"
                           DockPanel.Dock="Top"
                           FontSize="12"
                           FontWeight="SemiBold"
                           Foreground="{DynamicResource BrushTextSecondary}"
                           Margin="0,0,0,8" />
                <ScrollViewer VerticalScrollBarVisibility="Auto">
                    <TextBox x:Name="TbReleaseNotes"
                             Background="Transparent"
                             Foreground="{DynamicResource BrushTextPrimary}"
                             BorderThickness="0"
                             IsReadOnly="True"
                             TextWrapping="Wrap"
                             FontFamily="Segoe UI"
                             FontSize="12"
                             Cursor="Arrow" />
                </ScrollViewer>
            </DockPanel>
        </Border>

        <!-- Bottom Actions -->
        <DockPanel Grid.Row="2" LastChildFill="False">
            <CheckBox x:Name="ChkStartupCheck"
                      DockPanel.Dock="Left"
                      Style="{DynamicResource ModalCheckBox}"
                      Foreground="{DynamicResource BrushTextSecondary}"
                      FontSize="11.5" />
            <StackPanel DockPanel.Dock="Right" Orientation="Horizontal">
                <Button x:Name="BtnRemindLater"
                        Style="{DynamicResource ModalSecondaryButton}"
                        Margin="0,0,8,0"
                        IsCancel="True"
                        MinWidth="120" />
                <Button x:Name="BtnInstallNow"
                        Style="{DynamicResource ModalPrimaryButton}"
                        IsDefault="True"
                        MinWidth="130" />
            </StackPanel>
        </DockPanel>
    </Grid>
</Window>
"@

    $uReader = New-Object System.Xml.XmlNodeReader $updateXaml
    $updateWin = [System.Windows.Markup.XamlReader]::Load($uReader)
    Set-ModalWindowChrome $updateWin
    $script:activeUpdateWindow = $updateWin

    $upObj = if ($script:lang -and $script:lang.PSObject.Properties["Update"]) { $script:lang.Update } else { $null }
    $stObj = if ($script:lang -and $script:lang.PSObject.Properties["Settings"]) { $script:lang.Settings } else { $null }

    $updateWin.Title = Get-LocStr $upObj "DialogTitle" "Update Available"
    $updateWin.FindName("TxtDlgHeader").Text = [string]::Format((Get-LocStr $upObj "BannerText" "Update {0} is available"), $script:availableUpdateVersion)
    $updateWin.FindName("TxtDlgVersionDiff").Text = "v$($script:currentAppVersion) -> v$($script:availableUpdateVersion) (2026-11-19)"
    $updateWin.FindName("TxtNotesTitle").Text = "Release Notes & Changelog:"
    $updateWin.FindName("ChkStartupCheck").Content = Get-LocStr $stObj "AutoCheckUpdates" "Check for updates on startup"
    $updateWin.FindName("ChkStartupCheck").IsChecked = $script:autoCheckUpdates
    $updateWin.FindName("BtnRemindLater").Content = Get-LocStr $upObj "RemindLater" "Remind Later"
    $updateWin.FindName("BtnInstallNow").Content = Get-LocStr $upObj "InstallNow" "Update Now"

    # Load release notes from CHANGELOG.md if present, or provide clean summary
    $baseDir = if ($scriptDir) { $scriptDir } elseif ($script:scriptDir) { $script:scriptDir } else { "." }
    $changelogPath = Join-Path $baseDir "sw-spec\CHANGELOG.md"
    if (-not (Test-Path $changelogPath)) {
        $changelogPath = Join-Path $baseDir "CHANGELOG.md"
    }
    $notesText = ""
    if (Test-Path $changelogPath) {
        try {
            $clRaw = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8)
            $m = [regex]::Match($clRaw, '(?s)(## \[0\.2\.0-alpha\].*?)(?=\n## \[|\Z)')
            if ($m.Success) {
                $notesText = $m.Groups[1].Value.Trim()
            }
        } catch {}
    }
    if ([string]::IsNullOrWhiteSpace($notesText)) {
        $notesText = "SW-Specification v0.2.0-alpha (2026-11-19)`r`n`r`n- SolidWorks 2020-2026+ Template Property Reader (Config -> Global priority)`r`n- Smart Merge with unified Row Lock ([lock])`r`n- Green / Red Document Tree placement indicators`r`n- Default Stamp Profile switcher in Settings`r`n- Standalone Updater & Inno Setup installer"
    }
    $updateWin.FindName("TbReleaseNotes").Text = $notesText

    $updateWin.FindName("ChkStartupCheck").Add_Click({
        $script:autoCheckUpdates = [bool]$updateWin.FindName("ChkStartupCheck").IsChecked
        Save-UserSettings
    })

    $updateWin.FindName("BtnInstallNow").Add_Click({
        $script:updateAvailable = $false
        Update-BannerVisibility
        $txtCadStatus.Text = Get-LocStr $upObj "Checking" "Checking for updates..."
        $updateWin.Close()
    })

    $updateWin.FindName("BtnRemindLater").Add_Click({
        $updateWin.Close()
    })

    $updateWin.Add_Closed({
        $script:activeUpdateWindow = $null
    })

    $updateWin.ShowDialog() | Out-Null
}

function Show-InDevelopmentDialog() {
    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
    $title = "SW-Specification"
    $fbMsg = if ($script:currentLangCode -eq "ru-RU") {
        New-UnicodeString @(0x0424,0x0443,0x043D,0x043A,0x0446,0x0438,0x043E,0x043D,0x0430,0x043B,0x0020,0x043D,0x0430,0x0445,0x043E,0x0434,0x0438,0x0442,0x0441,0x044F,0x0020,0x0432,0x0020,0x0440,0x0430,0x0437,0x0440,0x0430,0x0431,0x043E,0x0442,0x043A,0x0435,0x002E)
    } else {
        "Feature is currently under development."
    }
    $msg = Get-LocStr $dl "InDevelopment" $fbMsg
    Show-ThemedMessageDialog -Message $msg -Title $title -Buttons "OK" -Kind "Info" | Out-Null
}

function Check-ForUpdatesAsync([bool]$silent = $false) {
    $upObj = if ($script:lang -and $script:lang.PSObject.Properties["Update"]) { $script:lang.Update } else { $null }
    if (-not $silent) {
        $txtCadStatus.Text = Get-LocStr $upObj "Checking" "Checking for updates..."
    }

    [System.Threading.Tasks.Task]::Run([Action]{
        $status = "OK"
        $latestVer = ""
        $errText = ""

        try {
            $handler = New-Object System.Net.Http.HttpClientHandler
            $client = New-Object System.Net.Http.HttpClient($handler)
            $client.Timeout = [TimeSpan]::FromSeconds(3)
            $client.DefaultRequestHeaders.UserAgent.ParseAdd("SW-Specification-Updater/1.0")

            $owner = if ($script:settings -and $script:settings.RepositoryOwner) { [string]$script:settings.RepositoryOwner } else { "" }
            $repo  = if ($script:settings -and $script:settings.RepositoryName)  { [string]$script:settings.RepositoryName }  else { "" }
            if (-not $owner -or -not $repo) {
                return
            }
            $url = "https://api.github.com/repos/$owner/$repo/releases/latest"
            $resp = $client.GetAsync($url).GetAwaiter().GetResult()
            if ($resp.IsSuccessStatusCode) {
                $json = $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                $m = [regex]::Match($json, '"tag_name"\s*:\s*"([^"]+)"')
                if ($m.Success) {
                    $latestVer = $m.Groups[1].Value.Trim().TrimStart('v','V')
                }
            } else {
                $status = "NET_ERROR"
                $errText = "HTTP " + [int]$resp.StatusCode
            }
        } catch {
            $status = "NET_ERROR"
            $errText = $_.Exception.Message
        }

        $window.Dispatcher.Invoke([Action]{
            if ($status -eq "NET_ERROR") {
                if (-not $silent) {
                    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
                    $txtCadStatus.Text = "Connection error while checking updates"
                    $title = "SW-Specification"
                    $fbMsg = if ($script:currentLangCode -eq "ru-RU") {
                        New-UnicodeString @(0x041E,0x0448,0x0438,0x0431,0x043A,0x0430,0x0020,0x0441,0x0432,0x044F,0x0437,0x0438,0x0020,0x043F,0x0440,0x0438,0x0020,0x043F,0x0440,0x043E,0x0432,0x0435,0x0440,0x043A,0x0435,0x0020,0x043E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x0438,0x0439,0x002E,0x0020,0x041F,0x0440,0x043E,0x0432,0x0435,0x0440,0x044C,0x0442,0x0435,0x0020,0x043F,0x043E,0x0434,0x043A,0x043B,0x044E,0x0447,0x0435,0x043D,0x0438,0x0435,0x0020,0x043A,0x0020,0x0441,0x0435,0x0442,0x0438,0x0020,0x0438,0x0020,0x043D,0x0430,0x0441,0x0442,0x0440,0x043E,0x0439,0x043A,0x0438,0x0020,0x0431,0x0440,0x0430,0x043D,0x0434,0x043C,0x0430,0x0443,0x044D,0x0440,0x0430,0x002E)
                    } else {
                        "Network connection error while checking for updates. Please check your internet connection and firewall settings."
                    }
                    $msg = Get-LocStr $dl "UpdateNetError" $fbMsg
                    Show-ThemedMessageDialog -Message $msg -Title $title -Buttons "OK" -Kind "Warning" | Out-Null
                }
                return
            }

            $cur = $script:currentAppVersion
            $isNewer = $false
            if ($latestVer -and $latestVer -ne $cur) {
                try {
                    $v1 = [System.Version]::Parse(($cur -replace '-.*$',''))
                    $v2 = [System.Version]::Parse(($latestVer -replace '-.*$',''))
                    if ($v2 -gt $v1) { $isNewer = $true }
                } catch {}
            }

            if ($isNewer) {
                $script:availableUpdateVersion = $latestVer
                $script:updateAvailable = $true
                Update-BannerVisibility
                Show-UpdateAvailableDialog
            } else {
                $script:updateAvailable = $false
                Update-BannerVisibility
                $txtCadStatus.Text = Get-LocStr $upObj "UpToDate" "You are on the latest version"
                if (-not $silent) {
                    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
                    $title = "SW-Specification"
                    $fbFmt = if ($script:currentLangCode -eq "ru-RU") {
                        (New-UnicodeString @(0x0423,0x0020,0x0432,0x0430,0x0441,0x0020,0x0443,0x0441,0x0442,0x0430,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x0430,0x0020,0x0430,0x043A,0x0442,0x0443,0x0430,0x043B,0x044C,0x043D,0x0430,0x044F,0x0020,0x0432,0x0435,0x0440,0x0441,0x0438,0x044F,0x0020,0x0028,0x0076)) + "{0})"
                    } else {
                        "You are on the latest version (v{0})."
                    }
                    $msg = [string]::Format((Get-LocStr $dl "UpToDateFmt" $fbFmt), $script:currentAppVersion)
                    Show-ThemedMessageDialog -Message $msg -Title $title -Buttons "OK" -Kind "Info" | Out-Null
                }
            }
        })
    }) | Out-Null
}


# 12C. Stamp Editor Modal Window (GOST 2.104 + White-Label Profiles)
function Show-StampEditorDialog() {
    if ($null -eq $script:docMeta) { Init-DocMetaFromLang $script:lang }
    [xml]$stampXaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Title Block (Stamp)"
        Width="620"
        Height="610"
        MinWidth="560"
        MinHeight="520"
        ResizeMode="CanResizeWithGrip"
        WindowStartupLocation="CenterOwner"
        ShowInTaskbar="False"
        Background="{DynamicResource BrushWindowBg}"
        Foreground="{DynamicResource BrushTextPrimary}">
    <Window.Resources>
        <Style x:Key="StampLabel" TargetType="TextBlock">
            <Setter Property="Foreground" Value="{DynamicResource BrushTextSecondary}" />
            <Setter Property="FontSize" Value="12" />
            <Setter Property="VerticalAlignment" Value="Center" />
            <Setter Property="Margin" Value="0,0,8,0" />
        </Style>
        <Style x:Key="StampInput" TargetType="TextBox">
            <Setter Property="Background" Value="{DynamicResource BrushComboBg}" />
            <Setter Property="Foreground" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="CaretBrush" Value="{DynamicResource BrushTextPrimary}" />
            <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
            <Setter Property="BorderThickness" Value="1" />
            <Setter Property="Padding" Value="7,4" />
            <Setter Property="FontSize" Value="12.5" />
            <Setter Property="Margin" Value="0,3" />
        </Style>
    </Window.Resources>
    <Grid Margin="16">
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
            <RowDefinition Height="Auto" />
        </Grid.RowDefinitions>

        <Border Grid.Row="0" Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="6" Padding="12" Margin="0,0,0,10">
            <StackPanel>
                <TextBlock x:Name="TxtProfileHeader" FontWeight="Bold" FontSize="11.5" Foreground="{DynamicResource BrushTextSecondary}" Margin="0,0,0,6" />
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="165" />
                        <ColumnDefinition Width="Auto" />
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <ComboBox x:Name="CmbProfiles" Grid.Column="0" Margin="0,0,8,0" Height="28" />
                    <Button x:Name="BtnApplyProfile" Grid.Column="1" Style="{DynamicResource ModalSecondaryButton}" Padding="12,5" Margin="0,0,10,0" />
                    <TextBox x:Name="TbNewProfileName" Grid.Column="2" Style="{DynamicResource StampInput}" Margin="0,0,8,0" />
                    <Button x:Name="BtnSaveProfile" Grid.Column="3" Style="{DynamicResource ModalSecondaryButton}" Padding="12,5" />
                </Grid>
                <TextBlock x:Name="TxtProfileStatus" Foreground="{DynamicResource BrushAccent}" FontSize="11" Margin="0,5,0,0" Visibility="Collapsed" />
            </StackPanel>
        </Border>

        <ScrollViewer Grid.Row="1" VerticalScrollBarVisibility="Auto">
            <StackPanel>
                <Border Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="6" Padding="12" Margin="0,0,0,10">
                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="130" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>
                        <TextBlock x:Name="LblDesig" Grid.Row="0" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbDesig" Grid.Row="0" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblName" Grid.Row="1" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbName" Grid.Row="1" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblCompany" Grid.Row="2" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbCompany" Grid.Row="2" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblDept" Grid.Row="3" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbDept" Grid.Row="3" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblLetters" Grid.Row="4" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <StackPanel Grid.Row="4" Grid.Column="1" Orientation="Horizontal">
                            <TextBox x:Name="TbLit1" Width="48" Style="{DynamicResource StampInput}" Margin="0,3,8,3" />
                            <TextBox x:Name="TbLit2" Width="48" Style="{DynamicResource StampInput}" Margin="0,3,8,3" />
                            <TextBox x:Name="TbLit3" Width="48" Style="{DynamicResource StampInput}" Margin="0,3,0,3" />
                        </StackPanel>
                    </Grid>
                </Border>

                <Border Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="6" Padding="12" Margin="0,0,0,10">
                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="130" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>
                        <TextBlock x:Name="LblDev" Grid.Row="0" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbDev" Grid.Row="0" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblChk" Grid.Row="1" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbChk" Grid.Row="1" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblTech" Grid.Row="2" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbTech" Grid.Row="2" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblNorm" Grid.Row="3" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbNorm" Grid.Row="3" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblAppr" Grid.Row="4" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbAppr" Grid.Row="4" Grid.Column="1" Style="{DynamicResource StampInput}" />
                    </Grid>
                </Border>

                <Border Background="{DynamicResource BrushSurfaceBg}" BorderBrush="{DynamicResource BrushBorder}" BorderThickness="1" CornerRadius="6" Padding="12">
                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="130" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>
                        <TextBlock x:Name="LblPrimApp" Grid.Row="0" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbPrimApp" Grid.Row="0" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblRefNum" Grid.Row="1" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbRefNum" Grid.Row="1" Grid.Column="1" Style="{DynamicResource StampInput}" />
                        <TextBlock x:Name="LblInvOrig" Grid.Row="2" Grid.Column="0" Style="{DynamicResource StampLabel}" />
                        <TextBox x:Name="TbInvOrig" Grid.Row="2" Grid.Column="1" Style="{DynamicResource StampInput}" />
                    </Grid>
                </Border>
            </StackPanel>
        </ScrollViewer>

        <DockPanel Grid.Row="2" Margin="0,12,0,0" LastChildFill="False">
            <Button x:Name="BtnClearStamp" DockPanel.Dock="Left" Style="{DynamicResource ModalSecondaryButton}" Padding="12,5" />
            <StackPanel DockPanel.Dock="Right" Orientation="Horizontal">
                <Button x:Name="BtnStampCancel" Style="{DynamicResource ModalSecondaryButton}" MinWidth="96" Height="32" Margin="0,0,8,0" IsCancel="True" />
                <Button x:Name="BtnStampApply" Style="{DynamicResource ModalPrimaryButton}" MinWidth="112" Height="32" IsDefault="True" />
            </StackPanel>
        </DockPanel>
    </Grid>
</Window>
"@

    $stReader = New-Object System.Xml.XmlNodeReader $stampXaml
    $stampWin = [System.Windows.Markup.XamlReader]::Load($stReader)
    Set-ModalWindowChrome $stampWin
    $script:activeStampWindow = $stampWin

    $se = if ($script:lang.PSObject.Properties["StampEditor"]) { $script:lang.StampEditor } else { $null }
    $stampWin.Title = Get-LocStr $se "Title" "Title Block (Stamp)"
    $stampWin.FindName("TxtProfileHeader").Text = Get-LocStr $se "ProfileSection" "Title Block Profile"
    $stampWin.FindName("BtnApplyProfile").Content = Get-LocStr $se "ApplyProfile" "Apply"
    $stampWin.FindName("BtnSaveProfile").Content  = Get-LocStr $se "SaveProfile"  "Save Profile"
    $stampWin.FindName("LblDesig").Text   = Get-LocStr $se "Designation" "Designation:"
    $stampWin.FindName("LblName").Text    = Get-LocStr $se "Name"        "Document Name:"
    $stampWin.FindName("LblCompany").Text = Get-LocStr $se "Company"     "Organization:"
    $stampWin.FindName("LblDept").Text    = Get-LocStr $se "Department"  "Department:"
    $stampWin.FindName("LblLetters").Text = Get-LocStr $se "Letters"     "Letters:"
    $stampWin.FindName("LblDev").Text     = Get-LocStr $se "Developer"   "Developed by:"
    $stampWin.FindName("LblChk").Text     = Get-LocStr $se "Checker"     "Checked by:"
    $stampWin.FindName("LblTech").Text    = Get-LocStr $se "TechChecker" "Tech. control:"
    $stampWin.FindName("LblNorm").Text    = Get-LocStr $se "NormChecker" "Norm. control:"
    $stampWin.FindName("LblAppr").Text    = Get-LocStr $se "Approver"    "Approved by:"
    $stampWin.FindName("LblPrimApp").Text = Get-LocStr $se "PrimaryApp"  "First appl.:"
    $stampWin.FindName("LblRefNum").Text  = Get-LocStr $se "RefNum"      "Ref. No.:"
    $stampWin.FindName("LblInvOrig").Text = Get-LocStr $se "InvOrig"     "Orig. Inv. No.:"
    $stampWin.FindName("BtnClearStamp").Content  = Get-LocStr $se "ClearNames" "Clear Names"
    $stampWin.FindName("BtnStampCancel").Content = Get-LocStr $se "Cancel"     "Cancel"
    $stampWin.FindName("BtnStampApply").Content  = Get-LocStr $se "Apply"      "Apply"

    $cmbProf   = $stampWin.FindName("CmbProfiles")
    $tbNewProf = $stampWin.FindName("TbNewProfileName")
    $txtProfSt = $stampWin.FindName("TxtProfileStatus")
    $tbDesig   = $stampWin.FindName("TbDesig")
    $tbName    = $stampWin.FindName("TbName")
    $tbComp    = $stampWin.FindName("TbCompany")
    $tbDept    = $stampWin.FindName("TbDept")
    $tbLit1    = $stampWin.FindName("TbLit1")
    $tbLit2    = $stampWin.FindName("TbLit2")
    $tbLit3    = $stampWin.FindName("TbLit3")
    $tbDev     = $stampWin.FindName("TbDev")
    $tbChk     = $stampWin.FindName("TbChk")
    $tbTech    = $stampWin.FindName("TbTech")
    $tbNorm    = $stampWin.FindName("TbNorm")
    $tbAppr    = $stampWin.FindName("TbAppr")
    $tbPrim    = $stampWin.FindName("TbPrimApp")
    $tbRef     = $stampWin.FindName("TbRefNum")
    $tbInv     = $stampWin.FindName("TbInvOrig")

    $tbDesig.Text = [string]$script:docMeta.designation
    $tbName.Text  = [string]$script:docMeta.name
    $tbComp.Text  = [string]$script:docMeta.company
    $tbDept.Text  = [string]$script:docMeta.department
    $tbLit1.Text  = [string]$script:docMeta.letter1
    $tbLit2.Text  = [string]$script:docMeta.letter2
    $tbLit3.Text  = [string]$script:docMeta.letter3
    $tbDev.Text   = [string]$script:docMeta.developer
    $tbChk.Text   = [string]$script:docMeta.checker
    $tbTech.Text  = [string]$script:docMeta.tech_checker
    $tbNorm.Text  = [string]$script:docMeta.norm_checker
    $tbAppr.Text  = [string]$script:docMeta.approver
    $tbPrim.Text  = [string]$script:docMeta.primary_application
    $tbRef.Text   = [string]$script:docMeta.reference_number
    $tbInv.Text   = [string]$script:docMeta.inv_num_orig

    $refreshProfiles = {
        $cmbProf.Items.Clear()
        if (Test-Path $script:profilesDir) {
            Get-ChildItem -Path $script:profilesDir -Filter "*.json" | Sort-Object Name | ForEach-Object {
                $cmbProf.Items.Add([System.IO.Path]::GetFileNameWithoutExtension($_.Name)) | Out-Null
            }
        }
        if ($cmbProf.Items.Count -eq 0) { $cmbProf.Items.Add("default") | Out-Null }
        $cmbProf.SelectedIndex = 0
    }
    & $refreshProfiles

    $stampWin.FindName("BtnApplyProfile").Add_Click({
        $pname = [string]$cmbProf.SelectedItem
        if (-not $pname) { return }
        $ppath = Join-Path $script:profilesDir "$pname.json"
        if (Test-Path $ppath) {
            try {
                $pobj = ConvertFrom-Json ([System.IO.File]::ReadAllText($ppath, [System.Text.Encoding]::UTF8))
                if ($pobj -and $pobj.Stamp) {
                    $s = $pobj.Stamp
                    if ($s.DevelopedBy)   { $tbDev.Text  = [string]$s.DevelopedBy }
                    if ($s.CheckedBy)     { $tbChk.Text  = [string]$s.CheckedBy }
                    if ($s.TechControlBy) { $tbTech.Text = [string]$s.TechControlBy }
                    if ($s.NormControlBy) { $tbNorm.Text = [string]$s.NormControlBy }
                    if ($s.ApprovedBy)    { $tbAppr.Text = [string]$s.ApprovedBy }
                    if ($s.Organization)  { $tbComp.Text = [string]$s.Organization }
                    if ($s.Department)    { $tbDept.Text = [string]$s.Department }
                    if ($s.Letter1)       { $tbLit1.Text = [string]$s.Letter1 }
                    if ($s.Letter2)       { $tbLit2.Text = [string]$s.Letter2 }
                    if ($s.Letter3)       { $tbLit3.Text = [string]$s.Letter3 }
                    $txtProfSt.Text = "Applied profile: $pname"
                    $txtProfSt.Visibility = [System.Windows.Visibility]::Visible
                }
            } catch {}
        }
    })

    $stampWin.FindName("BtnSaveProfile").Add_Click({
        $rawName = ([string]$tbNewProf.Text).Trim()
        if (-not $rawName -or $rawName.ToLowerInvariant() -eq "default") {
            $txtProfSt.Text = "Enter custom profile name (default is White-Label protected)."
            $txtProfSt.Visibility = [System.Windows.Visibility]::Visible
            return
        }
        $safe = [System.Text.RegularExpressions.Regex]::Replace($rawName, '[^a-zA-Z0-9_\-\.]', '_')
        if (-not (Test-Path $script:profilesDir)) { New-Item -ItemType Directory -Path $script:profilesDir -Force | Out-Null }
        $ppath = Join-Path $script:profilesDir "$safe.json"
        $pObj = [ordered]@{
            ProfileName = $safe
            Description = "User title block profile ($safe)"
            Stamp = [ordered]@{
                DevelopedBy   = $tbDev.Text
                CheckedBy     = $tbChk.Text
                TechControlBy = $tbTech.Text
                NormControlBy = $tbNorm.Text
                ApprovedBy    = $tbAppr.Text
                Organization  = $tbComp.Text
                Department    = $tbDept.Text
                Letter1       = $tbLit1.Text
                Letter2       = $tbLit2.Text
                Letter3       = $tbLit3.Text
            }
        }
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($ppath, ($pObj | ConvertTo-Json -Depth 4), $utf8NoBom)
        & $refreshProfiles
        $cmbProf.SelectedItem = $safe
        $tbNewProf.Text = ""
        $txtProfSt.Text = "Saved profile: $safe.json"
        $txtProfSt.Visibility = [System.Windows.Visibility]::Visible
    })

    $stampWin.FindName("BtnClearStamp").Add_Click({
        $tbDev.Text = ""; $tbChk.Text = ""; $tbTech.Text = ""; $tbNorm.Text = ""; $tbAppr.Text = ""; $tbComp.Text = ""; $tbDept.Text = ""
    })

    $stampWin.FindName("BtnStampApply").Add_Click({
        Push-UndoSnapshot
        $script:docMeta.designation         = $tbDesig.Text
        $script:docMeta.name                = $tbName.Text
        $script:docMeta.company             = $tbComp.Text
        $script:docMeta.department          = $tbDept.Text
        $script:docMeta.letter1             = $tbLit1.Text
        $script:docMeta.letter2             = $tbLit2.Text
        $script:docMeta.letter3             = $tbLit3.Text
        $script:docMeta.developer           = $tbDev.Text
        $script:docMeta.checker             = $tbChk.Text
        $script:docMeta.tech_checker        = $tbTech.Text
        $script:docMeta.norm_checker        = $tbNorm.Text
        $script:docMeta.approver            = $tbAppr.Text
        $script:docMeta.primary_application = $tbPrim.Text
        $script:docMeta.reference_number    = $tbRef.Text
        $script:docMeta.inv_num_orig        = $tbInv.Text
        $script:isDirty = $true
        Update-DocumentCard
        Update-WindowTitle
        if ($mainTabs.SelectedItem -eq $tabSheet) { Update-SheetView $true }
        $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
        $txtCadStatus.Text = Get-LocStr $st "StampUpdated" "Title block updated"
        $stampWin.Close()
    })

    $stampWin.Add_Closed({ $script:activeStampWindow = $null })
    $stampWin.ShowDialog() | Out-Null
}

# 13. Full Interactive Table Editing Functions, Context Menu & Event Handlers
function Invoke-InsertRowAtSelection($newRow) {
    Commit-GridEdits
    Push-UndoSnapshot
    $selIdx = $gridSpec.SelectedIndex
    if ($selIdx -ge 0 -and $selIdx -lt $script:allRows.Count) {
        $script:allRows.Insert($selIdx + 1, $newRow)
    } else {
        $script:allRows.Add($newRow) | Out-Null
    }
    Sync-GridMetadata $true
    $gridSpec.SelectedItem = $newRow
    $gridSpec.ScrollIntoView($newRow)
}

function Invoke-AddRow() {
    $newRow = New-SpecRow "" "" "" "" "" "1" "" 0 "Component"
    Invoke-InsertRowAtSelection $newRow
}

function Invoke-AddSection([string]$sectionTitle) {
    if (-not $sectionTitle) {
        $ed = if ($script:lang.PSObject.Properties["Editor"]) { $script:lang.Editor } else { $null }
        if ($ed -and $ed.Sections -and $ed.Sections.Count -ge 4) { $sectionTitle = [string]$ed.Sections[3] }
        else { $sectionTitle = "Parts" }
    }
    $newRow = New-SpecRow "" "" "" "" $sectionTitle "" "" 0 "SectionHeader" (Resolve-SectionEnumName $sectionTitle)
    Invoke-InsertRowAtSelection $newRow
}

function Invoke-AddBlank() {
    # Manually inserted blank rows are automatically locked against auto-removal during Format!
    $newRow = New-SpecRow "" "" "" "" "" "" "" 0 "Blank" "" "" "" $false "" $true
    Invoke-InsertRowAtSelection $newRow
}

function Invoke-AddReserve() {
    $newRow = New-SpecRow "" "" "" "" "" "" "" 0 "Reserve"
    Invoke-InsertRowAtSelection $newRow
    $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $txtCadStatus.Text = Get-LocStr $st "ReserveAdded" "Reserve row added"
}

function Invoke-ToggleRowLock() {
    Commit-GridEdits
    $selIdx = $gridSpec.SelectedIndex
    if ($selIdx -lt 0 -or $selIdx -ge $script:allRows.Count) { return }
    Push-UndoSnapshot
    $r = $script:allRows[$selIdx]
    $r.IsRowLocked = -not [bool]$r.IsRowLocked
    Sync-GridMetadata $true
}

function Invoke-DuplicateRow() {
    Commit-GridEdits
    $selIdx = $gridSpec.SelectedIndex
    if ($selIdx -lt 0 -or $selIdx -ge $script:allRows.Count) { return }
    $copy = Clone-SpecRow $script:allRows[$selIdx]
    $copy.Id = [Guid]::NewGuid().ToString("N").Substring(0, 8)
    Invoke-InsertRowAtSelection $copy
}

function Invoke-DeleteRow() {
    Commit-GridEdits
    $selIdx = $gridSpec.SelectedIndex
    if ($selIdx -lt 0 -or $selIdx -ge $script:allRows.Count) { return }
    Push-UndoSnapshot
    $script:allRows.RemoveAt($selIdx)
    Sync-GridMetadata $true
    if ($script:allRows.Count -gt 0) {
        $gridSpec.SelectedIndex = [math]::Min($selIdx, $script:allRows.Count - 1)
    }
}

function Invoke-MoveRow([int]$delta) {
    Commit-GridEdits
    $selIdx = $gridSpec.SelectedIndex
    $newIdx = $selIdx + $delta
    if ($selIdx -lt 0 -or $newIdx -lt 0 -or $newIdx -ge $script:allRows.Count) { return }
    Push-UndoSnapshot
    $item = $script:allRows[$selIdx]
    $script:allRows.RemoveAt($selIdx)
    $script:allRows.Insert($newIdx, $item)
    Sync-GridMetadata $true
    $gridSpec.SelectedIndex = $newIdx
    $gridSpec.ScrollIntoView($item)
}

function Get-NaturalSortKey([string]$s) {
    if (-not $s) { return "" }
    return [System.Text.RegularExpressions.Regex]::Replace($s.Trim().ToLowerInvariant(), '\d+', {
        param($m) $m.Value.PadLeft(10, '0')
    })
}

function Measure-SpecTableTextPt([string]$text) {
    if ([string]::IsNullOrEmpty($text)) { return 0.0 }
    if ($null -ne $script:vectorSheetCanvas) {
        try { return $script:vectorSheetCanvas.MeasureTableTextPt($text) } catch {}
    }
    return ([double]$text.Length * 6.3)
}

function Get-SpecWrapWidthPt([string]$columnKey) {
    if ($null -ne $script:vectorSheetCanvas) {
        try {
            if ($columnKey -eq "Designation") { return $script:vectorSheetCanvas.GetEffectiveWrapWidthPt(112.2, 308.7, 3.1, 2.5) }
            if ($columnKey -eq "Note")        { return $script:vectorSheetCanvas.GetEffectiveWrapWidthPt(513.5, 575.3, 2.5, 2.5) }
            return $script:vectorSheetCanvas.GetEffectiveWrapWidthPt(308.7, 485.5, 3.1, 2.5)
        } catch {}
    }
    if ($columnKey -eq "Designation") { return 184.08 }
    if ($columnKey -eq "Note")        { return 49.98 }
    return 164.38
}

function Split-OversizedWordByMetric([string]$word, [double]$maxWidthPt, [System.Collections.ArrayList]$output) {
    $start = 0
    $tail = ""
    while ($start -lt $word.Length) {
        $remaining = $word.Substring($start)
        if ((Measure-SpecTableTextPt $remaining) -le $maxWidthPt) {
            $tail = $remaining
            break
        }
        $lo = 1
        $hi = $remaining.Length
        $best = 1
        while ($lo -le $hi) {
            $mid = [int][math]::Floor(($lo + $hi) / 2)
            $sub = $remaining.Substring(0, $mid)
            if ((Measure-SpecTableTextPt $sub) -le $maxWidthPt) {
                $best = $mid
                $lo = $mid + 1
            } else {
                $hi = $mid - 1
            }
        }
        $fitLen = [math]::Max(1, $best)
        $splitIdx = -1
        for ($idx = $fitLen - 1; $idx -gt 0; $idx--) {
            $ch = $remaining[$idx]
            if ($ch -eq '-' -or $ch -eq '/' -or $ch -eq '\' -or $ch -eq '.') {
                $splitIdx = $idx + 1
                break
            }
        }
        $take = if ($splitIdx -gt 0) { $splitIdx } else { $fitLen }
        [void]$output.Add($remaining.Substring(0, $take))
        $start += $take
    }
    return $tail
}

function Split-TextToColumnLines([string]$text, [string]$columnKey) {
    $outLines = New-Object System.Collections.ArrayList
    $raw = if ($null -ne $text) { [string]$text } else { "" }
    if ($raw -eq "") {
        [void]$outLines.Add("")
        return @($outLines.ToArray())
    }

    $maxWidthPt = Get-SpecWrapWidthPt $columnKey
    $normalized = $raw.Replace("`r`n", "`n").Replace("`r", "`n")
    $litHash = [string][char]0xE001
    $nbsp    = [string][char]0x00A0
    $processed = $normalized.Replace("##", $litHash).Replace("#", $nbsp)
    $forcedSegments = $processed.Replace("|", "`n").Split(@("`n"), [System.StringSplitOptions]::None)

    foreach ($seg in $forcedSegments) {
        $trimmed = $seg.Trim()
        if ($trimmed -eq "") {
            if ($forcedSegments.Length -gt 1) { [void]$outLines.Add("") }
            continue
        }
        $words = $trimmed.Split(@(' '), [System.StringSplitOptions]::RemoveEmptyEntries)
        $cur = ""
        foreach ($w in $words) {
            if ($cur -eq "") {
                if ((Measure-SpecTableTextPt $w) -le $maxWidthPt) {
                    $cur = $w
                } else {
                    $cur = Split-OversizedWordByMetric $w $maxWidthPt $outLines
                }
            } else {
                $cand = "$cur $w"
                if ((Measure-SpecTableTextPt $cand) -le $maxWidthPt) {
                    $cur = $cand
                } else {
                    [void]$outLines.Add($cur)
                    if ((Measure-SpecTableTextPt $w) -le $maxWidthPt) {
                        $cur = $w
                    } else {
                        $cur = Split-OversizedWordByMetric $w $maxWidthPt $outLines
                    }
                }
            }
        }
        if ($cur -ne "") { [void]$outLines.Add($cur) }
    }

    if ($outLines.Count -eq 0) {
        [void]$outLines.Add("")
    }

    $final = New-Object System.Collections.ArrayList
    foreach ($ln in $outLines) {
        [void]$final.Add(([string]$ln).Replace($nbsp, " ").Replace($litHash, "#"))
    }
    return @($final.ToArray())
}

function Invoke-WrapRowsInList([System.Collections.IList]$sourceRows) {
    $finalRows = New-Object System.Collections.ArrayList
    $wrappedCount = 0

    foreach ($r in $sourceRows) {
        if ((Test-IsSectionRow $r) -or (Test-IsEmptyRow $r) -or ($r.Kind -eq "ConfigurationHeader")) {
            [void]$finalRows.Add($r)
            continue
        }
        $desigLines = @(Split-TextToColumnLines ([string]$r.Designation) "Designation")
        $nameLines  = @(Split-TextToColumnLines ([string]$r.Name)        "Name")
        $noteLines  = @(Split-TextToColumnLines ([string]$r.Note)        "Note")
        $lineCount  = [math]::Max($nameLines.Count, [math]::Max($desigLines.Count, $noteLines.Count))

        if ($lineCount -le 1) {
            $r.Designation = [string]$desigLines[0]
            $r.Name        = [string]$nameLines[0]
            $r.Note        = [string]$noteLines[0]
            [void]$finalRows.Add($r)
            continue
        }

        $r.Designation = [string]$desigLines[0]
        $r.Name        = [string]$nameLines[0]
        $r.Note        = [string]$noteLines[0]
        [void]$finalRows.Add($r)

        for ($li = 1; $li -lt $lineCount; $li++) {
            $cDesig = if ($li -lt $desigLines.Count) { [string]$desigLines[$li] } else { "" }
            $cName  = if ($li -lt $nameLines.Count)  { [string]$nameLines[$li] }  else { "" }
            $cNote  = if ($li -lt $noteLines.Count)  { [string]$noteLines[$li] }  else { "" }
            $cont = New-SpecRow "" "" "" $cDesig $cName "" $cNote 0 "WrappedContinuation" ([string]$r.Section)
            [void]$finalRows.Add($cont)
        }
        $wrappedCount++
    }

    return [PSCustomObject]@{
        Rows         = $finalRows
        WrappedCount = $wrappedCount
    }
}

# Unified One-Click Format Pipeline:
# 0) Unwrap continuations -> 1) Remove extra unlocked blanks (keep locked blanks & reserves)
# -> 2) Sort by Designation -> 3) Renumber -> 4) Auto-Wrap Long Names/Designations/Notes
function Invoke-FormatSpecification() {
    Commit-GridEdits
    Push-UndoSnapshot

    # Step 0: Unwrap existing WrappedContinuation rows back into parent Component rows (idempotent!)
    $unwrapped = New-Object System.Collections.ArrayList
    foreach ($r in $script:allRows) {
        if ($r.Kind -eq "WrappedContinuation" -and $unwrapped.Count -gt 0) {
            $parent = $unwrapped[$unwrapped.Count - 1]
            if (-not (Test-IsSectionRow $parent) -and -not (Test-IsEmptyRow $parent)) {
                $addDesig = ([string]$r.Designation).Trim()
                $addName  = ([string]$r.Name).Trim()
                $addNote  = ([string]$r.Note).Trim()
                if ($addDesig) { $parent.Designation = (([string]$parent.Designation).Trim() + " " + $addDesig).Trim() }
                if ($addName)  { $parent.Name        = (([string]$parent.Name).Trim() + " " + $addName).Trim() }
                if ($addNote)  { $parent.Note        = (([string]$parent.Note).Trim() + " " + $addNote).Trim() }
                continue
            }
        }
        $unwrapped.Add($r) | Out-Null
    }

    # Step 1: Clean up extra unlocked blank rows & normalize GOST section spacing
    # (1 blank after each SectionHeader, 1 blank before next SectionHeader; ALWAYS preserve IsRowLocked blanks & Reserve rows!)
    $cleaned = New-Object System.Collections.ArrayList
    for ($i = 0; $i -lt $unwrapped.Count; $i++) {
        $r = $unwrapped[$i]
        $isLocked = ($r.PSObject.Properties["IsRowLocked"] -and [bool]$r.IsRowLocked)
        if ((Test-IsEmptyRow $r) -and $r.Kind -ne "Reserve" -and -not $isLocked) {
            continue
        }

        if (Test-IsSectionRow $r) {
            if ($cleaned.Count -gt 0) {
                $prev = $cleaned[$cleaned.Count - 1]
                if (-not (Test-IsEmptyRow $prev)) {
                    $cleaned.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" ([string]$prev.Section))) | Out-Null
                }
            }
            $cleaned.Add($r) | Out-Null
            $nextIsLockedBlank = ($i + 1 -lt $unwrapped.Count) -and (Test-IsEmptyRow $unwrapped[$i + 1]) -and ($unwrapped[$i + 1].PSObject.Properties["IsRowLocked"] -and [bool]$unwrapped[$i + 1].IsRowLocked)
            if (-not $nextIsLockedBlank) {
                $cleaned.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" ([string]$r.Section))) | Out-Null
            }
            continue
        }

        $cleaned.Add($r) | Out-Null
    }

    # Step 2: Sort by Designation (natural numeric order), then Name within each section
    $sorted = New-Object System.Collections.ArrayList
    $buf = New-Object System.Collections.ArrayList

    $flushSorted = {
        if ($buf.Count -gt 0) {
            $ordered = $buf | Sort-Object `
                @{ Expression = { if ([string]::IsNullOrWhiteSpace($_.Designation)) { "zzzzzzzzzz" } else { Get-NaturalSortKey ([string]$_.Designation) } } }, `
                @{ Expression = { Get-NaturalSortKey ([string]$_.Name) } }
            foreach ($item in $ordered) { $sorted.Add($item) | Out-Null }
            $buf.Clear()
        }
    }

    foreach ($r in $cleaned) {
        if ((Test-IsSectionRow $r) -or (Test-IsEmptyRow $r)) {
            & $flushSorted
            $sorted.Add($r) | Out-Null
        } else {
            $buf.Add($r) | Out-Null
        }
    }
    & $flushSorted

    # Step 2b: Sequential Position Renumbering (skip Documentation, honor Reserve, #, |N, Locked)
    $posNum = 1
    $currentSec = "Documentation"
    foreach ($r in $sorted) {
        if (Test-IsSectionRow $r) {
            $r.Pos = ""
            $currentSec = Resolve-SectionEnumName ([string]$r.Name)
            continue
        }
        if (Test-IsEmptyRow $r) {
            $r.Pos = ""
            if ($r.Kind -eq "Reserve" -and $currentSec -ne "Documentation") { $posNum++ }
            continue
        }
        if ($currentSec -eq "Documentation") {
            $r.Pos = ""
            continue
        }
        $dir = ([string]$r.PositionDirective).Trim()
        if ($dir -eq "#") { $r.Pos = ""; continue }
        if ($dir.StartsWith("|")) {
            $jumpVal = 0
            if ([int]::TryParse($dir.Substring(1).Trim(), [ref]$jumpVal) -and $jumpVal -gt 0) { $posNum = $jumpVal }
        }
        if ($r.IsPositionLocked -and ([string]$r.Pos).Trim() -ne "") {
            $lockedVal = 0
            if ([int]::TryParse(([string]$r.Pos).Trim(), [ref]$lockedVal) -and $lockedVal -ge $posNum) { $posNum = $lockedVal + 1 }
            continue
        }
        $r.Pos = [string]$posNum
        $posNum++
    }

    # Step 3: Exact GOST metric auto-wrap across Designation, Name, and Note
    $wrapRes = Invoke-WrapRowsInList $sorted
    $finalRows = $wrapRes.Rows
    $wrappedCount = $wrapRes.WrappedCount

    $script:allRows.Clear()
    foreach ($item in $finalRows) { $script:allRows.Add($item) | Out-Null }
    Sync-GridMetadata $true
    Update-SheetView $true
    $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $txtCadStatus.Text = [string]::Format((Get-LocStr $st "FormattedFmt" "Formatted: pos. 1..{0}, wrapped: {1}"), ($posNum - 1), $wrappedCount)
}

function Build-InsertPopupMenu($targetButton) {
    $ed = if ($script:lang.PSObject.Properties["Editor"]) { $script:lang.Editor } else { $null }
    $pm = New-Object System.Windows.Controls.ContextMenu
    $pm.Resources = $window.Resources

    $addMi = {
        param([string]$hdr, [scriptblock]$act)
        $mi = New-Object System.Windows.Controls.MenuItem
        $mi.Header = $hdr
        $mi.Add_Click($act)
        $pm.Items.Add($mi) | Out-Null
    }

    & $addMi (Get-LocStr $ed "AddRow" "+ Row") { Invoke-AddRow }
    & $addMi (Get-LocStr $ed "Duplicate" "Duplicate (Ctrl+D)") { Invoke-DuplicateRow }

    $secMenu = New-Object System.Windows.Controls.MenuItem
    $secMenu.Header = Get-LocStr $ed "AddSection" "+ Section"
    $secList = if ($ed -and $ed.Sections) { $ed.Sections } else { @("Documentation","Complexes","Sub-assemblies","Parts","Standard components","Other components","Materials","Kits") }
    foreach ($secName in $secList) {
        $subMi = New-Object System.Windows.Controls.MenuItem
        $subMi.Header = [string]$secName
        $subMi.Tag = [string]$secName
        $subMi.Add_Click({ param($s,$e) Invoke-AddSection ([string]$s.Tag) })
        $secMenu.Items.Add($subMi) | Out-Null
    }
    $pm.Items.Add($secMenu) | Out-Null

    $pm.Items.Add((New-Object System.Windows.Controls.Separator)) | Out-Null
    & $addMi (Get-LocStr $ed "AddBlank" "+ Blank") { Invoke-AddBlank }
    & $addMi (Get-LocStr $ed "AddReserve" "+ Reserve") { Invoke-AddReserve }

    $pm.PlacementTarget = $targetButton
    $pm.Placement = [System.Windows.Controls.Primitives.PlacementMode]::Bottom
    $pm.HorizontalOffset = -8
    $pm.VerticalOffset = -4
    $pm.IsOpen = $true
}

function Build-SavePopupMenu($targetButton) {
    $ed = if ($script:lang.PSObject.Properties["Editor"]) { $script:lang.Editor } else { $null }
    $pm = New-Object System.Windows.Controls.ContextMenu
    $pm.Resources = $window.Resources

    $miSave = New-Object System.Windows.Controls.MenuItem
    $miSave.Header = Get-LocStr $ed "SaveMenu" "Save (Ctrl+S)"
    $miSave.Add_Click({ Invoke-SaveDocument $false | Out-Null })
    $pm.Items.Add($miSave) | Out-Null

    $miSaveAs = New-Object System.Windows.Controls.MenuItem
    $miSaveAs.Header = Get-LocStr $ed "SaveAsMenu" "Save As... (Ctrl+Shift+S)"
    $miSaveAs.Add_Click({ Invoke-SaveDocument $true | Out-Null })
    $pm.Items.Add($miSaveAs) | Out-Null

    $pm.PlacementTarget = $targetButton
    $pm.Placement = [System.Windows.Controls.Primitives.PlacementMode]::Bottom
    $pm.HorizontalOffset = -8
    $pm.VerticalOffset = -4
    $pm.IsOpen = $true
}

function Build-GridContextMenu() {
    $ed = if ($script:lang.PSObject.Properties["Editor"]) { $script:lang.Editor } else { $null }
    $cm = New-Object System.Windows.Controls.ContextMenu
    $cm.Resources = $window.Resources

    $addItem = {
        param([string]$hdr, [scriptblock]$act, [bool]$isDanger = $false)
        $mi = New-Object System.Windows.Controls.MenuItem
        $mi.Header = $hdr
        if ($isDanger) {
            $mi.SetResourceReference([System.Windows.Controls.Control]::ForegroundProperty, "BrushDanger")
        }
        $mi.Add_Click($act)
        $cm.Items.Add($mi) | Out-Null
    }

    & $addItem (Get-LocStr $ed "AddRow" "+ Row") { Invoke-AddRow }
    & $addItem (Get-LocStr $ed "Duplicate" "Duplicate") { Invoke-DuplicateRow }

    $secMenu = New-Object System.Windows.Controls.MenuItem
    $secMenu.Header = Get-LocStr $ed "AddSection" "+ Section"
    $secList = if ($ed -and $ed.Sections) { $ed.Sections } else { @("Documentation","Complexes","Sub-assemblies","Parts","Standard components","Other components","Materials","Kits") }
    foreach ($secName in $secList) {
        $subMi = New-Object System.Windows.Controls.MenuItem
        $subMi.Header = [string]$secName
        $subMi.Tag = [string]$secName
        $subMi.Add_Click({ param($s,$e) Invoke-AddSection ([string]$s.Tag) })
        $secMenu.Items.Add($subMi) | Out-Null
    }
    $cm.Items.Add($secMenu) | Out-Null

    & $addItem (Get-LocStr $ed "AddBlank" "+ Blank") { Invoke-AddBlank }
    & $addItem (Get-LocStr $ed "AddReserve" "+ Reserve") { Invoke-AddReserve }
    $cm.Items.Add((New-Object System.Windows.Controls.Separator)) | Out-Null
    & $addItem (Get-LocStr $ed "MoveUp" "Move Up") { Invoke-MoveRow -1 }
    & $addItem (Get-LocStr $ed "MoveDown" "Move Down") { Invoke-MoveRow 1 }
    $cm.Items.Add((New-Object System.Windows.Controls.Separator)) | Out-Null
    & $addItem (Get-LocStr $ed "LockRow" "Lock / unlock row") { Invoke-ToggleRowLock }
    & $addItem (Get-LocStr $ed "FormatAll" "Format (clean blanks -> sort -> renumber -> wrap)") { Invoke-FormatSpecification }
    $cm.Items.Add((New-Object System.Windows.Controls.Separator)) | Out-Null
    & $addItem (Get-LocStr $ed "Undo" "Undo (Ctrl+Z)") { Invoke-Undo }
    & $addItem (Get-LocStr $ed "Redo" "Redo (Ctrl+Y)") { Invoke-Redo }
    $cm.Items.Add((New-Object System.Windows.Controls.Separator)) | Out-Null
    & $addItem (Get-LocStr $ed "Delete" "Delete") { Invoke-DeleteRow } $true

    $gridSpec.ContextMenu = $cm
}

# Block editing on Section Header rows ("Documentation", "Assembly units", etc.) + capture Undo before cell edit
$gridSpec.Add_BeginningEdit({
    param($sender, $e)
    $rowItem = if ($e -and $e.Row) { $e.Row.Item } else { $null }
    if ($null -ne $rowItem) {
        $isSec = ($rowItem.PSObject.Properties["IsSection"] -and [bool]$rowItem.IsSection) -or
                 ($rowItem.PSObject.Properties["Kind"] -and $rowItem.Kind -eq "SectionHeader")
        if ($isSec) {
            $e.Cancel = $true
            return
        }
    }
    Push-UndoSnapshot
})

$gridSpec.Add_CellEditEnding({
    $window.Dispatcher.BeginInvoke([Action]{
        Sync-GridMetadata $true
    }, [System.Windows.Threading.DispatcherPriority]::Background) | Out-Null
})

# TreeView click-to-scroll navigation
$treeSections.Add_SelectedItemChanged({
    param($sender, $e)
    $item = $e.NewValue
    if ($item -is [System.Windows.Controls.TreeViewItem] -and ($item.Tag -is [int])) {
        $rowIdx = [int]$item.Tag
        if ($rowIdx -ge 0 -and $rowIdx -lt $script:allRows.Count) {
            $mainTabs.SelectedItem = $tabEditor
            $gridSpec.SelectedIndex = $rowIdx
            $gridSpec.ScrollIntoView($script:allRows[$rowIdx])
        }
    }
})

# Document Card click -> Stamp Editor
$cardBorder.Add_MouseLeftButtonUp({ Show-StampEditorDialog })

# Track Lock CheckBox clicks inside DataGrid so toggling a lock marks document dirty & records Undo
$gridSpec.AddHandler([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent, [System.Windows.RoutedEventHandler]{
    param($sender, $e)
    if ($e.OriginalSource -is [System.Windows.Controls.CheckBox]) {
        $script:isDirty = $true
        Update-WindowTitle
    }
})

# Single-Row Top Toolbar Clicks
$btnAddRow.Add_Click({ Build-InsertPopupMenu $btnAddRow })
$btnDeleteRow.Add_Click({ Invoke-DeleteRow })
$btnMoveUp.Add_Click({ Invoke-MoveRow -1 })
$btnMoveDown.Add_Click({ Invoke-MoveRow 1 })
$btnFormatAll.Add_Click({ Invoke-FormatSpecification })
$btnUndo.Add_Click({ Invoke-Undo })
$btnRedo.Add_Click({ Invoke-Redo })
$btnStamp.Add_Click({ Show-StampEditorDialog })

$btnNew.Add_Click({
    if (-not (Confirm-DiscardChanges)) { return }
    $script:isLoadingDoc = $true
    try {
        Init-DocMetaFromLang $script:lang
        $script:docMeta.developer = ""; $script:docMeta.checker = ""; $script:docMeta.tech_checker = ""; $script:docMeta.norm_checker = ""; $script:docMeta.approver = ""; $script:docMeta.company = ""
        Apply-StampProfileToDocMeta $script:defaultStampProfile $true | Out-Null
        $script:docCreatedAt = [DateTime]::Now.ToString("yyyy-MM-ddTHH:mm:ss")
        $script:allRows.Clear()
        $script:unclassifiedComponents.Clear()
        $blanks = Get-BlankGostRows 29
        foreach ($b in $blanks) { $script:allRows.Add($b) | Out-Null }
        $script:currentFilePath = ""
        $script:isDirty = $false
        $script:undoStack.Clear()
        $script:redoStack.Clear()
        Update-UndoRedoButtons
        Sync-GridMetadata $false
        Update-WindowTitle
        $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
        $txtCadStatus.Text = Get-LocStr $st "NewDoc" "New specification created"
    } finally {
        $script:isLoadingDoc = $false
    }
})

$btnOpen.Add_Click({
    if (-not (Confirm-DiscardChanges)) { return }
    $ofd = New-Object Microsoft.Win32.OpenFileDialog
    $ofd.Filter = "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|All Files (*.*)|*.*"
    $ofd.Title = "Open Specification (.swspec)"
    if ($ofd.ShowDialog() -eq $true) {
        try {
            Import-SwSpecFile $ofd.FileName
            $leaf = [System.IO.Path]::GetFileName($ofd.FileName)
            $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
            $txtCadStatus.Text = [string]::Format((Get-LocStr $st "OpenedFmt" "Opened: {0}"), $leaf)
            if ($mainTabs.SelectedItem -eq $tabSheet) {
                Update-SheetView $true
            }
        } catch {
            $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
            $errTitle = Get-LocStr $dl "OpenErrorTitle" "Open"
            $errMsg = [string]::Format((Get-LocStr $dl "OpenErrorFmt" "Failed to open specification file: {0}"), $_.Exception.Message)
            Show-ThemedMessageDialog -Message $errMsg -Title $errTitle -Buttons "OK" -Kind "Error" | Out-Null
        }
    }
})

# 13B. SolidWorks 2020-2026+ Live COM Assembly Reader (Config -> Global, 1st Level Only, Toolbox) + Smart Merge
function Get-SwPropertyConfigThenGlobal($modelDoc, [string]$cfgName, [string]$propName) {
    if ($null -eq $modelDoc -or [string]::IsNullOrWhiteSpace($propName)) { return "" }
    $readFromMgr = {
        param([string]$mgrCfg)
        try {
            $mgr = $modelDoc.Extension.CustomPropertyManager($mgrCfg)
            if ($null -eq $mgr) { return "" }
            $valOut = ""
            $resOut = ""
            try {
                [void]$mgr.Get4($propName, $false, [ref]$valOut, [ref]$resOut)
            } catch {
                try {
                    $wasRes = $false
                    [void]$mgr.Get5($propName, $false, [ref]$valOut, [ref]$resOut, [ref]$wasRes)
                } catch {
                    try { [void]$mgr.Get2($propName, [ref]$valOut, [ref]$resOut) } catch {}
                }
            }
            $cand = if (-not [string]::IsNullOrWhiteSpace($resOut)) { $resOut } else { $valOut }
            if (-not [string]::IsNullOrWhiteSpace($cand)) { return $cand.Trim() }
        } catch {}
        return ""
    }

    if (-not [string]::IsNullOrWhiteSpace($cfgName)) {
        $cfgVal = & $readFromMgr $cfgName
        if ($cfgVal -ne "") { return $cfgVal }
    }
    return (& $readFromMgr "")
}

function Get-SwSpecPipeName() {
    try {
        $regPath = "HKCU:\Software\SolidWorks\AddIns\{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}"
        if (Test-Path $regPath) {
            $props = Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue
            if ($props -and $props.RuntimeActive -eq 1 -and $props.RuntimePipe) {
                $pidOk = $true
                if ($props.RuntimePid) {
                    $proc = Get-Process -Id ([int]$props.RuntimePid) -ErrorAction SilentlyContinue
                    if (-not $proc -or $proc.ProcessName -notlike "*sldworks*") { $pidOk = $false }
                }
                if ($pidOk) { return [string]$props.RuntimePipe }
            }
        }
    } catch {}
    return "SWSpec_AddIn_Pipe"
}

function Invoke-AddInPipeRequest([hashtable]$payload, [int]$timeoutMs = 1500) {
    $pipeName = Get-SwSpecPipeName
    if (-not $pipeName) { return $null }
    try {
        $reqJson = ($payload | ConvertTo-Json -Compress -Depth 6)
        $respJson = [SWSpecCadHelper]::InvokeAddInPipe($pipeName, $reqJson, $timeoutMs)
        if (-not [string]::IsNullOrWhiteSpace($respJson)) {
            return ($respJson | ConvertFrom-Json)
        }
    } catch {
        Write-AppLog "WARN " "CAD" "Pipe request failed ($($payload.cmd)): $_"
    }
    return $null
}

function Get-SwAddInComObject($swApp) {
    if ($null -eq $swApp) { return $null }
    foreach ($id in @("{4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10}", "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10", "SWSpec.AddIn")) {
        try {
            $obj = $swApp.GetAddInObject($id)
            if ($null -ne $obj) { return $obj }
        } catch {}
    }
    return $null
}

function Get-SwRootHeaderCom($swApp, $doc, [string]$cfgName, [string]$asmPath, [string]$docTitle) {
    $rootDesig  = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, $script:SwPropDesignation)
    if (-not $rootDesig) { $rootDesig = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, "Designation") }
    $rootName   = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, $script:SwPropName)
    if (-not $rootName) { $rootName = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, "Name") }
    $rootFormat = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, $script:SwPropFormat)
    if (-not $rootFormat) { $rootFormat = [SWSpecCadHelper]::GetCustomProperty($doc, $cfgName, "Format") }

    if ((-not $rootFormat -or $rootFormat -eq "A3") -and $asmPath -and $null -ne $swApp) {
        try {
            $dir = [System.IO.Path]::GetDirectoryName($asmPath)
            $fn = [System.IO.Path]::GetFileNameWithoutExtension($asmPath)
            $candDrw = @(
                [System.IO.Path]::Combine($dir, "$fn.slddrw"),
                [System.IO.Path]::Combine($dir, "$fn $($script:SwRuSbSuffix).slddrw"),
                [System.IO.Path]::Combine($dir, "${fn}$($script:SwRuSbSuffix).slddrw")
            )
            foreach ($cd in $candDrw) {
                if (Test-Path $cd) {
                    $drw = $null
                    try { $drw = $swApp.GetOpenDocumentByName($cd) } catch {}
                    if ($null -ne $drw) {
                        $df = [SWSpecCadHelper]::GetCustomProperty($drw, "", $script:SwPropFormat)
                        if (-not $df) { $df = [SWSpecCadHelper]::GetCustomProperty($drw, "", "Format") }
                        if ($df) { $rootFormat = $df; break }
                    }
                }
            }
        } catch {}
    }
    if (-not $rootFormat) { $rootFormat = "A3" }
    if (-not $rootDesig) {
        $baseName = if ($asmPath) { [System.IO.Path]::GetFileNameWithoutExtension($asmPath) } elseif ($docTitle) { [System.IO.Path]::GetFileNameWithoutExtension($docTitle) } else { "" }
        if ($baseName) {
            $m = [regex]::Match($baseName, "^([^\s]+)\s+(.+)$")
            if ($m.Success) {
                $rootDesig = $m.Groups[1].Value
                if (-not $rootName) { $rootName = $m.Groups[2].Value }
            } else {
                $rootDesig = $baseName
            }
        } else {
            $rootDesig = "Assembly1"
        }
    }
    if ($rootDesig) {
        $sbPat = "(?i)[\s_\.\-]$($script:SwRuSbSuffix)$|(?i)[\s_\.\-]SB$|(?i)$($script:SwRuSbSuffix)$|(?i)SB$"
        $rootDesig = ($rootDesig -replace $sbPat, '').Trim()
    }
    if (-not $rootName) {
        $rootName = New-UnicodeString @(0x0421,0x0431,0x043E,0x0440,0x043E,0x0447,0x043D,0x044B,0x0439,0x0020,0x0443,0x0437,0x0435,0x043B)
    }
    return [PSCustomObject]@{
        Designation = $rootDesig
        Name        = $rootName
        Format      = $rootFormat
    }
}

function Get-AssemblyMetadataFast([string]$preferredPath = "") {
    if (-not $preferredPath -and $script:TargetAssemblyPath) {
        $preferredPath = $script:TargetAssemblyPath
    }

    # 1. Fast Named Pipe request (~5 ms)
    $pipeResp = Invoke-AddInPipeRequest @{ cmd = "GET_METADATA"; preferredPath = $preferredPath } 1200
    if ($null -ne $pipeResp) {
        if ($pipeResp.PSObject.Properties["Ok"] -and [bool]$pipeResp.Ok) {
            Write-AppLog "INFO " "CAD" "Metadata loaded via Named Pipe: '$($pipeResp.FilePath)', Configs=$($pipeResp.Configurations.Count)"
            return $pipeResp
        }
        $errCode = if ($pipeResp.PSObject.Properties["Error"]) { [string]$pipeResp.Error } else { "" }
        if ($errCode -eq "NO_ACTIVE_ASSEMBLY" -or $errCode -eq "NOT_AN_ASSEMBLY") {
            Write-AppLog "WARN " "CAD" "Pipe metadata reported: $errCode"
            return $pipeResp
        }
    }

    # 2. Secondary in-proc COM AddIn attempt
    try {
        $swApp = [SWSpecCadHelper]::GetSolidWorks()
        if ($null -ne $swApp) {
            $addin = Get-SwAddInComObject $swApp
            if ($null -ne $addin) {
                $mJson = ""
                try { $mJson = $addin.GetAssemblyMetadataJson() } catch {}
                if (-not [string]::IsNullOrWhiteSpace($mJson)) {
                    $mObj = $mJson | ConvertFrom-Json
                    if ($null -ne $mObj -and $mObj.Ok) {
                        Write-AppLog "INFO " "CAD" "Metadata loaded via AddIn COM: '$($mObj.FilePath)'"
                        return $mObj
                    }
                }
            }

            # 3. Direct COM metadata fallback
            $doc = [SWSpecCadHelper]::GetActiveOrOpenAssembly($swApp, $preferredPath)
            if ($null -eq $doc -and $preferredPath -and (Test-Path $preferredPath)) {
                try {
                    $docErrors = 0; $docWarnings = 0
                    $doc = $swApp.OpenDoc6($preferredPath, 2, 3, "", [ref]$docErrors, [ref]$docWarnings)
                } catch {}
            }
            if ($null -ne $doc -and [SWSpecCadHelper]::IsAssemblyDoc($doc)) {
                $metaDto = [SWSpecCadHelper]::GetAssemblyMetadata($swApp, $doc)
                if ($null -ne $metaDto) {
                    return [PSCustomObject]@{
                        Ok                  = $true
                        FilePath            = $metaDto.FilePath
                        ActiveConfiguration = $metaDto.ActiveConfiguration
                        SolidWorksVersion   = $metaDto.SolidWorksVersion
                        Configurations      = @($metaDto.Configurations)
                    }
                }
            }
        }
    } catch {
        Write-AppLog "WARN " "CAD" "Get-AssemblyMetadataFast COM fallback failed: $_"
    }
    return $null
}

function Read-LiveSolidWorksAssembly([string]$preferredPath = "", [string[]]$selectedConfigs = $null) {
    try {
        if (-not $preferredPath -and $script:TargetAssemblyPath) {
            $preferredPath = $script:TargetAssemblyPath
        }

        Write-AppLog "INFO " "CAD" "Starting Read-LiveSolidWorksAssembly (PreferredPath='$preferredPath')..."

        $swApp = [SWSpecCadHelper]::GetSolidWorks()
        if ($null -eq $swApp) {
            Write-AppLog "WARN " "CAD" "Could not connect to SolidWorks COM application (SldWorks.Application)."
            return $null
        }

        $doc = [SWSpecCadHelper]::GetActiveOrOpenAssembly($swApp, $preferredPath)
        if ($null -eq $doc -and $preferredPath -and (Test-Path $preferredPath)) {
            Write-AppLog "INFO " "CAD" "Assembly document not active; attempting OpenDoc6 for '$preferredPath'..."
            try {
                $docErrors = 0
                $docWarnings = 0
                $opened = $swApp.OpenDoc6($preferredPath, 2, 3, "", [ref]$docErrors, [ref]$docWarnings)
                if ($null -ne $opened) { $doc = $opened }
            } catch {
                Write-AppLog "WARN " "CAD" "OpenDoc6 attempt failed: $_"
            }
        }

        if ($null -eq $doc) {
            Write-AppLog "WARN " "CAD" "No active or open assembly document (.sldasm) found in SolidWorks."
            return $null
        }

        $docType  = [SWSpecCadHelper]::GetDocType($doc)
        $docTitle = [SWSpecCadHelper]::GetDocTitle($doc)
        $asmPath  = [SWSpecCadHelper]::GetDocPathName($doc)
        if (-not $asmPath -and $preferredPath) { $asmPath = $preferredPath }

        Write-AppLog "INFO " "CAD" "Examining ActiveDoc: Type=$docType, Title='$docTitle', Path='$asmPath'"

        if (-not ([SWSpecCadHelper]::IsAssemblyDoc($doc))) {
            Write-AppLog "WARN " "CAD" "ActiveDoc is not an assembly (DocType=$docType, Title='$docTitle', Path='$asmPath')"
            return $null
        }

        $metaDto = [SWSpecCadHelper]::GetAssemblyMetadata($swApp, $doc)
        $swVer = if ($metaDto) { [string]$metaDto.SolidWorksVersion } else { "" }
        $activeCfg = if ($metaDto) { [string]$metaDto.ActiveConfiguration } else { "" }
        $allCfgs = if ($metaDto -and $metaDto.Configurations) { @($metaDto.Configurations) } else { @() }
        if ($allCfgs.Count -eq 0 -and $activeCfg) { $allCfgs = @($activeCfg) }

        $targetConfigs = New-Object System.Collections.ArrayList
        if ($null -ne $selectedConfigs -and $selectedConfigs.Count -gt 0) {
            foreach ($sc in $selectedConfigs) {
                $s = ([string]$sc).Trim()
                if ($s -and -not $targetConfigs.Contains($s)) { [void]$targetConfigs.Add($s) }
            }
        }
        if ($targetConfigs.Count -eq 0) {
            if ($activeCfg) { [void]$targetConfigs.Add($activeCfg) }
            elseif ($allCfgs.Count -gt 0) { [void]$targetConfigs.Add($allCfgs[0]) }
            else { [void]$targetConfigs.Add("") }
        }

        $headersByConfig = @{}
        $compsByConfig = @{}

        $cb = [CadProgressCallback]{
            param($cur, $tot, $compName)
            $pct = if ($tot -gt 0) { [math]::Round(($cur / $tot) * 75.0, 1) } else { 0 }
            $progTxt = New-UnicodeString @(0x0427,0x0442,0x0435,0x043D,0x0438,0x0435,0x0020,0x043A,0x043E,0x043C,0x043F,0x043E,0x043D,0x0435,0x043D,0x0442,0x043E,0x0432,0x003A)
            Update-CadProgress $pct "$progTxt $cur / $tot ($compName)..."
        }

        foreach ($cfgName in $targetConfigs) {
            $headersByConfig[$cfgName] = Get-SwRootHeaderCom $swApp $doc $cfgName $asmPath $docTitle
            $rawComps = [SWSpecCadHelper]::ExtractComponentsForConfig($swApp, $doc, $cfgName, $activeCfg, $cb)
            $cList = New-Object System.Collections.ArrayList
            if ($rawComps) {
                foreach ($dto in $rawComps) {
                    if ($null -eq $dto) { continue }
                    [void]$cList.Add([PSCustomObject]@{
                        FilePath              = $dto.FilePath
                        FileNameWithoutExt    = $dto.FileNameWithoutExt
                        Configuration         = $dto.Configuration
                        Format                = $dto.Format
                        Designation           = $dto.Designation
                        Name                  = $dto.Name
                        Note                  = $dto.Note
                        SectionRaw            = $dto.SectionRaw
                        Quantity              = $dto.Quantity
                        IsEnvelope            = $dto.IsEnvelope
                        IsSuppressed          = $dto.IsSuppressed
                        IsExcludedFromBom     = $dto.IsExcludedFromBom
                        IsToolbox             = $dto.IsToolbox
                        FileNameAsProductName = $dto.FileNameAsProductName
                    })
                }
            }
            $compsByConfig[$cfgName] = @($cList.ToArray())
        }

        $primaryCfg = if ($activeCfg -and $headersByConfig.ContainsKey($activeCfg)) { $activeCfg } else { [string]$targetConfigs[0] }
        $rootHdr = $headersByConfig[$primaryCfg]
        $primaryComps = $compsByConfig[$primaryCfg]

        Write-AppLog "INFO " "CAD" "Read assembly via COM: '$asmPath', Configs=$($targetConfigs.Count), PrimaryComps=$($primaryComps.Count)"
        return [PSCustomObject]@{
            Ok                     = $true
            IsLive                 = $true
            FilePath               = $asmPath
            ActiveConfiguration    = $activeCfg
            Configurations         = $allCfgs
            SelectedConfigurations = @($targetConfigs.ToArray())
            SolidWorksVersion      = $swVer
            Designation            = $rootHdr.Designation
            Name                   = $rootHdr.Name
            Format                 = $rootHdr.Format
            Components             = $primaryComps
            HeadersByConfig        = [PSCustomObject]$headersByConfig
            ComponentsByConfig     = [PSCustomObject]$compsByConfig
        }
    } catch {
        Write-AppLog "ERROR" "CAD" "Exception in Read-LiveSolidWorksAssembly: $_"
        return $null
    }
}

function Get-AssemblySnapshotForConfigs([string]$preferredPath = "", [string[]]$selectedConfigs = $null) {
    # 1. Fast Named Pipe GET_SNAPSHOT (~15-50 ms)
    $pipeReq = @{
        cmd           = "GET_SNAPSHOT"
        preferredPath = $preferredPath
        configs       = if ($selectedConfigs) { @($selectedConfigs) } else { @() }
    }
    $pipeSnap = Invoke-AddInPipeRequest $pipeReq 2000
    if ($null -ne $pipeSnap -and $pipeSnap.PSObject.Properties["Ok"] -and [bool]$pipeSnap.Ok) {
        Write-AppLog "INFO " "CAD" "Snapshot loaded via Named Pipe in-proc ($($pipeSnap.SelectedConfigurations.Count) configs)"
        return $pipeSnap
    }

    # 2. Secondary in-proc COM AddIn attempt (non-spawning)
    try {
        $swApp = [SWSpecCadHelper]::GetSolidWorks()
        if ($null -ne $swApp) {
            $addin = Get-SwAddInComObject $swApp
            if ($null -ne $addin) {
                $json = ""
                $csv = if ($selectedConfigs) { ($selectedConfigs -join ",") } else { "" }
                try { $json = $addin.GetAssemblySnapshotForConfigsJson($csv) } catch {}
                if ([string]::IsNullOrWhiteSpace($json)) {
                    try { $json = $addin.GetAssemblySnapshotJson() } catch {}
                }
                if (-not [string]::IsNullOrWhiteSpace($json)) {
                    $snap = $json | ConvertFrom-Json
                    if ($null -ne $snap) {
                        Write-AppLog "INFO " "CAD" "Snapshot loaded via AddIn COM"
                        return $snap
                    }
                }
            }
        }
    } catch {
        Write-AppLog "WARN " "CAD" "AddIn COM snapshot failed: $_"
    }

    # 3. Fast deduplicated COM fallback
    return (Read-LiveSolidWorksAssembly $preferredPath $selectedConfigs)
}

function Test-SnapshotHasAllConfigs($snap, [string[]]$selectedConfigs) {
    if ($null -eq $snap -or $null -eq $selectedConfigs -or $selectedConfigs.Count -eq 0) { return $false }
    if ($snap.PSObject.Properties["ComponentsByConfig"] -and $null -ne $snap.ComponentsByConfig) {
        $hasAll = $true
        foreach ($cfg in $selectedConfigs) {
            if (-not ($snap.ComponentsByConfig.PSObject.Properties[$cfg])) {
                $hasAll = $false
                break
            }
        }
        if ($hasAll) { return $true }
    }
    if ($selectedConfigs.Count -eq 1 -and ([string]$selectedConfigs[0] -eq [string]$snap.ActiveConfiguration)) {
        return $true
    }
    return $false
}

function Invoke-LoadCadTransfer([string]$transferPath = "") {
    if (-not $transferPath) {
        $transferPath = Join-Path $env:LOCALAPPDATA "SWSpec\cad_transfer.json"
    }
    if (-not (Test-Path $transferPath)) {
        Write-AppLog "WARN " "CAD" "Transfer file not found: $transferPath"
        return
    }

    try {
        Update-CadProgress 20 (New-UnicodeString @(0x0417,0x0430,0x0433,0x0440,0x0443,0x0437,0x043A,0x0430,0x0020,0x0434,0x0430,0x043D,0x043D,0x044B,0x0445,0x0020,0x0043,0x0041,0x0044,0x002E,0x002E,0x002E))
        $raw = [System.IO.File]::ReadAllText($transferPath, [System.Text.Encoding]::UTF8)
        if (-not $raw) { return }
        $snap = $raw | ConvertFrom-Json
        if ($null -eq $snap) { return }

        Write-AppLog "INFO " "CAD" "Loaded CAD transfer snapshot: $($snap.FilePath)"

        $allCfgs = @()
        if ($snap.PSObject.Properties["Configurations"] -and $snap.Configurations) {
            $allCfgs = @($snap.Configurations | ForEach-Object { [string]$_ })
        }
        $activeCfg = if ($snap.PSObject.Properties["ActiveConfiguration"]) { [string]$snap.ActiveConfiguration } else { "" }
        if ($allCfgs.Count -eq 0 -and $activeCfg) { $allCfgs = @($activeCfg) }

        Hide-CadProgress
        $chosenConfigs = Show-ConfigurationSelectorDialog -Configurations $allCfgs -ActiveConfiguration $activeCfg -PreselectedConfigurations @($activeCfg) -IsLoadPrompt $true
        if ($null -eq $chosenConfigs) {
            $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }
            $txtCadStatus.Text = Get-LocStr $cs "Cancelled" "Configuration load cancelled"
            return
        }

        $targetSnap = $snap
        if (-not (Test-SnapshotHasAllConfigs $snap $chosenConfigs)) {
            Update-CadProgress 50 (New-UnicodeString @(0x0427,0x0442,0x0435,0x043D,0x0438,0x0435,0x0020,0x0432,0x044B,0x0431,0x0440,0x0430,0x043D,0x043D,0x044B,0x0445,0x0020,0x043A,0x043E,0x043D,0x0444,0x0438,0x0433,0x0443,0x0440,0x0430,0x0446,0x0438,0x0439,0x002E,0x002E,0x002E))
            $fetched = Get-AssemblySnapshotForConfigs ([string]$snap.FilePath) $chosenConfigs
            if ($null -ne $fetched) { $targetSnap = $fetched }
        }

        Update-CadProgress 80 (New-UnicodeString @(0x0420,0x0430,0x0441,0x043F,0x0440,0x0435,0x0434,0x0435,0x043B,0x0435,0x043D,0x0438,0x0435,0x0020,0x043A,0x043E,0x043C,0x043F,0x043E,0x043D,0x0435,0x043D,0x0442,0x043E,0x0432,0x002E,0x002E,0x002E))
        Apply-AssemblySnapshot $targetSnap $chosenConfigs
        Update-CadProgress 100 "OK"
    } catch {
        Write-AppLog "ERROR" "CAD" "Failed to load CAD transfer JSON: $_"
    } finally {
        Start-Sleep -Milliseconds 120
        Hide-CadProgress
    }
}

function Invoke-ReadFromSolidWorks([string]$preferredPath = "") {
    Update-CadStatus
    Commit-GridEdits

    if ($null -ne $btnReadSw) { $btnReadSw.IsEnabled = $false }
    try {
        Update-CadProgress 10 (New-UnicodeString @(0x041F,0x043E,0x0434,0x043A,0x043B,0x044E,0x0447,0x0435,0x043D,0x0438,0x0435,0x0020,0x043A,0x0020,0x0053,0x006F,0x006C,0x0069,0x0064,0x0057,0x006F,0x0072,0x006B,0x0073,0x002E,0x002E,0x002E))

        $meta = Get-AssemblyMetadataFast $preferredPath
        if ($null -eq $meta -or -not ($meta.PSObject.Properties["Ok"] -and [bool]$meta.Ok)) {
            Hide-CadProgress
            $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
            $fbMsg = if ($script:currentLangCode -eq "ru-RU") {
                New-UnicodeString @(0x0412,0x0020,0x0053,0x006F,0x006C,0x0069,0x0064,0x0057,0x006F,0x0072,0x006B,0x0073,0x0020,0x043D,0x0435,0x0020,0x043E,0x0442,0x043A,0x0440,0x044B,0x0442,0x0430,0x0020,0x0441,0x0431,0x043E,0x0440,0x043A,0x0430,0x0020,0x0028,0x002E,0x0073,0x006C,0x0064,0x0061,0x0073,0x006D,0x0029)
            } else {
                "No assembly document (.sldasm) is open in SolidWorks."
            }
            $msg = Get-LocStr $dl "NoAssemblyOpen" $fbMsg
            Show-ThemedMessageDialog -Message $msg -Title "SW-Specification" -Buttons "OK" -Kind "Warning" | Out-Null
            return
        }

        $allCfgs = @()
        if ($meta.PSObject.Properties["Configurations"] -and $meta.Configurations) {
            $allCfgs = @($meta.Configurations | ForEach-Object { [string]$_ })
        }
        $activeCfg = if ($meta.PSObject.Properties["ActiveConfiguration"]) { [string]$meta.ActiveConfiguration } else { "" }
        if ($allCfgs.Count -eq 0 -and $activeCfg) { $allCfgs = @($activeCfg) }

        Hide-CadProgress
        $chosenConfigs = Show-ConfigurationSelectorDialog -Configurations $allCfgs -ActiveConfiguration $activeCfg -PreselectedConfigurations @($activeCfg) -IsLoadPrompt $true
        if ($null -eq $chosenConfigs) {
            $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }
            $txtCadStatus.Text = Get-LocStr $cs "Cancelled" "Configuration load cancelled"
            return
        }

        Update-CadProgress 35 (New-UnicodeString @(0x0421,0x0447,0x0438,0x0442,0x044B,0x0432,0x0430,0x043D,0x0438,0x0435,0x0020,0x0441,0x0442,0x0440,0x0443,0x043A,0x0442,0x0443,0x0440,0x044B,0x0020,0x0441,0x0431,0x043E,0x0440,0x043A,0x0438,0x002E,0x002E,0x002E))
        $targetPath = if ($meta.PSObject.Properties["FilePath"] -and $meta.FilePath) { [string]$meta.FilePath } else { $preferredPath }
        $snap = Get-AssemblySnapshotForConfigs $targetPath $chosenConfigs
        if ($null -eq $snap) {
            $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
            $fbMsg = if ($script:currentLangCode -eq "ru-RU") {
                New-UnicodeString @(0x041D,0x0435,0x0020,0x0443,0x0434,0x0430,0x043B,0x043E,0x0441,0x044C,0x0020,0x043F,0x0440,0x043E,0x0447,0x0438,0x0442,0x0430,0x0442,0x044C,0x0020,0x0441,0x0431,0x043E,0x0440,0x043A,0x0443,0x0020,0x0438,0x0437,0x0020,0x0053,0x006F,0x006C,0x0069,0x0064,0x0057,0x006F,0x0072,0x006B,0x0073,0x002E)
            } else {
                "Failed to read assembly from SolidWorks."
            }
            $msg = Get-LocStr $dl "AssemblyReadFailed" $fbMsg
            Show-ThemedMessageDialog -Message $msg -Title "SW-Specification" -Buttons "OK" -Kind "Warning" | Out-Null
            return
        }

        Update-CadProgress 85 (New-UnicodeString @(0x0420,0x0430,0x0441,0x043F,0x0440,0x0435,0x0434,0x0435,0x043B,0x0435,0x043D,0x0438,0x0435,0x0020,0x043A,0x043E,0x043C,0x043F,0x043E,0x043D,0x0435,0x043D,0x0442,0x043E,0x0432,0x002E,0x002E,0x002E))
        Apply-AssemblySnapshot $snap $chosenConfigs
        Update-CadProgress 100 "OK"
    } finally {
        if ($null -ne $btnReadSw) { $btnReadSw.IsEnabled = $true }
        Start-Sleep -Milliseconds 120
        Hide-CadProgress
    }
}

function Convert-RawComponentsToGrouped($rawComps, $headerObj, $unclMap, [bool]$isRu) {
    $grouped = [ordered]@{}
    $docDrwName = if ($isRu) { $script:SwRuAssemblyDrw } else { "Assembly Drawing" }
    $cleanDesig = if ($headerObj -and $headerObj.Designation) { ([string]$headerObj.Designation).Trim() } else { "" }
    if ($cleanDesig -match '(?i)[\s_\.\-]SB$') {
        $docDrwDesig = ($cleanDesig -replace '(?i)[\s_\.\-]SB$', " $($script:SwRuSbSuffix)").Trim()
    } elseif ($cleanDesig -match "(?i)[\s_\.\-]$($script:SwRuSbSuffix)$") {
        $docDrwDesig = ($cleanDesig -replace "(?i)[\s_\.\-]$($script:SwRuSbSuffix)$", " $($script:SwRuSbSuffix)").Trim()
    } elseif ($cleanDesig -match "(?i)$($script:SwRuSbSuffix)$|(?i)SB$") {
        $docDrwDesig = ($cleanDesig -replace "(?i)$($script:SwRuSbSuffix)$|(?i)SB$", " $($script:SwRuSbSuffix)").Trim()
    } elseif ($cleanDesig) {
        $docDrwDesig = "$cleanDesig $($script:SwRuSbSuffix)"
    } else {
        $docDrwDesig = $script:SwRuSbSuffix
    }

    $docDrwKey = "Documentation|$docDrwDesig|$docDrwName"
    $grouped[$docDrwKey] = [PSCustomObject]@{
        CadKey      = "cad:$docDrwKey"
        Section     = "Documentation"
        Format      = if ($headerObj -and $headerObj.Format) { [string]$headerObj.Format } else { "A3" }
        Zone        = ""
        Designation = $docDrwDesig
        Name        = $docDrwName
        Qty         = ""
        Note        = ""
        NumQty      = 0
    }

    if ($null -eq $rawComps) { return $grouped }
    foreach ($c in $rawComps) {
        if ($null -eq $c) { continue }
        if ($c.IsEnvelope -or $c.IsSuppressed -or $c.IsExcludedFromBom) { continue }

        $secEnum = Try-ResolveSectionEnumName ([string]$c.SectionRaw)
        $resolvedName = ([string]$c.Name).Trim()

        if ($null -eq $secEnum) {
            if ($c.IsToolbox -or $c.FileNameAsProductName) {
                $secEnum = "StandardProducts"
                if ($c.FileNameAsProductName -or -not $resolvedName) {
                    $resolvedName = [string]$c.FileNameWithoutExt
                }
            } else {
                $lowFp = ([string]$c.FilePath).ToLowerInvariant()
                if ($lowFp.EndsWith(".sldasm")) {
                    $secEnum = "AssemblyUnits"
                    if (-not $resolvedName) { $resolvedName = [string]$c.FileNameWithoutExt }
                } elseif ($lowFp.EndsWith(".sldprt")) {
                    $secEnum = "Parts"
                    if (-not $resolvedName) { $resolvedName = [string]$c.FileNameWithoutExt }
                } else {
                    $disp = if ($resolvedName) { $resolvedName } elseif ($c.Designation) { [string]$c.Designation } else { [string]$c.FileNameWithoutExt }
                    $uKey = "$disp|$($c.Configuration)"
                    if ($unclMap.Contains($uKey)) {
                        $unclMap[$uKey].Qty += [int]$c.Quantity
                    } else {
                        $reason = if ($isRu) {
                            (New-UnicodeString @(0x041D,0x0435,0x0020,0x0437,0x0430,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x043E,0x0020,0x0441,0x0432,0x043E,0x0439,0x0441,0x0442,0x0432,0x043E,0x0020)) + "'" + $script:SwPropSection + "'"
                        } else {
                            "Missing '$($script:SwPropSection)' property"
                        }
                        $unclMap[$uKey] = [PSCustomObject]@{
                            FilePath      = [string]$c.FilePath
                            DisplayName   = $disp
                            Configuration = [string]$c.Configuration
                            Qty           = [int]$c.Quantity
                            Reason        = $reason
                        }
                    }
                    continue
                }
            }
        } elseif ($c.FileNameAsProductName -and [string]::IsNullOrWhiteSpace($resolvedName)) {
            $resolvedName = [string]$c.FileNameWithoutExt
        }

        $cDesig = ([string]$c.Designation).Trim()
        $cFmt   = ([string]$c.Format).Trim()
        $cNote  = ([string]$c.Note).Trim()
        $gKey   = "$secEnum|$cDesig|$resolvedName|$cFmt|$cNote"
        $qtyAdd = [math]::Max(1, [int]$c.Quantity)
        $srcFp  = ([string]$c.FilePath).Trim()
        $srcCfg = ([string]$c.Configuration).Trim()

        if ($grouped.Contains($gKey)) {
            $newNum = [int]$grouped[$gKey].NumQty + $qtyAdd
            $grouped[$gKey].NumQty = $newNum
            $grouped[$gKey].Qty = [string]$newNum
            if ($srcFp) {
                $existsSrc = $false
                foreach ($sc in $grouped[$gKey].SourceComponents) {
                    if ([string]::Equals([string]$sc.FilePath, $srcFp, [System.StringComparison]::OrdinalIgnoreCase) -and
                        [string]::Equals([string]$sc.Configuration, $srcCfg, [System.StringComparison]::OrdinalIgnoreCase)) {
                        $existsSrc = $true
                        break
                    }
                }
                if (-not $existsSrc) {
                    [void]$grouped[$gKey].SourceComponents.Add([PSCustomObject]@{ FilePath = $srcFp; Configuration = $srcCfg })
                }
            }
        } else {
            $srcList = New-Object System.Collections.ArrayList
            if ($srcFp) {
                [void]$srcList.Add([PSCustomObject]@{ FilePath = $srcFp; Configuration = $srcCfg })
            }
            $grouped[$gKey] = [PSCustomObject]@{
                CadKey           = "cad:$gKey"
                Section          = $secEnum
                Format           = $cFmt
                Zone             = ""
                Designation      = $cDesig
                Name             = $resolvedName
                Qty              = [string]$qtyAdd
                Note             = $cNote
                NumQty           = $qtyAdd
                SourceComponents = $srcList
            }
        }
    }
    return $grouped
}

function Get-ConfigComponentsFromSnap($snap, [string]$cfgName) {
    if ($null -eq $snap) { return @() }
    if ($snap.PSObject.Properties["ComponentsByConfig"] -and $null -ne $snap.ComponentsByConfig) {
        if ($snap.ComponentsByConfig.PSObject.Properties[$cfgName]) {
            return @($snap.ComponentsByConfig.$cfgName)
        }
        foreach ($prop in $snap.ComponentsByConfig.PSObject.Properties) {
            if ([string]::Equals([string]$prop.Name, $cfgName, [System.StringComparison]::OrdinalIgnoreCase)) {
                return @($prop.Value)
            }
        }
    }
    if ($snap.PSObject.Properties["Components"] -and $null -ne $snap.Components) {
        return @($snap.Components)
    }
    return @()
}

function Get-ConfigHeaderFromSnap($snap, [string]$cfgName) {
    if ($null -ne $snap -and $snap.PSObject.Properties["HeadersByConfig"] -and $null -ne $snap.HeadersByConfig) {
        foreach ($prop in $snap.HeadersByConfig.PSObject.Properties) {
            if ([string]::Equals([string]$prop.Name, $cfgName, [System.StringComparison]::OrdinalIgnoreCase)) {
                return $prop.Value
            }
        }
    }
    return [PSCustomObject]@{
        Designation = if ($snap) { [string]$snap.Designation } else { "" }
        Name        = if ($snap) { [string]$snap.Name } else { "" }
        Format      = if ($snap) { [string]$snap.Format } else { "A3" }
    }
}

function Apply-AssemblySnapshot($snap, [string[]]$selectedConfigs = $null) {
    if ($null -eq $snap) { return }

    Push-UndoSnapshot
    $script:lastCadSnapshot = $snap

    $targetConfigs = New-Object System.Collections.ArrayList
    if ($null -ne $selectedConfigs -and $selectedConfigs.Count -gt 0) {
        foreach ($sc in $selectedConfigs) {
            $s = ([string]$sc).Trim()
            if ($s -and -not $targetConfigs.Contains($s)) { [void]$targetConfigs.Add($s) }
        }
    } elseif ($snap.PSObject.Properties["SelectedConfigurations"] -and $snap.SelectedConfigurations) {
        foreach ($sc in $snap.SelectedConfigurations) {
            $s = ([string]$sc).Trim()
            if ($s -and -not $targetConfigs.Contains($s)) { [void]$targetConfigs.Add($s) }
        }
    }
    if ($targetConfigs.Count -eq 0) {
        $act = if ($snap.PSObject.Properties["ActiveConfiguration"]) { [string]$snap.ActiveConfiguration } else { "" }
        if ($act) { [void]$targetConfigs.Add($act) }
        elseif ($snap.Configurations -and $snap.Configurations.Count -gt 0) { [void]$targetConfigs.Add([string]$snap.Configurations[0]) }
        else { [void]$targetConfigs.Add("") }
    }
    $script:selectedAssemblyConfigs = @($targetConfigs.ToArray())

    $primaryCfg = [string]$targetConfigs[0]
    $primaryHdr = Get-ConfigHeaderFromSnap $snap $primaryCfg

    if ($null -eq $script:docMeta) { Init-DocMetaFromLang $script:lang }
    $rawDesig = if ($primaryHdr -and $primaryHdr.Designation) { [string]$primaryHdr.Designation } else { [string]$snap.Designation }
    $sbPat = "(?i)[\s_\.\-]$($script:SwRuSbSuffix)$|(?i)[\s_\.\-]SB$|(?i)$($script:SwRuSbSuffix)$|(?i)SB$"
    $script:docMeta.designation = ($rawDesig -replace $sbPat, '').Trim()
    $script:docMeta.name        = if ($primaryHdr -and $primaryHdr.Name) { [string]$primaryHdr.Name } else { [string]$snap.Name }
    Apply-StampProfileToDocMeta $script:defaultStampProfile $true | Out-Null

    if ($null -ne $script:docCadSource) {
        $script:docCadSource.assembly_path        = [string]$snap.FilePath
        $script:docCadSource.active_configuration = $primaryCfg
        $script:docCadSource.solidworks_version   = [string]$snap.SolidWorksVersion
        $script:docCadSource.last_synced_at       = [DateTime]::Now.ToString("yyyy-MM-ddTHH:mm:ss")
    }

    # Update docConfigs metadata for .swspec v2.0 serialization
    $selSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($tc in $targetConfigs) { [void]$selSet.Add($tc) }
    $allCfgSource = if ($snap.Configurations -and $snap.Configurations.Count -gt 0) { @($snap.Configurations) } else { @($targetConfigs.ToArray()) }
    $cfgMetaList = New-Object System.Collections.ArrayList
    $cfgIdx = 0
    foreach ($cItem in $allCfgSource) {
        $cStr = [string]$cItem
        $cHdr = Get-ConfigHeaderFromSnap $snap $cStr
        $cDes = if ($cHdr -and $cHdr.Designation) { ([string]$cHdr.Designation -replace $sbPat, '').Trim() } else { $script:docMeta.designation }
        [void]$cfgMetaList.Add([ordered]@{
            name        = $cStr
            suffix      = $cfgIdx.ToString("D2")
            designation = $cDes
            is_base     = ($cfgIdx -eq 0)
            include     = $selSet.Contains($cStr)
        })
        $cfgIdx++
    }
    $script:docConfigs = @($cfgMetaList.ToArray())

    if ($snap.Configurations -and $snap.Configurations.Count -gt 0) {
        $script:isSyncingConfigCombo = $true
        try {
            $cmbConfig.Items.Clear()
            foreach ($cfg in $snap.Configurations) { $cmbConfig.Items.Add($cfg) | Out-Null }
            if ($cmbConfig.Items.Contains($primaryCfg)) {
                $cmbConfig.SelectedItem = $primaryCfg
            } elseif ($cmbConfig.Items.Contains($snap.ActiveConfiguration)) {
                $cmbConfig.SelectedItem = $snap.ActiveConfiguration
            } else {
                $cmbConfig.SelectedIndex = 0
            }
        } finally {
            $script:isSyncingConfigCombo = $false
        }
    }

    $isRu = ($script:currentLangCode -eq "ru-RU")
    $unclMap = [ordered]@{}
    $secOrder = @("Documentation","Complexes","AssemblyUnits","Parts","StandardProducts","OtherProducts","Materials","Kits")

    # Collect per-config grouped dictionaries
    $perConfigGrouped = [ordered]@{}
    $totalRawComps = 0
    foreach ($tc in $targetConfigs) {
        $cHdr = Get-ConfigHeaderFromSnap $snap $tc
        $cComps = @(Get-ConfigComponentsFromSnap $snap $tc)
        $totalRawComps += $cComps.Count
        $perConfigGrouped[$tc] = Convert-RawComponentsToGrouped $cComps $cHdr $unclMap $isRu
    }

    if ($totalRawComps -eq 0) {
        $script:allRows.Clear()
        $script:unclassifiedComponents.Clear()
        $blanks = Get-BlankGostRows 29
        foreach ($b in $blanks) { $script:allRows.Add($b) | Out-Null }
        Sync-GridMetadata $false
        Rebuild-LiveDocumentTree
        Update-WindowTitle
        Update-SheetView $false
        $statusMsg = if ($isRu) {
            New-UnicodeString @(0x0421,0x0431,0x043E,0x0440,0x043A,0x0430,0x0020,0x043F,0x0443,0x0441,0x0442,0x0430,0x003A,0x0020,0x0030,0x0020,0x043A,0x043E,0x043C,0x043F,0x043E,0x043D,0x0435,0x043D,0x0442,0x043E,0x0432)
        } else {
            "Assembly is empty: 0 components"
        }
        $txtCadStatus.Text = $statusMsg
        return
    }

    $script:unclassifiedComponents.Clear()
    foreach ($uVal in $unclMap.Values) { [void]$script:unclassifiedComponents.Add($uVal) }

    # Determine Common vs Variable (GOST 2.106 Variant A for multiple configs)
    $commonGrouped = [ordered]@{}
    $variableByConfig = [ordered]@{}
    foreach ($tc in $targetConfigs) { $variableByConfig[$tc] = [ordered]@{} }

    if ($targetConfigs.Count -le 1) {
        $commonGrouped = $perConfigGrouped[$primaryCfg]
    } else {
        $allKeys = New-Object System.Collections.ArrayList
        $allKeySet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        foreach ($tc in $targetConfigs) {
            foreach ($k in $perConfigGrouped[$tc].Keys) {
                if (-not $allKeySet.Contains($k)) {
                    [void]$allKeySet.Add($k)
                    [void]$allKeys.Add($k)
                }
            }
        }

        foreach ($k in $allKeys) {
            $presentInAll = $true
            $sameQty = $true
            $firstEntry = $null
            foreach ($tc in $targetConfigs) {
                $dict = $perConfigGrouped[$tc]
                if (-not $dict.Contains($k)) {
                    $presentInAll = $false
                    break
                }
                $entry = $dict[$k]
                if ($null -eq $firstEntry) {
                    $firstEntry = $entry
                } elseif ($entry.Section -ne "Documentation" -and $entry.NumQty -ne $firstEntry.NumQty) {
                    $sameQty = $false
                }
            }

            if ($presentInAll -and $sameQty -and $null -ne $firstEntry) {
                $commonGrouped[$k] = $firstEntry
            } else {
                foreach ($tc in $targetConfigs) {
                    $dict = $perConfigGrouped[$tc]
                    if ($dict.Contains($k)) {
                        $item = $dict[$k]
                        $vKey = "$tc|$k"
                        $variableByConfig[$tc][$vKey] = [PSCustomObject]@{
                            CadKey           = "cad:$vKey"
                            Section          = $item.Section
                            Format           = $item.Format
                            Zone             = $item.Zone
                            Designation      = $item.Designation
                            Name             = $item.Name
                            Qty              = $item.Qty
                            Note             = $item.Note
                            SourceComponents = $item.SourceComponents
                        }
                    }
                }
            }
        }
    }

    # 2. Smart Merge respecting Unified Row Lock (IsRowLocked = $true)
    $bySection = [ordered]@{}
    foreach ($sName in $secOrder) { $bySection[$sName] = New-Object System.Collections.ArrayList }

    $skippedLocked = 0
    $lockedDocExists = $false
    $lockedKeys = New-Object 'System.Collections.Generic.HashSet[string]'
    $existingByCadKey = @{}

    foreach ($r in $script:allRows) {
        if ($r.IsSection -or $r.Kind -eq "SectionHeader" -or $r.Kind -eq "WrappedContinuation") { continue }
        $rSec = if ($r.Section -and $bySection.Contains($r.Section)) { [string]$r.Section } else { "Parts" }
        $isLocked = ($r.PSObject.Properties["IsRowLocked"] -and [bool]$r.IsRowLocked)
        $ck = if ($r.PSObject.Properties["CadKey"]) { [string]$r.CadKey } else { "" }

        if ($isLocked) {
            $skippedLocked++
            [void]$bySection[$rSec].Add((Clone-SpecRow $r))
            if ($rSec -eq "Documentation" -and -not (Test-IsEmptyRow $r)) { $lockedDocExists = $true }
            if ($ck) { [void]$lockedKeys.Add($ck) }
            $sig = "$rSec|$(([string]$r.Designation).Trim())|$(([string]$r.Name).Trim())"
            [void]$lockedKeys.Add($sig)
            continue
        }

        if (Test-IsEmptyRow $r) {
            if ($r.Kind -eq "Reserve") { [void]$bySection[$rSec].Add((Clone-SpecRow $r)) }
            continue
        }

        if ([string]::IsNullOrWhiteSpace($ck)) {
            [void]$bySection[$rSec].Add((Clone-SpecRow $r))
        } else {
            $existingByCadKey[$ck] = $r
        }
    }

    $placedCount = 0
    foreach ($gKey in $commonGrouped.Keys) {
        $inc = $commonGrouped[$gKey]
        $sec = $inc.Section
        $incSig = "$sec|$($inc.Designation)|$($inc.Name)"

        if ($sec -eq "Documentation" -and $lockedDocExists) { continue }
        if ($lockedKeys.Contains($inc.CadKey) -or $lockedKeys.Contains($incSig)) { continue }

        $incSrc = if ($inc.PSObject.Properties["SourceComponents"] -and $inc.SourceComponents) { @($inc.SourceComponents.ToArray()) } else { $null }
        $newRow = New-SpecRow $inc.Format $inc.Zone "" $inc.Designation $inc.Name $inc.Qty $inc.Note 0 "Component" $sec "" "" $false "" $false $inc.CadKey $incSrc
        if ($existingByCadKey.ContainsKey($inc.CadKey)) {
            $old = $existingByCadKey[$inc.CadKey]
            $newRow.Id = $old.Id
            $newRow.Zone = $old.Zone
            $newRow.PositionDirective = $old.PositionDirective
            $newRow.IsPositionLocked = $old.IsPositionLocked
            if ($old.IsPositionLocked) { $newRow.Pos = $old.Pos }
        }
        [void]$bySection[$sec].Add($newRow)
        $placedCount++
    }

    # 3. Rebuild $script:allRows in canonical GOST 8-section order + sequential renumbering
    $mergedRows = New-Object System.Collections.ArrayList
    $posNum = 1
    $posByItemSig = @{}

    foreach ($sName in $secOrder) {
        $bucket = $bySection[$sName]
        if ($bucket.Count -eq 0) { continue }
        if ($mergedRows.Count -gt 0) {
            [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" $sName))
        }
        $hdrTitle = Get-LocalizedSectionTitle $sName
        [void]$mergedRows.Add((New-SpecRow "" "" "" "" $hdrTitle "" "" 0 "SectionHeader" $sName))
        [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" $sName))

        foreach ($rowItem in $bucket) {
            $isRowLck = ($rowItem.PSObject.Properties["IsRowLocked"] -and [bool]$rowItem.IsRowLocked)
            if (-not $isRowLck -and -not (Test-IsEmptyRow $rowItem)) {
                if ($sName -eq "Documentation") {
                    $rowItem.Pos = ""
                } else {
                    $rowItem.Pos = [string]$posNum
                    $sig = "$sName|$(([string]$rowItem.Designation).Trim())|$(([string]$rowItem.Name).Trim())"
                    if (-not $posByItemSig.ContainsKey($sig)) { $posByItemSig[$sig] = [string]$posNum }
                    $posNum++
                }
            } elseif ($isRowLck -and $sName -ne "Documentation") {
                $lVal = 0
                if ([int]::TryParse(([string]$rowItem.Pos).Trim(), [ref]$lVal) -and $lVal -ge $posNum) {
                    $posNum = $lVal + 1
                }
            } elseif ($rowItem.Kind -eq "Reserve" -and $sName -ne "Documentation") {
                $posNum++
            }
            [void]$mergedRows.Add($rowItem)
        }
    }

    # 3b. Append Variable Data blocks for Group Specification (GOST 2.106 Variant A)
    if ($targetConfigs.Count -gt 1) {
        $hasAnyVariable = $false
        foreach ($tc in $targetConfigs) {
            if ($variableByConfig[$tc].Count -gt 0) { $hasAnyVariable = $true; break }
        }

        if ($hasAnyVariable) {
            $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }
            $fbVarHdr = if ($isRu) {
                New-UnicodeString @(0x041F,0x0435,0x0440,0x0435,0x043C,0x0435,0x043D,0x043D,0x044B,0x0435,0x0020,0x0434,0x0430,0x043D,0x043D,0x044B,0x0435,0x0020,0x0434,0x043B,0x044F,0x0020,0x0438,0x0441,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x0438,0x0439)
            } else { "Variable data for configurations" }
            $fbExecPrefix = if ($isRu) {
                New-UnicodeString @(0x0418,0x0441,0x043F,0x043E,0x043B,0x043D,0x0435,0x043D,0x0438,0x0435)
            } else { "Execution" }
            $varTitle   = Get-LocStr $cs "VariableDataHeader" $fbVarHdr
            $execPrefix = Get-LocStr $cs "ExecutionPrefix"    $fbExecPrefix

            if ($mergedRows.Count -gt 0) {
                [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" "Kits"))
            }
            [void]$mergedRows.Add((New-SpecRow "" "" "" "" $varTitle "" "" 0 "SectionHeader" "Kits"))
            [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" "Kits"))

            foreach ($tc in $targetConfigs) {
                $vDict = $variableByConfig[$tc]
                if ($vDict.Count -eq 0) { continue }

                $cHdr = Get-ConfigHeaderFromSnap $snap $tc
                $cDesig = if ($cHdr -and $cHdr.Designation) { ([string]$cHdr.Designation -replace $sbPat, '').Trim() } else { "" }
                $execTitle = if ($cDesig -and $cDesig -ne $script:docMeta.designation) { "$cDesig ($tc)" } else { "$execPrefix $tc" }

                [void]$mergedRows.Add((New-SpecRow "" "" "" "" $execTitle "" "" 0 "SectionHeader" "Kits"))
                [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" "Kits"))

                $varBySec = [ordered]@{}
                foreach ($sName in $secOrder) { $varBySec[$sName] = New-Object System.Collections.ArrayList }
                foreach ($vKey in $vDict.Keys) {
                    $vItem = $vDict[$vKey]
                    [void]$varBySec[$vItem.Section].Add($vItem)
                }

                foreach ($sName in $secOrder) {
                    $vBucket = $varBySec[$sName]
                    if ($vBucket.Count -eq 0) { continue }
                    $secHdr = Get-LocalizedSectionTitle $sName
                    [void]$mergedRows.Add((New-SpecRow "" "" "" "" $secHdr "" "" 0 "SectionHeader" $sName))
                    [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" $sName))

                    foreach ($inc in $vBucket) {
                        $sig = "$($inc.Section)|$($inc.Designation)|$($inc.Name)"
                        $assignedPos = ""
                        if ($inc.Section -ne "Documentation") {
                            if ($posByItemSig.ContainsKey($sig)) {
                                $assignedPos = $posByItemSig[$sig]
                            } else {
                                $assignedPos = [string]$posNum
                                $posByItemSig[$sig] = $assignedPos
                                $posNum++
                            }
                        }
                        $vIncSrc = if ($inc.PSObject.Properties["SourceComponents"] -and $inc.SourceComponents) { @($inc.SourceComponents.ToArray()) } else { $null }
                        $vRow = New-SpecRow $inc.Format $inc.Zone $assignedPos $inc.Designation $inc.Name $inc.Qty $inc.Note 0 "Component" $inc.Section "" "" $false "" $false $inc.CadKey $vIncSrc
                        [void]$mergedRows.Add($vRow)
                        $placedCount++
                    }
                    [void]$mergedRows.Add((New-SpecRow "" "" "" "" "" "" "" 0 "Blank" $sName))
                }
            }
        }
    }

    # 4. Auto-wrap long Designation / Name / Note so imported CAD rows immediately fit GOST columns
    $wrapRes = Invoke-WrapRowsInList $mergedRows
    $script:allRows.Clear()
    foreach ($mr in $wrapRes.Rows) { $script:allRows.Add($mr) | Out-Null }

    Sync-GridMetadata $true
    if ($mainTabs.SelectedItem -eq $tabSheet) { Update-SheetView $true }

    $st = if ($script:lang -and $script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
    $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }
    $readMsg = [string]::Format((Get-LocStr $st "ReadSwLiveFmt" "Read from SolidWorks: placed {0}, unclassified {1}, locked {2}"), $placedCount, $script:unclassifiedComponents.Count, $skippedLocked)
    if ($targetConfigs.Count -gt 1) {
        $grpMsg = [string]::Format((Get-LocStr $cs "StatusGroupFmt" "Group specification active ({0} executions)"), $targetConfigs.Count)
        $txtCadStatus.Text = "$grpMsg | $readMsg"
    } else {
        $txtCadStatus.Text = $readMsg
    }
}

function Invoke-SyncDrawingBalloons([string]$targetDrawingPath = "", [bool]$interactive = $true, [bool]$fromSolidWorks = $false) {
    Commit-GridEdits
    Update-CadStatus

    if ($fromSolidWorks) {
        try { [SWSpecCadHelper]::ActivateSolidWorksWindow($null) | Out-Null } catch {}
    }

    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
    $st = if ($script:lang -and $script:lang.PSObject.Properties["Status"])  { $script:lang.Status }  else { $null }
    $isRu = ($script:currentLangCode -eq "ru-RU")

    $fbDlgTitle = if ($isRu) {
        New-UnicodeString @(0x041E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x0438,0x0435,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0439,0x0020,0x043D,0x0430,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436,0x0435)
    } else { "Update Drawing Balloons" }
    $dlgTitle = Get-LocStr $dl "BalloonsTitle" $fbDlgTitle

    # Collect numbered specification rows and reassemble wrapped continuation lines
    $items = New-Object System.Collections.ArrayList
    $snapIndex = @{}
    if ($null -ne $script:lastCadSnapshot) {
        $snapComps = @()
        if ($script:lastCadSnapshot.PSObject.Properties["Components"] -and $script:lastCadSnapshot.Components) {
            $snapComps += @($script:lastCadSnapshot.Components)
        }
        if ($script:lastCadSnapshot.PSObject.Properties["ComponentsByConfig"] -and $script:lastCadSnapshot.ComponentsByConfig) {
            foreach ($prop in $script:lastCadSnapshot.ComponentsByConfig.PSObject.Properties) {
                if ($prop.Value) { $snapComps += @($prop.Value) }
            }
        }
        foreach ($sc in $snapComps) {
            if ($null -eq $sc -or [string]::IsNullOrWhiteSpace([string]$sc.FilePath)) { continue }
            $sd = ([string]$sc.Designation).Trim()
            $sn = ([string]$sc.Name).Trim()
            if (-not $sn -and $sc.FileNameWithoutExt) { $sn = ([string]$sc.FileNameWithoutExt).Trim() }
            $sig = "$sd||$sn"
            if (-not $snapIndex.ContainsKey($sig)) { $snapIndex[$sig] = New-Object System.Collections.ArrayList }
            $fp = [string]$sc.FilePath
            $cfg = [string]$sc.Configuration
            $dup = $false
            foreach ($existing in $snapIndex[$sig]) {
                if ([string]::Equals([string]$existing.FilePath, $fp, [System.StringComparison]::OrdinalIgnoreCase) -and
                    [string]::Equals([string]$existing.Configuration, $cfg, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $dup = $true; break
                }
            }
            if (-not $dup) {
                [void]$snapIndex[$sig].Add([PSCustomObject]@{ FilePath = $fp; Configuration = $cfg })
            }
        }
    }

    $rowCount = $script:allRows.Count
    for ($i = 0; $i -lt $rowCount; $i++) {
        $r = $script:allRows[$i]
        if ($null -eq $r) { continue }
        if ($r.Kind -eq "WrappedContinuation" -or (Test-IsSectionRow $r) -or (Test-IsEmptyRow $r)) { continue }

        $posStr = ([string]$r.Pos).Trim()
        if (-not $posStr) { continue }

        $fullDesig = ([string]$r.Designation).Trim()
        $fullName  = ([string]$r.Name).Trim()
        $j = $i + 1
        while ($j -lt $rowCount -and $script:allRows[$j].Kind -eq "WrappedContinuation") {
            $cDesig = ([string]$script:allRows[$j].Designation).Trim()
            $cName  = ([string]$script:allRows[$j].Name).Trim()
            if ($cDesig) { $fullDesig = ($fullDesig + " " + $cDesig).Trim() }
            if ($cName)  { $fullName  = ($fullName  + " " + $cName).Trim() }
            $j++
        }

        $srcList = @()
        if ($r.PSObject.Properties["SourceComponents"] -and $r.SourceComponents -and $r.SourceComponents.Count -gt 0) {
            $srcList = @($r.SourceComponents)
        } else {
            $sig = "$fullDesig||$fullName"
            if ($snapIndex.ContainsKey($sig)) {
                $srcList = @($snapIndex[$sig].ToArray())
            }
        }

        if ($srcList.Count -gt 0) {
            foreach ($src in $srcList) {
                [void]$items.Add([PSCustomObject]@{
                    pos           = $posStr
                    designation   = $fullDesig
                    name          = $fullName
                    filePath      = if ($src.PSObject.Properties["FilePath"])      { [string]$src.FilePath }      else { "" }
                    configuration = if ($src.PSObject.Properties["Configuration"]) { [string]$src.Configuration } else { "" }
                })
            }
        } else {
            [void]$items.Add([PSCustomObject]@{
                pos           = $posStr
                designation   = $fullDesig
                name          = $fullName
                filePath      = ""
                configuration = ""
            })
        }
    }

    if ($items.Count -eq 0) {
        $fbNoPos = if ($isRu) {
            New-UnicodeString @(0x0412,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x0438,0x0020,0x043E,0x0442,0x0441,0x0443,0x0442,0x0441,0x0442,0x0432,0x0443,0x044E,0x0442,0x0020,0x0441,0x0442,0x0440,0x043E,0x043A,0x0438,0x0020,0x0441,0x0020,0x043D,0x043E,0x043C,0x0435,0x0440,0x0430,0x043C,0x0438,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0439,0x002E)
        } else { "No numbered specification rows found." }
        $msg = Get-LocStr $dl "BalloonsNoPositions" $fbNoPos
        $txtCadStatus.Text = Get-LocStr $st "BalloonsFailed" "No numbered rows to sync"
        if ($interactive) {
            Show-ThemedMessageDialog -Message $msg -Title $dlgTitle -Buttons "OK" -Kind "Info" -ShowOverExternal:$fromSolidWorks | Out-Null
        }
        return $false
    }

    $asmPath = ""
    if ($script:docCadSource -and $script:docCadSource.assembly_path) {
        $asmPath = [string]$script:docCadSource.assembly_path
    } elseif ($script:lastCadSnapshot -and $script:lastCadSnapshot.PSObject.Properties["FilePath"] -and $script:lastCadSnapshot.FilePath) {
        $asmPath = [string]$script:lastCadSnapshot.FilePath
    } elseif ($script:TargetAssemblyPath) {
        $asmPath = [string]$script:TargetAssemblyPath
    }

    $drwPath = if ($targetDrawingPath) { $targetDrawingPath.Trim() } else { "" }

    $payload = @{
        cmd          = "UPDATE_BALLOONS"
        drawingPath  = $drwPath
        assemblyPath = $asmPath
        fromApp      = (-not $fromSolidWorks)
        bringToFront = $true
        items        = @($items.ToArray())
    }

    # 1. Named Pipe UPDATE_BALLOONS (in-proc AddIn STA UI thread)
    $swApp = $null
    $resp = Invoke-AddInPipeRequest $payload 8000

    # 2. Secondary AddIn COM fallback (UpdateDrawingBalloonsJson)
    if ($null -eq $resp) {
        try {
            $swApp = [SWSpecCadHelper]::GetSolidWorks()
            if ($null -ne $swApp) {
                $addin = Get-SwAddInComObject $swApp
                if ($null -ne $addin) {
                    $pJson = ($payload | ConvertTo-Json -Compress -Depth 6)
                    $rJson = ""
                    try { $rJson = $addin.UpdateDrawingBalloonsJson($pJson) } catch {}
                    if (-not [string]::IsNullOrWhiteSpace($rJson)) {
                        $resp = $rJson | ConvertFrom-Json
                    }
                }

                # 3. Direct late-bound COM fallback if AddIn pipe/COM isn't loaded
                if ($null -eq $resp) {
                    $dtoArr = New-Object 'CadBalloonItemDto[]' $items.Count
                    for ($k = 0; $k -lt $items.Count; $k++) {
                        $it = $items[$k]
                        $dto = New-Object CadBalloonItemDto
                        $dto.Pos = [string]$it.pos
                        $dto.Designation = [string]$it.designation
                        $dto.Name = [string]$it.name
                        $dto.FilePath = [string]$it.filePath
                        $dto.Configuration = [string]$it.configuration
                        $dtoArr[$k] = $dto
                    }
                    $directRes = [SWSpecCadHelper]::UpdateDrawingBalloonsDirect($swApp, $drwPath, $asmPath, $dtoArr)
                    if ($null -ne $directRes) {
                        $resp = [PSCustomObject]@{
                            Ok           = $directRes.Ok
                            Error        = $directRes.Error
                            DrawingPath  = $directRes.DrawingPath
                            Inspected    = $directRes.Inspected
                            Updated      = $directRes.Updated
                            Unchanged    = $directRes.Unchanged
                            Unmatched    = $directRes.Unmatched
                            Message      = $directRes.Message
                            MissingItems = $directRes.MissingItems
                        }
                    }
                }
            }
        } catch {
            Write-AppLog "WARN " "CAD" "Balloon sync COM fallback failed: $_"
        }
    }

    if ($null -eq $resp) {
        $fbNoSw = if ($isRu) {
            New-UnicodeString @(0x041F,0x0440,0x0435,0x0434,0x043F,0x0440,0x043E,0x0441,0x043C,0x043E,0x0442,0x0440,0x0020,0x043E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0451,0x043D,0x002E,0x0020,0x0414,0x043B,0x044F,0x0020,0x043E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x0438,0x044F,0x0020,0x0432,0x044B,0x043D,0x043E,0x0441,0x043E,0x043A,0x0020,0x0437,0x0430,0x043F,0x0443,0x0441,0x0442,0x0438,0x0442,0x0435,0x0020,0x0053,0x006F,0x006C,0x0069,0x0064,0x0057,0x006F,0x0072,0x006B,0x0073,0x0020,0x0438,0x0020,0x043E,0x0442,0x043A,0x0440,0x043E,0x0439,0x0442,0x0435,0x0020,0x0447,0x0435,0x0440,0x0442,0x0451,0x0436,0x0020,0x0028,0x002E,0x0073,0x006C,0x0064,0x0064,0x0072,0x0077,0x0029,0x002E)
        } else { "Preview refreshed. To update drawing balloons, launch SolidWorks and open a drawing (.slddrw)." }
        $txtCadStatus.Text = Get-LocStr $st "PreviewRefreshed" "Preview refreshed"
        if ($interactive) {
            Show-ThemedMessageDialog -Message (Get-LocStr $dl "BalloonsSwNotFound" $fbNoSw) -Title $dlgTitle -Buttons "OK" -Kind "Info" -ShowOverExternal:$fromSolidWorks | Out-Null
        }
        return $false
    }

    if ($resp.PSObject.Properties["Ok"] -and [bool]$resp.Ok) {
        $insp = if ($resp.PSObject.Properties["Inspected"]) { [int]$resp.Inspected } else { 0 }
        $upd  = if ($resp.PSObject.Properties["Updated"])   { [int]$resp.Updated }   else { 0 }
        $unch = if ($resp.PSObject.Properties["Unchanged"]) { [int]$resp.Unchanged } else { 0 }
        $unm  = if ($resp.PSObject.Properties["Unmatched"]) { [int]$resp.Unmatched } else { 0 }
        $outDrw = if ($resp.PSObject.Properties["DrawingPath"] -and $resp.DrawingPath) { [System.IO.Path]::GetFileName([string]$resp.DrawingPath) } else { "drawing.slddrw" }

        $missingList = New-Object System.Collections.ArrayList
        $seenMissing = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        if ($resp.PSObject.Properties["MissingItems"] -and $null -ne $resp.MissingItems) {
            foreach ($mi in @($resp.MissingItems)) {
                if ($null -eq $mi) { continue }
                $mp = if ($mi.PSObject.Properties["Pos"]) { ([string]$mi.Pos).Trim() } elseif ($mi.PSObject.Properties["pos"]) { ([string]$mi.pos).Trim() } else { "" }
                if (-not $mp) { continue }
                $md = if ($mi.PSObject.Properties["Designation"]) { ([string]$mi.Designation).Trim() } elseif ($mi.PSObject.Properties["designation"]) { ([string]$mi.designation).Trim() } else { "" }
                $mn = if ($mi.PSObject.Properties["Name"]) { ([string]$mi.Name).Trim() } elseif ($mi.PSObject.Properties["name"]) { ([string]$mi.name).Trim() } else { "" }
                $mk = "$mp|$md|$mn"
                if ($seenMissing.Add($mk)) {
                    [void]$missingList.Add([PSCustomObject]@{ Pos = $mp; Designation = $md; Name = $mn })
                }
            }
        }

        Write-AppLog "INFO " "CAD" "Balloons synced ($outDrw): inspected=$insp, updated=$upd, unchanged=$unch, unmatched=$unm, missing=$($missingList.Count)"

        # Keep/switch SolidWorks in foreground (never restore/pull main SWSpec window over SolidWorks)
        try { [SWSpecCadHelper]::ActivateSolidWorksWindow($swApp) | Out-Null } catch {}

        if ($missingList.Count -gt 0) {
            $fbStatFmt = if ($isRu) {
                (New-UnicodeString @(0x0412,0x044B,0x043D,0x043E,0x0441,0x043A,0x0438,0x0020,0x043E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x044B,0x003A,0x0020)) + "{0} / {1} / {2}"
            } else { "Balloons updated: {0} changed, {1} unchanged, {2} unmatched" }
            $txtCadStatus.Text = [string]::Format((Get-LocStr $st "BalloonsUpdatedFmt" $fbStatFmt), $upd, $unch, $unm)

            if ($interactive) {
                Show-MissingPositionsDialog -MissingItems @($missingList.ToArray()) -DrawingName $outDrw -Inspected $insp -Updated $upd -Unchanged $unch -ShowOverExternal $true
            }
            return $true
        }

        if ($insp -eq 0) {
            $txtCadStatus.Text = Get-LocStr $st "BalloonsNoneFound" "No balloons found on drawing"
            if ($interactive) {
                $fbNone = if ($isRu) {
                    New-UnicodeString @(0x041D,0x0430,0x0020,0x043E,0x0442,0x043A,0x0440,0x044B,0x0442,0x043E,0x043C,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436,0x0435,0x0020,0x043D,0x0435,0x0020,0x043D,0x0430,0x0439,0x0434,0x0435,0x043D,0x043E,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x043E,0x043D,0x043D,0x044B,0x0445,0x0020,0x0432,0x044B,0x043D,0x043E,0x0441,0x043E,0x043A,0x0020,0x0028,0x0042,0x004F,0x004D,0x0020,0x0042,0x0061,0x006C,0x006C,0x006F,0x006F,0x006E,0x0073,0x0029,0x002E)
                } else { "No BOM balloons were found on the open drawing." }
                Show-ThemedMessageDialog -Message (Get-LocStr $dl "BalloonsNoBalloonsFound" $fbNone) -Title $dlgTitle -Buttons "OK" -Kind "Warning" -ShowOverExternal $true | Out-Null
            }
            return $true
        }

        $fbStatFmt = if ($isRu) {
            (New-UnicodeString @(0x0412,0x044B,0x043D,0x043E,0x0441,0x043A,0x0438,0x0020,0x043E,0x0431,0x043D,0x043E,0x0432,0x043B,0x0435,0x043D,0x044B,0x003A,0x0020)) + "{0} / {1} / {2}"
        } else { "Balloons updated: {0} changed, {1} unchanged, {2} unmatched" }
        $txtCadStatus.Text = [string]::Format((Get-LocStr $st "BalloonsUpdatedFmt" $fbStatFmt), $upd, $unch, $unm)

        if ($interactive) {
            $fbAllPlaced = if ($isRu) {
                (New-UnicodeString @(0x0412,0x0441,0x0435,0x0020,0x043F,0x043E,0x0437,0x0438,0x0446,0x0438,0x0438,0x0020,0x0441,0x043F,0x0435,0x0446,0x0438,0x0444,0x0438,0x043A,0x0430,0x0446,0x0438,0x0438,0x0020,0x043F,0x0440,0x043E,0x0441,0x0442,0x0430,0x0432,0x043B,0x0435,0x043D,0x044B,0x0020,0x043D,0x0430,0x0020,0x0447,0x0435,0x0440,0x0442,0x0435,0x0436,0x0435,0x002E)) +
                "`n`n{0}`n{1} / {2} / {3}"
            } else {
                "All specification positions are placed on the drawing.`n`nDrawing: {0}`nBalloons inspected: {1}`nUpdated: {2}`nUnchanged: {3}"
            }
            $sumFmt = Get-LocStr $dl "BalloonsAllPlacedFmt" $fbAllPlaced
            $sumMsg = [string]::Format($sumFmt, $outDrw, $insp, $upd, $unch)
            Show-ThemedMessageDialog -Message $sumMsg -Title $dlgTitle -Buttons "OK" -Kind "Info" -ShowOverExternal $true | Out-Null
        }
        return $true
    }

    $errCode = if ($resp.PSObject.Properties["Error"]) { [string]$resp.Error } else { "" }
    $errMsg  = if ($resp.PSObject.Properties["Message"]) { [string]$resp.Message } else { "" }
    $txtCadStatus.Text = Get-LocStr $st "BalloonsFailed" "Failed to update drawing balloons"
    if ($interactive) {
        if ($errCode -eq "NO_DRAWING") {
            $fbNoDrw = if ($isRu) {
                New-UnicodeString @(0x0412,0x0020,0x0053,0x006F,0x006C,0x0069,0x0064,0x0057,0x006F,0x0072,0x006B,0x0073,0x0020,0x043D,0x0435,0x0020,0x043D,0x0430,0x0439,0x0434,0x0435,0x043D,0x0020,0x043E,0x0442,0x043A,0x0440,0x044B,0x0442,0x044B,0x0439,0x0020,0x0447,0x0435,0x0440,0x0442,0x0451,0x0436,0x0020,0x0028,0x002E,0x0073,0x006C,0x0064,0x0064,0x0072,0x0077,0x0029,0x002E)
            } else { "No open SolidWorks drawing (.slddrw) found for this assembly." }
            $displayErr = Get-LocStr $dl "BalloonsNoDrawing" $fbNoDrw
        } else {
            $errFmt = Get-LocStr $dl "BalloonsErrorFmt" "Failed to update drawing balloons: {0}"
            $displayErr = [string]::Format($errFmt, $(if ($errMsg) { $errMsg } else { $errCode }))
        }
        Show-ThemedMessageDialog -Message $displayErr -Title $dlgTitle -Buttons "OK" -Kind "Warning" -ShowOverExternal:$fromSolidWorks | Out-Null
    }
    return $false
}

$btnReadSw.Add_Click({
    Invoke-ReadFromSolidWorks
})

$btnRefreshDrw.Add_Click({
    Update-SheetView $true
    Invoke-SyncDrawingBalloons "" $true $false | Out-Null
})

$btnSettings.Add_Click({
    Show-SettingsDialog
})

$btnCheckUpdates.Add_Click({
    Check-ForUpdatesAsync $false
})

$btnBannerUpdate.Add_Click({
    Show-UpdateAvailableDialog
})

$btnBannerDismiss.Add_Click({
    $script:updateAvailable = $false
    Update-BannerVisibility
})

$btnSelectConfigs.Add_Click({
    $cfgs = if ($script:lastCadSnapshot -and $script:lastCadSnapshot.Configurations -and $script:lastCadSnapshot.Configurations.Count -gt 0) {
        @($script:lastCadSnapshot.Configurations | ForEach-Object { [string]$_ })
    } elseif ($cmbConfig.Items.Count -gt 0) {
        @($cmbConfig.Items | ForEach-Object { [string]$_ })
    } else {
        $null
    }
    $actCfg = if ($script:lastCadSnapshot -and $script:lastCadSnapshot.ActiveConfiguration) {
        [string]$script:lastCadSnapshot.ActiveConfiguration
    } elseif ($cmbConfig.SelectedItem) {
        [string]$cmbConfig.SelectedItem
    } else {
        ""
    }
    $presel = if ($script:selectedAssemblyConfigs -and $script:selectedAssemblyConfigs.Count -gt 0) {
        $script:selectedAssemblyConfigs
    } elseif ($actCfg) {
        @($actCfg)
    } else {
        $null
    }

    $chosen = Show-ConfigurationSelectorDialog -Configurations $cfgs -ActiveConfiguration $actCfg -PreselectedConfigurations $presel -IsLoadPrompt $false
    if ($null -eq $chosen) { return }

    if ($null -ne $script:lastCadSnapshot) {
        $targetSnap = $script:lastCadSnapshot
        if (-not (Test-SnapshotHasAllConfigs $targetSnap $chosen)) {
            $asmPath = if ($targetSnap.FilePath) { [string]$targetSnap.FilePath } elseif ($script:docCadSource) { [string]$script:docCadSource.assembly_path } else { "" }
            $fetched = Get-AssemblySnapshotForConfigs $asmPath $chosen
            if ($null -ne $fetched) { $targetSnap = $fetched }
        }
        Apply-AssemblySnapshot $targetSnap $chosen
    } else {
        $script:selectedAssemblyConfigs = @($chosen)
        $cs = if ($script:lang -and $script:lang.PSObject.Properties["ConfigSelector"]) { $script:lang.ConfigSelector } else { $null }
        if ($chosen.Count -gt 1) {
            $txtCadStatus.Text = [string]::Format((Get-LocStr $cs "StatusGroupFmt" "Group specification active ({0} executions)"), $chosen.Count)
        } elseif ($chosen.Count -eq 1) {
            $script:isSyncingConfigCombo = $true
            try { $cmbConfig.SelectedItem = $chosen[0] } finally { $script:isSyncingConfigCombo = $false }
            $txtCadStatus.Text = [string]::Format((Get-LocStr $cs "StatusSingleFmt" "Single specification active: {0}"), $chosen[0])
        }
    }
})

$cmbConfig.Add_SelectionChanged({
    if ($script:isSyncingConfigCombo -or $script:isLoadingDoc) { return }
    $selCfg = if ($cmbConfig.SelectedItem) { [string]$cmbConfig.SelectedItem } else { "" }
    if (-not $selCfg) { return }
    if ($null -ne $script:lastCadSnapshot -and $script:docCadSource -and $script:docCadSource.assembly_path) {
        $targetSnap = $script:lastCadSnapshot
        if (-not (Test-SnapshotHasAllConfigs $targetSnap @($selCfg))) {
            $fetched = Get-AssemblySnapshotForConfigs ([string]$script:docCadSource.assembly_path) @($selCfg)
            if ($null -ne $fetched) { $targetSnap = $fetched }
        }
        Apply-AssemblySnapshot $targetSnap @($selCfg)
    }
})

# Keyboard Shortcuts (Ctrl+N/O/S/Shift+S/Z/Y/D, Alt+Up/Down)
$window.Add_PreviewKeyDown({
    param($sender, $e)
    $mods = [System.Windows.Input.Keyboard]::Modifiers
    $ctrl = ($mods -band [System.Windows.Input.ModifierKeys]::Control) -ne 0
    $shift = ($mods -band [System.Windows.Input.ModifierKeys]::Shift) -ne 0
    $alt = ($mods -band [System.Windows.Input.ModifierKeys]::Alt) -ne 0
    $k = if ($e.Key -eq [System.Windows.Input.Key]::System) { $e.SystemKey } else { $e.Key }
    if ($k -eq [System.Windows.Input.Key]::Snapshot) { return }

    if ($ctrl -and $shift -and $k -eq [System.Windows.Input.Key]::S) {
        $e.Handled = $true; Invoke-SaveDocument $true | Out-Null
    } elseif ($ctrl -and -not $shift -and $k -eq [System.Windows.Input.Key]::S) {
        $e.Handled = $true; Invoke-SaveDocument $false | Out-Null
    } elseif ($ctrl -and $k -eq [System.Windows.Input.Key]::O) {
        $e.Handled = $true; $btnOpen.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
    } elseif ($ctrl -and $k -eq [System.Windows.Input.Key]::N) {
        $e.Handled = $true; $btnNew.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
    } elseif ($ctrl -and $k -eq [System.Windows.Input.Key]::Z) {
        if (-not ([System.Windows.Input.Keyboard]::FocusedElement -is [System.Windows.Controls.TextBox])) {
            $e.Handled = $true; Invoke-Undo
        }
    } elseif ($ctrl -and $k -eq [System.Windows.Input.Key]::Y) {
        if (-not ([System.Windows.Input.Keyboard]::FocusedElement -is [System.Windows.Controls.TextBox])) {
            $e.Handled = $true; Invoke-Redo
        }
    } elseif ($ctrl -and $k -eq [System.Windows.Input.Key]::D) {
        if (-not ([System.Windows.Input.Keyboard]::FocusedElement -is [System.Windows.Controls.TextBox])) {
            $e.Handled = $true; Invoke-DuplicateRow
        }
    } elseif ($alt -and $k -eq [System.Windows.Input.Key]::Up) {
        $e.Handled = $true; Invoke-MoveRow -1
    } elseif ($alt -and $k -eq [System.Windows.Input.Key]::Down) {
        $e.Handled = $true; Invoke-MoveRow 1
    }
})

$window.Add_Closing({
    param($sender, $e)
    if (-not (Confirm-DiscardChanges)) {
        $e.Cancel = $true
    }
})

# 14. Navigation & Tab Sync Handlers
$btnPrevPage.Add_Click({
    if ($script:currentPage -gt 1) {
        $script:currentPage--
        Update-SheetView $false
    }
})

$btnNextPage.Add_Click({
    if ($script:currentPage -lt $script:totalPages) {
        $script:currentPage++
        Update-SheetView $false
    }
})

$mainTabs.Add_SelectionChanged({
    param($sender, $e)
    # Ignore bubbled SelectionChanged events from DataGrid / ComboBox inside tabs
    if ($e.OriginalSource -ne $mainTabs) { return }
    if ($mainTabs.SelectedItem -eq $tabSheet) {
        Update-SheetView $true
    }
})

# 15. Save Dropdown (.swspec v2.0) and PDF Export Handlers
$btnSave.Add_Click({
    Build-SavePopupMenu $btnSave
})

$btnPdf.Add_Click({
    Commit-GridEdits
    $sfd = New-Object Microsoft.Win32.SaveFileDialog
    $sfd.Filter = "PDF Files (*.pdf)|*.pdf|All Files (*.*)|*.*"
    $sfd.DefaultExt = ".pdf"
    $initDir = Get-AssemblyInitialDirectory
    if ($initDir) { $sfd.InitialDirectory = $initDir }
    $sfd.FileName = Get-DefaultDocFileName ".pdf"
    $sfd.Title = "Save Specification as PDF"
    if ($sfd.ShowDialog() -eq $true) {
        $pdfPath = $sfd.FileName
        if (Test-Path $script:pyScript) {
            if (-not (Test-Path $script:previewTempDir)) {
                New-Item -ItemType Directory -Path $script:previewTempDir -Force | Out-Null
            }
            # Always use pure-ASCII temp files for IPC with Python daemon so Cyrillic/Unicode paths NEVER break!
            $liveJson = Join-Path $script:previewTempDir "export_live.json"
            $tmpPdf   = Join-Path $script:previewTempDir "export_out.pdf"
            if (Test-Path $tmpPdf) { Remove-Item $tmpPdf -Force -ErrorAction SilentlyContinue }
            Export-LiveSpecJson $liveJson | Out-Null

            $st = if ($script:lang.PSObject.Properties["Status"]) { $script:lang.Status } else { $null }
            $txtCadStatus.Text = Get-LocStr $st "PdfGenerating" "Generating PDF..."
            $resp = Invoke-DaemonRequest @{
                cmd  = "export"
                out  = $tmpPdf
                lang = $script:currentLangCode
                data = $liveJson
            }
            $pErr = ""
            if (-not ($resp -and $resp.status -eq "ok") -or -not (Test-Path $tmpPdf)) {
                $pyExe = Get-PythonExecutable
                Write-AppLog "INFO " "PDF" "Invoking fallback Python PDF export via: $pyExe"
                $psiExport = New-Object System.Diagnostics.ProcessStartInfo
                $psiExport.FileName = $pyExe
                $psiExport.Arguments = "`"$($script:pyScript)`" --out `"$tmpPdf`" --lang $($script:currentLangCode) --data `"$liveJson`""
                $psiExport.UseShellExecute = $false
                $psiExport.CreateNoWindow = $true
                $psiExport.RedirectStandardError = $true
                $pExport = [System.Diagnostics.Process]::Start($psiExport)
                $pErr = $pExport.StandardError.ReadToEnd()
                $pExport.WaitForExit(30000)
                if ($pErr) {
                    Write-AppLog "WARN " "PDF" "Python export stderr: $pErr"
                }
            }

            if (Test-Path $tmpPdf) {
                try {
                    [System.IO.File]::Copy($tmpPdf, $pdfPath, $true)
                    $leaf = [System.IO.Path]::GetFileName($pdfPath)
                    $txtCadStatus.Text = [string]::Format((Get-LocStr $st "PdfSavedFmt" "PDF saved: {0}"), $leaf)
                    Start-Process $pdfPath
                } catch {
                    $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
                    $pdfTitle = Get-LocStr $dl "PdfTitle" "Export PDF"
                    $pdfMsg = Get-LocStr $dl "PdfLocked" "Cannot overwrite target PDF file (it may be open in another program). Close it or choose another filename."
                    Show-ThemedMessageDialog -Message $pdfMsg -Title $pdfTitle -Buttons "OK" -Kind "Warning" | Out-Null
                }
            } else {
                $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
                $pdfTitle = Get-LocStr $dl "PdfTitle" "Export PDF"
                $errDetail = if ($pErr) { "`n`n" + $pErr.Trim() } else { "" }
                Write-AppLog "ERROR" "PDF" "PDF generation failed for $pdfPath. $pErr"
                $pdfFail = (Get-LocStr $dl "PdfFailed" "PDF generation failed.") + $errDetail
                Show-ThemedMessageDialog -Message $pdfFail -Title $pdfTitle -Buttons "OK" -Kind "Error" | Out-Null
            }
        } else {
            $dl = if ($script:lang -and $script:lang.PSObject.Properties["Dialogs"]) { $script:lang.Dialogs } else { $null }
            $pdfTitle = Get-LocStr $dl "PdfTitle" "Export PDF"
            $pdfMiss = [string]::Format((Get-LocStr $dl "PdfScriptMissingFmt" "export_pdf.py not found in: {0}"), $script:pyScript)
            Show-ThemedMessageDialog -Message $pdfMiss -Title $pdfTitle -Buttons "OK" -Kind "Warning" | Out-Null
        }
    }
})

# 16. Zoom Handlers (0 ms Instant Pure-Vector DirectX Zoom 25%..400% - Zero Rasterization!)
$zoomSteps = @(0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0)

function Set-SheetZoom([double]$z) {
    $clamped = [math]::Max(0.25, [math]::Min(4.0, $z))
    $script:zoomLevel = $clamped
    $scale = (96.0 / 72.0) * $clamped
    $wDip = [math]::Round(595.22 * $scale)
    $hDip = [math]::Round(842.0 * $scale)
    if ($null -ne $script:vectorSheetCanvas) {
        $script:vectorSheetCanvas.Zoom = $clamped
        $script:vectorSheetCanvas.Width = $wDip
        $script:vectorSheetCanvas.Height = $hDip
    }
    $paperSheet.Width  = $wDip + 2
    $paperSheet.Height = $hDip + 2
    $btnZoom100.Content = "$([int]([math]::Round($clamped * 100)))%"
    $btnZoomOut.IsEnabled = ($clamped -gt 0.251)
    $btnZoomIn.IsEnabled  = ($clamped -lt 3.999)
}

$btnZoomIn.Add_Click({
    $next = ($script:zoomSteps | Where-Object { $_ -gt ($script:zoomLevel + 0.01) } | Select-Object -First 1)
    if ($null -ne $next) { Set-SheetZoom $next } else { Set-SheetZoom 4.0 }
})

$btnZoomOut.Add_Click({
    $prev = ($script:zoomSteps | Where-Object { $_ -lt ($script:zoomLevel - 0.01) } | Select-Object -Last 1)
    if ($null -ne $prev) { Set-SheetZoom $prev } else { Set-SheetZoom 0.25 }
})

$btnZoom100.Add_Click({
    Set-SheetZoom 1.0
})

$btnZoomFit.Add_Click({
    $availW = $sheetScrollViewer.ViewportWidth - 56.0
    if ($availW -gt 200.0) {
        Set-SheetZoom ($availW / 794.0)
    } else {
        Set-SheetZoom 1.0
    }
})

$sheetScrollViewer.Add_PreviewMouseWheel({
    param($sender, $e)
    if (([System.Windows.Input.Keyboard]::Modifiers -band [System.Windows.Input.ModifierKeys]::Control) -ne 0) {
        $e.Handled = $true
        $factor = if ($e.Delta -gt 0) { 1.15 } else { 1.0 / 1.15 }
        Set-SheetZoom ($script:zoomLevel * $factor)
    }
})

# 17. Initial Load (Instant Pure-Vector Preview + Native Title Bar)
Apply-Language $lang $true
Apply-Theme $isDark
Set-SheetZoom 1.0
Update-SheetView $true

$window.Add_SourceInitialized({
    Set-NativeTitleBarTheme $window $script:isDark
})

$window.Add_Activated({
    Update-CadStatus
})

if ($null -ne $btnRefreshStatus) {
    $btnRefreshStatus.Add_MouseDown({
        Update-CadStatus
    })
}

$window.Add_KeyDown({
    param($sender, $e)
    if ($e.Key -eq [System.Windows.Input.Key]::F12 -or ($e.Key -eq [System.Windows.Input.Key]::L -and ($e.KeyboardDevice.Modifiers -band [System.Windows.Input.ModifierKeys]::Control))) {
        Show-DiagnosticLogs
    }
})

$window.Add_Closed({
    Write-AppLog "INFO " "App" "SWSpec application session closed."
    Stop-PreviewDaemon
    if ($null -ne $script:IpcTimer) {
        try { $script:IpcTimer.Stop() } catch {}
    }
})

$window.Add_Loaded({
    Write-AppLog "INFO " "App" "MainWindow loaded and displayed."
    if ($script:IsSyncDrawingOnlyStartup) {
        try { $window.Hide() } catch {}
    }
    Update-CadStatus

    # IPC Command Listener (Single-instance communication for SolidWorks commands)
    $script:IpcTimer = New-Object System.Windows.Threading.DispatcherTimer
    $script:IpcTimer.Interval = [TimeSpan]::FromMilliseconds(350)
    $script:IpcTimer.Add_Tick({
        try {
            $ipcFile = Join-Path $env:LOCALAPPDATA "SWSpec\ipc_command.json"
            if (Test-Path $ipcFile) {
                $raw = [System.IO.File]::ReadAllText($ipcFile, [System.Text.Encoding]::UTF8)
                try { [System.IO.File]::Delete($ipcFile) } catch {}
                if ($raw) {
                    $ipcCmd = $raw | ConvertFrom-Json
                    Write-AppLog "INFO " "IPC" "Received IPC command: action=$($ipcCmd.action), targetPath=$($ipcCmd.targetPath)"

                    if ($ipcCmd.action -eq "sync-drawing") {
                        # Never restore/activate/focus main SWSpec window during drawing balloon sync
                        Update-CadStatus
                        Invoke-SyncDrawingBalloons ([string]$ipcCmd.targetPath) $true $true | Out-Null
                    } else {
                        if ($window.WindowState -eq [System.Windows.WindowState]::Minimized) {
                            $window.WindowState = [System.Windows.WindowState]::Normal
                        }
                        $window.Activate()
                        $window.Focus()
                        Update-CadStatus

                        if ($ipcCmd.action -eq "load-transfer") {
                            Invoke-LoadCadTransfer $ipcCmd.targetPath
                        } elseif ($ipcCmd.action -eq "read-assembly") {
                            Invoke-ReadFromSolidWorks $ipcCmd.targetPath
                        } elseif ($ipcCmd.action -eq "open-spec" -and $ipcCmd.targetPath -and (Test-Path $ipcCmd.targetPath)) {
                            if ($ipcCmd.targetPath.EndsWith(".json", [System.StringComparison]::OrdinalIgnoreCase) -and ($ipcCmd.targetPath -match "cad_transfer" -or $ipcCmd.targetPath -match "transfer")) {
                                Invoke-LoadCadTransfer $ipcCmd.targetPath
                            } else {
                                try {
                                    Import-SwSpecFile $ipcCmd.targetPath
                                    if ($mainTabs.SelectedItem -eq $tabSheet) { Update-SheetView $true }
                                } catch {
                                    Write-AppLog "ERROR" "IPC" "Failed to open spec file from IPC: $_"
                                }
                            }
                        }
                    }
                }
            }
        } catch {
            Write-AppLog "WARN " "IPC" "Error processing IPC command: $_"
        }
    })
    $script:IpcTimer.Start()

    # Автоматическое считывание сборки при передаче команды из SolidWorks или CLI
    $clArgs = @($script:CommandLineArgs)
    $transferIdx = [array]::IndexOf($clArgs, "--load-transfer")
    if ($transferIdx -ge 0 -and $transferIdx + 1 -lt $clArgs.Count) {
        $tPath = $clArgs[$transferIdx + 1]
        Write-AppLog "INFO " "App" "Auto-loading transfer data as requested by CLI: $tPath"
        $window.Dispatcher.BeginInvoke([Action]{
            Invoke-LoadCadTransfer $tPath
        }, [System.Windows.Threading.DispatcherPriority]::Background)
    } elseif ($clArgs -contains "--read-assembly" -or $clArgs -contains "--from-cad" -or $clArgs -contains "--transfer" -or $script:TargetAssemblyPath) {
        Write-AppLog "INFO " "App" "Auto-reading assembly as requested by command line arguments ($($clArgs -join ' ')), target='$script:TargetAssemblyPath'."
        $window.Dispatcher.BeginInvoke([Action]{
            Invoke-ReadFromSolidWorks $script:TargetAssemblyPath
        }, [System.Windows.Threading.DispatcherPriority]::Background)
    } elseif ($script:RunSyncDrawingOnLoad -or $clArgs -contains "--sync-drawing" -or $clArgs -contains "-sync-drawing" -or $clArgs -contains "/sync-drawing") {
        Write-AppLog "INFO " "App" "Auto-syncing drawing balloons as requested by command line arguments ($($clArgs -join ' ')), target='$($script:TargetDrawingPath)'."
        $window.Dispatcher.BeginInvoke([Action]{
            try {
                try { [SWSpecCadHelper]::ActivateSolidWorksWindow($null) | Out-Null } catch {}
                Invoke-SyncDrawingBalloons $script:TargetDrawingPath $true $true | Out-Null
            } finally {
                if ($script:IsSyncDrawingOnlyStartup) {
                    try { $window.Close() } catch {}
                }
            }
        }, [System.Windows.Threading.DispatcherPriority]::Background)
    }

    if ($script:autoCheckUpdates) {
        Check-ForUpdatesAsync $true
    }
})

# Run Window
$window.ShowDialog() | Out-Null
