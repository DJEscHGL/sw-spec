using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using SWSpec.App.Services;
using SWSpec.App.Views;
using SWSpec.Core.Services;
using SWSpec.SolidWorks;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;
using SWSpec.UI.Views;

namespace SWSpec.App;

/// <summary>
/// Точка входа нативного WPF-приложения SW-Specification (.NET 11).
/// Обрабатывает CLI-флаги, регистрацию Add-In, единый экземпляр IPC и фоновый --sync-drawing.
/// </summary>
public partial class App : Application
{
    /// <summary>Действие запуска, разобранное из аргументов командной строки.</summary>
    public sealed record StartupAction(string Action, string TargetPath);

    private static readonly JsonSerializerOptions IpcJsonOptions = new() { WriteIndented = true };

    // P/Invoke WinAPI для единого AppUserModelID, поиска уже открытого окна приложения и передачи фокуса.
    [DllImport("shell32.dll", SetLastError = true)]
    private static extern void SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string AppID);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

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

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("shell32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var appArgs = e.Args ?? Array.Empty<string>();
        DiagnosticLog.Info("App", $"Запуск SW-Specification v{MainViewModel.GetCurrentAppVersion()}, args=[{string.Join(" ", appArgs)}]");

        AppDomain.CurrentDomain.UnhandledException += (_, domainArgs) =>
        {
            DiagnosticLog.Error("AppDomain", $"Критическое необработанное исключение (IsTerminating={domainArgs.IsTerminating}).", domainArgs.ExceptionObject as Exception);
        };

        TaskScheduler.UnobservedTaskException += (_, taskArgs) =>
        {
            DiagnosticLog.Error("TaskScheduler", "Необработанное исключение в фоновой задаче.", taskArgs.Exception);
            taskArgs.SetObserved();
        };

        DispatcherUnhandledException += (_, args) =>
        {
            DiagnosticLog.Error("Dispatcher", "Необработанное исключение UI-потока.", args.Exception);
            args.Handled = true;
            try
            {
                ThemedMessageDialog.Show(
                    $"Произошла непредвиденная ошибка:\n{args.Exception.Message}",
                    "SW-Specification",
                    ThemedMessageButtons.Ok,
                    ThemedMessageKind.Error);
            }
            catch (Exception dialogEx)
            {
                DiagnosticLog.Error("Dispatcher", "Сбой показа ThemedMessageDialog при обработке исключения.", dialogEx);
                MessageBox.Show(
                    $"Произошла непредвиденная ошибка:\n{args.Exception.Message}",
                    "SW-Specification",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        };

        ThemeManager.Instance.SetTheme(AppTheme.Dark);
        var args = appArgs;

        if (HasFlag(args, "--logs") || HasFlag(args, "/logs") || HasFlag(args, "-logs") || HasFlag(args, "--log"))
        {
            ShowDiagnosticLogs();
            Shutdown(0);
            return;
        }

        if (HasFlag(args, "--register-addin") || HasFlag(args, "/register") || HasFlag(args, "-register"))
        {
            var success = AddInRegistry.RegisterAddIn(out var msg);
            if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
            {
                ThemedMessageDialog.Show(
                    msg ?? (success ? "Успешно" : "Ошибка"),
                    "Регистрация SW-Specification",
                    ThemedMessageButtons.Ok,
                    success ? ThemedMessageKind.Info : ThemedMessageKind.Error);
            }
            Shutdown(success ? 0 : 1);
            return;
        }

        if (HasFlag(args, "--unregister-addin") || HasFlag(args, "/unregister") || HasFlag(args, "-unregister"))
        {
            var success = AddInRegistry.UnregisterAddIn(out var msg);
            if (!HasFlag(args, "--silent") && !HasFlag(args, "/s") && !HasFlag(args, "-s"))
            {
                ThemedMessageDialog.Show(
                    msg ?? (success ? "Успешно" : "Ошибка"),
                    "Удаление надстройки SW-Specification",
                    ThemedMessageButtons.Ok,
                    success ? ThemedMessageKind.Info : ThemedMessageKind.Error);
            }
            Shutdown(success ? 0 : 1);
            return;
        }

        if (HasFlag(args, "--generate-reg"))
        {
            var outDir = AppContext.BaseDirectory;
            AddInRegistry.GenerateRegistryScripts(outDir);
            Shutdown(0);
            return;
        }

        var startup = ParseStartupAction(args);
        bool isSyncDrawingOnly = string.Equals(startup.Action, "sync-drawing", StringComparison.OrdinalIgnoreCase);

        // Single-instance check: forward IPC command to existing SW-Specification window
        var existingHwnd = FindExistingAppWindow();
        if (existingHwnd != IntPtr.Zero)
        {
            if (!isSyncDrawingOnly)
            {
                ActivateWindow(existingHwnd);
            }
            WriteIpcCommand(startup.Action, startup.TargetPath);
            Shutdown(0);
            return;
        }

        RegisterFileAssociation();

        // Sync-drawing without an already-open editor window: run headlessly, show SolidWorks + dialog, then exit
        if (isSyncDrawingOnly)
        {
            try
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var bridge = new SolidWorksCadBridgeService();
                var vm = new MainViewModel();
                vm.SetCadBridgeService(bridge);
                bridge.ActivateSolidWorksWindow();
                await vm.ExecuteUpdateDrawingAsync(startup.TargetPath, fromSolidWorks: true).ConfigureAwait(true);
            }
            finally
            {
                Shutdown(0);
            }
            return;
        }

        var mainWindow = new MainWindow(startup);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    /// <summary>
    /// Разбирает аргументы командной строки (<c>--load-transfer</c>, <c>--read-assembly</c>, <c>--sync-drawing</c> или путь к <c>.swspec</c>).
    /// </summary>
    public static StartupAction ParseStartupAction(string[] args)
    {
        var action = "activate";
        var target = string.Empty;

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i] ?? string.Empty;
            if (a.Equals("--load-transfer", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("/load-transfer", StringComparison.OrdinalIgnoreCase) ||
                a.Equals("--transfer", StringComparison.OrdinalIgnoreCase))
            {
                action = "load-transfer";
                target = ReadNextArgValue(args, ref i);
            }
            else if (a.Equals("--read-assembly", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("/read-assembly", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("--from-cad", StringComparison.OrdinalIgnoreCase))
            {
                action = "read-assembly";
                target = ReadNextArgValue(args, ref i);
            }
            else if (a.Equals("--sync-drawing", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("/sync-drawing", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("-sync-drawing", StringComparison.OrdinalIgnoreCase))
            {
                action = "sync-drawing";
                target = ReadNextArgValue(args, ref i);
            }
            else if (a.EndsWith(".swspec", StringComparison.OrdinalIgnoreCase) ||
                     a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                action = "open-spec";
                target = a;
            }
        }

        return new StartupAction(action, target);
    }

    private static string ReadNextArgValue(string[] args, ref int index)
    {
        if (index + 1 < args.Length && !args[index + 1].StartsWith('-') && !args[index + 1].StartsWith('/'))
        {
            return args[++index];
        }

        return string.Empty;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static IntPtr FindExistingAppWindow()
    {
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero;

        IntPtr foundHwnd = IntPtr.Zero;
        int currentPid = Environment.ProcessId;

        try
        {
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                var sb = new StringBuilder(512);
                GetWindowText(hWnd, sb, sb.Capacity);
                var title = sb.ToString();
                if (!string.IsNullOrEmpty(title) &&
                    title.IndexOf("SW-Specification", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    GetWindowThreadProcessId(hWnd, out uint pid);
                    if (pid == 0 || (int)pid == currentPid) return true;

                    try
                    {
                        using var proc = Process.GetProcessById((int)pid);
                        var pname = proc.ProcessName ?? string.Empty;
                        if (pname.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                        if (!string.Equals(pname, "SWSpec", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(pname, "SWSpec.App", StringComparison.OrdinalIgnoreCase))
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
        catch (Exception ex)
        {
            DiagnosticLog.Warn("App", "Ошибка перечисления окон (EnumWindows) при поиске запущенного экземпляра.", ex);
        }

        return foundHwnd;
    }

    private static void ActivateWindow(IntPtr hWnd)
    {
        try
        {
            GetWindowThreadProcessId(hWnd, out uint targetPid);
            if (targetPid != 0)
            {
                AllowSetForegroundWindow((int)targetPid);
            }

            if (IsIconic(hWnd))
            {
                ShowWindow(hWnd, 9); // SW_RESTORE возвращает свёрнутое окно в его прежнее состояние (Normal/Maximized)
            }
            BringWindowToTop(hWnd);
            // Для корректного перевода фокуса из чужого окна временно прикрепляем поток ввода.
            var foreHwnd = GetForegroundWindow();
            uint foreThread = foreHwnd != IntPtr.Zero ? GetWindowThreadProcessId(foreHwnd, out _) : 0;
            uint currentThread = GetCurrentThreadId();
            if (foreThread != 0 && foreThread != currentThread)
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
        catch (Exception ex)
        {
            DiagnosticLog.Warn("App", "Не удалось активировать уже открытое окно SW-Specification.", ex);
        }
    }

    private static void WriteIpcCommand(string action, string targetPath)
    {
        try
        {
            var ipcDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec");
            Directory.CreateDirectory(ipcDir);
            var ipcFile = Path.Combine(ipcDir, "ipc_command.json");
            var tmpFile = ipcFile + ".tmp";

            var json = JsonSerializer.Serialize(new
            {
                timestamp = DateTime.Now.ToString("o"),
                action,
                targetPath = targetPath ?? string.Empty
            }, IpcJsonOptions);

            File.WriteAllText(tmpFile, json, new UTF8Encoding(false));
            try
            {
                if (File.Exists(ipcFile)) File.Delete(ipcFile);
                File.Move(tmpFile, ipcFile);
            }
            catch
            {
                File.WriteAllText(ipcFile, json, new UTF8Encoding(false));
                try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
            }
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("App", $"Ошибка записи IPC-команды '{action}'.", ex);
        }
    }

    private static void ShowDiagnosticLogs()
    {
        var localLogs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWSpec", "logs");
        var pdLogs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SWSpec", "logs");
        var targetDir = Directory.Exists(localLogs) ? localLogs : (Directory.Exists(pdLogs) ? pdLogs : null);

        if (targetDir != null)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{targetDir}\"") { UseShellExecute = true }); } catch { }
        }

        var candidates = new[]
        {
            Path.Combine(localLogs, "addin.log"),
            Path.Combine(pdLogs, "addin.log"),
            Path.Combine(localLogs, "app.log"),
            Path.Combine(pdLogs, "app.log")
        };

        var logToOpen = candidates.FirstOrDefault(File.Exists);
        if (logToOpen != null)
        {
            try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{logToOpen}\"") { UseShellExecute = true }); } catch { }
        }
        else
        {
            ThemedMessageDialog.Show(
                $"Файлы журнала пока не созданы.\nОжидаемый каталог:\n{targetDir ?? localLogs}",
                "SW-Specification",
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Info);
        }
    }

    private static void RegisterFileAssociation()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var exePath = Environment.ProcessPath ?? Path.Combine(baseDir, "SWSpec.exe");
            var icoPath = Path.Combine(baseDir, "SWSpec.ico");
            if (!File.Exists(icoPath))
            {
                icoPath = exePath;
            }

            using (var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
            {
                if (classes == null) return;
                using (var ext = classes.CreateSubKey(".swspec"))
                {
                    ext?.SetValue("", "SWSpec.Document");
                }
                using (var doc = classes.CreateSubKey("SWSpec.Document"))
                {
                    if (doc == null) return;
                    doc.SetValue("", "Спецификация изделия (SW-Specification)");
                    using (var icon = doc.CreateSubKey("DefaultIcon"))
                    {
                        icon?.SetValue("", icoPath == exePath ? $"\"{icoPath}\",0" : $"{icoPath},0");
                    }
                    using (var cmd = doc.CreateSubKey(@"shell\open\command"))
                    {
                        cmd?.SetValue("", $"\"{exePath}\" \"%1\"");
                    }
                }
            }
            SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("App", "Не удалось зарегистрировать ассоциацию файлов .swspec в HKCU.", ex);
        }
    }
}
