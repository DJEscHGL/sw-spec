using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SWSpec.AddIn.Registration;

/// <summary>
/// Сервис регистрации и удаления SolidWorks Add-In в реестре Windows (HKLM / HKCU).
/// Поддерживает автоматическую регистрацию для SolidWorks 2020 SP5.0 – 2026+,
/// генерацию файлов .reg и работу через параметры командной строки (--register-addin / --unregister-addin).
/// </summary>
public static class AddInRegistry
{
    /// <summary>
    /// Уникальный COM CLSID для надстройки SWSpec.AddIn.
    /// </summary>
    public const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

    /// <summary>
    /// White-Label заголовок надстройки в диспетчере добавления SolidWorks.
    /// </summary>
    public const string DefaultTitle = "SW-Specification";

    /// <summary>
    /// White-Label описание надстройки.
    /// </summary>
    public const string DefaultDescription = "Редактор и генератор спецификаций";

    private const string SwAddInsKeyPath = @"SOFTWARE\SolidWorks\AddIns\{" + AddInGuid + "}";
    private const string SwStartupKeyPath = @"Software\SolidWorks\AddInsStartup\{" + AddInGuid + "}";
    private const string ClsidKeyPath = @"CLSID\{" + AddInGuid + "}";

    /// <summary>
    /// Регистрирует плагин в реестре Windows для текущего пользователя и локальной машины.
    /// </summary>
    public static bool RegisterAddIn(
        out string? message,
        string? comHostDllPath = null,
        string title = DefaultTitle,
        string description = DefaultDescription)
    {
        message = null;
        if (!OperatingSystem.IsWindows())
        {
            message = "Регистрация надстройки SolidWorks поддерживается только в ОС Windows.";
            return false;
        }

        try
        {
            var dllPath = comHostDllPath;
            if (string.IsNullOrWhiteSpace(dllPath))
            {
                var baseDir = AppContext.BaseDirectory;
                var managedDll = Path.Combine(baseDir, "SWSpec.AddIn.dll");
                var comhost = Path.Combine(baseDir, "SWSpec.AddIn.comhost.dll");
                dllPath = File.Exists(managedDll) ? managedDll : comhost;
            }

            var isComHost = dllPath.EndsWith(".comhost.dll", StringComparison.OrdinalIgnoreCase);

            if (!isComHost && File.Exists(dllPath))
            {
                var windir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var regasm = Path.Combine(windir, "Microsoft.NET", "Framework64", "v4.0.30319", "regasm.exe");
                if (!File.Exists(regasm))
                {
                    regasm = Path.Combine(windir, "Microsoft.NET", "Framework", "v4.0.30319", "regasm.exe");
                }
                if (File.Exists(regasm))
                {
                    try
                    {
                        var tlb = Path.ChangeExtension(dllPath, ".tlb");
                        var psi = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = regasm,
                            Arguments = $"/codebase /tlb:\"{tlb}\" /silent \"{dllPath}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using var p = System.Diagnostics.Process.Start(psi);
                        p?.WaitForExit(10000);
                    }
                    catch { }
                }
            }

            var codebaseUri = "file:///" + dllPath.Replace('\\', '/');

            void RegisterHive(RegistryHive hive)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                    using (var key = baseKey.CreateSubKey(@"Software\SolidWorks\AddIns\{" + AddInGuid + "}"))
                    {
                        if (key != null)
                        {
                            key.SetValue(string.Empty, 1, RegistryValueKind.DWord);
                            key.SetValue("Title", title, RegistryValueKind.String);
                            key.SetValue("Description", description, RegistryValueKind.String);
                        }
                    }

                    using (var startup = baseKey.CreateSubKey(SwStartupKeyPath))
                    {
                        startup?.SetValue(string.Empty, 1, RegistryValueKind.DWord);
                    }

                    using (var clsid = baseKey.CreateSubKey(@"Software\Classes\" + ClsidKeyPath))
                    {
                        if (clsid != null)
                        {
                            clsid.SetValue(string.Empty, isComHost ? title : "SWSpec.AddIn.SwAddin");
                            if (!isComHost)
                            {
                                using var cat = clsid.CreateSubKey(@"Implemented Categories\{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}");
                                using var progId = clsid.CreateSubKey("ProgId");
                                progId?.SetValue(string.Empty, "SWSpec.AddIn");
                            }

                            using var inproc = clsid.CreateSubKey("InprocServer32");
                            if (inproc != null)
                            {
                                if (isComHost)
                                {
                                    inproc.SetValue(string.Empty, dllPath);
                                    inproc.SetValue("ThreadingModel", "Both");
                                }
                                else
                                {
                                    inproc.SetValue(string.Empty, "mscoree.dll");
                                    inproc.SetValue("ThreadingModel", "Both");
                                    inproc.SetValue("Class", "SWSpec.AddIn.SwAddin");
                                    inproc.SetValue("Assembly", "SWSpec.AddIn, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null");
                                    inproc.SetValue("RuntimeVersion", "v4.0.30319");
                                    inproc.SetValue("CodeBase", codebaseUri);
                                }
                            }
                        }
                    }

                    if (!isComHost)
                    {
                        using var progIdKey = baseKey.CreateSubKey(@"Software\Classes\SWSpec.AddIn\CLSID");
                        progIdKey?.SetValue(string.Empty, "{" + AddInGuid + "}");
                    }
                }
                catch { }
            }

            RegisterHive(RegistryHive.CurrentUser);
            RegisterHive(RegistryHive.LocalMachine);

            message = $"Надстройка '{title}' успешно зарегистрирована в SolidWorks.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Ошибка регистрации надстройки: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Удаляет регистрационные ключи надстройки из реестра Windows.
    /// </summary>
    public static bool UnregisterAddIn(out string? message)
    {
        message = null;
        if (!OperatingSystem.IsWindows())
        {
            message = "Операция поддерживается только в ОС Windows.";
            return false;
        }

        try
        {
            // 1. Удаление из HKCU AddIns
            Registry.CurrentUser.DeleteSubKeyTree(SwAddInsKeyPath, false);

            // 2. Удаление из HKCU Startup
            using (var startupKey = Registry.CurrentUser.OpenSubKey(@"Software\SolidWorks\AddInsStartup", true))
            {
                startupKey?.DeleteValue("{" + AddInGuid + "}", false);
            }

            // 3. Удаление из HKCU CLSID
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ClsidKeyPath, false);

            // 4. Попытка удаления из HKLM
            try
            {
                Registry.LocalMachine.DeleteSubKeyTree(SwAddInsKeyPath, false);
            }
            catch
            {
                // Подавление ошибок при отсутствии прав администратора
            }

            message = "Надстройка SW-Specification успешно разрегистрирована.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Ошибка разрегистрации: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Генерирует готовые скрипты .reg для установки и удаления надстройки.
    /// </summary>
    public static void GenerateRegistryScripts(string outputDirectory, string? comHostDllPath = null)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory)) return;

        Directory.CreateDirectory(outputDirectory);

        var dllPath = comHostDllPath ?? Path.Combine(outputDirectory, "SWSpec.AddIn.dll");
        var codebase = "file:///" + Path.GetFullPath(dllPath).Replace('\\', '/');

        var installReg = $@"Windows Registry Editor Version 5.00

; SW-Specification SolidWorks Add-In Registration
; Compatible with SolidWorks 2020 SP5.0 - 2026+

[HKEY_CURRENT_USER\Software\SolidWorks\AddIns\{{{AddInGuid}}}]
@=dword:00000001
""Title""=""{DefaultTitle}""
""Description""=""{DefaultDescription}""

[HKEY_CURRENT_USER\Software\SolidWorks\AddInsStartup\{{{AddInGuid}}}]
@=dword:00000001

[HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}]
@=""SWSpec.AddIn.SwAddin""

[HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}\InprocServer32]
@=""mscoree.dll""
""ThreadingModel""=""Both""
""Class""=""SWSpec.AddIn.SwAddin""
""Assembly""=""SWSpec.AddIn, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null""
""RuntimeVersion""=""v4.0.30319""
""CodeBase""=""{codebase}""

[HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}\ProgId]
@=""SWSpec.AddIn""

[HKEY_CURRENT_USER\Software\Classes\SWSpec.AddIn\CLSID]
@=""{{{AddInGuid}}}""
";

        var uninstallReg = $@"Windows Registry Editor Version 5.00

; SW-Specification SolidWorks Add-In Removal

[-HKEY_CURRENT_USER\Software\SolidWorks\AddIns\{{{AddInGuid}}}]
[-HKEY_CURRENT_USER\Software\SolidWorks\AddInsStartup\{{{AddInGuid}}}]
[-HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}]
[-HKEY_CURRENT_USER\Software\Classes\SWSpec.AddIn]
";

        File.WriteAllText(Path.Combine(outputDirectory, "install_addin.reg"), installReg);
        File.WriteAllText(Path.Combine(outputDirectory, "uninstall_addin.reg"), uninstallReg);
    }
}
