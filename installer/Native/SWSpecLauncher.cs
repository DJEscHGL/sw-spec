using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SWSpec.Launcher
{
    static class Program
    {
        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";
        private const string DefaultTitle = "SW-Specification";
        private const string DefaultDescription = "Редактор и генератор спецификаций ГОСТ";

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

        [STAThread]
        static int Main(string[] args)
        {
            try { SetCurrentProcessExplicitAppUserModelID("SWSpec.Application"); } catch { }
            if (args != null && args.Length > 0)
            {
                string cmd = args[0].ToLowerInvariant();
                if (cmd == "--register-addin" || cmd == "/register" || cmd == "-register")
                {
                    string msg;
                    bool ok = RegisterAddIn(out msg);
                    if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
                    {
                        MessageBox.Show(msg, "SW-Specification", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                    }
                    return ok ? 0 : 1;
                }
                if (cmd == "--unregister-addin" || cmd == "/unregister" || cmd == "-unregister")
                {
                    string msg;
                    bool ok = UnregisterAddIn(out msg);
                    if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
                    {
                        MessageBox.Show(msg, "SW-Specification", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                    }
                    return ok ? 0 : 1;
                }
                if (cmd == "--generate-reg")
                {
                    GenerateRegScripts(AppDomain.CurrentDomain.BaseDirectory);
                    return 0;
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.Combine(baseDir, "run_preview.ps1");
            if (!File.Exists(scriptPath))
            {
                scriptPath = Path.Combine(baseDir, "bin\\run_preview.ps1");
            }

            if (!File.Exists(scriptPath))
            {
                MessageBox.Show("Не найден рабочий скрипт запуска:\n" + scriptPath, "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            string extraArgs = (args != null && args.Length > 0) ? " " + string.Join(" ", args) : "";
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + scriptPath + "\"" + extraArgs;
            psi.WorkingDirectory = baseDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;

            try
            {
                Process.Start(psi);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка запуска SW-Specification:\n" + ex.Message, "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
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
                    catch { }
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
                    catch { }
                };

                registerHive(RegistryHive.CurrentUser);
                registerHive(RegistryHive.LocalMachine);

                message = "Плагин SW-Specification успешно зарегистрирован в SolidWorks.";
                return true;
            }
            catch (Exception ex)
            {
                message = "Ошибка регистрации плагина: " + ex.Message;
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
                return false;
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
            string codebase = "file:///C:/Program Files/SWSpec/SWSpec.AddIn.dll";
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
                "@=\"SWSpec.AddIn.SwAddin\"\r\n\r\n" +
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
