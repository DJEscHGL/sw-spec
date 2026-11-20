using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SWSpec.Uninstaller
{
    static class Program
    {
        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

        [STAThread]
        static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            bool silent = HasFlag(args, "--silent") || HasFlag(args, "/s") || HasFlag(args, "-s");

            // 1. Проверка прав администратора при расположении в Program Files
            bool isAdmin = false;
            try
            {
                WindowsPrincipal principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
                isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { }

            if (!isAdmin && baseDir.IndexOf("Program Files", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                try
                {
                    ProcessStartInfo elevatePsi = new ProcessStartInfo();
                    elevatePsi.FileName = Application.ExecutablePath;
                    elevatePsi.Arguments = (args != null && args.Length > 0) ? string.Join(" ", args) : "";
                    elevatePsi.Verb = "runas";
                    elevatePsi.UseShellExecute = true;
                    Process p = Process.Start(elevatePsi);
                    if (p != null) return 0;
                }
                catch
                {
                    // Пользователь отклонил запрос UAC
                    return 1;
                }
            }

            if (!silent)
            {
                DialogResult res = MessageBox.Show(
                    "Вы действительно хотите удалить SW-Specification с вашего компьютера?",
                    "Удаление SW-Specification",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (res != DialogResult.Yes) return 0;
            }

            // 2. Закрытие запущенных процессов SWSpec перед удалением файлов
            try
            {
                foreach (Process proc in Process.GetProcessesByName("SWSpec"))
                {
                    try { if (proc.Id != Process.GetCurrentProcess().Id) proc.Kill(); } catch { }
                }
            }
            catch { }

            // 3. Вызов regasm /u для снятия COM-регистрации плагина
            try
            {
                string dllPath = Path.Combine(baseDir, "SWSpec.AddIn.dll");
                string windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string regasm = Path.Combine(windir, "Microsoft.NET", "Framework64", "v4.0.30319", "regasm.exe");
                if (!File.Exists(regasm))
                {
                    regasm = Path.Combine(windir, "Microsoft.NET", "Framework", "v4.0.30319", "regasm.exe");
                }
                if (File.Exists(regasm) && File.Exists(dllPath))
                {
                    ProcessStartInfo regPsi = new ProcessStartInfo
                    {
                        FileName = regasm,
                        Arguments = "/u /silent \"" + dllPath + "\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (Process p = Process.Start(regPsi))
                    {
                        if (p != null) p.WaitForExit(5000);
                    }
                }
            }
            catch { }

            // 4. Снятие регистрации AddIn из реестра SolidWorks и COM (64-бит и 32-бит)
            RegistryHive[] hives = new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine };
            RegistryView[] views = new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 };

            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                        {
                            baseKey.DeleteSubKeyTree(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}", false);
                            using (RegistryKey startup = baseKey.OpenSubKey(@"Software\SolidWorks\AddInsStartup", true))
                            {
                                if (startup != null) startup.DeleteValue("{" + AddInGuid + "}", false);
                            }
                            baseKey.DeleteSubKeyTree(@"Software\Classes\CLSID\{" + AddInGuid + "}", false);
                            baseKey.DeleteSubKeyTree(@"Software\Classes\SWSpec.AddIn", false);
                        }
                    }
                    catch { }
                }
            }

            // 5. Удаление ярлыков
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnkDesktop = Path.Combine(desktop, "SW-Specification.lnk");
                if (File.Exists(lnkDesktop)) File.Delete(lnkDesktop);

                string commDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                string commLnk = Path.Combine(commDesktop, "SW-Specification.lnk");
                if (File.Exists(commLnk)) File.Delete(commLnk);

                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string startDir = Path.Combine(programs, "SW-Specification");
                if (Directory.Exists(startDir)) Directory.Delete(startDir, true);

                string commPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                string commStartDir = Path.Combine(commPrograms, "SW-Specification");
                if (Directory.Exists(commStartDir)) Directory.Delete(commStartDir, true);
            }
            catch { }

            // 6. Удаление записи из Установки и удаления программ (Uninstall)
            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                        {
                            baseKey.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\SWSpec", false);
                        }
                    }
                    catch { }
                }
            }

            // 7. Удаление шрифта из реестра
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", true))
                {
                    if (key != null) key.DeleteValue("ГОСТ тип А (TrueType)", false);
                }
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts", true))
                {
                    if (key != null) key.DeleteValue("ГОСТ тип А (TrueType)", false);
                }
            }
            catch { }

            // 8. Удаление всех файлов из каталога установки (кроме uninstall.exe)
            try
            {
                if (Directory.Exists(baseDir))
                {
                    string thisExe = Application.ExecutablePath;
                    foreach (string file in Directory.GetFiles(baseDir))
                    {
                        if (!string.Equals(file, thisExe, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(file); } catch { }
                        }
                    }
                    foreach (string dir in Directory.GetDirectories(baseDir))
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }
            catch { }

            // 9. Планирование отложенного удаления каталога и самого uninstall.exe
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/c timeout /t 1 /nobreak > NUL & rd /s /q \"" + baseDir.TrimEnd('\\') + "\"";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                Process.Start(psi);
            }
            catch { }

            if (!silent)
            {
                MessageBox.Show(
                    "SW-Specification успешно удалена с вашего компьютера.",
                    "Удаление завершено",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            return 0;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
