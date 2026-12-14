using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using SWSpec.Core.Services;

namespace SWSpec.SolidWorks;

/// <summary>
/// Сервис регистрации и удаления SolidWorks COM Add-In (.NET Framework 4.8 / regasm / comhost)
/// в реестре Windows (HKCU / HKLM) с генерацией .reg-скриптов.
/// </summary>
public static class AddInRegistry
{
    /// <summary>Уникальный COM CLSID надстройки SWSpec.AddIn.</summary>
    public const string AddInGuid = "4F8F0A2B-3B2C-4E7E-8D2A-9A2E8B3F4A10";

    /// <summary>Отображаемый заголовок надстройки в диспетчере добавлений SolidWorks.</summary>
    public const string DefaultTitle = "SW-Specification";

    /// <summary>Описание надстройки в диспетчере добавлений SolidWorks.</summary>
    public const string DefaultDescription = "Редактор и генератор спецификаций ГОСТ";

    private const string SwAddInsKeyPath = @"SOFTWARE\SolidWorks\AddIns\{" + AddInGuid + "}";
    private const string SwStartupKeyPath = @"Software\SolidWorks\AddInsStartup\{" + AddInGuid + "}";
    private const string ClsidKeyPath = @"CLSID\{" + AddInGuid + "}";

    /// <summary>
    /// Регистрирует COM-надстройку в HKCU и (при наличии прав) HKLM для SolidWorks 2020 SP5.0 – 2026+.
    /// </summary>
    public static bool RegisterAddIn(
        out string? message,
        string? dllPathOverride = null,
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
            var dllPath = dllPathOverride;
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
                        var psi = new ProcessStartInfo
                        {
                            FileName = regasm,
                            Arguments = $"/codebase /tlb:\"{tlb}\" /silent \"{dllPath}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using var p = Process.Start(psi);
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
                catch (Exception ex)
                {
                    DiagnosticLog.Warn("AddInRegistry", $"Не удалось записать ключи COM-надстройки в куст {hive}.", ex);
                }
            }

            RegisterHive(RegistryHive.CurrentUser);
            RegisterHive(RegistryHive.LocalMachine);

            message = $"Надстройка '{title}' успешно зарегистрирована в SolidWorks.";
            DiagnosticLog.Info("AddInRegistry", message);
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("AddInRegistry", "Критическая ошибка регистрации COM-надстройки.", ex);
            message = $"Ошибка регистрации надстройки: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Удаляет ключи регистрации COM-надстройки из реестра Windows (HKCU и HKLM).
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
            using (var baseCu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
            {
                baseCu.DeleteSubKeyTree(SwAddInsKeyPath, false);
                using (var startupKey = baseCu.OpenSubKey(@"Software\SolidWorks\AddInsStartup", true))
                {
                    startupKey?.DeleteValue("{" + AddInGuid + "}", false);
                }
                baseCu.DeleteSubKeyTree(@"Software\Classes\" + ClsidKeyPath, false);
                baseCu.DeleteSubKeyTree(@"Software\Classes\SWSpec.AddIn", false);
            }

            try
            {
                using var baseHklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                baseHklm.DeleteSubKeyTree(SwAddInsKeyPath, false);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("AddInRegistry", "Не удалось удалить ветку COM-надстройки из HKLM (возможна нехватка прав администратора).", ex);
            }

            message = "Надстройка SW-Specification успешно разрегистрирована.";
            DiagnosticLog.Info("AddInRegistry", message);
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("AddInRegistry", "Ошибка разрегистрации COM-надстройки.", ex);
            message = $"Ошибка разрегистрации: {ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// Генерирует автономные файлы <c>install_addin.reg</c> и <c>uninstall_addin.reg</c>
    /// для ручной установки или удаления надстройки.
    /// </summary>
    public static void GenerateRegistryScripts(string outputDirectory, string? addInDllPath = null)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory)) return;

        Directory.CreateDirectory(outputDirectory);
        var dllPath = addInDllPath ?? Path.Combine(outputDirectory, "SWSpec.AddIn.dll");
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
