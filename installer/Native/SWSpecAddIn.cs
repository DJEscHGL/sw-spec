using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SWSpec.AddIn
{
    /// <summary>
    /// Официальный COM-интерфейс надстроек SolidWorks (версии 2020-2026+).
    /// Строго IUnknown vtable (соответствие SolidWorks.Interop.swpublished.dll).
    /// </summary>
    [ComImport]
    [Guid("DA306A0D-EAC5-4406-8610-B1DA805D9270")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISwAddin
    {
        bool ConnectToSW([MarshalAs(UnmanagedType.IDispatch)] object ThisSW, int Cookie);
        bool DisconnectFromSW();
    }

    [Guid("4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    [ProgId("SWSpec.AddIn")]
    public class SwAddin : ISwAddin
    {
        private const int CommandGroupId = 2026;
        private object _swApp;
        private object _cmdMgr;
        private int _cookie;

        public SwAddin()
        {
            Log("SwAddin COM instance created.");
        }

        private static void Log(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [SWSpecAddIn] " + msg + Environment.NewLine;
            // 1. Try assembly directory
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(SwAddin).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir) && Directory.Exists(asmDir))
                    File.AppendAllText(Path.Combine(asmDir, "addin.log"), line);
            }
            catch { }

            // 2. Try ProgramData (всегда доступен всем процессам)
            try
            {
                string pd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SWSpec");
                if (!Directory.Exists(pd)) Directory.CreateDirectory(pd);
                File.AppendAllText(Path.Combine(pd, "addin.log"), line);
            }
            catch { }

            // 3. Try User Profile LocalAppData
            try
            {
                string user = Environment.GetEnvironmentVariable("USERPROFILE");
                if (!string.IsNullOrEmpty(user))
                {
                    string dir = Path.Combine(user, "AppData", "Local", "SWSpec");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "addin.log"), line);
                }
            }
            catch { }
        }

        [ComRegisterFunction]
        public static void RegisterFunction(Type t)
        {
            try
            {
                string clsid = t.GUID.ToString("B");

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
                catch { }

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
                catch { }
            }
            catch { }
        }

        [ComUnregisterFunction]
        public static void UnregisterFunction(Type t)
        {
            try
            {
                string clsid = t.GUID.ToString("B");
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
            }
            catch { }
        }

        public bool ConnectToSW([MarshalAs(UnmanagedType.IDispatch)] object ThisSW, int Cookie)
        {
            Log("ConnectToSW called: Cookie=" + Cookie + ", ThisSW=" + (ThisSW != null ? "Not-Null" : "NULL"));
            _swApp = ThisSW;
            _cookie = Cookie;
            if (_swApp == null)
            {
                Log("ConnectToSW aborted: _swApp is null.");
                return false;
            }

            try
            {
                dynamic sw = _swApp;

                // 1. Регистрация интерфейса обратных вызовов
                try
                {
                    bool cbRes = sw.SetAddinCallbackInfo2(0L, this, _cookie);
                    Log("SetAddinCallbackInfo2 result: " + cbRes);
                }
                catch (Exception exCb2)
                {
                    Log("SetAddinCallbackInfo2 threw: " + exCb2.Message + ", trying SetAddinCallbackInfo...");
                    try
                    {
                        bool cbRes1 = sw.SetAddinCallbackInfo(0, this, _cookie);
                        Log("SetAddinCallbackInfo result: " + cbRes1);
                    }
                    catch (Exception exCb1)
                    {
                        Log("SetAddinCallbackInfo threw: " + exCb1.Message);
                    }
                }

                // 2. Получение диспетчера команд
                dynamic mgr = sw.GetCommandManager(_cookie);
                _cmdMgr = mgr;
                Log("GetCommandManager returned: " + (mgr != null ? "Valid" : "NULL"));

                if (mgr != null)
                {
                    // В SolidWorks API Title задается как "SW-Спецификация" (без префикса меню).
                    // Свойство HasMenu = true автоматически размещает подменю в системном меню "Инструменты".
                    int errors = 0;
                    dynamic cmdGroup = mgr.CreateCommandGroup2(
                        CommandGroupId,
                        "SW-Спецификация",
                        "Редактор и генератор спецификаций",
                        "Редактор и генератор спецификаций ГОСТ",
                        -1,
                        true,
                        ref errors);

                    Log("CreateCommandGroup2 returned: " + (cmdGroup != null ? "Valid" : "NULL") + ", errors=" + errors);

                    if (cmdGroup != null)
                    {
                        cmdGroup.HasMenu = true;
                        cmdGroup.HasToolbar = false;

                        int c1 = cmdGroup.AddCommandItem2(
                            "Открыть спецификацию...",
                            -1,
                            "Открыть или создать спецификацию для активного документа",
                            "Открыть спецификацию",
                            -1,
                            "OpenSpecification",
                            "", // Без EnableMethod для исключения CHECKS_ENABLE сбоев
                            1,
                            1); // swMenuItem = 1
                        Log("AddCommandItem2(OpenSpecification) returned: " + c1);

                        int c2 = cmdGroup.AddCommandItem2(
                            "Обновить позиции в чертеже",
                            -1,
                            "Расставить или обновить позиции в активном чертеже",
                            "Обновить позиции в чертеже",
                            -1,
                            "UpdateBOMPositions",
                            "", // Без EnableMethod для исключения CHECKS_ENABLE сбоев
                            2,
                            1); // swMenuItem = 1
                        Log("AddCommandItem2(UpdateBOMPositions) returned: " + c2);

                        bool act = cmdGroup.Activate();
                        Log("cmdGroup.Activate returned: " + act);
                    }
                }

                Log("ConnectToSW SUCCESS.");
                return true;
            }
            catch (Exception ex)
            {
                Log("EXCEPTION in ConnectToSW: " + ex.ToString());
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            Log("DisconnectFromSW called.");
            try
            {
                if (_cmdMgr != null)
                {
                    dynamic mgr = _cmdMgr;
                    mgr.RemoveCommandGroup2(CommandGroupId, true);
                    _cmdMgr = null;
                }

                _swApp = null;
                GC.Collect();
                Log("DisconnectFromSW completed.");
                return true;
            }
            catch (Exception ex)
            {
                Log("EXCEPTION in DisconnectFromSW: " + ex.Message);
                return false;
            }
        }

        public void OpenSpecification()
        {
            try
            {
                string exe = FindSWSpecExe();
                if (!string.IsNullOrEmpty(exe))
                {
                    Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
                }
                else
                {
                    MessageBox.Show(
                        "Исполняемый файл SWSpec.exe не найден.\nПроверьте установку программы в C:\\Program Files\\SWSpec",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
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
                if (_swApp == null) return;
                dynamic sw = _swApp;
                dynamic doc = sw.ActiveDoc;
                if (doc == null || (int)doc.GetType() != 3) // swDocDRAWING = 3
                {
                    MessageBox.Show(
                        "Для расстановки позиций переключитесь на окно чертежа SolidWorks (.slddrw).",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                string exe = FindSWSpecExe();
                if (!string.IsNullOrEmpty(exe))
                {
                    Process.Start(new ProcessStartInfo(exe, "--sync-drawing") { WorkingDirectory = Path.GetDirectoryName(exe) });
                }
                else
                {
                    MessageBox.Show(
                        "Исполняемый файл SWSpec.exe не найден.\nПроверьте установку программы в C:\\Program Files\\SWSpec",
                        "SW-Спецификация",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Ошибка расстановки позиций: " + ex.Message,
                    "SW-Спецификация",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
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
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string path = Path.Combine(pf, "SWSpec", "SWSpec.exe");
                if (File.Exists(path)) return path;
            }
            catch { }

            try
            {
                string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec", "SWSpec.exe");
                if (File.Exists(local)) return local;
            }
            catch { }

            return null;
        }
    }
}
