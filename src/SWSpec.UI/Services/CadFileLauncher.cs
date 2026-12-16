using System;
using System.Diagnostics;
using System.IO;
using SWSpec.Core.Services;

namespace SWSpec.UI.Services;

/// <summary>
/// Общий помощник быстрого открытия CAD-моделей (.SLDPRT/.SLDASM), чертежей (.SLDDRW)
/// и перехода к файлу в Проводнике Windows из таблицы спецификации и дерева документа.
/// </summary>
public static class CadFileLauncher
{
    public static bool TryOpenModel(string? cadFilePath, out string? openedPath, out string? errorMessage)
    {
        openedPath = CadFilePathResolver.ResolveExistingModelPath(cadFilePath);
        if (string.IsNullOrWhiteSpace(openedPath))
        {
            errorMessage = LocalizationManager.Instance.IsRussian
                ? "Файл модели не найден на диске или не привязан к SolidWorks."
                : "Model file was not found on disk or is not linked to SolidWorks.";
            return false;
        }

        return LaunchWithShell(openedPath, out errorMessage);
    }

    public static bool TryOpenDrawing(string? cadFilePath, out string? openedPath, out string? errorMessage)
    {
        openedPath = CadFilePathResolver.ResolveExistingDrawingPath(cadFilePath);
        if (string.IsNullOrWhiteSpace(openedPath))
        {
            errorMessage = LocalizationManager.Instance.IsRussian
                ? "Чертёж (.SLDDRW) рядом с файлом модели не найден."
                : "Drawing (.SLDDRW) was not found alongside the model file.";
            return false;
        }

        return LaunchWithShell(openedPath, out errorMessage);
    }

    public static bool TryRevealInExplorer(string? cadFilePath, out string? revealedPath, out string? errorMessage)
    {
        revealedPath = CadFilePathResolver.ResolveExistingModelPath(cadFilePath)
            ?? CadFilePathResolver.ResolveExistingDrawingPath(cadFilePath);
        if (string.IsNullOrWhiteSpace(revealedPath))
        {
            errorMessage = LocalizationManager.Instance.IsRussian
                ? "Файл на диске не найден."
                : "File was not found on disk.";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{revealedPath}\"",
                UseShellExecute = true
            });
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("CadFileLauncher", $"Не удалось открыть Проводник для '{revealedPath}'.", ex);
            errorMessage = ex.Message;
            return false;
        }
    }

    private static bool LaunchWithShell(string filePath, out string? errorMessage)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            });
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("CadFileLauncher", $"Не удалось открыть файл '{filePath}'.", ex);
            errorMessage = ex.Message;
            return false;
        }
    }
}
