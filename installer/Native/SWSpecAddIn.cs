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
    /// </summary>
    [ComImport]
    [Guid("DA306A0D-EAC5-4406-8610-B1DA805D9270")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface ISwAddin
    {
        [DispId(1)]
        bool ConnectToSW([MarshalAs(UnmanagedType.IDispatch)] object ThisSW, int Cookie);

        [DispId(2)]
        bool DisconnectFromSW();
    }

    [Guid("4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10")]
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    [ProgId("SWSpec.AddIn")]
    public class SwAddin : ISwAddin
    {
        private const int CommandGroupId = 1050;
        private object _swApp;
        private object _cmdMgr;
        private int _cookie;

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

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            _swApp = ThisSW;
            _cookie = Cookie;
            if (_swApp == null) return false;

            try
            {
                dynamic sw = _swApp;
                sw.SetAddinCallbackInfo2(0, this, _cookie);

                dynamic mgr = sw.GetCommandManager(_cookie);
                _cmdMgr = mgr;

                if (mgr != null)
                {
                    int errors = 0;
                    dynamic cmdGroup = mgr.CreateCommandGroup2(
                        CommandGroupId,
                        "SW-Спецификация",
                        "Команды управления спецификацией",
                        "Редактор и генератор спецификаций",
                        -1,
                        true,
                        ref errors);

                    if (cmdGroup != null)
                    {
                        cmdGroup.HasMenu = true;
                        cmdGroup.HasToolbar = false;

                        string lang = "russian";
                        try
                        {
                            lang = (string)sw.GetCurrentLanguage();
                        }
                        catch { }

                        string toolsMenuName = (lang != null && lang.IndexOf("russ", StringComparison.OrdinalIgnoreCase) >= 0)
                            ? "Инструменты"
                            : "Tools";

                        try
                        {
                            cmdGroup.MenuParentLabel = toolsMenuName;
                            cmdGroup.MenuPosition = -1;
                        }
                        catch { }

                        cmdGroup.AddCommandItem2(
                            "Открыть спецификацию...",
                            -1,
                            "Открыть или создать спецификацию для активного документа",
                            "Открыть спецификацию",
                            0,
                            "OpenSpecification",
                            "EnableForAssemblyOrDrawing",
                            1,
                            1); // swMenuItem = 1

                        cmdGroup.AddCommandItem2(
                            "Обновить позиции в чертеже",
                            -1,
                            "Расставить или обновить позиции в активном чертеже",
                            "Обновить позиции в чертеже",
                            1,
                            "UpdateBOMPositions",
                            "EnableForDrawing",
                            2,
                            1); // swMenuItem = 1

                        cmdGroup.Activate();
                    }
                }

                // Регистрация выпадающего меню под «Инструменты -> SW-Спецификация»
                try
                {
                    string lang = "russian";
                    try { lang = (string)sw.GetCurrentLanguage(); } catch { }
                    string toolsMenuName = (lang != null && lang.IndexOf("russ", StringComparison.OrdinalIgnoreCase) >= 0) ? "Инструменты" : "Tools";
                    string menuPrefix = toolsMenuName + "/SW-Спецификация/";

                    int[] docTypes = new int[] { 0, 1, 2, 3 };
                    foreach (int dt in docTypes)
                    {
                        try
                        {
                            sw.AddMenuItem5(
                                dt,
                                _cookie,
                                menuPrefix + "Открыть спецификацию...@Инструменты",
                                -1,
                                "OpenSpecification",
                                "EnableForAssemblyOrDrawing",
                                "Открыть или создать спецификацию",
                                "");

                            if (dt == 0 || dt == 3)
                            {
                                sw.AddMenuItem5(
                                    dt,
                                    _cookie,
                                    menuPrefix + "Обновить позиции в чертеже@Инструменты",
                                    -1,
                                    "UpdateBOMPositions",
                                    "EnableForDrawing",
                                    "Обновить позиции в активном чертеже",
                                    "");
                            }
                        }
                        catch { }
                    }
                }
                catch { }

                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool DisconnectFromSW()
        {
            try
            {
                if (_cmdMgr != null)
                {
                    dynamic mgr = _cmdMgr;
                    mgr.RemoveCommandGroup2(CommandGroupId, true);
                    _cmdMgr = null;
                }

                if (_swApp != null)
                {
                    dynamic sw = _swApp;
                    try
                    {
                        int[] docTypes = new int[] { 0, 1, 2, 3 };
                        foreach (int dt in docTypes)
                        {
                            sw.RemoveMenuPopupItem2(dt, _cookie, "Инструменты/SW-Спецификация", "");
                            sw.RemoveMenuPopupItem2(dt, _cookie, "Tools/SW-Спецификация", "");
                        }
                    }
                    catch { }
                }

                _swApp = null;
                GC.Collect();
                return true;
            }
            catch
            {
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
            try
            {
                if (_swApp == null) return 1;
                dynamic sw = _swApp;
                dynamic doc = sw.ActiveDoc;
                if (doc == null) return 1;
                int t = (int)doc.GetType();
                return (t == 1 || t == 2 || t == 3) ? 1 : 0;
            }
            catch { return 1; }
        }

        public int EnableForDrawing()
        {
            try
            {
                if (_swApp == null) return 0;
                dynamic sw = _swApp;
                dynamic doc = sw.ActiveDoc;
                if (doc == null) return 0;
                return ((int)doc.GetType() == 3) ? 1 : 0; // swDocDRAWING = 3
            }
            catch { return 0; }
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
