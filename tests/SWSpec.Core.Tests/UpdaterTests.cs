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
/// 3. Скрипт Inno Setup 6 (проверка структуры, шрифта ГОСТ, защиты профилей и White-Label).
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

    #endregion

    #region 3. Inno Setup Script Syntax & White-Label Safety Tests

    [Fact]
    public void InnoSetup_Script_ShouldExistAndHaveRequiredSectionsAndWhiteLabelRules()
    {
        // Поиск файла SWSpec_Setup.iss от текущей директории тестов вверх по иерархии
        var currentDir = new DirectoryInfo(AppContext.BaseDirectory);
        FileInfo? issFile = null;

        while (currentDir != null)
        {
            var candidate = Path.Combine(currentDir.FullName, "installer", "InnoSetup", "SWSpec_Setup.iss");
            if (File.Exists(candidate))
            {
                issFile = new FileInfo(candidate);
                break;
            }
            currentDir = currentDir.Parent;
        }

        issFile.Should().NotBeNull("Файл 'installer/InnoSetup/SWSpec_Setup.iss' должен существовать в репозитории.");
        var issContent = File.ReadAllText(issFile!.FullName);

        // 1. Проверка обязательных секций Inno Setup
        issContent.Should().Contain("[Setup]");
        issContent.Should().Contain("[Files]");
        issContent.Should().Contain("[Icons]");
        issContent.Should().Contain("[Run]");
        issContent.Should().Contain("[UninstallRun]");

        // 2. Проверка ключевых параметров приложения
        issContent.Should().Contain("AppName={#MyAppName}");
        issContent.Should().Contain("SW-Specification");
        issContent.Should().Contain("DefaultDirName={autopf}\\SWSpec");
        issContent.Should().Contain("Compression=lzma2/ultra64");

        // 3. Проверка установки шрифта ГОСТ 2.304 Тип А в системную папку шрифтов
        issContent.Should().Contain("GOST-TypeA.ttf");
        issContent.Should().Contain("DestDir: \"{autofonts}\"");
        issContent.Should().Contain("FontInstall: \"ГОСТ тип А\"");
        issContent.Should().Contain("onlyifdoesntexist uninsneveruninstall");

        // 4. КРИТИЧЕСКАЯ WHITE-LABEL ЗАЩИТА: флаг onlyifdoesntexist для профилей и настроек
        issContent.Should().MatchRegex(
            @"Source:\s*""\{#RepoRoot\}\\config\\profiles\\\*"";\s*DestDir:\s*""\{app\}\\config\\profiles"";\s*Flags:\s*[^;\r\n]*onlyifdoesntexist",
            "Пользовательские профили в config/profiles/* должны быть защищены флагом onlyifdoesntexist!");

        issContent.Should().MatchRegex(
            @"Source:\s*""\{#RepoRoot\}\\config\\user_settings\.json"";\s*DestDir:\s*""\{app\}\\config"";\s*Flags:\s*[^;\r\n]*onlyifdoesntexist",
            "Файл настроек user_settings.json должен быть защищен флагом onlyifdoesntexist!");

        // 5. Проверка саморегистрации надстройки SolidWorks
        issContent.Should().Contain("Parameters: \"--register-addin\"");
        issContent.Should().Contain("Parameters: \"--unregister-addin\"");

        // 6. Проверка отсутствия хардкода персональных данных авторов или чужих брендов
        issContent.Should().NotContain("SWR-Спецификация");
        issContent.Should().NotContain("SolidWorks Corp");
        issContent.Should().NotContain("Dassault");
        issContent.Should().NotContain("SHEV");
    }

    #endregion
}
