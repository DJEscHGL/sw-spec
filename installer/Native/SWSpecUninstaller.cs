using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SWSpec.Uninstaller
{
    static class Program
    {
        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

        private static string FormatCommandLineArgs(string[] args)
        {
            if (args == null || args.Length == 0) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0) sb.Append(" ");
                string a = args[i];
                if (a.Contains(" ") && !a.StartsWith("\"") && !a.EndsWith("\""))
                {
                    sb.Append("\"").Append(a).Append("\"");
                }
                else
                {
                    sb.Append(a);
                }
            }
            return sb.ToString();
        }

        [STAThread]
        static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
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
                    elevatePsi.Arguments = FormatCommandLineArgs(args);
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

            // 2. Закрытие запущенных процессов SWSpec и PowerShell host перед удалением файлов
            try
            {
                foreach (Process proc in Process.GetProcessesByName("SWSpec"))
                {
                    try { if (proc.Id != Process.GetCurrentProcess().Id) proc.Kill(); } catch { }
                }
                foreach (Process proc in Process.GetProcessesByName("powershell"))
                {
                    try
                    {
                        if (proc.MainWindowTitle.IndexOf("SW-Specification", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            proc.MainWindowTitle.IndexOf("Спецификация", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            proc.Kill();
                        }
                    }
                    catch { }
                }
            }
            catch { }

            // 2.1 Очистка данных и журналов в AppData
            try
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string localSwSpec = Path.Combine(localApp, "SWSpec");
                if (Directory.Exists(localSwSpec)) Directory.Delete(localSwSpec, true);

                string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string pdSwSpec = Path.Combine(progData, "SWSpec");
                if (Directory.Exists(pdSwSpec)) Directory.Delete(pdSwSpec, true);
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
                            baseKey.DeleteSubKeyTree(@"Software\Classes\.swspec", false);
                            baseKey.DeleteSubKeyTree(@"Software\Classes\SWSpec.Document", false);
                        }
                    }
                    catch { }
                }
            }
            try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); } catch { }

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

            // 8. Удаление всех файлов из каталога установки (кроме работающего uninstall.exe)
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

            // 9. Сообщение пользователю об успешном завершении (ДО запуска отложенного удаления)
            if (!silent)
            {
                MessageBox.Show(
                    "SW-Specification успешно удалена с вашего компьютера.",
                    "Удаление завершено",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            // 10. Отложенное самоудаление через bat-скрипт в %TEMP%
            // Скрипт выполняется вне каталога установки (рабочая папка %TEMP%),
            // циклически ожидает завершения процесса uninstall.exe и удаляет каталог полностью.
            try
            {
                string tempDir = Path.GetTempPath();
                string cleanupBat = Path.Combine(tempDir, "swspec_cleanup_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".bat");
                string batContent = 
                    "@echo off\r\n" +
                    "set \"TARGET=" + baseDir + "\"\r\n" +
                    "for /l %%i in (1,1,40) do (\r\n" +
                    "    if exist \"%TARGET%\" (\r\n" +
                    "        taskkill /f /im uninstall.exe >nul 2>&1\r\n" +
                    "        del /f /q /a \"%TARGET%\\*.*\" >nul 2>&1\r\n" +
                    "        for /d %%d in (\"%TARGET%\\*\") do rd /s /q \"%%d\" >nul 2>&1\r\n" +
                    "        rd /s /q \"%TARGET%\" >nul 2>&1\r\n" +
                    "        ping 127.0.0.1 -n 2 >nul\r\n" +
                    "    ) else (\r\n" +
                    "        goto done\r\n" +
                    "    )\r\n" +
                    ")\r\n" +
                    ":done\r\n" +
                    "del \"%~f0\" >nul 2>&1\r\n";

                File.WriteAllText(cleanupBat, batContent, System.Text.Encoding.Default);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/c \"" + cleanupBat + "\"";
                psi.WorkingDirectory = tempDir;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            catch { }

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
