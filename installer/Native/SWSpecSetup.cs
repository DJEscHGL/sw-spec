using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SWSpec.Installer
{
    public class SetupForm : Form
    {
        private const string AppTitle = "SW-Specification";
        private const string AppVersion = "0.2.0-alpha";
        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

        [DllImport("gdi32.dll", EntryPoint = "AddFontResourceW", SetLastError = true)]
        private static extern int AddFontResource([In, MarshalAs(UnmanagedType.LPWStr)] string lpFileName);

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        private const uint WM_FONTCHANGE = 0x001D;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);

        private TextBox txtPath;
        private Button btnBrowse;
        private CheckBox chkRegisterAddIn;
        private CheckBox chkInstallFont;
        private CheckBox chkDesktopShortcut;
        private CheckBox chkStartMenuShortcut;
        private CheckBox chkLaunchAfter;
        private ProgressBar progressBar;
        private Label lblStatus;
        private Button btnInstall;
        private Button btnCancel;

        private bool isInstalled = false;

        public SetupForm() : this(null) { }

        public SetupForm(string initialDir)
        {
            InitializeComponent(initialDir);
        }

        private void InitializeComponent(string initialDir)
        {
            this.Text = "Установка " + AppTitle + " " + AppVersion;
            this.Size = new Size(540, 480);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.MaximizeBox = false;
            this.MinimizeBox = true;
            this.BackColor = Color.FromArgb(245, 247, 250);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);

            try
            {
                using (Stream icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon"))
                {
                    if (icoStream != null) this.Icon = new Icon(icoStream);
                }
            }
            catch { }

            // 1. Header Banner
            Panel pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = Color.FromArgb(33, 36, 43)
            };
            this.Controls.Add(pnlHeader);

            Label lblTitle = new Label
            {
                Text = "Мастер установки " + AppTitle,
                Font = new Font("Segoe UI", 12F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(20, 14),
                AutoSize = true
            };
            pnlHeader.Controls.Add(lblTitle);

            Label lblSub = new Label
            {
                Text = "Установка программы и плагина для SolidWorks 2020–2026+",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(160, 174, 192),
                Location = new Point(22, 40),
                AutoSize = true
            };
            pnlHeader.Controls.Add(lblSub);

            // 2. Target Directory Group
            GroupBox grpPath = new GroupBox
            {
                Text = " Папка назначения ",
                Location = new Point(20, 88),
                Size = new Size(484, 80),
                ForeColor = Color.FromArgb(45, 55, 72)
            };
            this.Controls.Add(grpPath);

            txtPath = new TextBox
            {
                Location = new Point(16, 32),
                Size = new Size(360, 24),
                Text = !string.IsNullOrEmpty(initialDir) ? initialDir : GetDefaultInstallDir()
            };
            grpPath.Controls.Add(txtPath);

            btnBrowse = new Button
            {
                Text = "Обзор...",
                Location = new Point(386, 30),
                Size = new Size(84, 28),
                BackColor = Color.White
            };
            btnBrowse.Click += (s, e) =>
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.SelectedPath = txtPath.Text;
                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        txtPath.Text = fbd.SelectedPath;
                    }
                }
            };
            grpPath.Controls.Add(btnBrowse);

            // 3. Components / Options Group
            GroupBox grpOptions = new GroupBox
            {
                Text = " Компоненты и действия ",
                Location = new Point(20, 180),
                Size = new Size(484, 140),
                ForeColor = Color.FromArgb(45, 55, 72)
            };
            this.Controls.Add(grpOptions);

            chkRegisterAddIn = new CheckBox
            {
                Text = "Зарегистрировать встраиваемый плагин для SolidWorks (2020–2026+)",
                Location = new Point(16, 26),
                Size = new Size(450, 22),
                Checked = true
            };
            grpOptions.Controls.Add(chkRegisterAddIn);

            chkInstallFont = new CheckBox
            {
                Text = "Установить чертежный шрифт ЕСКД (ГОСТ тип А) в систему",
                Location = new Point(16, 52),
                Size = new Size(450, 22),
                Checked = true
            };
            grpOptions.Controls.Add(chkInstallFont);

            chkDesktopShortcut = new CheckBox
            {
                Text = "Создать ярлык на Рабочем столе",
                Location = new Point(16, 78),
                Size = new Size(450, 22),
                Checked = true
            };
            grpOptions.Controls.Add(chkDesktopShortcut);

            chkStartMenuShortcut = new CheckBox
            {
                Text = "Создать группу в меню «Пуск»",
                Location = new Point(16, 104),
                Size = new Size(450, 22),
                Checked = true
            };
            grpOptions.Controls.Add(chkStartMenuShortcut);

            // 4. Progress and Status
            progressBar = new ProgressBar
            {
                Location = new Point(20, 335),
                Size = new Size(484, 20),
                Visible = false
            };
            this.Controls.Add(progressBar);

            lblStatus = new Label
            {
                Location = new Point(20, 360),
                Size = new Size(484, 20),
                ForeColor = Color.FromArgb(74, 85, 104),
                Text = "Нажмите «Установить» для начала копирования файлов."
            };
            this.Controls.Add(lblStatus);

            chkLaunchAfter = new CheckBox
            {
                Text = "Запустить SW-Specification после завершения",
                Location = new Point(20, 390),
                Size = new Size(320, 22),
                Checked = true,
                Visible = false
            };
            this.Controls.Add(chkLaunchAfter);

            // 5. Action Buttons
            btnInstall = new Button
            {
                Text = "Установить",
                Location = new Point(300, 390),
                Size = new Size(100, 32),
                BackColor = Color.FromArgb(59, 130, 246),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnInstall.Click += BtnInstall_Click;
            this.Controls.Add(btnInstall);

            btnCancel = new Button
            {
                Text = "Отмена",
                Location = new Point(410, 390),
                Size = new Size(94, 32),
                BackColor = Color.White
            };
            btnCancel.Click += (s, e) => this.Close();
            this.Controls.Add(btnCancel);
        }

        private static string GetDefaultInstallDir()
        {
            bool isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            if (isAdmin)
            {
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                return Path.Combine(pf, "SWSpec");
            }
            else
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(local, "Programs\\SWSpec");
            }
        }

        private void BtnInstall_Click(object sender, EventArgs e)
        {
            if (isInstalled)
            {
                if (chkLaunchAfter.Checked)
                {
                    string exePath = Path.Combine(txtPath.Text, "SWSpec.exe");
                    if (File.Exists(exePath))
                    {
                        Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = txtPath.Text });
                    }
                }
                this.Close();
                return;
            }

            string targetDir = txtPath.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("Укажите папку для установки.", "SW-Specification", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnInstall.Enabled = false;
            btnCancel.Enabled = false;
            btnBrowse.Enabled = false;
            txtPath.ReadOnly = true;
            progressBar.Visible = true;
            progressBar.Style = ProgressBarStyle.Marquee;

            Thread worker = new Thread(() => PerformInstall(targetDir));
            worker.IsBackground = true;
            worker.Start();
        }

        private void PerformInstall(string targetDir)
        {
            try
            {
                InstallCore(
                    targetDir,
                    chkInstallFont.Checked,
                    chkRegisterAddIn.Checked,
                    chkDesktopShortcut.Checked,
                    chkStartMenuShortcut.Checked,
                    SetStatus);

                this.Invoke((MethodInvoker)delegate
                {
                    progressBar.Style = ProgressBarStyle.Blocks;
                    progressBar.Value = 100;
                    lblStatus.Text = "Установка успешно завершена!";
                    lblStatus.ForeColor = Color.FromArgb(22, 101, 52);
                    btnInstall.Text = "Готово";
                    btnInstall.BackColor = Color.FromArgb(22, 163, 74);
                    btnInstall.Enabled = true;
                    btnCancel.Visible = false;
                    chkLaunchAfter.Visible = true;
                    isInstalled = true;
                });
            }
            catch (Exception ex)
            {
                this.Invoke((MethodInvoker)delegate
                {
                    progressBar.Visible = false;
                    lblStatus.Text = "Ошибка установки: " + ex.Message;
                    lblStatus.ForeColor = Color.FromArgb(185, 28, 28);
                    btnInstall.Enabled = true;
                    btnCancel.Enabled = true;
                    MessageBox.Show("Во время установки произошла ошибка:\n" + ex.Message, "Ошибка установки", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
            }
        }

        public static void InstallCore(string targetDir, bool installFont, bool registerAddIn, bool desktopShortcut, bool startMenuShortcut, Action<string> statusCallback)
        {
            if (statusCallback != null) statusCallback("Создание целевого каталога...");
            Directory.CreateDirectory(targetDir);

            if (statusCallback != null) statusCallback("Распаковка файлов программы...");
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("Пакет установки не найден во встроенных ресурсах инсталлятора.");
                }

                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name) && (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")))
                        {
                            Directory.CreateDirectory(Path.Combine(targetDir, entry.FullName));
                            continue;
                        }

                        string destPath = Path.Combine(targetDir, entry.FullName.Replace('/', '\\'));
                        string parent = Path.GetDirectoryName(destPath);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                        // White-Label protection: do NOT overwrite existing user profiles
                        if (destPath.IndexOf("config\\profiles\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            destPath.EndsWith("user_settings.json", StringComparison.OrdinalIgnoreCase))
                        {
                            if (File.Exists(destPath))
                            {
                                continue; // Preserve user files
                            }
                        }

                        entry.ExtractToFile(destPath, true);
                    }
                }
            }

            // Install Font
            if (installFont)
            {
                if (statusCallback != null) statusCallback("Установка чертежного шрифта ЕСКД...");
                InstallFont(targetDir);
            }

            // Register AddIn
            if (registerAddIn)
            {
                if (statusCallback != null) statusCallback("Регистрация плагина в SolidWorks...");
                RegisterSolidWorksAddIn(targetDir);
            }

            // Shortcuts
            if (desktopShortcut || startMenuShortcut)
            {
                if (statusCallback != null) statusCallback("Создание ярлыков...");
                CreateShortcuts(targetDir, desktopShortcut, startMenuShortcut);
            }

            // Register Uninstaller
            if (statusCallback != null) statusCallback("Регистрация деинсталлятора...");
            RegisterUninstall(targetDir);
        }

        private void SetStatus(string text)
        {
            if (this.InvokeRequired)
            {
                this.Invoke((MethodInvoker)(() => SetStatus(text)));
                return;
            }
            lblStatus.Text = text;
        }

        private static void InstallFont(string targetDir)
        {
            try
            {
                string fontSrc = Path.Combine(targetDir, "Fonts\\GOST-TypeA.ttf");
                if (!File.Exists(fontSrc))
                {
                    fontSrc = Path.Combine(targetDir, "GOST-TypeA.ttf");
                }

                if (File.Exists(fontSrc))
                {
                    string winFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                    string destFont = Path.Combine(winFonts, "GOST-TypeA.ttf");

                    try
                    {
                        File.Copy(fontSrc, destFont, true);
                        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", true))
                        {
                            if (key != null) key.SetValue("ГОСТ тип А (TrueType)", "GOST-TypeA.ttf");
                        }
                    }
                    catch
                    {
                        // Fallback to HKCU font registry
                        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts", true))
                        {
                            if (key != null) key.SetValue("ГОСТ тип А (TrueType)", destFont);
                        }
                    }

                    AddFontResource(destFont);
                    SendMessage(HWND_BROADCAST, WM_FONTCHANGE, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch { }
        }

        private static void RegisterSolidWorksAddIn(string targetDir)
        {
            try
            {
                string dllPath = Path.Combine(targetDir, "SWSpec.AddIn.comhost.dll");
                if (!File.Exists(dllPath)) dllPath = Path.Combine(targetDir, "SWSpec.AddIn.dll");

                // HKCU SolidWorks AddIns (Open via Registry64)
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                {
                    using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}"))
                    {
                        if (key != null)
                        {
                            key.SetValue("Title", AppTitle, RegistryValueKind.String);
                            key.SetValue("Description", "Редактор и генератор спецификаций", RegistryValueKind.String);
                            key.SetValue("Default", 1, RegistryValueKind.DWord);
                        }
                    }

                    using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddInsStartup\{" + AddInGuid + "}"))
                    {
                        if (key != null) key.SetValue("", 1, RegistryValueKind.DWord);
                    }

                    using (RegistryKey key = baseKey.CreateSubKey(@"Software\Classes\CLSID\{" + AddInGuid + "}"))
                    {
                        if (key != null)
                        {
                            key.SetValue("", AppTitle);
                            using (RegistryKey inproc = key.CreateSubKey("InprocServer32"))
                            {
                                if (inproc != null)
                                {
                                    inproc.SetValue("", dllPath);
                                    inproc.SetValue("ThreadingModel", "Both");
                                }
                            }
                        }
                    }
                }

                // Try HKLM if running with admin rights
                try
                {
                    using (RegistryKey baseHklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    {
                        using (RegistryKey key = baseHklm.CreateSubKey(@"SOFTWARE\SolidWorks\AddIns\{" + AddInGuid + "}"))
                        {
                            if (key != null)
                            {
                                key.SetValue("Title", AppTitle, RegistryValueKind.String);
                                key.SetValue("Description", "Редактор и генератор спецификаций", RegistryValueKind.String);
                                key.SetValue("Default", 1, RegistryValueKind.DWord);
                            }
                        }
                    }
                }
                catch { }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(targetDir, "install.log"), "AddIn reg error: " + ex.ToString() + "\r\n"); } catch { }
            }
        }

        private static void CreateShortcuts(string targetDir, bool desktop, bool startMenu)
        {
            try
            {
                string exePath = Path.Combine(targetDir, "SWSpec.exe");
                string icoPath = Path.Combine(targetDir, "SWSpec.ico");

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType);

                if (desktop)
                {
                    string deskDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    dynamic lnk = shell.CreateShortcut(Path.Combine(deskDir, AppTitle + ".lnk"));
                    lnk.TargetPath = exePath;
                    lnk.WorkingDirectory = targetDir;
                    lnk.Description = "Редактор спецификаций";
                    if (File.Exists(icoPath)) lnk.IconLocation = icoPath + ",0";
                    lnk.Save();
                }

                if (startMenu)
                {
                    string progDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                    string menuDir = Path.Combine(progDir, AppTitle);
                    Directory.CreateDirectory(menuDir);

                    dynamic lnk = shell.CreateShortcut(Path.Combine(menuDir, AppTitle + ".lnk"));
                    lnk.TargetPath = exePath;
                    lnk.WorkingDirectory = targetDir;
                    lnk.Description = "Редактор спецификаций";
                    if (File.Exists(icoPath)) lnk.IconLocation = icoPath + ",0";
                    lnk.Save();

                    dynamic lnkUn = shell.CreateShortcut(Path.Combine(menuDir, "Удалить " + AppTitle + ".lnk"));
                    lnkUn.TargetPath = Path.Combine(targetDir, "uninstall.exe");
                    lnkUn.WorkingDirectory = targetDir;
                    lnkUn.Save();
                }
            }
            catch { }
        }

        private static void RegisterUninstall(string targetDir)
        {
            try
            {
                string unExe = Path.Combine(targetDir, "uninstall.exe");
                string ico = Path.Combine(targetDir, "SWSpec.ico");

                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                using (RegistryKey key = baseKey.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\SWSpec"))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", AppTitle, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", "Open Source Community", RegistryValueKind.String);
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + unExe + "\"", RegistryValueKind.String);
                        if (File.Exists(ico)) key.SetValue("DisplayIcon", ico, RegistryValueKind.String);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(Path.Combine(targetDir, "install.log"), "Uninstall reg error: " + ex.ToString() + "\r\n"); } catch { }
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            bool silent = HasFlag(args, "/s") || HasFlag(args, "/silent") || HasFlag(args, "--silent") || HasFlag(args, "-s");
            string customDir = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase))
                    {
                        customDir = a.Substring(5).Trim('\"');
                    }
                    else if (a.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase))
                    {
                        customDir = a.Substring(6).Trim('\"');
                    }
                }
            }

            if (silent)
            {
                string targetDir = !string.IsNullOrEmpty(customDir) ? customDir : GetDefaultInstallDir();
                try
                {
                    InstallCore(targetDir, true, true, true, true, null);
                    return 0;
                }
                catch (Exception ex)
                {
                    try { File.WriteAllText("install_error.log", ex.ToString()); } catch { }
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(customDir));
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
