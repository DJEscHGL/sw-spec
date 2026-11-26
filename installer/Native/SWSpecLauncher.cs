using System;
using System.Diagnostics;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("SW-Specification")]
[assembly: AssemblyDescription("SW-Specification")]
[assembly: AssemblyProduct("SW-Specification")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]

namespace SWSpec.Launcher
{
    internal static class LauncherLogger
    {
        private static readonly object _syncRoot = new object();
        private const long MaxLogSizeBytes = 5 * 1024 * 1024; // 5 MB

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
            string full = (ex != null) ? message + Environment.NewLine + ex.ToString() : message;
            Write("ERROR", category, full);
        }

        private static string GetLocalDirectory()
        {
            try
            {
                string env = Environment.GetEnvironmentVariable("LOCALAPPDATA");
                if (!string.IsNullOrEmpty(env) && Directory.Exists(env))
                    return env;
                string user = Environment.GetEnvironmentVariable("USERPROFILE");
                if (!string.IsNullOrEmpty(user))
                {
                    string appdata = Path.Combine(user, "AppData", "Local");
                    if (Directory.Exists(appdata)) return appdata;
                }
                return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }
            catch { return null; }
        }

        private static string GetProgramDataDirectory()
        {
            try
            {
                string pd = Environment.GetEnvironmentVariable("ProgramData");
                if (!string.IsNullOrEmpty(pd) && Directory.Exists(pd))
                    return pd;
                return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            }
            catch { return null; }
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
                    string formatted = string.Format("[{0}] [{1}] [P:{2}] [{3}] {4}{5}",
                        timestamp, level, pid, category, message, Environment.NewLine);

                    // 1. LocalAppData
                    try
                    {
                        string local = GetLocalDirectory();
                        if (!string.IsNullOrEmpty(local))
                        {
                            WriteEntry(Path.Combine(local, "SWSpec", "logs"), "launcher.log", formatted);
                        }
                    }
                    catch { }

                    // 2. ProgramData
                    try
                    {
                        string pd = GetProgramDataDirectory();
                        if (!string.IsNullOrEmpty(pd))
                        {
                            WriteEntry(Path.Combine(pd, "SWSpec", "logs"), "launcher.log", formatted);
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
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                string fullPath = Path.Combine(folder, fileName);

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

    static class Program
    {
        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";
        private const string DefaultTitle = "SW-Specification";
        private const string DefaultDescription = "Редактор и генератор спецификаций ГОСТ";

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        private static IntPtr FindExistingAppWindow()
        {
            IntPtr foundHwnd = IntPtr.Zero;
            int currentPid = Process.GetCurrentProcess().Id;
            try
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    System.Text.StringBuilder sb = new System.Text.StringBuilder(512);
                    GetWindowText(hWnd, sb, sb.Capacity);
                    string title = sb.ToString();
                    if (!string.IsNullOrEmpty(title) && title.IndexOf("SW-Specification", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        uint pid = 0;
                        GetWindowThreadProcessId(hWnd, out pid);
                        if (pid == 0 || (int)pid == currentPid) return true;
                        try
                        {
                            Process proc = Process.GetProcessById((int)pid);
                            string pname = proc.ProcessName ?? "";
                            if (pname.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return true;
                            }
                            if (!string.Equals(pname, "SWSpec", StringComparison.OrdinalIgnoreCase) &&
                                pname.IndexOf("powershell", StringComparison.OrdinalIgnoreCase) < 0 &&
                                pname.IndexOf("pwsh", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                return true;
                            }
                        }
                        catch
                        {
                            return true;
                        }
                        foundHwnd = hWnd;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return foundHwnd;
        }

        private static void ActivateWindow(IntPtr hWnd)
        {
            try
            {
                ShowWindow(hWnd, 9); // SW_RESTORE
                BringWindowToTop(hWnd);
                IntPtr foreHwnd = GetForegroundWindow();
                uint forePid;
                uint foreThread = GetWindowThreadProcessId(foreHwnd, out forePid);
                uint currentThread = GetCurrentThreadId();
                if (foreThread != currentThread)
                {
                    AttachThreadInput(currentThread, foreThread, true);
                    SetForegroundWindow(hWnd);
                    AttachThreadInput(currentThread, foreThread, false);
                }
                else
                {
                    SetForegroundWindow(hWnd);
                }
            }
            catch { }
        }

        private static void SendIpcCommand(string[] args)
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string ipcDir = Path.Combine(local, "SWSpec");
                if (!Directory.Exists(ipcDir)) Directory.CreateDirectory(ipcDir);
                string ipcFile = Path.Combine(ipcDir, "ipc_command.json");

                string action = "activate";
                string targetPath = "";

                if (args != null && args.Length > 0)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        string a = args[i];
                        if (string.Equals(a, "--load-transfer", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a, "/load-transfer", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a, "--transfer", StringComparison.OrdinalIgnoreCase))
                        {
                            action = "load-transfer";
                            if (i + 1 < args.Length && !args[i + 1].StartsWith("-") && !args[i + 1].StartsWith("/"))
                            {
                                targetPath = args[++i];
                            }
                        }
                        else if (string.Equals(a, "--read-assembly", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(a, "/read-assembly", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(a, "--from-cad", StringComparison.OrdinalIgnoreCase))
                        {
                            action = "read-assembly";
                            if (i + 1 < args.Length && !args[i + 1].StartsWith("-") && !args[i + 1].StartsWith("/"))
                            {
                                targetPath = args[++i];
                            }
                        }
                        else if (string.Equals(a, "--sync-drawing", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(a, "/sync-drawing", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(a, "-sync-drawing", StringComparison.OrdinalIgnoreCase))
                        {
                            action = "sync-drawing";
                            if (i + 1 < args.Length && !args[i + 1].StartsWith("-") && !args[i + 1].StartsWith("/"))
                            {
                                targetPath = args[++i];
                            }
                        }
                        else if (a.EndsWith(".swspec", StringComparison.OrdinalIgnoreCase) ||
                                 a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        {
                            action = "open-spec";
                            targetPath = a;
                        }
                    }
                }

                string json = string.Format(
                    "{{\r\n  \"timestamp\": \"{0:o}\",\r\n  \"action\": \"{1}\",\r\n  \"targetPath\": \"{2}\"\r\n}}",
                    DateTime.Now, action, targetPath.Replace("\\", "\\\\").Replace("\"", "\\\""));

                string tmpFile = ipcFile + ".tmp";
                File.WriteAllText(tmpFile, json, System.Text.Encoding.UTF8);
                try
                {
                    if (File.Exists(ipcFile)) File.Delete(ipcFile);
                    File.Move(tmpFile, ipcFile);
                }
                catch
                {
                    File.WriteAllText(ipcFile, json, System.Text.Encoding.UTF8);
                    try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
                }
                LauncherLogger.Info("IPC", "Wrote IPC command to " + ipcFile + ": Action=" + action + ", Target=" + targetPath);
            }
            catch (Exception ex)
            {
                LauncherLogger.Error("IPC", "Failed to write IPC command", ex);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { SetCurrentProcessExplicitAppUserModelID("SWSpec.Application"); } catch { }

            LauncherLogger.Info("Launcher", "SWSpec.exe started. Arguments: " + ((args != null && args.Length > 0) ? string.Join(" ", args) : "(none)"));

            if (args != null && args.Length > 0)
            {
                string cmd = args[0].ToLowerInvariant();

                if (cmd == "--logs" || cmd == "/logs" || cmd == "-logs" || cmd == "--log")
                {
                    LauncherLogger.Info("Launcher", "Displaying diagnostic logs requested.");
                    ShowDiagnosticLogs();
                    return 0;
                }

                if (cmd == "--register-addin" || cmd == "/register" || cmd == "-register")
                {
                    LauncherLogger.Info("Launcher", "Add-in registration requested.");
                    string msg;
                    bool ok = RegisterAddIn(out msg);
                    LauncherLogger.Info("Launcher", "Add-in registration outcome: " + ok + " - " + msg);
                    if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
                    {
                        MessageBox.Show(msg, "SW-Specification", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                    }
                    return ok ? 0 : 1;
                }

                if (cmd == "--unregister-addin" || cmd == "/unregister" || cmd == "-unregister")
                {
                    LauncherLogger.Info("Launcher", "Add-in unregistration requested.");
                    string msg;
                    bool ok = UnregisterAddIn(out msg);
                    LauncherLogger.Info("Launcher", "Add-in unregistration outcome: " + ok + " - " + msg);
                    if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
                    {
                        MessageBox.Show(msg, "SW-Specification", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                    }
                    return ok ? 0 : 1;
                }

                if (cmd == "--generate-reg")
                {
                    LauncherLogger.Info("Launcher", "Generating reg scripts.");
                    GenerateRegScripts(AppDomain.CurrentDomain.BaseDirectory);
                    return 0;
                }
            }

            bool isSyncDrawing = HasFlag(args, "--sync-drawing") ||
                                 HasFlag(args, "/sync-drawing") ||
                                 HasFlag(args, "-sync-drawing");

            // Single-Instance Check: If SW-Specification is already running, forward IPC command & bring to front (except --sync-drawing)
            IntPtr existingHwnd = FindExistingAppWindow();
            if (existingHwnd != IntPtr.Zero)
            {
                SendIpcCommand(args);
                if (isSyncDrawing)
                {
                    LauncherLogger.Info("Launcher", "Existing SW-Specification window found (hWnd=0x" + existingHwnd.ToString("X") + "). Forwarded sync-drawing IPC without activating SWSpec window.");
                }
                else
                {
                    LauncherLogger.Info("Launcher", "Existing SW-Specification window found (hWnd=0x" + existingHwnd.ToString("X") + "). Forwarding IPC command and activating.");
                    ActivateWindow(existingHwnd);
                }
                return 0;
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.Combine(baseDir, "SWSpec.App.ps1");
            if (!File.Exists(scriptPath)) scriptPath = Path.Combine(baseDir, "bin\\SWSpec.App.ps1");
            if (!File.Exists(scriptPath)) scriptPath = Path.Combine(baseDir, "..\\..\\SWSpec.App.ps1");
            if (!File.Exists(scriptPath)) scriptPath = Path.Combine(baseDir, "sw-spec\\SWSpec.App.ps1");

            if (!File.Exists(scriptPath))
            {
                LauncherLogger.Error("Launcher", "Main application script not found in: " + baseDir);
                MessageBox.Show("Не найден рабочий скрипт приложения SWSpec.App.ps1:\n" + scriptPath, "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            try { RegisterFileAssociation(baseDir); } catch { }

            try
            {
                Environment.CurrentDirectory = baseDir;
                InitialSessionState iss = InitialSessionState.CreateDefault();
                iss.AuthorizationManager = new AuthorizationManager("SWSpec");

                using (Runspace runspace = RunspaceFactory.CreateRunspace(iss))
                {
                    runspace.ApartmentState = System.Threading.ApartmentState.STA;
                    runspace.ThreadOptions = PSThreadOptions.UseCurrentThread;
                    runspace.Open();

                    using (System.Management.Automation.PowerShell ps = System.Management.Automation.PowerShell.Create())
                    {
                        ps.Runspace = runspace;
                        ps.AddCommand(scriptPath);
                        if (args != null)
                        {
                            for (int i = 0; i < args.Length; i++)
                            {
                                ps.AddArgument(args[i]);
                            }
                        }

                        LauncherLogger.Info("Launcher", "Executing SWSpec.App.ps1 in-process via native host. PID=" + Process.GetCurrentProcess().Id);
                        ps.Invoke();

                        if (ps.HadErrors && ps.Streams != null && ps.Streams.Error != null && ps.Streams.Error.Count > 0)
                        {
                            System.Text.StringBuilder errSb = new System.Text.StringBuilder();
                            foreach (ErrorRecord er in ps.Streams.Error)
                            {
                                if (er != null)
                                {
                                    errSb.AppendLine(er.ToString());
                                    if (!string.IsNullOrEmpty(er.ScriptStackTrace))
                                    {
                                        errSb.AppendLine(er.ScriptStackTrace);
                                    }
                                }
                            }
                            string errText = errSb.ToString().Trim();
                            if (!string.IsNullOrEmpty(errText))
                            {
                                LauncherLogger.Error("Launcher", "Runtime error in SWSpec.App.ps1:\r\n" + errText);
                                MessageBox.Show("Ошибка выполнения SW-Specification:\n\n" + errText, "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Error);
                                return 1;
                            }
                        }

                        try
                        {
                            object lastExit = runspace.SessionStateProxy.GetVariable("LASTEXITCODE");
                            if (lastExit is int && (int)lastExit != 0)
                            {
                                return (int)lastExit;
                            }
                        }
                        catch { }
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                LauncherLogger.Error("Launcher", "Failed to execute SWSpec.App.ps1 in-process", ex);
                MessageBox.Show("Ошибка запуска SW-Specification:\n" + ex.Message, "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        public static void ShowDiagnosticLogs()
        {
            string localLogs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec", "logs");
            string pdLogs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SWSpec", "logs");

            string targetDir = Directory.Exists(localLogs) ? localLogs : (Directory.Exists(pdLogs) ? pdLogs : null);
            if (targetDir != null)
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + targetDir + "\"") { UseShellExecute = true }); } catch { }
            }

            string logToOpen = null;
            string[] candidates = new string[]
            {
                Path.Combine(localLogs, "addin.log"),
                Path.Combine(pdLogs, "addin.log"),
                Path.Combine(localLogs, "app.log"),
                Path.Combine(pdLogs, "app.log"),
                Path.Combine(localLogs, "launcher.log"),
                Path.Combine(pdLogs, "launcher.log")
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    logToOpen = path;
                    break;
                }
            }

            if (logToOpen != null)
            {
                try { Process.Start(new ProcessStartInfo("notepad.exe", "\"" + logToOpen + "\"") { UseShellExecute = true }); } catch { }
            }
            else
            {
                MessageBox.Show("Файлы журнала пока не созданы.\nОжидаемый каталог:\n" + (targetDir != null ? targetDir : localLogs), "SW-Спецификация", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        public static bool RegisterAddIn(out string message)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string dllPath = Path.Combine(baseDir, "SWSpec.AddIn.dll");
                if (!File.Exists(dllPath))
                {
                    dllPath = Path.Combine(baseDir, "SWSpec.AddIn.comhost.dll");
                }

                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string regasm = Path.Combine(windir, "Microsoft.NET", "Framework64", "v4.0.30319", "regasm.exe");
                if (!File.Exists(regasm))
                {
                    regasm = Path.Combine(windir, "Microsoft.NET", "Framework", "v4.0.30319", "regasm.exe");
                }

                if (File.Exists(regasm) && File.Exists(dllPath))
                {
                    try
                    {
                        string tlb = Path.ChangeExtension(dllPath, ".tlb");
                        ProcessStartInfo psi = new ProcessStartInfo
                        {
                            FileName = regasm,
                            Arguments = "/codebase /tlb:\"" + tlb + "\" /silent \"" + dllPath + "\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using (Process p = Process.Start(psi))
                        {
                            if (p != null) p.WaitForExit(10000);
                        }
                    }
                    catch (Exception exRegasm)
                    {
                        LauncherLogger.Warn("Registry", "regasm execution threw: " + exRegasm.Message);
                    }
                }

                string codebaseUri = "file:///" + dllPath.Replace('\\', '/');

                Action<RegistryHive> registerHive = (hive) =>
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                        {
                            using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}"))
                            {
                                if (key != null)
                                {
                                    key.SetValue("", 1, RegistryValueKind.DWord);
                                    key.SetValue("Title", DefaultTitle, RegistryValueKind.String);
                                    key.SetValue("Description", DefaultDescription, RegistryValueKind.String);
                                }
                            }

                            using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddInsStartup\{" + AddInGuid + "}"))
                            {
                                if (key != null)
                                {
                                    key.SetValue("", 1, RegistryValueKind.DWord);
                                }
                            }

                            using (RegistryKey key = baseKey.CreateSubKey(@"Software\Classes\CLSID\{" + AddInGuid + "}"))
                            {
                                if (key != null)
                                {
                                    key.SetValue("", "SWSpec.AddIn.SwAddin");
                                    using (RegistryKey cat = key.CreateSubKey(@"Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}")) { }

                                    using (RegistryKey inproc = key.CreateSubKey("InprocServer32"))
                                    {
                                        if (inproc != null)
                                        {
                                            inproc.SetValue("", "mscoree.dll");
                                            inproc.SetValue("ThreadingModel", "Both");
                                            inproc.SetValue("Class", "SWSpec.AddIn.SwAddin");
                                            inproc.SetValue("Assembly", "SWSpec.AddIn, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null");
                                            inproc.SetValue("RuntimeVersion", "v4.0.30319");
                                            inproc.SetValue("CodeBase", codebaseUri);
                                        }
                                    }

                                    using (RegistryKey progId = key.CreateSubKey("ProgId"))
                                    {
                                        if (progId != null) progId.SetValue("", "SWSpec.AddIn");
                                    }
                                }
                            }

                            using (RegistryKey progIdKey = baseKey.CreateSubKey(@"Software\Classes\SWSpec.AddIn\CLSID"))
                            {
                                if (progIdKey != null) progIdKey.SetValue("", "{" + AddInGuid + "}");
                            }
                        }
                    }
                    catch (Exception exHive)
                    {
                        LauncherLogger.Warn("Registry", "Error registering in hive " + hive + ": " + exHive.Message);
                    }
                };

                registerHive(RegistryHive.CurrentUser);
                registerHive(RegistryHive.LocalMachine);

                message = "Плагин SW-Specification успешно зарегистрирован в SolidWorks.";
                return true;
            }
            catch (Exception ex)
            {
                message = "Ошибка регистрации плагина: " + ex.Message;
                LauncherLogger.Error("Registry", "RegisterAddIn failed", ex);
                return false;
            }
        }

        public static bool UnregisterAddIn(out string message)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                {
                    baseKey.DeleteSubKeyTree(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}", false);
                    using (RegistryKey startup = baseKey.OpenSubKey(@"Software\SolidWorks\AddInsStartup", true))
                    {
                        if (startup != null) startup.DeleteValue("{" + AddInGuid + "}", false);
                    }
                    baseKey.DeleteSubKeyTree(@"Software\Classes\CLSID\{" + AddInGuid + "}", false);
                }

                try
                {
                    using (RegistryKey baseHklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    {
                        baseHklm.DeleteSubKeyTree(@"SOFTWARE\SolidWorks\AddIns\{" + AddInGuid + "}", false);
                    }
                }
                catch { }

                message = "Плагин SW-Specification успешно удален из SolidWorks.";
                return true;
            }
            catch (Exception ex)
            {
                message = "Ошибка удаления плагина: " + ex.Message;
                LauncherLogger.Error("Registry", "UnregisterAddIn failed", ex);
                return false;
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        public static void RegisterFileAssociation(string baseDir)
        {
            try
            {
                string exePath = Path.Combine(baseDir, "SWSpec.exe");
                string icoPath = Path.Combine(baseDir, "SWSpec.ico");
                if (!File.Exists(icoPath))
                {
                    icoPath = Path.Combine(baseDir, "src\\SWSpec.UI\\Assets\\Icons\\SWSpec.ico");
                }

                using (RegistryKey classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
                {
                    if (classes != null)
                    {
                        using (RegistryKey ext = classes.CreateSubKey(".swspec"))
                        {
                            if (ext != null) ext.SetValue("", "SWSpec.Document");
                        }
                        using (RegistryKey doc = classes.CreateSubKey("SWSpec.Document"))
                        {
                            if (doc != null)
                            {
                                doc.SetValue("", "Спецификация изделия (SW-Specification)");
                                using (RegistryKey icon = doc.CreateSubKey("DefaultIcon"))
                                {
                                    if (icon != null) icon.SetValue("", icoPath + ",0");
                                }
                                using (RegistryKey cmd = doc.CreateSubKey(@"shell\open\command"))
                                {
                                    if (cmd != null) cmd.SetValue("", "\"" + exePath + "\" \"%1\"");
                                }
                            }
                        }
                    }
                }
                SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                LauncherLogger.Warn("Registry", "Failed to register .swspec file association: " + ex.Message);
            }
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static void GenerateRegScripts(string outDir)
        {
            string dllPath = Path.GetFullPath(Path.Combine(outDir, "SWSpec.AddIn.dll"));
            string codebase = "file:///" + dllPath.Replace('\\', '/');
            string install = "Windows Registry Editor Version 5.00\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\SolidWorks\\AddIns\\{" + AddInGuid + "}]\r\n" +
                "@=dword:00000001\r\n" +
                "\"Title\"=\"" + DefaultTitle + "\"\r\n" +
                "\"Description\"=\"" + DefaultDescription + "\"\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\SolidWorks\\AddInsStartup\\{" + AddInGuid + "}]\r\n" +
                "@=dword:00000001\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\Classes\\CLSID\\{" + AddInGuid + "}]\r\n" +
                "@=\"SWSpec.AddIn.SwAddin\"\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\Classes\\CLSID\\{" + AddInGuid + "}\\InprocServer32]\r\n" +
                "@=\"mscoree.dll\"\r\n" +
                "\"ThreadingModel\"=\"Both\"\r\n" +
                "\"Class\"=\"SWSpec.AddIn.SwAddin\"\r\n" +
                "\"Assembly\"=\"SWSpec.AddIn, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null\"\r\n" +
                "\"RuntimeVersion\"=\"v4.0.30319\"\r\n" +
                "\"CodeBase\"=\"" + codebase + "\"\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\Classes\\CLSID\\{" + AddInGuid + "}\\ProgId]\r\n" +
                "@=\"SWSpec.AddIn\"\r\n\r\n" +
                "[HKEY_CURRENT_USER\\Software\\Classes\\SWSpec.AddIn\\CLSID]\r\n" +
                "@=\"{" + AddInGuid + "}\"\r\n";

            string uninstall = "Windows Registry Editor Version 5.00\r\n\r\n" +
                "[-HKEY_CURRENT_USER\\Software\\SolidWorks\\AddIns\\{" + AddInGuid + "}]\r\n" +
                "[-HKEY_CURRENT_USER\\Software\\SolidWorks\\AddInsStartup\\{" + AddInGuid + "}]\r\n" +
                "[-HKEY_CURRENT_USER\\Software\\Classes\\CLSID\\{" + AddInGuid + "}]\r\n" +
                "[-HKEY_CURRENT_USER\\Software\\Classes\\SWSpec.AddIn]\r\n";

            File.WriteAllText(Path.Combine(outDir, "install_addin.reg"), install);
            File.WriteAllText(Path.Combine(outDir, "uninstall_addin.reg"), uninstall);
        }
    }
}
