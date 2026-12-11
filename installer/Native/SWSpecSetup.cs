using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace SWSpec.Installer
{
    public class SetupApp : Application
    {
        private const string AppTitle = "SW-Specification";
        private static readonly string AppVersion = ResolveAppVersion();
        private const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

        private static string ResolveAppVersion()
        {
            try
            {
                var attr = Assembly.GetExecutingAssembly()
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                if (attr != null && !string.IsNullOrWhiteSpace(attr.InformationalVersion))
                {
                    var plusIdx = attr.InformationalVersion.IndexOf('+');
                    return plusIdx > 0
                        ? attr.InformationalVersion.Substring(0, plusIdx)
                        : attr.InformationalVersion;
                }
            }
            catch { }
            return "1.0.0-alpha";
        }

        [DllImport("gdi32.dll", EntryPoint = "AddFontResourceW", SetLastError = true)]
        private static extern int AddFontResource([In, MarshalAs(UnmanagedType.LPWStr)] string lpFileName);

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        private const uint WM_FONTCHANGE = 0x001D;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xffff);

        // Modern IFileOpenDialog COM Interop (Vista / Windows 7 / 8 / 10 / 11)
        [ComImport]
        [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show([In] IntPtr parent);
            void SetFileTypes([In] uint cFileTypes, [In] IntPtr rgFilterSpec);
            void SetFileTypeIndex([In] uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise([In, MarshalAs(UnmanagedType.Interface)] IntPtr pfde, out uint pdwCookie);
            void Unadvise([In] uint dwCookie);
            void SetOptions([In] uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi);
            void SetFolder([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi);
            void GetFolder([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void GetCurrentSelection([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void SetFileName([In, MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([In, MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([In, MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void AddPlace([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi, int fdap);
            void SetDefaultExtension([In, MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close([MarshalAs(UnmanagedType.Error)] int hr);
            void SetClientGuid([In] ref Guid guid);
            void ClearClientData();
            void SetFilter([MarshalAs(UnmanagedType.Interface)] IntPtr pFilter);
            void GetResults([MarshalAs(UnmanagedType.Interface)] out IntPtr ppenum);
            void GetSelectedItems([MarshalAs(UnmanagedType.Interface)] out IntPtr ppsai);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler([In, MarshalAs(UnmanagedType.Interface)] IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppv);
            void GetParent([MarshalAs(UnmanagedType.Interface)] out IShellItem ppsi);
            void GetDisplayName([In] uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes([In] uint sfgaoMask, out uint psfgaoAttribs);
            void Compare([In, MarshalAs(UnmanagedType.Interface)] IShellItem psi, [In] uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            [In] ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        private static string SelectFolderModern(IntPtr owner, string initialDir)
        {
            try
            {
                Type dialogType = Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"));
                IFileOpenDialog dialog = (IFileOpenDialog)Activator.CreateInstance(dialogType);

                uint options;
                dialog.GetOptions(out options);
                // FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40
                dialog.SetOptions(options | 0x00000020 | 0x00000040);
                dialog.SetTitle("Выберите папку для установки SW-Specification");

                if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir))
                {
                    Guid shellItemGuid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                    IShellItem folderItem;
                    if (SHCreateItemFromParsingName(initialDir, IntPtr.Zero, ref shellItemGuid, out folderItem) == 0 && folderItem != null)
                    {
                        dialog.SetFolder(folderItem);
                    }
                }

                int hr = dialog.Show(owner);
                if (hr == 0)
                {
                    IShellItem resultItem;
                    dialog.GetResult(out resultItem);
                    if (resultItem != null)
                    {
                        string path;
                        resultItem.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out path);
                        return path;
                    }
                }
            }
            catch { }
            return null;
        }

        public class ModernSetupWindow : Window
        {
            private TextBox txtPath;
            private Button btnBrowse;
            private CheckBox chkRegisterAddIn;
            private CheckBox chkInstallFont;
            private CheckBox chkDesktopShortcut;
            private CheckBox chkStartMenuShortcut;
            private ProgressBar progressBar;
            private TextBlock lblStatus;
            private CheckBox chkLaunchAfter;
            private Button btnInstall;
            private Button btnCancel;
            private Border pnlOptions;
            private Border pnlPath;
            private StackPanel pnlSuccess;

            private bool isInstalled = false;

            public ModernSetupWindow(string initialDir)
            {
                InitializeWindow(initialDir);
            }

            private void InitializeWindow(string initialDir)
            {
                this.Title = "Установка " + AppTitle + " " + AppVersion;
                this.Width = 620;
                this.Height = 560;
                this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                this.ResizeMode = ResizeMode.CanMinimize;
                this.Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)); // Slate 50
                this.FontFamily = new FontFamily("Segoe UI, Segoe UI Variable, Arial");

                try
                {
                    using (Stream icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon"))
                    {
                        if (icoStream != null)
                        {
                            this.Icon = BitmapFrame.Create(icoStream);
                        }
                    }
                }
                catch { }

                Grid rootGrid = new Grid();
                rootGrid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(82, GridUnitType.Pixel) }); // Header
                rootGrid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(1, GridUnitType.Star) });   // Body
                rootGrid.RowDefinitions.Add(new RowDefinition() { Height = new GridLength(64, GridUnitType.Pixel) }); // Footer
                this.Content = rootGrid;

                // 1. HEADER (Deep Slate with accent line)
                Border headerBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)), // Slate 900
                    BorderBrush = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                    BorderThickness = new Thickness(0, 0, 0, 1)
                };
                Grid.SetRow(headerBorder, 0);
                rootGrid.Children.Add(headerBorder);

                Grid headerContent = new Grid { Margin = new Thickness(24, 0, 24, 0) };
                headerContent.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(48, GridUnitType.Pixel) });
                headerContent.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                headerBorder.Child = headerContent;

                // App Icon in header
                Border iconBox = new Border
                {
                    Width = 38,
                    Height = 38,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                    BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                try
                {
                    using (Stream icoStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon"))
                    {
                        if (icoStream != null)
                        {
                            Image img = new Image
                            {
                                Source = BitmapFrame.Create(icoStream),
                                Width = 26,
                                Height = 26,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            iconBox.Child = img;
                        }
                    }
                }
                catch { }
                Grid.SetColumn(iconBox, 0);
                headerContent.Children.Add(iconBox);

                // Titles in header
                StackPanel titleStack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0)
                };
                Grid.SetColumn(titleStack, 1);
                headerContent.Children.Add(titleStack);

                StackPanel titleLine = new StackPanel { Orientation = Orientation.Horizontal };
                titleStack.Children.Add(titleLine);

                TextBlock txtTitle = new TextBlock
                {
                    Text = "Мастер установки " + AppTitle,
                    FontSize = 16,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                titleLine.Children.Add(txtTitle);

                Border versionBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                versionBadge.Child = new TextBlock
                {
                    Text = AppVersion,
                    FontSize = 11,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184))
                };
                titleLine.Children.Add(versionBadge);

                TextBlock txtSub = new TextBlock
                {
                    Text = "Установка программы и интеграции с SolidWorks 2020–2026+",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)), // Slate 400
                    Margin = new Thickness(0, 3, 0, 0)
                };
                titleStack.Children.Add(txtSub);

                // 2. BODY CONTENT
                StackPanel bodyStack = new StackPanel
                {
                    Margin = new Thickness(24, 16, 24, 12)
                };
                Grid.SetRow(bodyStack, 1);
                rootGrid.Children.Add(bodyStack);

                // CARD 1: Destination Folder
                pnlPath = CreateCard("Папка назначения", "Программа будет установлена в каталог на вашем компьютере:");
                bodyStack.Children.Add(pnlPath);

                Grid pathRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                pathRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
                pathRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(96, GridUnitType.Pixel) });

                Border txtBoxBorder = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)), // Slate 300
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 4, 6, 4)
                };
                txtPath = new TextBox
                {
                    Text = !string.IsNullOrEmpty(initialDir) ? initialDir : GetDefaultInstallDir(),
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                txtBoxBorder.Child = txtPath;
                Grid.SetColumn(txtBoxBorder, 0);
                pathRow.Children.Add(txtBoxBorder);

                btnBrowse = CreateStyledButton("Обзор...", false);
                btnBrowse.Margin = new Thickness(8, 0, 0, 0);
                btnBrowse.Click += (s, e) =>
                {
                    IntPtr handle = new WindowInteropHelper(this).Handle;
                    string selected = SelectFolderModern(handle, txtPath.Text);
                    if (!string.IsNullOrEmpty(selected))
                    {
                        txtPath.Text = selected;
                    }
                };
                Grid.SetColumn(btnBrowse, 1);
                pathRow.Children.Add(btnBrowse);

                ((StackPanel)pnlPath.Child).Children.Add(pathRow);

                // CARD 2: Components & Options
                pnlOptions = CreateCard("Компоненты и интеграция", "Выберите действия, выполняемые мастером установки:");
                pnlOptions.Margin = new Thickness(0, 12, 0, 0);
                bodyStack.Children.Add(pnlOptions);

                StackPanel optsStack = (StackPanel)pnlOptions.Child;

                chkRegisterAddIn = CreateOptionCheckBox(
                    "Зарегистрировать встраиваемый плагин для SolidWorks (2020–2026+)",
                    "Интеграция в меню САПР, чтение дерева сборки и синхронизация позиций",
                    true);
                optsStack.Children.Add(chkRegisterAddIn);

                chkInstallFont = CreateOptionCheckBox(
                    "Установить чертежный шрифт ЕСКД (ГОСТ тип А) в систему",
                    "Точное векторное отображение чертежных надписей и таблиц спецификации",
                    true);
                optsStack.Children.Add(chkInstallFont);

                chkDesktopShortcut = CreateOptionCheckBox(
                    "Создать ярлык на Рабочем столе",
                    "Быстрый запуск автономного редактора спецификаций",
                    true);
                optsStack.Children.Add(chkDesktopShortcut);

                chkStartMenuShortcut = CreateOptionCheckBox(
                    "Создать группу в меню «Пуск»",
                    "Ярлыки SW-Specification и утилиты удаления программы",
                    true);
                optsStack.Children.Add(chkStartMenuShortcut);

                // Progress & Status Area (Below cards)
                StackPanel statusPanel = new StackPanel { Margin = new Thickness(4, 12, 4, 0) };
                bodyStack.Children.Add(statusPanel);

                progressBar = new ProgressBar
                {
                    Height = 6,
                    BorderThickness = new Thickness(0),
                    Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    Foreground = new SolidColorBrush(Color.FromRgb(37, 99, 235)), // Blue 600
                    IsIndeterminate = false,
                    Visibility = Visibility.Collapsed,
                    Margin = new Thickness(0, 0, 0, 6)
                };
                statusPanel.Children.Add(progressBar);

                lblStatus = new TextBlock
                {
                    Text = "Нажмите «Установить» для начала копирования файлов.",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)) // Slate 500
                };
                statusPanel.Children.Add(lblStatus);

                // Success panel (hidden until installed)
                pnlSuccess = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
                chkLaunchAfter = new CheckBox
                {
                    Content = "Запустить SW-Specification после закрытия",
                    IsChecked = true,
                    FontSize = 13,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59))
                };
                pnlSuccess.Children.Add(chkLaunchAfter);
                statusPanel.Children.Add(pnlSuccess);

                // 3. FOOTER
                Border footerBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)), // Slate 100
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Padding = new Thickness(24, 0, 24, 0)
                };
                Grid.SetRow(footerBorder, 2);
                rootGrid.Children.Add(footerBorder);

                Grid footerGrid = new Grid();
                footerBorder.Child = footerGrid;

                // Left footer hint
                TextBlock txtFooterHint = new TextBlock
                {
                    Text = "🔒 Пользовательские настройки защищены от перезаписи",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                footerGrid.Children.Add(txtFooterHint);

                // Right buttons
                StackPanel btnPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                footerGrid.Children.Add(btnPanel);

                btnInstall = CreateStyledButton("Установить", true);
                btnInstall.Width = 115;
                btnInstall.Height = 36;
                btnInstall.Click += BtnInstall_Click;
                btnPanel.Children.Add(btnInstall);

                btnCancel = CreateStyledButton("Отмена", false);
                btnCancel.Width = 90;
                btnCancel.Height = 36;
                btnCancel.Margin = new Thickness(8, 0, 0, 0);
                btnCancel.Click += (s, e) => this.Close();
                btnPanel.Children.Add(btnCancel);
            }

            private Border CreateCard(string title, string subtitle)
            {
                Border card = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)), // Slate 200
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(16, 12, 16, 12)
                };

                StackPanel stack = new StackPanel();
                card.Child = stack;

                TextBlock txtTitle = new TextBlock
                {
                    Text = title,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42))
                };
                stack.Children.Add(txtTitle);

                if (!string.IsNullOrEmpty(subtitle))
                {
                    TextBlock txtSub = new TextBlock
                    {
                        Text = subtitle,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    stack.Children.Add(txtSub);
                }

                return card;
            }

            private CheckBox CreateOptionCheckBox(string title, string subtitle, bool isChecked)
            {
                CheckBox chk = new CheckBox
                {
                    IsChecked = isChecked,
                    Margin = new Thickness(0, 8, 0, 0),
                    VerticalContentAlignment = VerticalAlignment.Top
                };

                StackPanel itemStack = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
                itemStack.Children.Add(new TextBlock
                {
                    Text = title,
                    FontSize = 12,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59))
                });
                if (!string.IsNullOrEmpty(subtitle))
                {
                    itemStack.Children.Add(new TextBlock
                    {
                        Text = subtitle,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                        Margin = new Thickness(0, 1, 0, 0)
                    });
                }

                chk.Content = itemStack;
                return chk;
            }

            private Button CreateStyledButton(string text, bool isPrimary)
            {
                Button btn = new Button
                {
                    Content = text,
                    FontSize = 12,
                    FontWeight = isPrimary ? FontWeights.SemiBold : FontWeights.Medium,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    Padding = new Thickness(12, 6, 12, 6)
                };

                Style style = new Style(typeof(Button));
                ControlTemplate template = new ControlTemplate(typeof(Button));
                FrameworkElementFactory border = new FrameworkElementFactory(typeof(Border));
                border.Name = "BtnBorder";
                border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));

                if (isPrimary)
                {
                    border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235))); // Blue 600
                    border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
                    btn.Foreground = Brushes.White;
                }
                else
                {
                    border.SetValue(Border.BackgroundProperty, Brushes.White);
                    border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
                    border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
                    btn.Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85));
                }

                FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
                cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
                border.AppendChild(cp);
                template.VisualTree = border;

                // Hover triggers
                Trigger hoverTrigger = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
                if (isPrimary)
                {
                    hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 216)), "BtnBorder"));
                }
                else
                {
                    hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)), "BtnBorder"));
                }
                template.Triggers.Add(hoverTrigger);

                style.Setters.Add(new Setter(Button.TemplateProperty, template));
                btn.Style = style;
                return btn;
            }

            private void BtnInstall_Click(object sender, RoutedEventArgs e)
            {
                if (isInstalled)
                {
                    if (chkLaunchAfter.IsChecked == true)
                    {
                        string exePath = Path.Combine(txtPath.Text, "SWSpec.exe");
                        if (File.Exists(exePath))
                        {
                            try
                            {
                                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + exePath + "\"") { UseShellExecute = true });
                            }
                            catch
                            {
                                Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = txtPath.Text });
                            }
                        }
                    }
                    this.Close();
                    return;
                }

                string targetDir = txtPath.Text.Trim();
                if (string.IsNullOrEmpty(targetDir))
                {
                    MessageBox.Show("Укажите папку для установки программы.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                btnInstall.IsEnabled = false;
                btnCancel.IsEnabled = false;
                btnBrowse.IsEnabled = false;
                txtPath.IsEnabled = false;
                chkRegisterAddIn.IsEnabled = false;
                chkInstallFont.IsEnabled = false;
                chkDesktopShortcut.IsEnabled = false;
                chkStartMenuShortcut.IsEnabled = false;
                progressBar.Visibility = Visibility.Visible;
                progressBar.IsIndeterminate = true;

                bool doAddIn = chkRegisterAddIn.IsChecked == true;
                bool doFont  = chkInstallFont.IsChecked == true;
                bool doDesk  = chkDesktopShortcut.IsChecked == true;
                bool doMenu  = chkStartMenuShortcut.IsChecked == true;

                Thread worker = new Thread(() =>
                {
                    try
                    {
                        InstallCore(targetDir, doFont, doAddIn, doDesk, doMenu, msg =>
                        {
                            this.Dispatcher.Invoke((Action)(() => lblStatus.Text = msg));
                        });

                        this.Dispatcher.Invoke((Action)(() =>
                        {
                            progressBar.IsIndeterminate = false;
                            progressBar.Value = 100;
                            lblStatus.Text = "Установка успешно завершена!";
                            lblStatus.Foreground = new SolidColorBrush(Color.FromRgb(22, 101, 52)); // Green 800
                            lblStatus.FontWeight = FontWeights.SemiBold;

                            pnlOptions.Visibility = Visibility.Collapsed;
                            pnlPath.Visibility = Visibility.Collapsed;
                            pnlSuccess.Visibility = Visibility.Visible;

                            btnInstall.Content = "Готово";
                            btnInstall.IsEnabled = true;
                            btnCancel.Visibility = Visibility.Collapsed;
                            isInstalled = true;
                        }));
                    }
                    catch (Exception ex)
                    {
                        this.Dispatcher.Invoke((Action)(() =>
                        {
                            progressBar.Visibility = Visibility.Collapsed;
                            lblStatus.Text = "Ошибка установки: " + ex.Message;
                            lblStatus.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28)); // Red 700
                            btnInstall.IsEnabled = true;
                            btnCancel.IsEnabled = true;
                            MessageBox.Show("Во время установки произошла ошибка:\n" + ex.Message, "Ошибка установки", MessageBoxButton.OK, MessageBoxImage.Error);
                        }));
                    }
                });
                worker.IsBackground = true;
                worker.Start();
            }
        }

        public static string GetDefaultInstallDir()
        {
            // Requirement 2: Installation path MUST be in C:\Program Files\SWSpec
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return Path.Combine(pf, "SWSpec");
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

                        // White-Label & User Settings protection: do NOT overwrite existing user profiles, themes, or settings
                        if (destPath.IndexOf("config\\profiles\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            destPath.IndexOf("config\\themes\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            destPath.EndsWith("settings.json", StringComparison.OrdinalIgnoreCase) ||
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

            // Clean up legacy _backup_* folders from previous updaters
            try
            {
                foreach (string legacyBackup in Directory.GetDirectories(targetDir, "_backup_*"))
                {
                    try { Directory.Delete(legacyBackup, true); } catch { }
                }
            }
            catch { }

            // Install Font
            if (installFont)
            {
                if (statusCallback != null) statusCallback("Установка чертежного шрифта ЕСКД...");
                InstallFont(targetDir);
            }

            // Ensure .NET 11 Desktop Runtime (x64) is installed silently
            EnsureDotNetDesktopRuntime(statusCallback);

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
            RegisterFileAssociation(targetDir);

            // Cleanup obsolete files and redundant scripts from previous versions
            CleanupObsoleteFiles(targetDir);
        }

        private static void CleanupObsoleteFiles(string targetDir)
        {
            string[] legacyFiles = new string[]
            {
                @"tools\export_pdf.py",
                @"templates\formats\a4_format.json",
                @"templates\fonts\GOST-TypeA.ttf",
                "install_addin.reg", "uninstall_addin.reg",
                "unregister_addin.bat", "unregister_addin.ps1", "unregister_addin.reg",
                "run_preview.bat", "run_preview.ps1",
                "open_logs.bat", "open_logs.ps1",
                "register_addin.bat", "register_addin.ps1",
                "SWSpec.bat", "SWSpec.App.ps1", "SWSpec.AddIn.comhost.dll"
            };

            foreach (string lf in legacyFiles)
            {
                try
                {
                    string full = Path.Combine(targetDir, lf);
                    if (File.Exists(full))
                    {
                        FileAttributes attrs = File.GetAttributes(full);
                        if ((attrs & FileAttributes.ReadOnly) != 0)
                        {
                            File.SetAttributes(full, attrs & ~FileAttributes.ReadOnly);
                        }
                        File.Delete(full);
                    }
                }
                catch { }
            }

            string[] stalePatterns = new string[] { "*.pdb", "*.old" };
            foreach (string pattern in stalePatterns)
            {
                try
                {
                    foreach (string stale in Directory.GetFiles(targetDir, pattern))
                    {
                        try { File.Delete(stale); } catch { }
                    }
                }
                catch { }
            }

            string[] legacyDirs = new string[] { @"tools", @"templates\formats", @"templates\fonts" };
            foreach (string ld in legacyDirs)
            {
                try
                {
                    string fullDir = Path.Combine(targetDir, ld);
                    if (Directory.Exists(fullDir) &&
                        Directory.GetFiles(fullDir).Length == 0 &&
                        Directory.GetDirectories(fullDir).Length == 0)
                    {
                        Directory.Delete(fullDir, false);
                    }
                }
                catch { }
            }
        }

        private static bool IsDotNet11DesktopRuntimeInstalled()
        {
            try
            {
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string sharedDesktop = Path.Combine(programFiles, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                if (Directory.Exists(sharedDesktop))
                {
                    string[] dirs = Directory.GetDirectories(sharedDesktop, "11.*");
                    if (dirs != null && dirs.Length > 0)
                    {
                        for (int i = 0; i < dirs.Length; i++)
                        {
                            if (File.Exists(Path.Combine(dirs[i], "PresentationFramework.dll")))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static string ResolveDotNet11DesktopRuntimeUrl(WebClient client)
        {
            try
            {
                string json = client.DownloadString("https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json");
                Match m = Regex.Match(
                    json,
                    @"https://[^""'\s]+windowsdesktop-runtime-11\.[0-9.]+(?:-preview\.[0-9]+|-rc\.[0-9]+)?-win-x64\.exe",
                    RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    return m.Value;
                }
            }
            catch { }
            return "https://aka.ms/dotnet/11.0/windowsdesktop-runtime-win-x64.exe";
        }

        private static void EnsureDotNetDesktopRuntime(Action<string> statusCallback)
        {
            if (IsDotNet11DesktopRuntimeInstalled())
            {
                return;
            }

            if (statusCallback != null) statusCallback("Загрузка .NET 11 Desktop Runtime...");
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;

            string tempExe = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-11-win-x64.exe");
            try
            {
                using (WebClient client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "SWSpec-Setup");
                    string url = ResolveDotNet11DesktopRuntimeUrl(client);
                    client.DownloadFile(url, tempExe);
                }

                if (statusCallback != null) statusCallback("Автоматическая установка .NET 11 Desktop Runtime...");
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = tempExe,
                    Arguments = "/install /quiet /norestart",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        throw new InvalidOperationException("Не удалось запустить установщик .NET 11 Desktop Runtime.");
                    }

                    proc.WaitForExit();
                    // 0 = success, 3010 = success (reboot recommended), 1638 = newer version already installed
                    if (proc.ExitCode != 0 && proc.ExitCode != 3010 && proc.ExitCode != 1638)
                    {
                        throw new InvalidOperationException(
                            string.Format("Ошибка установки .NET 11 Desktop Runtime (код: {0}).", proc.ExitCode));
                    }
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempExe)) File.Delete(tempExe);
                }
                catch { }
            }
        }

        private static void InstallFont(string targetDir)
        {
            try
            {
                string fontSrc = Path.Combine(targetDir, "Fonts\\GOST-TypeA.ttf");
                if (!File.Exists(fontSrc)) fontSrc = Path.Combine(targetDir, "GOST-TypeA.ttf");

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
                string dllPath = Path.Combine(targetDir, "SWSpec.AddIn.dll");
                if (!File.Exists(dllPath)) dllPath = Path.Combine(targetDir, "SWSpec.AddIn.comhost.dll");

                // 1. Invoke regasm.exe /codebase to register .NET COM component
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

                // 2. Ensure explicit 64-bit registry entries for SolidWorks AddIns and COM host mscoree.dll
                string codebaseUri = "file:///" + dllPath.Replace('\\', '/');

                Action<RegistryHive> registerHive = (hive) =>
                {
                    try
                    {
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                        {
                            // SolidWorks AddIns key
                            using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}"))
                            {
                                if (key != null)
                                {
                                    key.SetValue("", 1, RegistryValueKind.DWord);
                                    key.SetValue("Title", AppTitle, RegistryValueKind.String);
                                    key.SetValue("Description", "Редактор и генератор спецификаций ГОСТ", RegistryValueKind.String);
                                }
                            }

                            // SolidWorks AddInsStartup key
                            using (RegistryKey key = baseKey.CreateSubKey(@"Software\SolidWorks\AddInsStartup\{" + AddInGuid + "}"))
                            {
                                if (key != null)
                                {
                                    key.SetValue("", 1, RegistryValueKind.DWord);
                                }
                            }

                            // COM Class registration with mscoree.dll host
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

                // 3. Ensure ProgramData\SWSpec\logs directory exists and is writable for all users
                try
                {
                    string pd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SWSpec", "logs");
                    if (!Directory.Exists(pd)) Directory.CreateDirectory(pd);
                    ProcessStartInfo psiAcl = new ProcessStartInfo("icacls.exe", "\"" + Path.GetDirectoryName(pd) + "\" /grant *S-1-5-32-545:(OI)(CI)M /T /Q")
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    using (Process pAcl = Process.Start(psiAcl))
                    {
                        if (pAcl != null) pAcl.WaitForExit(5000);
                    }
                }
                catch { }
            }
            catch { }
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
                    if (!string.IsNullOrEmpty(deskDir) && Directory.Exists(deskDir))
                    {
                        dynamic lnk = shell.CreateShortcut(Path.Combine(deskDir, AppTitle + ".lnk"));
                        lnk.TargetPath = exePath;
                        lnk.WorkingDirectory = targetDir;
                        lnk.Description = "Редактор спецификаций";
                        lnk.IconLocation = File.Exists(icoPath) ? (icoPath + ",0") : (exePath + ",0");
                        lnk.Save();
                    }
                }

                if (startMenu)
                {
                    string progDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                    if (!string.IsNullOrEmpty(progDir) && Directory.Exists(progDir))
                    {
                        string menuDir = Path.Combine(progDir, AppTitle);
                        Directory.CreateDirectory(menuDir);

                        dynamic lnk = shell.CreateShortcut(Path.Combine(menuDir, AppTitle + ".lnk"));
                        lnk.TargetPath = exePath;
                        lnk.WorkingDirectory = targetDir;
                        lnk.Description = "Редактор спецификаций";
                        lnk.IconLocation = File.Exists(icoPath) ? (icoPath + ",0") : (exePath + ",0");
                        lnk.Save();

                        dynamic lnkLog = shell.CreateShortcut(Path.Combine(menuDir, "Журнал работы (логи).lnk"));
                        lnkLog.TargetPath = exePath;
                        lnkLog.Arguments = "--logs";
                        lnkLog.WorkingDirectory = targetDir;
                        lnkLog.Description = "Диагностические журналы SW-Specification";
                        if (File.Exists(icoPath)) lnkLog.IconLocation = icoPath + ",0";
                        lnkLog.Save();

                        dynamic lnkUn = shell.CreateShortcut(Path.Combine(menuDir, "Удалить " + AppTitle + ".lnk"));
                        lnkUn.TargetPath = Path.Combine(targetDir, "uninstall.exe");
                        lnkUn.WorkingDirectory = targetDir;
                        lnkUn.Save();
                    }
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
                        key.SetValue("Publisher", "DJEsc", RegistryValueKind.String);
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + unExe + "\"", RegistryValueKind.String);
                        string exe = Path.Combine(targetDir, "SWSpec.exe");
                        key.SetValue("DisplayIcon", File.Exists(ico) ? ico : exe, RegistryValueKind.String);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch { }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private static void RegisterFileAssociation(string targetDir)
        {
            try
            {
                string exePath = Path.Combine(targetDir, "SWSpec.exe");
                string icoPath = Path.Combine(targetDir, "SWSpec.ico");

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
            catch { }
        }

        private static bool IsAdministrator()
        {
            WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity != null)
            {
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            return false;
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

            // If installing to Program Files and not elevated, prompt UAC elevation
            if (!IsAdministrator() && !HasFlag(args, "--no-elevate"))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = Process.GetCurrentProcess().MainModule.FileName;
                    if (args != null && args.Length > 0)
                    {
                        psi.Arguments = FormatCommandLineArgs(args);
                    }
                    psi.Verb = "runas";
                    psi.UseShellExecute = true;
                    Process p = Process.Start(psi);
                    if (p != null)
                    {
                        p.WaitForExit();
                        return p.ExitCode;
                    }
                }
                catch
                {
                    // User declined UAC prompt; continue as current user
                }
            }

            // Silent headless install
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

            SetupApp app = new SetupApp();
            ModernSetupWindow win = new ModernSetupWindow(customDir);
            app.Run(win);
            return 0;
        }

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
