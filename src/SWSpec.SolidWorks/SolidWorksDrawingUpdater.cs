using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.SolidWorks;

/// <summary>
/// Позиция спецификации, для которой не найдена проставленная выноска на чертеже SolidWorks.
/// </summary>
public sealed record MissingDrawingPositionItem(string Pos, string Designation, string Name);

/// <summary>
/// Результат синхронизации номеров позиций на выносках (Balloons) чертежа SolidWorks (.SLDDRW).
/// </summary>
public sealed record DrawingBalloonUpdateResult
{
    public bool Success { get; init; }
    public string DrawingFilePath { get; init; } = string.Empty;
    public int TotalBalloonsInspected { get; init; }
    public int UpdatedCount { get; init; }
    public int UnchangedCount { get; init; }
    public int UnmatchedCount { get; init; }
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<MissingDrawingPositionItem> MissingItems { get; init; } = Array.Empty<MissingDrawingPositionItem>();
}

/// <summary>
/// Сервис обновления позиционных выносок (Balloons) на активном или связанном открытом чертеже (.SLDDRW)
/// в соответствии с рассчитанными позициями <see cref="SpecificationDocument"/>.
/// Принципиально НЕ записывает позиции обратно в файлы сборок (.SLDASM) или деталей (.SLDPRT) —
/// модели остаются строго в режиме чтения (Read-Only).
/// </summary>
public sealed class SolidWorksDrawingUpdater
{
    private readonly ISolidWorksConnector _connector;
    private readonly SwTemplatePropertyReader _propertyReader;

    public SolidWorksDrawingUpdater(
        ISolidWorksConnector connector,
        SwTemplatePropertyReader? propertyReader = null)
    {
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _propertyReader = propertyReader ?? new SwTemplatePropertyReader();
    }

    /// <summary>
    /// Находит активный или связанный с <see cref="SpecificationDocument.SourceAssemblyPath"/>
    /// открытый чертеж (.SLDDRW) в SolidWorks и обновляет номера позиций на его выносках.
    /// </summary>
    public DrawingBalloonUpdateResult UpdateBalloons(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!_connector.IsConnected && !_connector.TryConnect(out var connectError))
        {
            return new DrawingBalloonUpdateResult
            {
                Success = false,
                Message = connectError ?? "Не удалось подключиться к SolidWorks."
            };
        }

        var drawingModel = FindTargetDrawingDocument(document.SourceAssemblyPath);
        if (drawingModel is null)
        {
            return new DrawingBalloonUpdateResult
            {
                Success = false,
                Message = "В SolidWorks не найден активный или связанный открытый чертеж (.SLDDRW)."
            };
        }

        return UpdateBalloonsOnDrawing(drawingModel, document);
    }

    /// <summary>
    /// Обновляет номера позиций на выносках указанного документа чертежа (.SLDDRW)
    /// без изменения свойств или файлов исходной сборки (.SLDASM) и деталей (.SLDPRT).
    /// </summary>
    public DrawingBalloonUpdateResult UpdateBalloonsOnDrawing(
        IModelDoc2 drawingModel,
        SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(drawingModel);
        ArgumentNullException.ThrowIfNull(document);

        if (drawingModel.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
        {
            return new DrawingBalloonUpdateResult
            {
                Success = false,
                Message = "Переданный документ SolidWorks не является чертежом (.SLDDRW)."
            };
        }

        var drawingPath = SafeGetPathName(drawingModel);
        var lookup = PositionLookupIndex.Build(document);
        var warnings = new List<string>();
        var matchedPositions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (lookup.Count == 0)
        {
            return new DrawingBalloonUpdateResult
            {
                Success = true,
                DrawingFilePath = drawingPath,
                Message = "В документе спецификации отсутствуют строки с назначенными номерами позиций."
            };
        }

        var drawingDoc = (IDrawingDoc)drawingModel;
        var originalSheetName = SafeGetCurrentSheetName(drawingDoc);
        var sheetNames = GetSheetNames(drawingDoc);

        var inspected = 0;
        var updated = 0;
        var unchanged = 0;
        var unmatched = 0;

        try
        {
            foreach (var sheetName in sheetNames)
            {
                if (!string.IsNullOrWhiteSpace(sheetName))
                {
                    try
                    {
                        drawingDoc.ActivateSheet(sheetName);
                    }
                    catch (COMException ex)
                    {
                        warnings.Add($"Не удалось активировать лист «{sheetName}»: {ex.Message}");
                        continue;
                    }
                }

                ProcessActiveSheetBalloons(
                    drawingDoc,
                    lookup,
                    matchedPositions,
                    warnings,
                    ref inspected,
                    ref updated,
                    ref unchanged,
                    ref unmatched);
            }

            try { drawingModel.GraphicsRedraw2(); } catch { }
        }
        catch (COMException ex)
        {
            return new DrawingBalloonUpdateResult
            {
                Success = false,
                DrawingFilePath = drawingPath,
                TotalBalloonsInspected = inspected,
                UpdatedCount = updated,
                UnchangedCount = unchanged,
                UnmatchedCount = unmatched,
                Message = $"Ошибка COM при обновлении выносок чертежа: {ex.Message}",
                Warnings = warnings
            };
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(originalSheetName))
            {
                try
                {
                    drawingDoc.ActivateSheet(originalSheetName);
                }
                catch
                {
                    // Безопасное восстановление активного листа.
                }
            }
        }

        if (updated > 0)
        {
            try
            {
                drawingModel.GraphicsRedraw2();
            }
            catch
            {
                // Перерисовка не критична для результата обновления.
            }
        }

        var missingItems = CollectMissingItems(lookup.Items, matchedPositions);

        return new DrawingBalloonUpdateResult
        {
            Success = true,
            DrawingFilePath = drawingPath,
            TotalBalloonsInspected = inspected,
            UpdatedCount = updated,
            UnchangedCount = unchanged,
            UnmatchedCount = unmatched,
            Message = $"Выноски чертежа обработаны: обновлено {updated}, без изменений {unchanged}, не сопоставлено {unmatched}.",
            Warnings = warnings,
            MissingItems = missingItems
        };
    }

    /// <summary>
    /// Выполняет синхронизацию выносок: сначала через быстрый Named Pipe Add-In,
    /// при необходимости — через прямой COM API, и выводит SolidWorks на передний план.
    /// </summary>
    public DrawingBalloonUpdateResult UpdateBalloonsViaPipeOrCom(
        SpecificationDocument document,
        string? targetDrawingPath = null,
        bool fromApp = true,
        bool bringToFront = true)
    {
        ArgumentNullException.ThrowIfNull(document);

        var syncItems = BuildSyncItems(document);
        if (syncItems.Count == 0)
        {
            return new DrawingBalloonUpdateResult
            {
                Success = false,
                Message = "В спецификации отсутствуют строки с назначенными номерами позиций."
            };
        }

        var pipeClient = new CadPipeClient();
        var pipeResult = pipeClient.TryUpdateDrawingBalloons(
            targetDrawingPath,
            document.SourceAssemblyPath,
            syncItems,
            fromApp,
            bringToFront);

        if (pipeResult != null)
        {
            if (pipeResult.Success && bringToFront)
            {
                pipeClient.ActivateSolidWorksWindow();
            }
            return pipeResult;
        }

        var comResult = UpdateBalloons(document);
        if (comResult.Success && bringToFront)
        {
            pipeClient.ActivateSolidWorksWindow();
        }
        return comResult;
    }

    public static IReadOnlyList<CadBalloonSyncItem> BuildSyncItems(SpecificationDocument document)
    {
        var items = new List<CadBalloonSyncItem>();
        var flat = document.GetAllFlatRows();

        for (int i = 0; i < flat.Count; i++)
        {
            var row = flat[i];
            if (row.Kind != RowKind.Component || !row.Section.UsesPositionNumbers())
            {
                continue;
            }

            var pos = (row.Position ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(pos)) continue;

            var fullDesig = (row.Designation ?? string.Empty).Trim();
            var fullName = (row.Name ?? string.Empty).Trim();
            int j = i + 1;
            while (j < flat.Count && flat[j].Kind == RowKind.WrappedContinuation)
            {
                var cDesig = (flat[j].Designation ?? string.Empty).Trim();
                var cName = (flat[j].Name ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(cDesig)) fullDesig = $"{fullDesig} {cDesig}".Trim();
                if (!string.IsNullOrEmpty(cName)) fullName = $"{fullName} {cName}".Trim();
                j++;
            }

            items.Add(new CadBalloonSyncItem(
                pos,
                fullDesig,
                fullName,
                (row.CadFilePath ?? string.Empty).Trim(),
                (row.CadConfiguration ?? string.Empty).Trim()));
        }

        return items;
    }

    private static IReadOnlyList<MissingDrawingPositionItem> CollectMissingItems(
        IReadOnlyList<CadBalloonSyncItem> items,
        HashSet<string> matchedPositions)
    {
        var missing = new List<MissingDrawingPositionItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (matchedPositions.Contains(item.Pos)) continue;
            var key = $"{item.Pos}||{item.Designation}||{item.Name}";
            if (seen.Add(key))
            {
                missing.Add(new MissingDrawingPositionItem(item.Pos, item.Designation, item.Name));
            }
        }

        return missing;
    }

    private void ProcessActiveSheetBalloons(
        IDrawingDoc drawingDoc,
        PositionLookupIndex lookup,
        HashSet<string> matchedPositions,
        List<string> warnings,
        ref int inspected,
        ref int updated,
        ref int unchanged,
        ref int unmatched)
    {
        var currentView = drawingDoc.GetFirstView() as IView;
        var isSheetFormatView = true;

        while (currentView is not null)
        {
            if (currentView.GetNotes() is Array rawNotes)
            {
                foreach (var noteObj in rawNotes)
                {
                    if (noteObj is not INote note)
                    {
                        continue;
                    }

                    var isBomBalloon = SafeIsBomBalloon(note);
                    var isManualBalloon = !isBomBalloon && !isSheetFormatView && SafeIsManualBalloon(note);
                    if (!isBomBalloon && !isManualBalloon)
                    {
                        continue;
                    }

                    inspected++;

                    var attachedComp = TryGetAttachedComponent(note);
                    if (attachedComp is null)
                    {
                        unmatched++;
                        continue;
                    }

                    var targetPosition = ResolveTargetPosition(attachedComp, lookup);
                    if (string.IsNullOrWhiteSpace(targetPosition))
                    {
                        unmatched++;
                        continue;
                    }

                    matchedPositions.Add(targetPosition.Trim());

                    if (isBomBalloon)
                    {
                        var currentUpperText = SafeGetBomBalloonText(note, upper: true);
                        if (string.Equals(currentUpperText, targetPosition, StringComparison.Ordinal))
                        {
                            unchanged++;
                            continue;
                        }

                        var lowerStyle = SafeGetBomBalloonTextStyle(note, upper: false);
                        var lowerText = SafeGetBomBalloonText(note, upper: false);

                        try
                        {
                            var setOk = note.SetBomBalloonText(
                                (int)swBalloonTextContent_e.swBalloonTextCustom,
                                targetPosition,
                                lowerStyle,
                                lowerText);

                            if (!setOk || !string.Equals(SafeGetBomBalloonText(note, upper: true), targetPosition, StringComparison.Ordinal))
                            {
                                setOk = note.SetBomBalloonText(
                                    (int)swBalloonTextContent_e.swBalloonTextCustom,
                                    targetPosition,
                                    (int)swBalloonTextContent_e.swBalloonTextCustom,
                                    string.Empty);
                            }

                            if (!setOk || !string.Equals(SafeGetBomBalloonText(note, upper: true), targetPosition, StringComparison.Ordinal))
                            {
                                try
                                {
                                    if (note.SetText(targetPosition))
                                    {
                                        setOk = true;
                                    }
                                }
                                catch { }
                            }

                            if (setOk)
                            {
                                updated++;
                            }
                            else
                            {
                                warnings.Add($"SolidWorks отклонил установку позиции «{targetPosition}» для одной из выносок.");
                                unmatched++;
                            }
                        }
                        catch (COMException ex)
                        {
                            warnings.Add($"Ошибка обновления выноски на позицию «{targetPosition}»: {ex.Message}");
                            unmatched++;
                        }
                    }
                    else
                    {
                        var currentText = SafeGetNoteText(note);
                        if (string.Equals(currentText, targetPosition, StringComparison.Ordinal))
                        {
                            unchanged++;
                            continue;
                        }

                        try
                        {
                            if (note.SetText(targetPosition))
                            {
                                updated++;
                            }
                            else
                            {
                                warnings.Add($"SolidWorks отклонил установку позиции «{targetPosition}» для ручной выноски.");
                                unmatched++;
                            }
                        }
                        catch (COMException ex)
                        {
                            warnings.Add($"Ошибка обновления ручной выноски на позицию «{targetPosition}»: {ex.Message}");
                            unmatched++;
                        }
                    }
                }
            }

            isSheetFormatView = false;
            currentView = currentView.GetNextView() as IView;
        }
    }

    private string? ResolveTargetPosition(IComponent2 comp, PositionLookupIndex lookup)
    {
        var filePath = SafeGetComponentPath(comp);
        var configName = SafeGetComponentConfiguration(comp);

        if (lookup.TryMatchByFileAndConfig(filePath, configName, out var position))
        {
            return position;
        }

        if (lookup.TryMatchByFileOnly(filePath, out position))
        {
            return position;
        }

        // Резервное сопоставление только для чтения: по свойствам Обозначение / Наименование.
        var compModel = SafeGetComponentModel(comp);
        if (compModel is not null)
        {
            var props = _propertyReader.ReadComponentProperties(compModel, configName, filePath);
            var effectiveName = props.FileNameAsProductName && !string.IsNullOrWhiteSpace(filePath)
                ? Path.GetFileNameWithoutExtension(filePath)
                : props.Name;

            if (lookup.TryMatchByDesignationAndName(props.Designation, effectiveName, out position))
            {
                return position;
            }
        }

        return null;
    }

    private IModelDoc2? FindTargetDrawingDocument(string? sourceAssemblyPath)
    {
        // 1. Если активный документ уже чертеж — используем его напрямую.
        var activeDrawing = _connector.GetActiveDrawingDocument();
        if (activeDrawing is not null)
        {
            return activeDrawing;
        }

        var app = _connector.Application;
        if (app is null)
        {
            return null;
        }

        var targetAssemblyPath = !string.IsNullOrWhiteSpace(sourceAssemblyPath)
            ? sourceAssemblyPath.Trim()
            : SafeGetPathName(_connector.GetActiveAssemblyDocument());

        if (string.IsNullOrWhiteSpace(targetAssemblyPath))
        {
            return null;
        }

        // 2. Проверяем одноименный открытый .SLDDRW рядом со сборкой.
        var siblingDrawingPath = Path.ChangeExtension(targetAssemblyPath, ".SLDDRW");
        if (!string.IsNullOrWhiteSpace(siblingDrawingPath))
        {
            try
            {
                if (app.GetOpenDocumentByName(siblingDrawingPath) is IModelDoc2 directDoc &&
                    directDoc.GetType() == (int)swDocumentTypes_e.swDocDRAWING)
                {
                    return directDoc;
                }
            }
            catch (COMException)
            {
                // Продолжаем поиск среди всех открытых документов.
            }
        }

        // 3. Ищем среди всех открытых чертежей тот, чьи виды ссылаются на целевую сборку.
        try
        {
            if (app.GetDocuments() is Array openDocs)
            {
                foreach (var obj in openDocs)
                {
                    if (obj is not IModelDoc2 doc ||
                        doc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                    {
                        continue;
                    }

                    if (DrawingReferencesModel(doc, targetAssemblyPath))
                    {
                        return doc;
                    }
                }
            }
        }
        catch (COMException)
        {
            // Ошибка перечисления открытых документов.
        }

        return null;
    }

    private static bool DrawingReferencesModel(IModelDoc2 drawingModel, string targetAssemblyPath)
    {
        try
        {
            var drawingDoc = (IDrawingDoc)drawingModel;
            var view = drawingDoc.GetFirstView() as IView;
            var isSheetView = true;

            while (view is not null)
            {
                if (!isSheetView)
                {
                    var refPath = view.GetReferencedModelName();
                    if (!string.IsNullOrWhiteSpace(refPath) &&
                        string.Equals(refPath.Trim(), targetAssemblyPath, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                isSheetView = false;
                view = view.GetNextView() as IView;
            }
        }
        catch
        {
            // Пропускаем проблемный чертеж.
        }

        return false;
    }

    private static IComponent2? TryGetAttachedComponent(INote note)
    {
        try
        {
            if (note.GetAnnotation() is not IAnnotation annotation)
            {
                return null;
            }

            if (annotation.GetAttachedEntities3() is not Array entities)
            {
                return null;
            }

            foreach (var entityObj in entities)
            {
                if (entityObj is IEntity entity &&
                    entity.GetComponent() is IComponent2 comp)
                {
                    return comp;
                }

                if (entityObj is ISilhouetteEdge silEdge &&
                    silEdge.GetFace() is IEntity faceEntity &&
                    faceEntity.GetComponent() is IComponent2 silComp)
                {
                    return silComp;
                }
            }
        }
        catch
        {
            // Выноска может быть отсоединена (dangling) или привязана к эскизу.
        }

        return null;
    }

    private static IReadOnlyList<string> GetSheetNames(IDrawingDoc drawingDoc)
    {
        var list = new List<string>();
        try
        {
            if (drawingDoc.GetSheetNames() is Array rawNames)
            {
                foreach (var item in rawNames)
                {
                    if (item is string name && !string.IsNullOrWhiteSpace(name))
                    {
                        list.Add(name);
                    }
                }
            }
        }
        catch
        {
            // Fallback на текущий активный лист.
        }

        if (list.Count == 0)
        {
            list.Add(SafeGetCurrentSheetName(drawingDoc));
        }

        return list;
    }

    private static string SafeGetCurrentSheetName(IDrawingDoc drawingDoc)
    {
        try
        {
            return (drawingDoc.GetCurrentSheet() as ISheet)?.GetName() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool SafeIsBomBalloon(INote note)
    {
        try
        {
            return note.IsBomBalloon();
        }
        catch
        {
            return false;
        }
    }

    private static bool SafeIsManualBalloon(INote note)
    {
        try
        {
            return note.GetBalloonStyle() != (int)swBalloonStyle_e.swBS_None;
        }
        catch
        {
            return false;
        }
    }

    private static string SafeGetNoteText(INote note)
    {
        try
        {
            return (note.GetText() ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeGetBomBalloonText(INote note, bool upper)
    {
        try
        {
            return (note.GetBomBalloonText(upper) ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static int SafeGetBomBalloonTextStyle(INote note, bool upper)
    {
        try
        {
            return note.GetBomBalloonTextStyle(upper);
        }
        catch
        {
            return (int)swBalloonTextContent_e.swBalloonTextCustom;
        }
    }

    private static string SafeGetComponentPath(IComponent2 comp)
    {
        try
        {
            return (comp.GetPathName() ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string SafeGetComponentConfiguration(IComponent2 comp)
    {
        try
        {
            return (comp.ReferencedConfiguration ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private static IModelDoc2? SafeGetComponentModel(IComponent2 comp)
    {
        try
        {
            return comp.GetModelDoc2() as IModelDoc2;
        }
        catch
        {
            return null;
        }
    }

    private static string SafeGetPathName(IModelDoc2? modelDoc)
    {
        if (modelDoc is null)
        {
            return string.Empty;
        }

        try
        {
            return (modelDoc.GetPathName() ?? string.Empty).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class PositionLookupIndex
    {
        private readonly Dictionary<string, string> _byFileAndConfig = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string?> _byFileOnly = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _byDesignationAndName = new(StringComparer.OrdinalIgnoreCase);
        public List<CadBalloonSyncItem> Items { get; } = new();

        public int Count => _byFileAndConfig.Count + _byDesignationAndName.Count;

        public static PositionLookupIndex Build(SpecificationDocument document)
        {
            var index = new PositionLookupIndex();
            var syncItems = BuildSyncItems(document);
            index.Items.AddRange(syncItems);

            foreach (var item in syncItems)
            {
                var pos = item.Pos;
                var path = item.FilePath;
                var cfg = item.Configuration;

                if (!string.IsNullOrWhiteSpace(path))
                {
                    var fileCfgKey = $"{path}||{cfg}";
                    index._byFileAndConfig.TryAdd(fileCfgKey, pos);

                    if (!index._byFileOnly.TryGetValue(path, out var existing))
                    {
                        index._byFileOnly[path] = pos;
                    }
                    else if (!string.Equals(existing, pos, StringComparison.Ordinal))
                    {
                        // Несколько разных исполнений одного файла имеют разные позиции — запрещаем неточный fallback.
                        index._byFileOnly[path] = null;
                    }
                }

                if (!string.IsNullOrWhiteSpace(item.Designation) || !string.IsNullOrWhiteSpace(item.Name))
                {
                    var key = $"{item.Designation}||{item.Name}";
                    index._byDesignationAndName.TryAdd(key, pos);
                }
            }

            return index;
        }

        public bool TryMatchByFileAndConfig(string filePath, string configName, out string position)
        {
            position = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            var key = $"{filePath.Trim()}||{configName.Trim()}";
            return _byFileAndConfig.TryGetValue(key, out position!);
        }

        public bool TryMatchByFileOnly(string filePath, out string position)
        {
            position = string.Empty;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return false;
            }

            if (_byFileOnly.TryGetValue(filePath.Trim(), out var found) &&
                !string.IsNullOrWhiteSpace(found))
            {
                position = found;
                return true;
            }

            return false;
        }

        public bool TryMatchByDesignationAndName(string designation, string name, out string position)
        {
            position = string.Empty;
            var d = (designation ?? string.Empty).Trim();
            var n = (name ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(d) && string.IsNullOrWhiteSpace(n))
            {
                return false;
            }

            var key = $"{d}||{n}";
            return _byDesignationAndName.TryGetValue(key, out position!);
        }
    }
}
