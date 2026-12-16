using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using SWSpec.UI.ViewModels;

namespace SWSpec.UI.Services;

/// <summary>
/// Генератор векторных страниц (<see cref="DocumentPaginator"/>) для прямой печати спецификации ГОСТ 2.106 (А4)
/// через системный диалог печати Windows (<c>Ctrl+P</c>) без растеризации.
/// </summary>
public sealed class SpecificationDocumentPaginator : DocumentPaginator
{
    private readonly SheetPreviewViewModel _vm;
    private readonly GostVectorSheetTemplate _template;
    private readonly Typeface _typeface;
    private Size _pageSize;

    public SpecificationDocumentPaginator(SheetPreviewViewModel vm)
    {
        _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        _template = GostVectorSheetTemplate.LoadDefault();
        _typeface = GostVectorSheetTemplate.ResolveGostTypeface();
        _pageSize = new Size(
            _template.PageWidthPt * GostVectorSheetTemplate.PtToDipBase,
            _template.PageHeightPt * GostVectorSheetTemplate.PtToDipBase);
    }

    public override bool IsPageCountValid => true;

    public override int PageCount => Math.Max(1, _vm.TotalPages);

    public override Size PageSize
    {
        get => _pageSize;
        set
        {
            // Бланк ГОСТ 2.106 строго привязан к формату A4 книжный; сохраняем совместимость свойства.
            if (value.Width > 0 && value.Height > 0)
            {
                _pageSize = value;
            }
        }
    }

    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        int sheetNumber = Math.Clamp(pageNumber + 1, 1, PageCount);
        var rows = _vm.GetRowsForSheet(sheetNumber);

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            _template.RenderPage(
                dc,
                _typeface,
                _vm,
                rows,
                sheetNumber,
                PageCount,
                zoom: 1.0,
                dpiX: 1.0,
                dpiY: 1.0,
                snapToPixels: false);
        }

        var box = new Rect(0, 0, _pageSize.Width, _pageSize.Height);
        return new DocumentPage(visual, _pageSize, box, box);
    }
}
