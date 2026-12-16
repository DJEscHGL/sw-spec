using System;
using System.IO;

namespace SWSpec.Core.Services;

/// <summary>
/// Поиск связанных файлов CAD-моделей (.SLDPRT / .SLDASM) и чертежей (.SLDDRW) на диске
/// для быстрого открытия из таблицы спецификации и дерева документа.
/// </summary>
public static class CadFilePathResolver
{
    /// <summary>
    /// Возвращает существующий полный путь к файлу модели (.SLDPRT / .SLDASM / др.), если он найден на диске.
    /// </summary>
    public static string? ResolveExistingModelPath(string? cadFilePath)
    {
        if (string.IsNullOrWhiteSpace(cadFilePath))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(cadFilePath.Trim());
            return File.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Ищет файл чертежа SolidWorks (<c>.SLDDRW</c>) рядом с моделью <paramref name="cadFilePath"/>.
    /// Для сборок (<c>.SLDASM</c>) дополнительно проверяет типовые суффиксы <c>СБ</c>.
    /// </summary>
    public static string? ResolveExistingDrawingPath(string? cadFilePath)
    {
        if (string.IsNullOrWhiteSpace(cadFilePath))
        {
            return null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(cadFilePath.Trim());
        }
        catch
        {
            return null;
        }

        var dir = Path.GetDirectoryName(full);
        var baseName = Path.GetFileNameWithoutExtension(full);
        var ext = Path.GetExtension(full);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(baseName))
        {
            return null;
        }

        if (string.Equals(ext, ".slddrw", StringComparison.OrdinalIgnoreCase))
        {
            return File.Exists(full) ? full : null;
        }

        string[] candidates = string.Equals(ext, ".sldasm", StringComparison.OrdinalIgnoreCase)
            ? new[]
            {
                Path.Combine(dir, $"{baseName}.SLDDRW"),
                Path.Combine(dir, $"{baseName} СБ.SLDDRW"),
                Path.Combine(dir, $"{baseName}_СБ.SLDDRW"),
                Path.Combine(dir, $"{baseName}СБ.SLDDRW")
            }
            : new[]
            {
                Path.Combine(dir, $"{baseName}.SLDDRW")
            };

        foreach (var candidate in candidates)
        {
            var existing = FindCaseInsensitiveFile(candidate);
            if (existing != null)
            {
                return existing;
            }
        }

        return null;
    }

    private static string? FindCaseInsensitiveFile(string candidatePath)
    {
        if (File.Exists(candidatePath))
        {
            return candidatePath;
        }

        var dir = Path.GetDirectoryName(candidatePath);
        var targetName = Path.GetFileName(candidatePath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || string.IsNullOrEmpty(targetName))
        {
            return null;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.slddrw", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(Path.GetFileName(file), targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return file;
                }
            }
        }
        catch
        {
            // Игнорируем ошибки перечисления каталога (сеть/права доступа).
        }

        return null;
    }
}
