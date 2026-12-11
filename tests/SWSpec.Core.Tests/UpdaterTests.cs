using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using SWSpec.Core.Services;
using SWSpec.Updater;
using SWSpec.Updater.Services;
using Xunit;

namespace SWSpec.Core.Tests;

/// <summary>
/// Модульные тесты подсистемы развертывания, инсталляции и автоматического обновления:
/// 1. Семантическое версионирование (SemanticVersion: парсинг, предрелизы, сортировка).
/// 2. Сервис UpdateInstaller (резервные копии, White-Label защита настроек, откат Rollback).
/// 3. Нативный установщик SWSpecSetup.cs и скрипт сборки (шрифт ГОСТ, защита профилей и White-Label).
/// </summary>
public sealed class UpdaterTests : IDisposable
{
    private readonly List<string> _tempDirs = new();

    private string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "swspec_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        _tempDirs.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch
            {
                // Подавление ошибок очистки временных файлов в тестах
            }
        }
    }

    #region 1. SemanticVersion Tests

    [Theory]
    [InlineData("1.0.0", 1, 0, 0, "", false)]
    [InlineData("v2.1.3", 2, 1, 3, "", false)]
    [InlineData("V0.2.0-alpha", 0, 2, 0, "alpha", true)]
    [InlineData("1.0.0-beta.2", 1, 0, 0, "beta.2", true)]
    [InlineData("1.5.0-rc.1+build.42", 1, 5, 0, "rc.1", true)]
    [InlineData("2.4", 2, 4, 0, "", false)]
    public void SemanticVersion_TryParse_ValidFormats_ShouldParseCorrectly(
        string raw, int expectedMajor, int expectedMinor, int expectedPatch, string expectedPrerelease, bool expectedIsPrerelease)
    {
        var ok = SemanticVersion.TryParse(raw, out var version);

        ok.Should().BeTrue();
        version.Major.Should().Be(expectedMajor);
        version.Minor.Should().Be(expectedMinor);
        version.Patch.Should().Be(expectedPatch);
        version.Prerelease.Should().Be(expectedPrerelease);
        version.IsPrerelease.Should().Be(expectedIsPrerelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.0.0")]
    public void SemanticVersion_TryParse_InvalidFormats_ShouldReturnFalse(string? raw)
    {
        var ok = SemanticVersion.TryParse(raw, out var version);

        ok.Should().BeFalse();
        version.Should().Be(default);
    }

    [Theory]
    [InlineData("1.0.0", "0.9.9", 1)]
    [InlineData("0.2.0", "0.2.0", 0)]
    [InlineData("0.1.0", "0.2.0", -1)]
    [InlineData("1.0.0", "1.0.0-alpha", 1)] // Стабильный релиз всегда старше prerelease
    [InlineData("1.0.0-alpha", "1.0.0", -1)]
    [InlineData("1.0.0-beta", "1.0.0-alpha", 1)] // beta старше alpha
    [InlineData("1.0.0-alpha", "1.0.0-beta", -1)]
    [InlineData("0.2.0-alpha", "0.1.0", 1)] // Major/Minor старше независимо от prerelease
    public void SemanticVersion_CompareTo_ShouldOrderCorrectly(string v1Raw, string v2Raw, int expectedSign)
    {
        SemanticVersion.TryParse(v1Raw, out var v1).Should().BeTrue();
        SemanticVersion.TryParse(v2Raw, out var v2).Should().BeTrue();

        var cmp = v1.CompareTo(v2);

        Math.Sign(cmp).Should().Be(expectedSign);
    }

    [Fact]
    public void SemanticVersion_ToString_ShouldFormatCorrectly()
    {
        var stable = new SemanticVersion(1, 2, 3);
        var pre = new SemanticVersion(0, 2, 0, "alpha");

        stable.ToString().Should().Be("1.2.3");
        pre.ToString().Should().Be("0.2.0-alpha");
    }

    #endregion

    #region 2. UpdateInstaller Logic & White-Label Protection Tests

    [Fact]
    public void UpdateInstaller_CreateBackup_ShouldCopyTargetFilesAndExcludePreviousBackups()
    {
        var targetDir = CreateTempDirectory();
        var backupDir = Path.Combine(targetDir, "_backup_v0.1.0");

        // Подготовка файлов в целевом каталоге
        File.WriteAllText(Path.Combine(targetDir, "SWSpec.App.exe"), "APP_CONTENT");
        Directory.CreateDirectory(Path.Combine(targetDir, "config"));
        File.WriteAllText(Path.Combine(targetDir, "config", "settings.json"), "SETTINGS_CONTENT");

        // Имитируем старый каталог резервной копии, который НЕ должен копироваться рекурсивно
        var oldBackupDir = Path.Combine(targetDir, "_backup_v0.0.9");
        Directory.CreateDirectory(oldBackupDir);
        File.WriteAllText(Path.Combine(oldBackupDir, "old.txt"), "OLD_CONTENT");

        // Действие: создание бэкапа
        UpdateInstaller.CreateBackup(targetDir, backupDir, null, CancellationToken.None);

        // Проверки
        File.Exists(Path.Combine(backupDir, "SWSpec.App.exe")).Should().BeTrue();
        File.ReadAllText(Path.Combine(backupDir, "SWSpec.App.exe")).Should().Be("APP_CONTENT");

        File.Exists(Path.Combine(backupDir, "config", "settings.json")).Should().BeTrue();
        File.ReadAllText(Path.Combine(backupDir, "config", "settings.json")).Should().Be("SETTINGS_CONTENT");

        // Старый бэкап не должен попасть в новый бэкап
        Directory.Exists(Path.Combine(backupDir, "_backup_v0.0.9")).Should().BeFalse();
    }

    [Fact]
    public async Task UpdateInstaller_InstallAsync_WhiteLabelProtection_ShouldNeverOverwriteUserProfilesAndSettings()
    {
        var targetDir = CreateTempDirectory();
        var packageDir = CreateTempDirectory();
        var zipPath = Path.Combine(packageDir, "update_package.zip");

        // 1. Создаем существующие файлы пользователя в targetDir
        File.WriteAllText(Path.Combine(targetDir, "SWSpec.App.exe"), "VERSION_1_EXE");

        var targetProfilesDir = Path.Combine(targetDir, "config", "profiles");
        Directory.CreateDirectory(targetProfilesDir);
        var targetDefaultProfile = Path.Combine(targetProfilesDir, "default.json");
        var customUserProfileContent = "{\"developer\": \"Custom User Department\", \"profile_id\": \"USER_PROFILE_123\"}";
        File.WriteAllText(targetDefaultProfile, customUserProfileContent);

        var targetCustomProfile = Path.Combine(targetProfilesDir, "team_custom.json");
        File.WriteAllText(targetCustomProfile, "{\"custom\": true}");

        var targetUserSettings = Path.Combine(targetDir, "user_settings.json");
        var customUserSettingsContent = "{\"theme\": \"Dark\", \"userPersonalKey\": \"DO_NOT_OVERWRITE_XYZ\"}";
        File.WriteAllText(targetUserSettings, customUserSettingsContent);

        // 2. Создаем архив пакета обновления .zip, содержащий обновленные файлы, включая попытку перезаписи профилей
        using (var zipStream = new FileStream(zipPath, FileMode.Create))
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
        {
            // Обновленный exe
            var exeEntry = archive.CreateEntry("SWSpec.App.exe");
            using (var writer = new StreamWriter(exeEntry.Open()))
            {
                writer.Write("VERSION_2_EXE_UPDATED");
            }

            // Попытка перезаписать default.json
            var profileEntry = archive.CreateEntry("config/profiles/default.json");
            using (var writer = new StreamWriter(profileEntry.Open()))
            {
                writer.Write("{\"developer\": \"OVERWRITTEN_DEFAULT_ATTEMPT\"}");
            }

            // Попытка перезаписать user_settings.json
            var settingsEntry = archive.CreateEntry("user_settings.json");
            using (var writer = new StreamWriter(settingsEntry.Open()))
            {
                writer.Write("{\"theme\": \"Light\", \"userPersonalKey\": \"OVERWRITTEN\"}");
            }

            // Новый файл шаблона
            var templateEntry = archive.CreateEntry("templates/new_template.json");
            using (var writer = new StreamWriter(templateEntry.Open()))
            {
                writer.Write("{\"isNewTemplate\": true}");
            }
        }

        // 3. Запуск установки обновления
        var installer = new UpdateInstaller();
        var options = new CommandLineOptions
        {
            TargetDirectory = targetDir,
            PackagePath = zipPath,
            CurrentVersion = "0.1.0",
            NewVersion = "0.2.0",
            AutoRestart = false,
            Silent = true,
            SkipProcessWait = true
        };

        var result = await installer.InstallAsync(options);

        // 4. Проверки результата
        result.Success.Should().BeTrue();
        result.FilesExtracted.Should().BeGreaterThan(0);
        result.FilesSkippedWhiteLabel.Should().Be(2, "Должны быть пропущены config/profiles/default.json и user_settings.json");

        // Бинарник приложения успешно обновлен
        File.ReadAllText(Path.Combine(targetDir, "SWSpec.App.exe")).Should().Be("VERSION_2_EXE_UPDATED");

        // Новый файл шаблона успешно распакован
        File.Exists(Path.Combine(targetDir, "templates", "new_template.json")).Should().BeTrue();

        // КРИТИЧЕСКАЯ WHITE-LABEL ПРОВЕРКА: пользовательский профиль остался нетронутым!
        File.ReadAllText(targetDefaultProfile).Should().Be(customUserProfileContent);
        File.ReadAllText(targetDefaultProfile).Should().NotContain("OVERWRITTEN_DEFAULT_ATTEMPT");

        // КРИТИЧЕСКАЯ ПРОВЕРКА: настройки пользователя не затерты!
        File.ReadAllText(targetUserSettings).Should().Be(customUserSettingsContent);
        File.ReadAllText(targetUserSettings).Should().NotContain("OVERWRITTEN");
    }

    [Fact]
    public void UpdateInstaller_RollbackFromBackup_ShouldRestoreOriginalFilesAndRemoveNewFiles()
    {
        var targetDir = CreateTempDirectory();
        var backupDir = CreateTempDirectory();

        // Исходное состояние в бэкапе
        File.WriteAllText(Path.Combine(backupDir, "file_a.txt"), "ORIGINAL_A");
        File.WriteAllText(Path.Combine(backupDir, "file_b.txt"), "ORIGINAL_B");

        // Состояние в targetDir после частичной установки (повреждено или частично записано)
        File.WriteAllText(Path.Combine(targetDir, "file_a.txt"), "CORRUPTED_A");
        File.Delete(Path.Combine(targetDir, "file_b.txt"));

        // Новый файл, созданный обновлением перед сбоем
        var newFile = Path.Combine(targetDir, "partial_new_file.txt");
        File.WriteAllText(newFile, "NEW_PARTIAL");

        // Действие: откат из бэкапа
        UpdateInstaller.RollbackFromBackup(backupDir, targetDir, new[] { newFile });

        // Проверки
        File.ReadAllText(Path.Combine(targetDir, "file_a.txt")).Should().Be("ORIGINAL_A");
        File.ReadAllText(Path.Combine(targetDir, "file_b.txt")).Should().Be("ORIGINAL_B");
        File.Exists(newFile).Should().BeFalse("Новый незавершенный файл должен быть удален при откате.");
    }

    [Fact]
    public async Task UpdateInstaller_InstallAsync_Cancelled_ShouldRollbackSuccessfully()
    {
        var targetDir = CreateTempDirectory();
        var packageDir = CreateTempDirectory();
        var zipPath = Path.Combine(packageDir, "pkg.zip");

        File.WriteAllText(Path.Combine(targetDir, "app.txt"), "ORIGINAL_APP");

        using (var zipStream = new FileStream(zipPath, FileMode.Create))
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("app.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("NEW_APP");
        }

        var installer = new UpdateInstaller();
        var options = new CommandLineOptions
        {
            TargetDirectory = targetDir,
            PackagePath = zipPath,
            CurrentVersion = "0.1.0",
            NewVersion = "0.2.0"
        };

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // Мгновенная отмена

        var result = await installer.InstallAsync(options, cancellationToken: cts.Token);

        result.Success.Should().BeFalse();
        result.Message.Should().Contain("отменен");
    }

    [Fact]
    public void UpdateInstaller_GetBlockingProcesses_ShouldExcludeCurrentProcess()
    {
        var currentDir = AppContext.BaseDirectory;
        var running = UpdateInstaller.GetBlockingProcesses(currentDir);

        running.Should().NotContain(p => p.Id == Environment.ProcessId);
    }

    [Fact]
    public async Task UpdateInstaller_InstallAsync_ShouldRemoveObsoleteLegacyFiles_WhilePreservingUserProfilesAndThemes()
    {
        var targetDir = CreateTempDirectory();
        var packageDir = CreateTempDirectory();
        var zipPath = Path.Combine(packageDir, "update.zip");

        // Создаём устаревшие файлы и каталоги, оставшиеся от старых версий
        Directory.CreateDirectory(Path.Combine(targetDir, "tools"));
        File.WriteAllText(Path.Combine(targetDir, "tools", "export_pdf.py"), "# legacy python pdf");

        Directory.CreateDirectory(Path.Combine(targetDir, "templates", "formats"));
        File.WriteAllText(Path.Combine(targetDir, "templates", "formats", "a4_format.json"), "{}");

        Directory.CreateDirectory(Path.Combine(targetDir, "templates", "fonts"));
        File.WriteAllText(Path.Combine(targetDir, "templates", "fonts", "GOST-TypeA.ttf"), "DUP_FONT");

        Directory.CreateDirectory(Path.Combine(targetDir, "templates", "tables"));
        var blankDimsPath = Path.Combine(targetDir, "templates", "tables", "blank_dimensions.json");
        File.WriteAllText(blankDimsPath, "{\"version\":1}");

        File.WriteAllText(Path.Combine(targetDir, "install_addin.reg"), "REG");
        File.WriteAllText(Path.Combine(targetDir, "uninstall_addin.reg"), "REG");
        File.WriteAllText(Path.Combine(targetDir, "unregister_addin.ps1"), "# legacy");
        File.WriteAllText(Path.Combine(targetDir, "SWSpec.AddIn.comhost.dll"), "OLD_HOST");
        File.WriteAllText(Path.Combine(targetDir, "SWSpec.pdb"), "OLD_PDB");
        File.WriteAllText(Path.Combine(targetDir, "SWSpec.Updater.dll.old"), "OLD_UPDATER");

        // Защищаемые пользовательские настройки, профили и темы
        Directory.CreateDirectory(Path.Combine(targetDir, "config", "profiles"));
        Directory.CreateDirectory(Path.Combine(targetDir, "config", "themes"));
        var customProfile = Path.Combine(targetDir, "config", "profiles", "custom_user.json");
        var customTheme = Path.Combine(targetDir, "config", "themes", "my_theme.json");
        var userSettings = Path.Combine(targetDir, "config", "user_settings.json");
        File.WriteAllText(customProfile, "{\"org\":\"Custom\"}");
        File.WriteAllText(customTheme, "{\"name\":\"MyTheme\"}");
        File.WriteAllText(userSettings, "{\"theme\":\"MyTheme\"}");

        using (var zipStream = new FileStream(zipPath, FileMode.Create))
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("SWSpec.dll");
            using var w = new StreamWriter(entry.Open());
            w.Write("NEW_BINARY");
        }

        var installer = new UpdateInstaller();
        var options = new CommandLineOptions
        {
            TargetDirectory = targetDir,
            PackagePath = zipPath,
            CurrentVersion = "2.1.0",
            NewVersion = "2.2.0",
            AutoRestart = false,
            Silent = true,
            SkipProcessWait = true
        };

        var result = await installer.InstallAsync(options);

        result.Success.Should().BeTrue();
        File.Exists(Path.Combine(targetDir, "tools", "export_pdf.py")).Should().BeFalse();
        Directory.Exists(Path.Combine(targetDir, "tools")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "templates", "formats", "a4_format.json")).Should().BeFalse();
        Directory.Exists(Path.Combine(targetDir, "templates", "formats")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "templates", "fonts", "GOST-TypeA.ttf")).Should().BeFalse();
        Directory.Exists(Path.Combine(targetDir, "templates", "fonts")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "install_addin.reg")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "uninstall_addin.reg")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "unregister_addin.ps1")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "SWSpec.AddIn.comhost.dll")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "SWSpec.pdb")).Should().BeFalse();
        File.Exists(Path.Combine(targetDir, "SWSpec.Updater.dll.old")).Should().BeFalse();

        // Актуальные шаблоны и пользовательские файлы должны остаться нетронутыми
        File.Exists(blankDimsPath).Should().BeTrue();
        File.ReadAllText(customProfile).Should().Be("{\"org\":\"Custom\"}");
        File.ReadAllText(customTheme).Should().Be("{\"name\":\"MyTheme\"}");
        File.ReadAllText(userSettings).Should().Be("{\"theme\":\"MyTheme\"}");
    }

    #endregion

    #region 3. Native Installer & White-Label Safety Tests

    [Fact]
    public void NativeInstaller_ScriptAndSetup_ShouldExistAndPreserveUserProfilesAndWhiteLabelRules()
    {
        var currentDir = new DirectoryInfo(AppContext.BaseDirectory);
        FileInfo? setupCs = null;
        FileInfo? buildScript = null;

        while (currentDir != null)
        {
            var setupCandidate = Path.Combine(currentDir.FullName, "installer", "Native", "SWSpecSetup.cs");
            var scriptCandidate = Path.Combine(currentDir.FullName, "installer", "Native", "build_native_setup.ps1");
            if (File.Exists(setupCandidate) && File.Exists(scriptCandidate))
            {
                setupCs = new FileInfo(setupCandidate);
                buildScript = new FileInfo(scriptCandidate);
                break;
            }
            currentDir = currentDir.Parent;
        }

        setupCs.Should().NotBeNull("Файл 'installer/Native/SWSpecSetup.cs' должен существовать в репозитории.");
        buildScript.Should().NotBeNull("Файл 'installer/Native/build_native_setup.ps1' должен существовать в репозитории.");

        var setupContent = File.ReadAllText(setupCs!.FullName);
        var scriptContent = File.ReadAllText(buildScript!.FullName);

        // 1. Ключевые параметры приложения и сборки
        setupContent.Should().Contain("SW-Specification");
        setupContent.Should().Contain("SWSpec.exe");
        setupContent.Should().Contain("SWSpec.AddIn.dll");
        scriptContent.Should().Contain("SWSpec.Updater.csproj");
        scriptContent.Should().Contain("SWSpec_Update.zip");

        // 2. Установка шрифта ГОСТ 2.304 Тип А в системную папку шрифтов Windows
        setupContent.Should().Contain("GOST-TypeA.ttf");
        setupContent.Should().Contain("ГОСТ тип А (TrueType)");

        // 3. КРИТИЧЕСКАЯ WHITE-LABEL ЗАЩИТА: сохранение пользовательских профилей и настроек
        setupContent.Should().Contain(@"config\\profiles\\");
        setupContent.Should().Contain("user_settings.json");

        // 4. Отсутствие хардкода персональных данных авторов или чужих брендов в коде инсталлятора
        setupContent.Should().NotContain("SWR-Спецификация");
        setupContent.Should().NotContain("SolidWorks Corp");
        setupContent.Should().NotContain("Dassault");
        setupContent.Should().NotContain("SHEV");
    }

    #endregion
}
