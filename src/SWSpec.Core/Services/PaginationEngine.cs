using System;
using System.Collections.Generic;
using System.Linq;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;

namespace SWSpec.Core.Services;

/// <summary>
/// Движок пагинации спецификации по ГОСТ 2.106-96:
/// Лист 1 (Форма 2) — 26 строк; Листы 2+ (Форма 2а) — 30 строк.
/// Обеспечивает вставку пустых и резервных строк, защиту от «висячих» заголовков разделов,
/// неразрывность перенесенных многострочных позиций и автоматическое заполнение полей «Лист» / «Листов».
/// </summary>
public sealed class PaginationEngine
{
    private readonly PaginationSettings _settings;

    public PaginationEngine(PaginationSettings? settings = null)
    {
        _settings = settings ?? new PaginationSettings();
    }

    /// <summary>
    /// Разбивает разделы документа на листы (<see cref="SpecificationDocument.Pages"/>)
    /// и обновляет поля <see cref="StampData.SheetNumber"/> и <see cref="StampData.TotalSheets"/>.
    /// </summary>
    public List<SpecificationPage> Paginate(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var maxSheet1 = Math.Max(1, _settings.MaxLinesFirstPage);
        var maxSheetN = Math.Max(1, _settings.MaxLinesSubsequentPages);

        var pages = new List<SpecificationPage>();
        var currentPage = CreatePage(1, maxSheet1, document.Stamp);
        pages.Add(currentPage);

        var orderedSections = document.GetOrderedNonEmptySections();

        for (var secIdx = 0; secIdx < orderedSections.Count; secIdx++)
        {
            var section = orderedSections[secIdx];
            var itemsAsBlocks = BuildRowBlocks(section.Rows);
            if (itemsAsBlocks.Count == 0)
            {
                continue;
            }

            // Пустые строки между разделами (не добавляем в самом начале нового листа)
            if (secIdx > 0 && currentPage.Rows.Count > 0)
            {
                var emptyBetween = Math.Max(0, section.EmptyLinesAfterSection > 0
                    ? _settings.EmptyLinesBetweenSections
                    : 0);
                for (var e = 0; e < emptyBetween; e++)
                {
                    if (currentPage.FreeRowsCount > 0)
                    {
                        currentPage.Rows.Add(SpecificationRow.CreateBlank(section.SectionType));
                    }
                }
            }

            var emptyAfterHeader = Math.Max(0, section.EmptyLinesAfterHeader);
            var firstBlockHeight = itemsAsBlocks[0].Count;
            var headerBlockNeeded = 1 + emptyAfterHeader + firstBlockHeight;

            // Защита от висячего заголовка раздела: на листе должно поместиться
            // (Заголовок + пустая строка после заголовка + первый компонент целиком)
            if (currentPage.Rows.Count > 0 && currentPage.FreeRowsCount < headerBlockNeeded)
            {
                currentPage = CreatePage(pages.Count + 1, maxSheetN, document.Stamp);
                pages.Add(currentPage);
            }

            // Добавляем заголовок раздела и пустые строки после него
            currentPage.Rows.Add(SpecificationRow.CreateSectionHeader(section.SectionType, section.Title, document.Language));
            for (var e = 0; e < emptyAfterHeader && currentPage.FreeRowsCount > 0; e++)
            {
                currentPage.Rows.Add(SpecificationRow.CreateBlank(section.SectionType));
            }

            // Размещаем блоки строк (основная строка + строки переноса держатся вместе!)
            foreach (var block in itemsAsBlocks)
            {
                if (currentPage.Rows.Count > 0 && currentPage.FreeRowsCount < block.Count)
                {
                    currentPage = CreatePage(pages.Count + 1, maxSheetN, document.Stamp);
                    pages.Add(currentPage);
                }

                // Если даже один гигантский блок больше целого листа, переносим построчно
                foreach (var row in block)
                {
                    if (currentPage.FreeRowsCount == 0)
                    {
                        currentPage = CreatePage(pages.Count + 1, maxSheetN, document.Stamp);
                        pages.Add(currentPage);
                    }

                    currentPage.Rows.Add(row);
                }
            }

            // Резервные пустые строки в конце раздела (если заданы и помещаются или переходят на лист)
            var reserveLines = section.SectionType.UsesPositionNumbers()
                ? Math.Max(0, section.ReservePositions)
                : 0;
            for (var r = 0; r < reserveLines; r++)
            {
                if (currentPage.FreeRowsCount == 0)
                {
                    currentPage = CreatePage(pages.Count + 1, maxSheetN, document.Stamp);
                    pages.Add(currentPage);
                }

                currentPage.Rows.Add(SpecificationRow.CreateReserve(section.SectionType));
            }
        }

        // Убираем лишние пустые/резервные строки в конце самого последнего листа?
        // Нет: резервные строки в конце раздела важны по ГОСТ 2.106, оставляем их на месте.

        // Проставляем сквозные индексы строк и поля Лист / Листов
        var totalPages = pages.Count;
        var globalRowIndex = 1;
        for (var i = 0; i < totalPages; i++)
        {
            var page = pages[i];
            page.PageNumber = i + 1;
            page.TotalPages = totalPages;
            page.Stamp.SheetNumber = page.PageNumber;
            page.Stamp.TotalSheets = totalPages;

            foreach (var row in page.Rows)
            {
                row.RowIndex = globalRowIndex++;
            }
        }

        document.Stamp.SheetNumber = 1;
        document.Stamp.TotalSheets = totalPages;
        document.Pages = pages;

        return pages;
    }

    /// <summary>
    /// Разбивает плоский список строк (из редактора или .swspec) на листы 26 + 30 + 30...
    /// с защитой от «висячих» заголовков разделов, разрыва перенесённых позиций и поддержкой ручного переноса раздела (<c>PageBreakBefore</c>).
    /// </summary>
    public List<SpecificationPage> PaginateFlatRows(
        IEnumerable<SpecificationRow> flatRows,
        StampData baseStamp)
    {
        ArgumentNullException.ThrowIfNull(flatRows);
        ArgumentNullException.ThrowIfNull(baseStamp);

        var maxSheet1 = Math.Max(1, _settings.MaxLinesFirstPage);
        var maxSheetN = Math.Max(1, _settings.MaxLinesSubsequentPages);

        var allRows = flatRows.ToList();
        var pages = new List<SpecificationPage>();
        var currentPage = CreatePage(1, maxSheet1, baseStamp);
        pages.Add(currentPage);

        for (var i = 0; i < allRows.Count; i++)
        {
            var row = allRows[i];

            // Не начинаем новый лист с межраздельной незаблокированной пустой строки перед заголовком раздела
            if (currentPage.Rows.Count == 0 &&
                row.Kind == RowKind.Blank &&
                !row.IsRowLocked &&
                i + 1 < allRows.Count &&
                IsSectionHeaderRow(allRows[i + 1]))
            {
                continue;
            }

            if (row.PageBreakBefore && currentPage.Rows.Count > 0)
            {
                TrimTrailingUnlockedBlanks(currentPage);
                if (currentPage.Rows.Count > 0)
                {
                    currentPage = CreatePage(pages.Count + 1, maxSheetN, baseStamp);
                    pages.Add(currentPage);
                }
            }

            if (IsSectionHeaderRow(row))
            {
                var sectionBlockNeeded = MeasureHeaderBlockHeight(allRows, i);
                if (currentPage.Rows.Count > 0 &&
                    sectionBlockNeeded <= maxSheetN &&
                    currentPage.FreeRowsCount < sectionBlockNeeded)
                {
                    TrimTrailingUnlockedBlanks(currentPage);
                    if (currentPage.Rows.Count > 0)
                    {
                        currentPage = CreatePage(pages.Count + 1, maxSheetN, baseStamp);
                        pages.Add(currentPage);
                    }
                }
            }
            else if (row.Kind == RowKind.Component)
            {
                var compBlockHeight = 1;
                while (i + compBlockHeight < allRows.Count &&
                       allRows[i + compBlockHeight].Kind == RowKind.WrappedContinuation)
                {
                    compBlockHeight++;
                }

                if (currentPage.Rows.Count > 0 &&
                    compBlockHeight <= maxSheetN &&
                    currentPage.FreeRowsCount < compBlockHeight)
                {
                    currentPage = CreatePage(pages.Count + 1, maxSheetN, baseStamp);
                    pages.Add(currentPage);
                }
            }

            if (currentPage.FreeRowsCount == 0)
            {
                currentPage = CreatePage(pages.Count + 1, maxSheetN, baseStamp);
                pages.Add(currentPage);
            }

            currentPage.Rows.Add(row);
        }

        var totalPages = pages.Count;
        var globalRowIndex = 1;
        for (var i = 0; i < totalPages; i++)
        {
            pages[i].PageNumber = i + 1;
            pages[i].TotalPages = totalPages;
            pages[i].Stamp.SheetNumber = i + 1;
            pages[i].Stamp.TotalSheets = totalPages;
            foreach (var r in pages[i].Rows)
            {
                r.RowIndex = globalRowIndex++;
            }
        }

        return pages;
    }

    private static bool IsSectionHeaderRow(SpecificationRow row) =>
        row.Kind is RowKind.SectionHeader or RowKind.VariableDataHeader or RowKind.ConfigurationHeader;

    private static int MeasureHeaderBlockHeight(IReadOnlyList<SpecificationRow> rows, int headerIndex)
    {
        var height = 1;
        var cursor = headerIndex + 1;

        while (cursor < rows.Count && rows[cursor].Kind is RowKind.Blank or RowKind.Reserve)
        {
            height++;
            cursor++;
        }

        if (cursor < rows.Count && !IsSectionHeaderRow(rows[cursor]))
        {
            // Обязательно вмещаем заголовок + отступ + хотя бы первый компонент целиком (с его переносами)
            height++;
            cursor++;
            while (cursor < rows.Count && rows[cursor].Kind == RowKind.WrappedContinuation)
            {
                height++;
                cursor++;
            }
        }
        else
        {
            // Даже если в разделе ещё не заполнены строки, не оставляем одинокий заголовок в самом конце листа
            height++;
        }

        return height;
    }

    private static void TrimTrailingUnlockedBlanks(SpecificationPage page)
    {
        while (page.Rows.Count > 0 &&
               page.Rows[^1].Kind == RowKind.Blank &&
               !page.Rows[^1].IsRowLocked)
        {
            page.Rows.RemoveAt(page.Rows.Count - 1);
        }
    }

    /// <summary>
    /// Группирует основную строку компонента вместе с ее строками продолжения (<see cref="RowKind.WrappedContinuation"/>)
    /// в неделимые блоки, чтобы перенесенное наименование не разрывалось между листами.
    /// </summary>
    private static List<List<SpecificationRow>> BuildRowBlocks(List<SpecificationRow> sectionRows)
    {
        var blocks = new List<List<SpecificationRow>>();
        foreach (var row in sectionRows)
        {
            if (row.Kind == RowKind.WrappedContinuation && blocks.Count > 0)
            {
                blocks[^1].Add(row);
            }
            else
            {
                blocks.Add(new List<SpecificationRow> { row });
            }
        }

        return blocks;
    }

    private static SpecificationPage CreatePage(int pageNumber, int maxRows, StampData baseStamp)
    {
        var stamp = baseStamp.Clone();
        stamp.SheetNumber = pageNumber;
        return new SpecificationPage
        {
            PageNumber = pageNumber,
            MaxRows    = maxRows,
            Stamp      = stamp
        };
    }
}
