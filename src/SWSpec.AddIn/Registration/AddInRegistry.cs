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
        string? comHostDllPath = null,
        string title = DefaultTitle,
        string description = DefaultDescription,
        out string? message)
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
                var candidate = Path.Combine(baseDir, "SWSpec.AddIn.comhost.dll");
                if (File.Exists(candidate))
                {
                    dllPath = candidate;
                }
                else
                {
                    dllPath = Path.Combine(baseDir, "SWSpec.AddIn.dll");
                }
            }

            // 1. Регистрация в HKCU\Software\SolidWorks\AddIns\{GUID}
            using (var key = Registry.CurrentUser.CreateSubKey(SwAddInsKeyPath))
            {
                if (key != null)
                {
                    key.SetValue("Title", title, RegistryValueKind.String);
                    key.SetValue("Description", description, RegistryValueKind.String);
                    key.SetValue("Default", 1, RegistryValueKind.DWord);
                }
            }

            // 2. Регистрация в HKCU\Software\SolidWorks\AddInsStartup\{GUID} (Автозапуск)
            using (var key = Registry.CurrentUser.CreateSubKey(SwStartupKeyPath))
            {
                key?.SetValue(string.Empty, 1, RegistryValueKind.DWord);
            }

            // 3. Попытка регистрации в HKLM (если есть повышенные права)
            try
            {
                using var hklmKey = Registry.LocalMachine.CreateSubKey(SwAddInsKeyPath);
                if (hklmKey != null)
                {
                    hklmKey.SetValue("Title", title, RegistryValueKind.String);
                    hklmKey.SetValue("Description", description, RegistryValueKind.String);
                    hklmKey.SetValue("Default", 1, RegistryValueKind.DWord);
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Запись в HKLM требует прав администратора; регистрация в HKCU достаточна для работы SolidWorks.
            }

            // 4. Регистрация COM-сервера в HKCU\Software\Classes\CLSID\{GUID}
            using (var clsidKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ClsidKeyPath))
            {
                if (clsidKey != null)
                {
                    clsidKey.SetValue(string.Empty, title);
                    using var inprocKey = clsidKey.CreateSubKey("InprocServer32");
                    if (inprocKey != null)
                    {
                        inprocKey.SetValue(string.Empty, dllPath);
                        inprocKey.SetValue("ThreadingModel", "Both");
                    }
                }
            }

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

        var dllPath = comHostDllPath ?? Path.Combine(AppContext.BaseDirectory, "SWSpec.AddIn.comhost.dll");
        var escapedPath = dllPath.Replace(@"\", @"\\");

        var installReg = $@"Windows Registry Editor Version 5.00

; SW-Specification SolidWorks Add-In Registration
; Compatible with SolidWorks 2020 SP5.0 - 2026+

[HKEY_CURRENT_USER\Software\SolidWorks\AddIns\{{{AddInGuid}}}]
""Title""=""{DefaultTitle}""
""Description""=""{DefaultDescription}""
""Default""=dword:00000001

[HKEY_CURRENT_USER\Software\SolidWorks\AddInsStartup\{{{AddInGuid}}}]
@=dword:00000001

[HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}]
@=""{DefaultTitle}""

[HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}\InprocServer32]
@=""{escapedPath}""
""ThreadingModel""=""Both""
";

        var uninstallReg = $@"Windows Registry Editor Version 5.00

; SW-Specification SolidWorks Add-In Removal

[-HKEY_CURRENT_USER\Software\SolidWorks\AddIns\{{{AddInGuid}}}]
[-HKEY_CURRENT_USER\Software\Classes\CLSID\{{{AddInGuid}}}]

[HKEY_CURRENT_USER\Software\SolidWorks\AddInsStartup]
""{{{AddInGuid}}}""=-
";

        File.WriteAllText(Path.Combine(outputDirectory, "install_addin.reg"), installReg);
        File.WriteAllText(Path.Combine(outputDirectory, "uninstall_addin.reg"), uninstallReg);
    }
}
