using System;
using System.IO;

namespace SWSpec.Updater;

/// <summary>
/// Параметры командной строки автономного установщика обновлений SW-Specification.
/// </summary>
public sealed record CommandLineOptions
{
    /// <summary>Путь к целевому каталогу установки SW-Specification.</summary>
    public string TargetDirectory { get; init; } = string.Empty;

    /// <summary>Путь к архиву пакета обновления (.zip).</summary>
    public string PackagePath { get; init; } = string.Empty;

    /// <summary>Текущая версия установленного приложения (например, 0.1.0).</summary>
    public string CurrentVersion { get; init; } = string.Empty;

    /// <summary>Новая версия приложения, устанавливаемая из пакета (например, 0.2.0).</summary>
    public string NewVersion { get; init; } = string.Empty;

    /// <summary>Флаг автоматического перезапуска SWSpec.App.exe после успешного обновления.</summary>
    public bool AutoRestart { get; init; }

    /// <summary>Флаг автоматического (тихого) режима обновления без отображения GUI.</summary>
    public bool Silent { get; init; }

    /// <summary>Флаг запроса справки по использованию командной строки.</summary>
    public bool ShowHelp { get; init; }

    /// <summary>Пропустить ожидание глобальных процессов (используется для изолированных тестов).</summary>
    public bool SkipProcessWait { get; init; }

    /// <summary>Текст ошибки валидации параметров (если есть).</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Признак корректности переданных аргументов командной строки.</summary>
    public bool IsValid => string.IsNullOrEmpty(ErrorMessage) && !ShowHelp &&
                           !string.IsNullOrWhiteSpace(TargetDirectory) &&
                           !string.IsNullOrWhiteSpace(PackagePath);

    /// <summary>
    /// Разбирает массив строковых аргументов командной строки.
    /// </summary>
    public static CommandLineOptions Parse(string[]? args)
    {
        if (args == null || args.Length == 0)
        {
            return new CommandLineOptions
            {
                ShowHelp = true,
                ErrorMessage = "Не указаны обязательные параметры командной строки."
            };
        }

        string targetDir = string.Empty;
        string packagePath = string.Empty;
        string currentVer = string.Empty;
        string newVer = string.Empty;
        bool autoRestart = false;
        bool silent = false;
        bool showHelp = false;

        for (int i = 0; i < args.Length; i++)
        {
            var rawArg = args[i].Trim();
            if (string.IsNullOrEmpty(rawArg))
            {
                continue;
            }

            if (rawArg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("/?", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("-?", StringComparison.OrdinalIgnoreCase))
            {
                showHelp = true;
                continue;
            }

            if (rawArg.Equals("--auto-restart", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("-r", StringComparison.OrdinalIgnoreCase))
            {
                autoRestart = true;
                continue;
            }

            if (rawArg.Equals("--silent", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("-s", StringComparison.OrdinalIgnoreCase) ||
                rawArg.Equals("--no-ui", StringComparison.OrdinalIgnoreCase))
            {
                silent = true;
                continue;
            }

            // Обработка формата --key=value
            var eqIdx = rawArg.IndexOf('=');
            if (eqIdx > 0)
            {
                var key = rawArg[..eqIdx].Trim();
                var val = rawArg[(eqIdx + 1)..].Trim().Trim('"', '\'');

                if (key.Equals("--target-dir", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("-t", StringComparison.OrdinalIgnoreCase))
                {
                    targetDir = val;
                }
                else if (key.Equals("--package", StringComparison.OrdinalIgnoreCase) ||
                         key.Equals("-p", StringComparison.OrdinalIgnoreCase))
                {
                    packagePath = val;
                }
                else if (key.Equals("--current-version", StringComparison.OrdinalIgnoreCase) ||
                         key.Equals("-c", StringComparison.OrdinalIgnoreCase))
                {
                    currentVer = val;
                }
                else if (key.Equals("--new-version", StringComparison.OrdinalIgnoreCase) ||
                         key.Equals("-n", StringComparison.OrdinalIgnoreCase))
                {
                    newVer = val;
                }
                continue;
            }

            // Обработка формата --key value
            if (i + 1 < args.Length)
            {
                var nextVal = args[i + 1].Trim().Trim('"', '\'');

                if (rawArg.Equals("--target-dir", StringComparison.OrdinalIgnoreCase) ||
                    rawArg.Equals("-t", StringComparison.OrdinalIgnoreCase))
                {
                    targetDir = nextVal;
                    i++;
                    continue;
                }

                if (rawArg.Equals("--package", StringComparison.OrdinalIgnoreCase) ||
                    rawArg.Equals("-p", StringComparison.OrdinalIgnoreCase))
                {
                    packagePath = nextVal;
                    i++;
                    continue;
                }

                if (rawArg.Equals("--current-version", StringComparison.OrdinalIgnoreCase) ||
                    rawArg.Equals("-c", StringComparison.OrdinalIgnoreCase))
                {
                    currentVer = nextVal;
                    i++;
                    continue;
                }

                if (rawArg.Equals("--new-version", StringComparison.OrdinalIgnoreCase) ||
                    rawArg.Equals("-n", StringComparison.OrdinalIgnoreCase))
                {
                    newVer = nextVal;
                    i++;
                    continue;
                }
            }
        }

        if (showHelp)
        {
            return new CommandLineOptions { ShowHelp = true };
        }

        if (string.IsNullOrWhiteSpace(targetDir))
        {
            return new CommandLineOptions
            {
                ErrorMessage = "Не указан обязательный параметр --target-dir <путь>."
            };
        }

        if (string.IsNullOrWhiteSpace(packagePath))
        {
            return new CommandLineOptions
            {
                ErrorMessage = "Не указан обязательный параметр --package <путь_к_zip>."
            };
        }

        try
        {
            targetDir = Path.GetFullPath(targetDir);
        }
        catch (Exception ex)
        {
            return new CommandLineOptions
            {
                ErrorMessage = $"Некорректный путь целевого каталога '{targetDir}': {ex.Message}"
            };
        }

        try
        {
            packagePath = Path.GetFullPath(packagePath);
        }
        catch (Exception ex)
        {
            return new CommandLineOptions
            {
                ErrorMessage = $"Некорректный путь пакета обновления '{packagePath}': {ex.Message}"
            };
        }

        return new CommandLineOptions
        {
            TargetDirectory = targetDir,
            PackagePath = packagePath,
            CurrentVersion = currentVer,
            NewVersion = newVer,
            AutoRestart = autoRestart,
            Silent = silent,
            ShowHelp = false,
            ErrorMessage = null
        };
    }

    /// <summary>
    /// Возвращает справочный текст по параметрам командной строки.
    /// </summary>
    public static string GetUsageHelp()
    {
        return
            "SWSpec.Updater — автономный установщик обновлений SW-Specification\n\n" +
            "Использование:\n" +
            "  SWSpec.Updater.exe --target-dir <путь> --package <путь_к_zip> [опции]\n\n" +
            "Обязательные параметры:\n" +
            "  --target-dir, -t <путь>        Каталог установки SW-Specification\n" +
            "  --package, -p <путь>           Путь к файлу архива обновления (.zip)\n\n" +
            "Дополнительные параметры:\n" +
            "  --current-version, -c <версия> Текущая версия приложения (например, 0.1.0)\n" +
            "  --new-version, -n <версия>     Новая версия приложения (например, 0.2.0)\n" +
            "  --auto-restart, -r             Автоматически запустить SWSpec.App.exe после обновления\n" +
            "  --silent, -s                   Выполнить установку без отображения графического интерфейса\n" +
            "  --help, -h, /?                 Показать эту справку";
    }
}
