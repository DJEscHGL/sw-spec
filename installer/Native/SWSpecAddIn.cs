using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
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
    public interface ISWSpecAddIn
    {
        bool IsLoaded();
        string GetVersion();
        void TransferToSpecification();
        string GetAssemblySnapshotJson();
    }

    [Guid("4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    [ProgId("SWSpec.AddIn")]
    public class SwAddin : ISwAddin, ISWSpecAddIn
    {
        private const int CommandGroupId = 2027; // Инкремент для сброса устаревшего кэша команд в SolidWorks
        private ISldWorks _swApp;
        private ICommandManager _cmdMgr;
        private int _cookie;

        public bool IsLoaded() { return true; }
        public string GetVersion() { return "1.0.0"; }
        public void TransferToSpecification() { TransferDataToSpecification(); }

        public string GetAssemblySnapshotJson()
        {
            try
            {
                if (_swApp == null) return string.Empty;
                ModelDoc2 doc = _swApp.IActiveDoc2;
                if (doc == null) doc = _swApp.ActiveDoc as ModelDoc2;
                if (doc == null)
                {
                    object[] docs = _swApp.GetDocuments() as object[];
                    if (docs != null)
                    {
                        foreach (object d in docs)
                        {
                            ModelDoc2 md = d as ModelDoc2;
                            if (md != null && md.GetType() == 2) { doc = md; break; }
                        }
                    }
                }
                if (doc == null) return string.Empty;
                return ExtractAssemblySnapshotJson(doc);
            }
            catch (Exception ex)
            {
                AddInLogger.Error("AddIn", "GetAssemblySnapshotJson failed: " + ex.Message, ex);
                return string.Empty;
            }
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
                        }
                    }
                    string dir = AddInLogger.PrimaryLogDirectory;
                    if (!string.IsNullOrEmpty(dir))
                    {
                        File.WriteAllText(Path.Combine(dir, "addin.active"), "PID:" + Process.GetCurrentProcess().Id + " TIME:" + DateTime.Now.ToString("o"));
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

                ModelDoc2 doc = _swApp.IActiveDoc2;
                if (doc == null) doc = _swApp.ActiveDoc as ModelDoc2;
                if (doc == null)
                {
                    try
                    {
                        object[] docs = _swApp.GetDocuments() as object[];
                        if (docs != null)
                        {
                            foreach (object d in docs)
                            {
                                ModelDoc2 md = d as ModelDoc2;
                                if (md != null && md.GetType() == 2) // swDocASSEMBLY
                                {
                                    doc = md;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                }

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

                string transferJson = ExtractAssemblySnapshotJson(doc);
                File.WriteAllText(transferPath, transferJson, System.Text.Encoding.UTF8);
                AddInLogger.Info("AddIn", "Successfully extracted and saved assembly snapshot to: " + transferPath);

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

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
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

        private string ExtractAssemblySnapshotJson(ModelDoc2 doc)
        {
            StringBuilder sb = new StringBuilder();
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
                if (raw != null) cfgs.AddRange(raw);
            } catch { }
            if (cfgs.Count == 0 && !string.IsNullOrEmpty(activeCfg)) cfgs.Add(activeCfg);

            string rootName = GetPropVal(doc, activeCfg, "Наименование");
            if (string.IsNullOrEmpty(rootName)) rootName = GetPropVal(doc, activeCfg, "Name");

            string rootDesig = GetPropVal(doc, activeCfg, "Обозначение");
            if (string.IsNullOrEmpty(rootDesig)) rootDesig = GetPropVal(doc, activeCfg, "Designation");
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

            string rootFormat = GetPropVal(doc, activeCfg, "Формат");
            if (string.IsNullOrEmpty(rootFormat)) rootFormat = GetPropVal(doc, activeCfg, "Format");

            // Попытка уточнить формат по открытому или сопутствующему чертежу .slddrw
            if ((string.IsNullOrEmpty(rootFormat) || rootFormat == "A3") && !string.IsNullOrEmpty(asmPath))
            {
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
                                if (!string.IsNullOrEmpty(df)) { rootFormat = df; break; }
                            }
                        }
                    }

                    // Если через candDrw не найден, проверяем среди всех открытых чертежей в SolidWorks
                    if ((string.IsNullOrEmpty(rootFormat) || rootFormat == "A3") && _swApp != null)
                    {
                        object[] openDocs = _swApp.GetDocuments() as object[];
                        if (openDocs != null)
                        {
                            for (int od = 0; od < openDocs.Length; od++)
                            {
                                ModelDoc2 d = openDocs[od] as ModelDoc2;
                                if (d != null && d.GetType() == 3) // swDocDRAWING = 3
                                {
                                    string dPath = d.GetPathName();
                                    string dTitle = d.GetTitle();
                                    if ((!string.IsNullOrEmpty(dPath) && dPath.IndexOf(fn, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                        (!string.IsNullOrEmpty(dTitle) && dTitle.IndexOf(fn, StringComparison.OrdinalIgnoreCase) >= 0))
                                    {
                                        string df = GetPropVal(d, "", "Формат");
                                        if (string.IsNullOrEmpty(df)) df = GetPropVal(d, "", "Format");
                                        if (!string.IsNullOrEmpty(df)) { rootFormat = df; break; }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(rootFormat)) rootFormat = "A3";

            string swVer = "";
            try { swVer = _swApp.RevisionNumber(); } catch { }

            sb.Append("{\r\n");
            sb.AppendFormat("  \"FilePath\": \"{0}\",\r\n", EscapeJson(asmPath));
            sb.AppendFormat("  \"Designation\": \"{0}\",\r\n", EscapeJson(rootDesig));
            sb.AppendFormat("  \"Name\": \"{0}\",\r\n", EscapeJson(rootName));
            sb.AppendFormat("  \"Format\": \"{0}\",\r\n", EscapeJson(rootFormat));
            sb.AppendFormat("  \"ActiveConfiguration\": \"{0}\",\r\n", EscapeJson(activeCfg));
            sb.AppendFormat("  \"SolidWorksVersion\": \"{0}\",\r\n", EscapeJson(swVer));
            sb.Append("  \"Configurations\": [");
            for (int i = 0; i < cfgs.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.AppendFormat("\"{0}\"", EscapeJson(cfgs[i]));
            }
            sb.Append("],\r\n");
            sb.Append("  \"Components\": [\r\n");

            AssemblyDoc asm = doc as AssemblyDoc;
            if (asm != null)
            {
                object[] comps = null;
                try { comps = asm.GetComponents(true) as object[]; } catch { }
                if (comps != null)
                {
                    bool firstComp = true;
                    foreach (object c in comps)
                    {
                        Component2 comp = c as Component2;
                        if (comp == null) continue;

                        bool isEnv = false;
                        try { isEnv = comp.IsEnvelope(); } catch { }
                        bool isSupp = false;
                        try { isSupp = (comp.GetSuppression2() == 0); } catch { }
                        bool isExcl = false;
                        try { isExcl = comp.ExcludeFromBOM; } catch { }

                        string cPath = "";
                        try { cPath = comp.GetPathName(); } catch { }
                        string cCfg = "";
                        try { cCfg = comp.ReferencedConfiguration; } catch { }
                        string cName2 = "";
                        try { cName2 = comp.Name2; } catch { }
                        string cFileNoExt = !string.IsNullOrEmpty(cPath) ? Path.GetFileNameWithoutExtension(cPath) : cName2;

                        string cFmt = "", cDesig = "", cName = "", cNote = "", cSec = "";
                        bool fnAsName = false, isTb = false;

                        ModelDoc2 cModel = null;
                        try { cModel = comp.GetModelDoc2() as ModelDoc2; } catch { }

                        if (cModel != null && !isEnv && !isSupp && !isExcl)
                        {
                            cFmt = GetPropVal(cModel, cCfg, "Формат");
                            if (string.IsNullOrEmpty(cFmt)) cFmt = GetPropVal(cModel, cCfg, "Format");

                            cDesig = GetPropVal(cModel, cCfg, "Обозначение");
                            if (string.IsNullOrEmpty(cDesig)) cDesig = GetPropVal(cModel, cCfg, "Designation");

                            cName = GetPropVal(cModel, cCfg, "Наименование");
                            if (string.IsNullOrEmpty(cName)) cName = GetPropVal(cModel, cCfg, "Name");

                            cNote = GetPropVal(cModel, cCfg, "Примечание");
                            if (string.IsNullOrEmpty(cNote)) cNote = GetPropVal(cModel, cCfg, "Note");

                            cSec = GetPropVal(cModel, cCfg, "Раздел");
                            if (string.IsNullOrEmpty(cSec)) cSec = GetPropVal(cModel, cCfg, "Section");

                            string fnFlag = GetPropVal(cModel, cCfg, "file_name_as_product_name").ToLowerInvariant();
                            fnAsName = (fnFlag == "да" || fnFlag == "yes" || fnFlag == "true" || fnFlag == "1");

                            string fastFlag = GetPropVal(cModel, cCfg, "IsFastener").ToLowerInvariant();
                            string tbType = GetPropVal(cModel, cCfg, "SwToolboxPartType");
                            string lowPath = (cPath != null ? cPath : "").ToLowerInvariant();
                            isTb = (fastFlag == "1" || fastFlag == "yes" || fastFlag == "true" || fastFlag == "да" ||
                                    !string.IsNullOrEmpty(tbType) || lowPath.Contains("toolbox") || lowPath.Contains("browser data"));

                            if (string.IsNullOrEmpty(cSec))
                            {
                                if (isTb) cSec = "Стандартные изделия";
                                else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) cSec = "Сборочные единицы";
                                else if (!string.IsNullOrEmpty(cPath) && cPath.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase)) cSec = "Детали";
                            }
                        }

                        if (!firstComp) sb.Append(",\r\n");
                        firstComp = false;

                        sb.Append("    {\r\n");
                        sb.AppendFormat("      \"FilePath\": \"{0}\",\r\n", EscapeJson(cPath));
                        sb.AppendFormat("      \"FileNameWithoutExt\": \"{0}\",\r\n", EscapeJson(cFileNoExt));
                        sb.AppendFormat("      \"Configuration\": \"{0}\",\r\n", EscapeJson(cCfg));
                        sb.AppendFormat("      \"Format\": \"{0}\",\r\n", EscapeJson(cFmt));
                        sb.AppendFormat("      \"Designation\": \"{0}\",\r\n", EscapeJson(cDesig));
                        sb.AppendFormat("      \"Name\": \"{0}\",\r\n", EscapeJson(cName));
                        sb.AppendFormat("      \"Note\": \"{0}\",\r\n", EscapeJson(cNote));
                        sb.AppendFormat("      \"SectionRaw\": \"{0}\",\r\n", EscapeJson(cSec));
                        sb.Append("      \"Quantity\": 1,\r\n");
                        sb.AppendFormat("      \"IsEnvelope\": {0},\r\n", isEnv ? "true" : "false");
                        sb.AppendFormat("      \"IsSuppressed\": {0},\r\n", isSupp ? "true" : "false");
                        sb.AppendFormat("      \"IsExcludedFromBom\": {0},\r\n", isExcl ? "true" : "false");
                        sb.AppendFormat("      \"IsToolbox\": {0},\r\n", isTb ? "true" : "false");
                        sb.AppendFormat("      \"FileNameAsProductName\": {0}\r\n", fnAsName ? "true" : "false");
                        sb.Append("    }");
                    }
                }
            }

            sb.Append("\r\n  ]\r\n}");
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

                if (doc == null || doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                {
                    AddInLogger.Info("AddIn", "ActiveDoc is not a drawing (.slddrw). Type=" + (doc != null ? doc.GetType().ToString() : "null"));
                    MessageBox.Show(
                        "Для расстановки позиций переключитесь на окно чертежа SolidWorks (.slddrw).",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                string drawingPath = doc.GetPathName();
                AddInLogger.Info("AddIn", "Target drawing for BOM positions: " + drawingPath);

                string exe = FindSWSpecExe();
                AddInLogger.Info("AddIn", "SWSpec.exe path: " + (exe != null ? exe : "NOT FOUND"));

                if (!string.IsNullOrEmpty(exe))
                {
                    string args = !string.IsNullOrEmpty(drawingPath) ? "--sync-drawing \"" + drawingPath + "\"" : "--sync-drawing";
                    ProcessStartInfo psi = new ProcessStartInfo(exe, args)
                    {
                        WorkingDirectory = Path.GetDirectoryName(exe)
                    };
                    Process p = Process.Start(psi);
                    AddInLogger.Info("AddIn", "Process started with --sync-drawing. PID=" + (p != null ? p.Id : -1));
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
