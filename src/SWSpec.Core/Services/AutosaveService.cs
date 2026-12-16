using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Запись сохранённого черновика автосохранения для восстановления после сбоя.
/// </summary>
public sealed record AutosaveDraftEntry(
    string TabId,
    string DraftFilePath,
    string SourceFilePath,
    string DisplayTitle,
    DateTime SavedAtUtc);

/// <summary>
/// Сервис периодического автосохранения несохранённых вкладок спецификаций в <c>%LOCALAPPDATA%\SWSpec\autosave</c>.
/// При штатном сохранении/закрытии вкладки черновик удаляется; при аварийном завершении предлагается восстановление при следующем запуске.
/// </summary>
public sealed class AutosaveService
{
    private sealed class DraftMetadataDto
    {
        public string TabId { get; set; } = string.Empty;
        public string SourceFilePath { get; set; } = string.Empty;
        public string DisplayTitle { get; set; } = string.Empty;
        public DateTime SavedAtUtc { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly SwSpecFileSerializer _serializer = new();

    public AutosaveService(string? directoryPath = null)
    {
        AutosaveDirectory = string.IsNullOrWhiteSpace(directoryPath)
            ? GetDefaultDirectory()
            : directoryPath;
    }

    /// <summary>Каталог хранения черновиков автосохранения.</summary>
    public string AutosaveDirectory { get; }

    public static string GetDefaultDirectory()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            local = Path.GetTempPath();
        }

        return Path.Combine(local, "SWSpec", "autosave");
    }

    /// <summary>Атомарно сохраняет черновик документа и его метаданные для указанной вкладки.</summary>
    public void SaveDraft(string tabId, SpecificationDocument document, string? sourceFilePath, string? displayTitle)
    {
        if (string.IsNullOrWhiteSpace(tabId))
        {
            throw new ArgumentException("Идентификатор вкладки не может быть пустым.", nameof(tabId));
        }

        ArgumentNullException.ThrowIfNull(document);

        var safeId = SanitizeTabId(tabId);
        Directory.CreateDirectory(AutosaveDirectory);

        var draftPath = GetDraftPath(safeId);
        var metaPath = GetMetaPath(safeId);
        var metaTempPath = $"{metaPath}.{Guid.NewGuid():N}.tmp";

        _serializer.SaveToFile(document, draftPath, createBackup: false);

        var meta = new DraftMetadataDto
        {
            TabId = safeId,
            SourceFilePath = sourceFilePath ?? string.Empty,
            DisplayTitle = string.IsNullOrWhiteSpace(displayTitle) ? safeId : displayTitle.Trim(),
            SavedAtUtc = DateTime.UtcNow
        };

        try
        {
            File.WriteAllText(metaTempPath, JsonSerializer.Serialize(meta, JsonOptions), Utf8NoBom);
            File.Move(metaTempPath, metaPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(metaTempPath))
            {
                try { File.Delete(metaTempPath); } catch { }
            }
            throw;
        }
    }

    /// <summary>Возвращает список доступных черновиков автосохранения, отсортированных по дате (новые первыми).</summary>
    public IReadOnlyList<AutosaveDraftEntry> ListDrafts()
    {
        if (!Directory.Exists(AutosaveDirectory))
        {
            return Array.Empty<AutosaveDraftEntry>();
        }

        var entries = new List<AutosaveDraftEntry>();
        foreach (var draftFile in Directory.EnumerateFiles(AutosaveDirectory, "*" + SwSpecFileSerializer.FileExtension))
        {
            var tabId = Path.GetFileNameWithoutExtension(draftFile);
            if (string.IsNullOrWhiteSpace(tabId)) continue;

            var metaPath = GetMetaPath(tabId);
            string sourcePath = string.Empty;
            string title = tabId;
            DateTime savedAt = File.GetLastWriteTimeUtc(draftFile);

            if (File.Exists(metaPath))
            {
                try
                {
                    var dto = JsonSerializer.Deserialize<DraftMetadataDto>(File.ReadAllText(metaPath, Encoding.UTF8), JsonOptions);
                    if (dto != null)
                    {
                        sourcePath = dto.SourceFilePath ?? string.Empty;
                        title = string.IsNullOrWhiteSpace(dto.DisplayTitle) ? tabId : dto.DisplayTitle;
                        if (dto.SavedAtUtc != default)
                        {
                            savedAt = dto.SavedAtUtc;
                        }
                    }
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Warn(nameof(AutosaveService), $"Не удалось прочитать метаданные черновика '{metaPath}'.", ex);
                }
            }

            entries.Add(new AutosaveDraftEntry(tabId, draftFile, sourcePath, title, savedAt));
        }

        return entries
            .OrderByDescending(e => e.SavedAtUtc)
            .ToList();
    }

    /// <summary>Загружает документ из сохранённого черновика.</summary>
    public SpecificationDocument? LoadDraft(string tabId)
    {
        if (string.IsNullOrWhiteSpace(tabId)) return null;
        var draftPath = GetDraftPath(SanitizeTabId(tabId));
        if (!File.Exists(draftPath)) return null;

        try
        {
            return _serializer.LoadFromFile(draftPath);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn(nameof(AutosaveService), $"Не удалось загрузить черновик '{draftPath}'.", ex);
            return null;
        }
    }

    /// <summary>Удаляет черновик и метаданные указанной вкладки.</summary>
    public void RemoveDraft(string? tabId)
    {
        if (string.IsNullOrWhiteSpace(tabId)) return;
        var safeId = SanitizeTabId(tabId);
        TryDeleteFile(GetDraftPath(safeId));
        TryDeleteFile(GetMetaPath(safeId));
    }

    /// <summary>Удаляет все накопленные черновики автосохранения (например, при штатном выходе или отказе от восстановления).</summary>
    public void ClearAllDrafts()
    {
        if (!Directory.Exists(AutosaveDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(AutosaveDirectory))
        {
            TryDeleteFile(file);
        }
    }

    private string GetDraftPath(string safeTabId) =>
        Path.Combine(AutosaveDirectory, safeTabId + SwSpecFileSerializer.FileExtension);

    private string GetMetaPath(string safeTabId) =>
        Path.Combine(AutosaveDirectory, safeTabId + ".meta.json");

    private static string SanitizeTabId(string tabId)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(tabId.Length);
        foreach (char c in tabId.Trim())
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        return sb.Length > 0 ? sb.ToString() : "tab";
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path)) return;
        try { File.Delete(path); } catch { }
    }
}
