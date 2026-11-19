using System;
using System.Diagnostics;
using System.IO;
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
            bool silent = HasFlag(args, "--silent") || HasFlag(args, "/s") || HasFlag(args, "-s");

            if (!silent)
            {
                DialogResult res = MessageBox.Show(
                    "Вы действительно хотите удалить SW-Specification с вашего компьютера?",
                    "Удаление SW-Specification",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (res != DialogResult.Yes) return 0;
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            // 1. Unregister AddIn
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
            }
            catch { }

            // 2. Remove Shortcuts
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnkDesktop = Path.Combine(desktop, "SW-Specification.lnk");
                if (File.Exists(lnkDesktop)) File.Delete(lnkDesktop);

                string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                string startDir = Path.Combine(programs, "SW-Specification");
                if (Directory.Exists(startDir)) Directory.Delete(startDir, true);
            }
            catch { }

            // 3. Remove Uninstall Entry
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                {
                    baseKey.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\SWSpec", false);
                }
                try
                {
                    using (RegistryKey baseHklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    {
                        baseHklm.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\SWSpec", false);
                    }
                }
                catch { }
            }
            catch { }

            // 4. Remove Font registry key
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

            // 5. Schedule self-deletion of folder
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/c timeout /t 2 /nobreak > NUL & rd /s /q \"" + baseDir.TrimEnd('\\') + "\"";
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
