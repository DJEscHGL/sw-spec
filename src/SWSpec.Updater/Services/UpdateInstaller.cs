using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWSpec.Core.Services;

namespace SWSpec.Updater.Services;

/// <summary>
/// Шаги процесса установки обновления.
/// </summary>
public enum UpdateStep
{
    Initializing,
    WaitingForProcesses,
    CreatingBackup,
    ExtractingFiles,
    RegisteringAddIn,
    Restarting,
    Completed,
    Failed,
    RollingBack,
    RolledBack
}

/// <summary>
/// Отчет о текущем состоянии и прогрессе выполнения обновления.
/// </summary>
public sealed record UpdateProgressReport
{
    public UpdateStep Step { get; init; }
    public string StatusMessage { get; init; } = string.Empty;
    public string DetailMessage { get; init; } = string.Empty;
    public double? ProgressPercentage { get; init; }
    public bool IsIndeterminate => ProgressPercentage == null;
}

/// <summary>
/// Результат выполнения операции обновления SW-Specification.
/// </summary>
public sealed record UpdateResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? BackupDirectory { get; init; }
    public int FilesExtracted { get; init; }
    public int FilesSkippedWhiteLabel { get; init; }
    public bool RolledBack { get; init; }
    public bool ComAddInRegistered { get; init; }
    public bool Restarted { get; init; }
    public Exception? Exception { get; init; }

    public static UpdateResult Ok(
        string message,
        string backupDir,
        int filesExtracted,
        int filesSkipped,
        bool comRegistered,
        bool restarted) => new()
    {
        Success = true,
        Message = message,
        BackupDirectory = backupDir,
        FilesExtracted = filesExtracted,
        FilesSkippedWhiteLabel = filesSkipped,
        ComAddInRegistered = comRegistered,
        Restarted = restarted
    };

    public static UpdateResult Fail(
        string message,
        Exception? ex,
        string? backupDir = null,
        bool rolledBack = false) => new()
    {
        Success = false,
        Message = message,
        Exception = ex,
        BackupDirectory = backupDir,
        RolledBack = rolledBack
    };
}

/// <summary>
/// Сервис безопасной установки обновления SW-Specification из архива .zip.
/// Обеспечивает ожидание процессов SolidWorks и SWSpec.App, создание резервной копии,
/// защиту настроек White-Label (config/profiles/ и user_settings.json),
/// гарантированный откат (Rollback) при сбое, саморегистрацию COM надстройки и перезапуск.
/// </summary>
public sealed class UpdateInstaller
{
    /// <summary>Устаревшие относительные пути файлов прошлых версий, подлежащие удалению при обновлении.</summary>
    private static readonly string[] ObsoleteRelativeFiles =
    {
        @"tools\export_pdf.py",
        @"templates\formats\a4_format.json",
        @"templates\fonts\GOST-TypeA.ttf",
        "install_addin.reg",
        "uninstall_addin.reg",
        "unregister_addin.bat",
        "unregister_addin.ps1",
        "unregister_addin.reg",
        "run_preview.bat",
        "run_preview.ps1",
        "open_logs.bat",
        "open_logs.ps1",
        "register_addin.bat",
        "register_addin.ps1",
        "SWSpec.bat",
        "SWSpec.App.ps1",
        "SWSpec.AddIn.comhost.dll"
    };

    /// <summary>Каталоги прежних версий, удаляемые если они опустели после очистки устаревших файлов.</summary>
    private static readonly string[] ObsoleteRelativeDirectories =
    {
        @"tools",
        @"templates\formats",
        @"templates\fonts"
    };

    /// <summary>Список имен COM-бинарных файлов, требующих перерегистрации надстройки при изменении.</summary>
    private static readonly HashSet<string> ComBinaryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SWSpec.AddIn.dll",
        "SWSpec.AddIn.comhost.dll",
        "SWSpec.SolidWorks.dll",
        "SWSpec.App.exe",
        "SWSpec.exe"
    };

    /// <summary>
    /// Выполняет полный цикл установки обновления.
    /// </summary>
    public async Task<UpdateResult> InstallAsync(
        CommandLineOptions options,
        IProgress<UpdateProgressReport>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.IsValid)
        {
            var err = options.ErrorMessage ?? "Некорректные параметры обновления.";
            Report(progress, UpdateStep.Failed, "Ошибка параметров обновления", err, 0);
            return UpdateResult.Fail(err, null);
        }

        if (!File.Exists(options.PackagePath))
        {
            var err = $"Файл пакета обновления не найден: '{options.PackagePath}'.";
            Report(progress, UpdateStep.Failed, "Пакет обновления не найден", err, 0);
            return UpdateResult.Fail(err, new FileNotFoundException(err, options.PackagePath));
        }

        string targetDir = Path.GetFullPath(options.TargetDirectory);
        if (!Directory.Exists(targetDir))
        {
            Directory.CreateDirectory(targetDir);
        }

        string currentVerTag = !string.IsNullOrWhiteSpace(options.CurrentVersion)
            ? options.CurrentVersion.Trim().TrimStart('v', 'V')
            : "previous";
        string backupDir = Path.Combine(Path.GetTempPath(), $"SWSpec_backup_v{currentVerTag}_{Guid.NewGuid():N}");

        // 1. Ожидание закрытия запущенных процессов SolidWorks и SWSpec
        if (!options.SkipProcessWait)
        {
            try
            {
                await WaitForProcessesExitAsync(targetDir, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Report(progress, UpdateStep.Failed, "Обновление отменено пользователем", string.Empty, 0);
                return UpdateResult.Fail("Обновление отменено пользователем.", null);
            }
            catch (Exception ex)
            {
                Report(progress, UpdateStep.Failed, "Процессы не были закрыты", ex.Message, 0);
                return UpdateResult.Fail(ex.Message, ex);
            }
        }

        // 2. Создание резервной копии целевого каталога
        try
        {
            Report(progress, UpdateStep.CreatingBackup, "Создание резервной копии...", $"Каталог: _backup_v{currentVerTag}", null);
            CreateBackup(targetDir, backupDir, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Report(progress, UpdateStep.Failed, "Обновление отменено пользователем", string.Empty, 0);
            return UpdateResult.Fail("Обновление отменено пользователем при создании резервной копии.", null);
        }
        catch (Exception ex)
        {
            Report(progress, UpdateStep.Failed, "Ошибка создания резервной копии", ex.Message, 0);
            return UpdateResult.Fail($"Не удалось создать резервную копию: {ex.Message}", ex);
        }

        // 3. Распаковка архива обновления с защитой White-Label и гарантированным Rollback
        int extractedCount = 0;
        int skippedWhiteLabelCount = 0;
        bool comBinariesChanged = false;
        var newFilesCreated = new List<string>();

        try
        {
            Report(progress, UpdateStep.ExtractingFiles, "Установка обновлений...", "Чтение архива пакета...", 0);

            using (var archive = ZipFile.OpenRead(options.PackagePath))
            {
                var validEntries = archive.Entries.ToList();
                int totalEntries = validEntries.Count;

                for (int i = 0; i < totalEntries; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var entry = validEntries[i];
                    var rawFullName = entry.FullName;
                    var normalizedUnix = rawFullName.Replace('\\', '/').TrimStart('/');

                    // Пропуск каталогов
                    if (string.IsNullOrEmpty(entry.Name) || normalizedUnix.EndsWith('/'))
                    {
                        var dirPath = Path.Combine(targetDir, rawFullName.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(dirPath);
                        continue;
                    }

                    var destinationPath = Path.Combine(targetDir, rawFullName.Replace('/', Path.DirectorySeparatorChar));

                    // CRITICAL WHITE-LABEL & USER SETTINGS PROTECTION:
                    // 1. Никогда не перезаписывать файлы внутри config/profiles/ и config/themes/
                    if ((normalizedUnix.StartsWith("config/profiles/", StringComparison.OrdinalIgnoreCase) ||
                         normalizedUnix.StartsWith("config/themes/", StringComparison.OrdinalIgnoreCase)) &&
                        File.Exists(destinationPath))
                    {
                        skippedWhiteLabelCount++;
                        continue;
                    }

                    // 2. Никогда не перезаписывать settings.json и user_settings.json
                    if ((normalizedUnix.Equals("settings.json", StringComparison.OrdinalIgnoreCase) ||
                         normalizedUnix.Equals("config/settings.json", StringComparison.OrdinalIgnoreCase) ||
                         normalizedUnix.Equals("user_settings.json", StringComparison.OrdinalIgnoreCase) ||
                         normalizedUnix.Equals("config/user_settings.json", StringComparison.OrdinalIgnoreCase)) &&
                        File.Exists(destinationPath))
                    {
                        skippedWhiteLabelCount++;
                        continue;
                    }

                    // Проверка на изменение COM-бинарных файлов
                    if (ComBinaryNames.Contains(entry.Name))
                    {
                        comBinariesChanged = true;
                    }

                    // Обеспечиваем существование подпапки
                    var parentDir = Path.GetDirectoryName(destinationPath);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                    }

                    // Снимаем атрибут ReadOnly при перезаписи, если был установлен
                    if (File.Exists(destinationPath))
                    {
                        var attrs = File.GetAttributes(destinationPath);
                        if (attrs.HasFlag(FileAttributes.ReadOnly))
                        {
                            File.SetAttributes(destinationPath, attrs & ~FileAttributes.ReadOnly);
                        }
                    }
                    else
                    {
                        newFilesCreated.Add(destinationPath);
                    }

                    try
                    {
                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Если файл занят текущим процессом (например, сам SWSpec.Updater),
                        // Windows позволяет переименовать запущенный бинарник в .old и записать новый.
                        var stalePath = destinationPath + ".old";
                        if (File.Exists(stalePath))
                        {
                            try { File.Delete(stalePath); } catch { }
                        }
                        File.Move(destinationPath, stalePath, overwrite: true);
                        entry.ExtractToFile(destinationPath, overwrite: true);
                    }
                    extractedCount++;

                    double pct = totalEntries > 0 ? (double)(i + 1) / totalEntries * 100.0 : 100.0;
                    Report(progress, UpdateStep.ExtractingFiles, "Установка обновлений...", entry.Name, pct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            Report(progress, UpdateStep.RollingBack, "Отмена обновления. Выполняется откат изменений...", string.Empty, null);
            RollbackFromBackup(backupDir, targetDir, newFilesCreated);
            Report(progress, UpdateStep.RolledBack, "Откат завершен", "Предыдущая версия восстановлена.", 0);
            return UpdateResult.Fail("Установка обновления отменена пользователем. Изменения успешно откатаны.", null, backupDir, rolledBack: true);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("UpdateInstaller", "Сбой установки обновления; выполняется откат.", ex, DiagnosticLog.UpdaterLogFileName);
            Report(progress, UpdateStep.RollingBack, "Ошибка установки. Выполняется откат изменений...", ex.Message, null);
            try
            {
                RollbackFromBackup(backupDir, targetDir, newFilesCreated);
                DiagnosticLog.Info("UpdateInstaller", "Откат файлов из резервной копии выполнен успешно.", DiagnosticLog.UpdaterLogFileName);
                Report(progress, UpdateStep.RolledBack, "Откат завершен", $"Предыдущая версия восстановлена: {ex.Message}", 0);
                return UpdateResult.Fail($"Ошибка при копировании файлов: {ex.Message}. Предыдущее состояние успешно восстановлено из резервной копии.", ex, backupDir, rolledBack: true);
            }
            catch (Exception rollbackEx)
            {
                DiagnosticLog.Error("UpdateInstaller", "Критическая ошибка при откате обновления.", rollbackEx, DiagnosticLog.UpdaterLogFileName);
                var combined = new AggregateException("Произошла ошибка при установке файлов обновления и сбой при откате.", ex, rollbackEx);
                Report(progress, UpdateStep.Failed, "Критическая ошибка при откате", combined.Message, 0);
                return UpdateResult.Fail(combined.Message, combined, backupDir, rolledBack: false);
            }
        }

        // 4. Регистрация COM-надстройки SolidWorks при изменении бинарников
        bool registeredOk = false;
        if (comBinariesChanged)
        {
            try
            {
                Report(progress, UpdateStep.RegisteringAddIn, "Регистрация надстройки SolidWorks...", "Вызов SWSpec.App.exe --register-addin", null);
                registeredOk = await RegisterAddInAsync(targetDir, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Не роняем все обновление, если регистрация завершилась с предупреждением
                Report(progress, UpdateStep.RegisteringAddIn, "Предупреждение регистрации", ex.Message, null);
            }
        }

        // 5. Очистка устаревших файлов прошлых версий, временного бэкапа и папок _backup_*
        CleanupObsoleteFiles(targetDir);
        CleanupBackups(targetDir, backupDir);
        UpdateUninstallRegistryMetadata(targetDir, options.NewVersion);

        // 6. Автоматический перезапуск приложения при наличии флага --auto-restart
        bool restarted = false;
        if (options.AutoRestart)
        {
            try
            {
                Report(progress, UpdateStep.Restarting, "Перезапуск приложения...", "Запуск SWSpec.App.exe", 100);
                restarted = RestartApplication(targetDir);
            }
            catch (Exception ex)
            {
                Report(progress, UpdateStep.Restarting, "Не удалось автоматически перезапустить приложение", ex.Message, 100);
            }
        }

        string doneMessage = !string.IsNullOrWhiteSpace(options.NewVersion)
            ? $"Обновление до версии v{options.NewVersion} успешно завершено!"
            : "Обновление успешно завершено!";

        Report(progress, UpdateStep.Completed, doneMessage, $"Распаковано файлов: {extractedCount}, сохранено профилей: {skippedWhiteLabelCount}.", 100);

        return UpdateResult.Ok(
            doneMessage,
            backupDir,
            extractedCount,
            skippedWhiteLabelCount,
            registeredOk,
            restarted);
    }

    /// <summary>
    /// Удаляет устаревшие файлы и опустевшие подкаталоги предыдущих версий из каталога установки,
    /// не затрагивая пользовательские профили, темы и настройки White-Label.
    /// </summary>
    public static int CleanupObsoleteFiles(string targetDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory) || !Directory.Exists(targetDirectory))
        {
            return 0;
        }

        int removedCount = 0;

        foreach (var relPath in ObsoleteRelativeFiles)
        {
            var fullPath = Path.Combine(targetDirectory, relPath);
            if (!File.Exists(fullPath))
            {
                continue;
            }

            try
            {
                var attrs = File.GetAttributes(fullPath);
                if (attrs.HasFlag(FileAttributes.ReadOnly))
                {
                    File.SetAttributes(fullPath, attrs & ~FileAttributes.ReadOnly);
                }
                File.Delete(fullPath);
                removedCount++;
            }
            catch
            {
                // Не прерываем обновление, если устаревший файл временно заблокирован ОС.
            }
        }

        foreach (var pattern in new[] { "*.pdb", "*.old" })
        {
            try
            {
                foreach (var staleFile in Directory.EnumerateFiles(targetDirectory, pattern, SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        File.Delete(staleFile);
                        removedCount++;
                    }
                    catch { }
                }
            }
            catch { }
        }

        foreach (var relDir in ObsoleteRelativeDirectories)
        {
            var fullDir = Path.Combine(targetDirectory, relDir);
            try
            {
                if (Directory.Exists(fullDir) && !Directory.EnumerateFileSystemEntries(fullDir).Any())
                {
                    Directory.Delete(fullDir, recursive: false);
                }
            }
            catch { }
        }

        return removedCount;
    }

    private static void CleanupBackups(string targetDir, string tempBackupDir)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(tempBackupDir) && Directory.Exists(tempBackupDir))
            {
                Directory.Delete(tempBackupDir, recursive: true);
            }
        }
        catch { }

        try
        {
            if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir))
            {
                foreach (var legacyDir in Directory.EnumerateDirectories(targetDir, "_backup_*"))
                {
                    try { Directory.Delete(legacyDir, recursive: true); } catch { }
                }
            }
        }
        catch { }
    }

    private static void UpdateUninstallRegistryMetadata(string targetDir, string? newVersion)
    {
        try
        {
            using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
                Microsoft.Win32.RegistryHive.CurrentUser,
                Microsoft.Win32.RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\SWSpec", writable: true);
            if (key == null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(newVersion))
            {
                key.SetValue("DisplayVersion", newVersion.Trim().TrimStart('v', 'V'), Microsoft.Win32.RegistryValueKind.String);
            }

            key.SetValue("Publisher", "DJEsc", Microsoft.Win32.RegistryValueKind.String);

            var ico = Path.Combine(targetDir, "SWSpec.ico");
            var exe = Path.Combine(targetDir, "SWSpec.exe");
            if (File.Exists(ico))
            {
                key.SetValue("DisplayIcon", ico, Microsoft.Win32.RegistryValueKind.String);
            }
            else if (File.Exists(exe))
            {
                key.SetValue("DisplayIcon", exe, Microsoft.Win32.RegistryValueKind.String);
            }
        }
        catch { }
    }

    /// <summary>
    /// Проверяет и ожидает завершения процессов SolidWorks и SWSpec.App.
    /// </summary>
    public static async Task WaitForProcessesExitAsync(
        string targetDirectory,
        IProgress<UpdateProgressReport>? progress,
        CancellationToken cancellationToken,
        TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        var startTime = DateTime.UtcNow;

        while (DateTime.UtcNow - startTime < effectiveTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var blocking = GetBlockingProcesses(targetDirectory);
            if (blocking.Count == 0)
            {
                return;
            }

            var names = string.Join(", ", blocking.Select(p => p.ProcessName).Distinct());
            Report(
                progress,
                UpdateStep.WaitingForProcesses,
                "Ожидание закрытия SolidWorks и SW-Спецификация...",
                $"Запущены процессы: {names}. Пожалуйста, сохраните работу и закройте их.",
                null);

            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }

        var remaining = GetBlockingProcesses(targetDirectory);
        if (remaining.Count > 0)
        {
            var names = string.Join(", ", remaining.Select(p => p.ProcessName).Distinct());
            throw new TimeoutException($"Не удалось продолжить обновление: процесс(ы) [{names}] все еще запущены.");
        }
    }

    /// <summary>
    /// Находит все запущенные процессы SolidWorks или процессы, запущенные из целевого каталога SWSpec.
    /// </summary>
    public static List<Process> GetBlockingProcesses(string targetDirectory)
    {
        var result = new List<Process>();
        var candidateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SLDWORKS",
            "SWSpec.App",
            "SWSpec"
        };

        var allProcesses = Process.GetProcesses();
        string normalizedTarget = !string.IsNullOrWhiteSpace(targetDirectory)
            ? Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar
            : string.Empty;

        var currentPid = Environment.ProcessId;
        foreach (var proc in allProcesses)
        {
            try
            {
                if (proc.Id == currentPid ||
                    proc.ProcessName.StartsWith("SWSpec.Updater", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (candidateNames.Contains(proc.ProcessName))
                {
                    result.Add(proc);
                    continue;
                }

                if (!string.IsNullOrEmpty(normalizedTarget))
                {
                    try
                    {
                        var modulePath = proc.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(modulePath) &&
                            modulePath.StartsWith(normalizedTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(proc);
                        }
                    }
                    catch
                    {
                        // Доступ к чужим системным процессам запрещен — безопасно игнорируем
                    }
                }
            }
            catch
            {
                // Процесс мог завершиться во время проверки
            }
        }

        return result;
    }

    /// <summary>
    /// Создает резервную копию файлов установленного приложения.
    /// Исключает каталоги предыдущих бэкапов (_backup_*).
    /// </summary>
    public static void CreateBackup(
        string targetDirectory,
        string backupDirectory,
        IProgress<UpdateProgressReport>? progress,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(targetDirectory))
        {
            return;
        }

        if (Directory.Exists(backupDirectory))
        {
            try
            {
                Directory.Delete(backupDirectory, recursive: true);
            }
            catch
            {
                // Если не удалось удалить старый бэкап целиком, перезапишем файлы поверх
            }
        }

        Directory.CreateDirectory(backupDirectory);

        var allFiles = Directory.EnumerateFiles(targetDirectory, "*", SearchOption.AllDirectories);
        string normalizedTarget = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var file in allFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var rel = Path.GetRelativePath(targetDirectory, file);

            // Исключаем каталоги бэкапов из резервной копии
            if (rel.StartsWith("_backup_", StringComparison.OrdinalIgnoreCase) ||
                rel.Contains($"{Path.DirectorySeparatorChar}_backup_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dest = Path.Combine(backupDirectory, rel);
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            File.Copy(file, dest, overwrite: true);
        }
    }

    /// <summary>
    /// Выполняет откат файлов из каталога резервной копии и удаляет новые незавершенные файлы.
    /// </summary>
    public static void RollbackFromBackup(
        string backupDirectory,
        string targetDirectory,
        IEnumerable<string>? newlyCreatedFiles = null)
    {
        if (newlyCreatedFiles != null)
        {
            foreach (var newFile in newlyCreatedFiles)
            {
                try
                {
                    if (File.Exists(newFile))
                    {
                        File.Delete(newFile);
                    }
                }
                catch
                {
                    // Подавление ошибок удаления временных файлов при откате
                }
            }
        }

        if (!Directory.Exists(backupDirectory))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(backupDirectory, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(backupDirectory, file);
            var dest = Path.Combine(targetDirectory, rel);
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            if (File.Exists(dest))
            {
                var attrs = File.GetAttributes(dest);
                if (attrs.HasFlag(FileAttributes.ReadOnly))
                {
                    File.SetAttributes(dest, attrs & ~FileAttributes.ReadOnly);
                }
            }

            File.Copy(file, dest, overwrite: true);
        }
    }

    /// <summary>
    /// Вызывает SWSpec.App.exe --register-addin для перерегистрации COM надстройки SolidWorks.
    /// </summary>
    public static async Task<bool> RegisterAddInAsync(string targetDirectory, CancellationToken cancellationToken)
    {
        var appExe = Path.Combine(targetDirectory, "SWSpec.exe");
        if (!File.Exists(appExe))
        {
            appExe = Path.Combine(targetDirectory, "SWSpec.App.exe");
        }
        if (!File.Exists(appExe))
        {
            return false;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = appExe,
            Arguments = "--register-addin --silent",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = targetDirectory
        };

        using var proc = Process.Start(startInfo);
        if (proc == null)
        {
            return false;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linkedCts.CancelAfter(TimeSpan.FromSeconds(20));

        await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        return proc.ExitCode == 0;
    }

    /// <summary>
    /// Запускает обновленный экземпляр SWSpec.exe (или SWSpec.App.exe).
    /// </summary>
    public static bool RestartApplication(string targetDirectory)
    {
        var appExe = Path.Combine(targetDirectory, "SWSpec.exe");
        if (!File.Exists(appExe))
        {
            appExe = Path.Combine(targetDirectory, "SWSpec.App.exe");
        }
        if (!File.Exists(appExe))
        {
            return false;
        }

        // Важно: запускаем SWSpec.exe через explorer.exe (без прав администратора),
        // чтобы Windows UIPI не блокировал скриншоты и горячие клавиши внутри программы.
        try
        {
            var explorerStart = new ProcessStartInfo("explorer.exe", $"\"{appExe}\"")
            {
                UseShellExecute = true
            };
            var explorerProc = Process.Start(explorerStart);
            if (explorerProc != null)
            {
                return true;
            }
        }
        catch
        {
            // Fallback below
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = appExe,
            UseShellExecute = true,
            WorkingDirectory = targetDirectory
        };

        var proc = Process.Start(startInfo);
        return proc != null;
    }

    private static void Report(
        IProgress<UpdateProgressReport>? progress,
        UpdateStep step,
        string status,
        string detail,
        double? percent)
    {
        if (step != UpdateStep.ExtractingFiles || percent == null || percent <= 0 || percent >= 100)
        {
            DiagnosticLog.Info("UpdateInstaller", $"[{step}] {status} {detail}".Trim(), DiagnosticLog.UpdaterLogFileName);
        }

        progress?.Report(new UpdateProgressReport
        {
            Step = step,
            StatusMessage = status,
            DetailMessage = detail,
            ProgressPercentage = percent
        });
    }
}
