using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// ViewModel для векторного предпросмотра листа спецификации 1:1 по ГОСТ 2.104 / 2.106:
/// навигация по страницам (Форма 2 — 26 строк, Форма 2а — 30 строк), масштабирование,
/// параметры основной и дополнительной надписей (строго White-Label).
/// </summary>
public class SheetPreviewViewModel : ViewModelBase
{
    public const int FirstSheetCapacity = 26;
    public const int SubsequentSheetCapacity = 30;

    private int _currentPage = 1;
    private int _totalPages = 1;
    private int _rowPageCount = 1;
    private double _zoomLevel = 1.0;
    private List<SpecificationRowViewModel> _allRows = new();
    private List<List<SpecificationRowViewModel>> _paginatedRowPages = new() { new List<SpecificationRowViewModel>() };
    private string? _highlightedRowId;
    private SpecificationFormType _formType = SpecificationFormType.Single;
    private IReadOnlyList<ConfigurationData> _executionConfigurations = Array.Empty<ConfigurationData>();

    // Поля основной надписи (строго White-Label, пустые по умолчанию)
    private string _documentDesignation = string.Empty;
    private string _documentName = "Спецификация";
    private string _developer = string.Empty;
    private string _developedDate = string.Empty;
    private string _checker = string.Empty;
    private string _checkedDate = string.Empty;
    private string _techControl = string.Empty;
    private string _techControlDate = string.Empty;
    private string _normControl = string.Empty;
    private string _normControlDate = string.Empty;
    private string _approver = string.Empty;
    private string _approvedDate = string.Empty;
    private string _organization = string.Empty;
    private string _department = string.Empty;
    private string _letter1 = string.Empty;
    private string _letter2 = string.Empty;
    private string _letter3 = string.Empty;

    // Поля дополнительных и боковых инвентарных граф (ГОСТ 2.104, графы 19-25)
    private string _inventoryNumber = string.Empty;
    private string _signAndDate = string.Empty;
    private string _replInventoryNumber = string.Empty;
    private string _duplicateNumber = string.Empty;
    private string _duplicateSignAndDate = string.Empty;
    private string _referenceNumber = string.Empty;
    private string _firstApplication = string.Empty;

    public SheetPreviewViewModel()
    {
        SheetRows = new ObservableCollection<SpecificationRowViewModel>();

        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNext);
        PrevPageCommand = new RelayCommand(GoToPrevPage, () => CanGoPrev);
        FirstPageCommand = new RelayCommand(GoToFirstPage, () => CurrentPage > 1);
        LastPageCommand = new RelayCommand(GoToLastPage, () => CurrentPage < TotalPages);

        ZoomInCommand = new RelayCommand(ZoomIn, () => ZoomLevel < 3.0);
        ZoomOutCommand = new RelayCommand(ZoomOut, () => ZoomLevel > 0.3);
        ResetZoomCommand = new RelayCommand(ResetZoom);
        FitToWidthCommand = new RelayCommand(FitToWidth);
        FitToPageCommand = new RelayCommand(FitToPage);
    }

    public int CurrentPage
    {
        get => _currentPage;
        set
        {
            int clamped = Math.Clamp(value, 1, Math.Max(1, TotalPages));
            if (SetField(ref _currentPage, clamped))
            {
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(CanGoPrev));
                OnPropertyChanged(nameof(IsFirstSheet));
                OnPropertyChanged(nameof(CurrentFormName));
                OnPropertyChanged(nameof(PageStatusText));
                OnPropertyChanged(nameof(SheetNumber));
                UpdateCurrentSheetRows();
                (NextPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (PrevPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (FirstPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (LastPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public int TotalPages
    {
        get => _totalPages;
        set
        {
            int newVal = Math.Max(1, value);
            if (SetField(ref _totalPages, newVal))
            {
                OnPropertyChanged(nameof(PageStatusText));
                OnPropertyChanged(nameof(SheetsCount));
                OnPropertyChanged(nameof(SheetsSuffixText));
                if (CurrentPage > _totalPages)
                {
                    CurrentPage = _totalPages;
                }
                (NextPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (PrevPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public double ZoomLevel
    {
        get => _zoomLevel;
        set
        {
            double clamped = Math.Clamp(value, 0.25, 4.0);
            if (SetField(ref _zoomLevel, clamped))
            {
                OnPropertyChanged(nameof(ZoomPercentageText));
                (ZoomInCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (ZoomOutCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public string ZoomPercentageText => $"{Math.Round(ZoomLevel * 100)}%";
    public bool IsFirstSheet => CurrentPage == 1;
    public string CurrentFormName
    {
        get
        {
            var loc = LocalizationManager.Instance;
            string formName = IsFirstSheet
                ? loc.GetString("Sheet.Form2Name", loc.IsRussian ? "Форма 2 (Лист 1)" : "Form 2 (Sheet 1)")
                : loc.GetString("Sheet.Form2aName", loc.IsRussian ? "Форма 2а (Последующий лист)" : "Form 2a (Next sheet)");

            if (FormType == SpecificationFormType.GroupVariantA)
            {
                return $"{formName} · {loc.GetString("ConfigSelector.VariantAShort", loc.IsRussian ? "Вариант А" : "Variant A")}";
            }

            if (FormType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG)
            {
                return $"{formName} · {loc.GetString("ConfigSelector.VariantBShort", loc.IsRussian ? "Вариант Б" : "Variant B")}";
            }

            return formName;
        }
    }

    public string PageStatusText
    {
        get
        {
            var loc = LocalizationManager.Instance;
            return loc.Format("Sheet.PageStatusFmt", loc.IsRussian ? "Лист {0} из {1}" : "Sheet {0} of {1}", CurrentPage, TotalPages);
        }
    }

    public string SheetsSuffixText
    {
        get
        {
            var loc = LocalizationManager.Instance;
            return loc.Format("Main.SheetsCountFmt", loc.IsRussian ? " ({0} листа)" : " ({0} sh.)", TotalPages);
        }
    }

    /// <summary>Обновляет локализованные подписи страниц и названия форм ГОСТ при смене языка.</summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(CurrentFormName));
        OnPropertyChanged(nameof(PageStatusText));
        OnPropertyChanged(nameof(SheetsSuffixText));
    }
    public bool CanGoNext => CurrentPage < TotalPages;
    public bool CanGoPrev => CurrentPage > 1;

    public ObservableCollection<SpecificationRowViewModel> SheetRows { get; }

    public SpecificationFormType FormType
    {
        get => _formType;
        private set
        {
            if (SetField(ref _formType, value))
            {
                OnPropertyChanged(nameof(CurrentFormName));
                OnPropertyChanged(nameof(IsVariantBMatrix));
            }
        }
    }

    public IReadOnlyList<ConfigurationData> ExecutionConfigurations
    {
        get => _executionConfigurations;
        private set => SetField(ref _executionConfigurations, value);
    }

    public bool IsVariantBMatrix =>
        FormType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG
        && ExecutionConfigurations.Count > 1;

    /// <summary>Идентификатор выделенной строки для подсветки на листе 1:1 предпросмотра.</summary>
    public string? HighlightedRowId
    {
        get => _highlightedRowId;
        set => SetField(ref _highlightedRowId, value);
    }

    /// <summary>Подсвечивает указанную строку на векторном бланке 1:1 и при необходимости перелистывает на её страницу.</summary>
    public void HighlightRow(SpecificationRowViewModel? row, bool navigateToPage = true)
    {
        if (row == null || row.IsBlankRow || row.IsReserveRow)
        {
            HighlightedRowId = null;
            return;
        }

        HighlightedRowId = row.Id;

        if (!navigateToPage)
        {
            return;
        }

        for (int p = 0; p < _paginatedRowPages.Count; p++)
        {
            if (_paginatedRowPages[p].Any(r => string.Equals(r.Id, row.Id, StringComparison.Ordinal)))
            {
                int targetSheet = p + 1;
                if (CurrentPage != targetSheet)
                {
                    CurrentPage = targetSheet;
                }
                break;
            }
        }
    }

    /// <summary>Возвращает набор колонок исполнений (до 10 штук по ГОСТ 2.106 Форма 1а) для указанного листа.</summary>
    public IReadOnlyList<ConfigurationData> GetExecutionColumnsForSheet(int sheetNumber)
    {
        if (!IsVariantBMatrix)
        {
            return Array.Empty<ConfigurationData>();
        }

        const int maxCols = ConfigurationProcessor.MaxColumnsPerVariantBBlock;
        int basePages = Math.Max(1, _rowPageCount);
        int blockIdx = Math.Clamp((Math.Max(1, sheetNumber) - 1) / basePages, 0,
            Math.Max(0, (int)Math.Ceiling((double)ExecutionConfigurations.Count / maxCols) - 1));
        return ExecutionConfigurations
            .Skip(blockIdx * maxCols)
            .Take(maxCols)
            .ToList();
    }

    #region Свойства штампа (Основная надпись ГОСТ 2.104)

    public string DocumentDesignation { get => _documentDesignation; set => SetField(ref _documentDesignation, value); }
    public string DocumentName { get => _documentName; set => SetField(ref _documentName, value); }
    public string Developer { get => _developer; set => SetField(ref _developer, value); }
    public string DevelopedDate { get => _developedDate; set => SetField(ref _developedDate, value); }
    public string Checker { get => _checker; set => SetField(ref _checker, value); }
    public string CheckedDate { get => _checkedDate; set => SetField(ref _checkedDate, value); }
    public string TechControl { get => _techControl; set => SetField(ref _techControl, value); }
    public string TechControlDate { get => _techControlDate; set => SetField(ref _techControlDate, value); }
    public string NormControl { get => _normControl; set => SetField(ref _normControl, value); }
    public string NormControlDate { get => _normControlDate; set => SetField(ref _normControlDate, value); }
    public string Approver { get => _approver; set => SetField(ref _approver, value); }
    public string ApprovedDate { get => _approvedDate; set => SetField(ref _approvedDate, value); }
    public string Organization { get => _organization; set => SetField(ref _organization, value); }
    public string Department { get => _department; set => SetField(ref _department, value); }
    public string Letter1 { get => _letter1; set => SetField(ref _letter1, value); }
    public string Letter2 { get => _letter2; set => SetField(ref _letter2, value); }
    public string Letter3 { get => _letter3; set => SetField(ref _letter3, value); }

    public string SheetNumber => CurrentPage.ToString();
    public string SheetsCount => TotalPages.ToString();

    #endregion

    #region Боковые инвентарные графы (ГОСТ 2.104)

    public string InventoryNumber { get => _inventoryNumber; set => SetField(ref _inventoryNumber, value); }
    public string SignAndDate { get => _signAndDate; set => SetField(ref _signAndDate, value); }
    public string ReplInventoryNumber { get => _replInventoryNumber; set => SetField(ref _replInventoryNumber, value); }
    public string DuplicateNumber { get => _duplicateNumber; set => SetField(ref _duplicateNumber, value); }
    public string DuplicateSignAndDate { get => _duplicateSignAndDate; set => SetField(ref _duplicateSignAndDate, value); }
    public string ReferenceNumber { get => _referenceNumber; set => SetField(ref _referenceNumber, value); }
    public string FirstApplication { get => _firstApplication; set => SetField(ref _firstApplication, value); }

    #endregion

    #region Команды

    public ICommand NextPageCommand { get; }
    public ICommand PrevPageCommand { get; }
    public ICommand FirstPageCommand { get; }
    public ICommand LastPageCommand { get; }
    public ICommand ZoomInCommand { get; }
    public ICommand ZoomOutCommand { get; }
    public ICommand ResetZoomCommand { get; }
    public ICommand FitToWidthCommand { get; }
    public ICommand FitToPageCommand { get; }

    #endregion

    /// <summary>
    /// Загружает все 23 графы штампа из модели ядра <see cref="StampData"/>.
    /// </summary>
    public void LoadFromStamp(StampData stamp)
    {
        ArgumentNullException.ThrowIfNull(stamp);

        DocumentDesignation = stamp.Designation;
        DocumentName        = stamp.Name;
        Organization        = stamp.Organization;
        Department          = stamp.Department;
        Developer           = stamp.DevelopedBy;
        DevelopedDate       = stamp.DevelopedDate;
        Checker             = stamp.CheckedBy;
        CheckedDate         = stamp.CheckedDate;
        TechControl         = stamp.TechControlBy;
        TechControlDate     = stamp.TechControlDate;
        NormControl         = stamp.NormControlBy;
        NormControlDate     = stamp.NormControlDate;
        Approver            = stamp.ApprovedBy;
        ApprovedDate        = stamp.ApprovedDate;
        Letter1             = stamp.Letter1;
        Letter2             = stamp.Letter2;
        Letter3             = stamp.Letter3;
        FirstApplication    = stamp.PrimaryApplication;
        ReferenceNumber     = stamp.ReferenceNumber;
        InventoryNumber     = stamp.OriginalInventoryNumber;
        ReplInventoryNumber = stamp.ReplacedInventoryNumber;
        DuplicateNumber     = stamp.DuplicateInventoryNumber;
    }

    /// <summary>
    /// Экспортирует текущие значения полей штампа в модель ядра <see cref="StampData"/>.
    /// </summary>
    public StampData ExportToStamp() => new()
    {
        Designation              = DocumentDesignation,
        Name                     = DocumentName,
        Organization             = Organization,
        Department               = Department,
        DevelopedBy              = Developer,
        DevelopedDate            = DevelopedDate,
        CheckedBy                = Checker,
        CheckedDate              = CheckedDate,
        TechControlBy            = TechControl,
        TechControlDate          = TechControlDate,
        NormControlBy            = NormControl,
        NormControlDate          = NormControlDate,
        ApprovedBy               = Approver,
        ApprovedDate             = ApprovedDate,
        Letter1                  = Letter1,
        Letter2                  = Letter2,
        Letter3                  = Letter3,
        PrimaryApplication       = FirstApplication,
        ReferenceNumber          = ReferenceNumber,
        OriginalInventoryNumber  = InventoryNumber,
        ReplacedInventoryNumber  = ReplInventoryNumber,
        DuplicateInventoryNumber = DuplicateNumber,
        SheetNumber              = CurrentPage,
        TotalSheets              = TotalPages
    };

    /// <summary>Переходит на следующую страницу бланка.</summary>
    public void GoToNextPage()
    {
        if (CanGoNext) CurrentPage++;
    }

    /// <summary>Переходит на предыдущую страницу бланка.</summary>
    public void GoToPrevPage()
    {
        if (CanGoPrev) CurrentPage--;
    }

    /// <summary>Переходит на первый лист спецификации (Форма 2).</summary>
    public void GoToFirstPage() => CurrentPage = 1;

    /// <summary>Переходит на последний лист спецификации.</summary>
    public void GoToLastPage() => CurrentPage = TotalPages;

    /// <summary>Увеличивает масштаб просмотра листа на 25%.</summary>
    public void ZoomIn() => ZoomLevel = Math.Round(ZoomLevel + 0.25, 2);

    /// <summary>Уменьшает масштаб просмотра листа на 25%.</summary>
    public void ZoomOut() => ZoomLevel = Math.Round(ZoomLevel - 0.25, 2);

    /// <summary>Сбрасывает масштаб просмотра на 100% (1:1).</summary>
    public void ResetZoom() => ZoomLevel = 1.0;

    /// <summary>Подгоняет масштаб просмотра по ширине области.</summary>
    public void FitToWidth() => ZoomLevel = 1.25;

    /// <summary>Подгоняет лист целиком в видимую область просмотра.</summary>
    public void FitToPage() => ZoomLevel = 0.85;

    /// <summary>Пересчитывает страницы с учётом правил ГОСТ 2.106 (без висячих заголовков, разрыва переносов и ручных разрывов страниц).</summary>
    public void UpdateFromSpecification(
        IEnumerable<SpecificationRowViewModel> rows,
        SpecificationFormType formType = SpecificationFormType.Single,
        IReadOnlyList<ConfigurationData>? configurations = null,
        PaginationSettings? paginationSettings = null)
    {
        _allRows = rows.ToList();
        FormType = formType;
        ExecutionConfigurations = configurations?.Where(c => c.IncludeInSpecification).ToList()
            ?? (IReadOnlyList<ConfigurationData>)Array.Empty<ConfigurationData>();

        var coreList = new List<SpecificationRow>(_allRows.Count);
        var byCore = new Dictionary<SpecificationRow, SpecificationRowViewModel>(_allRows.Count, ReferenceEqualityComparer.Instance);
        foreach (var vmRow in _allRows)
        {
            var core = vmRow.ToCoreRow();
            coreList.Add(core);
            byCore[core] = vmRow;
        }

        var engine = new PaginationEngine(paginationSettings);
        var corePages = engine.PaginateFlatRows(coreList, ExportToStamp());
        _paginatedRowPages = corePages
            .Select(p => p.Rows.Select(c => byCore[c]).ToList())
            .ToList();

        if (_paginatedRowPages.Count == 0)
        {
            _paginatedRowPages.Add(new List<SpecificationRowViewModel>());
        }

        _rowPageCount = _paginatedRowPages.Count;

        int blockCount = IsVariantBMatrix
            ? Math.Max(1, (int)Math.Ceiling((double)ExecutionConfigurations.Count / ConfigurationProcessor.MaxColumnsPerVariantBBlock))
            : 1;
        TotalPages = _rowPageCount * blockCount;

        UpdateCurrentSheetRows();
    }

    /// <summary>Возвращает срез строк указанного листа спецификации для предпросмотра и векторной печати.</summary>
    public IReadOnlyList<SpecificationRowViewModel> GetRowsForSheet(int sheetNumber)
    {
        int clampedPage = Math.Clamp(sheetNumber, 1, Math.Max(1, TotalPages));
        int basePages = Math.Max(1, _rowPageCount);
        int rowSheetNumber = ((clampedPage - 1) % basePages) + 1;
        bool isFirst = rowSheetNumber == 1;
        int targetCapacity = isFirst ? FirstSheetCapacity : SubsequentSheetCapacity;

        var sourceSlice = (rowSheetNumber - 1) < _paginatedRowPages.Count
            ? _paginatedRowPages[rowSheetNumber - 1]
            : new List<SpecificationRowViewModel>();

        var slice = new List<SpecificationRowViewModel>(targetCapacity);
        for (int i = 0; i < sourceSlice.Count && i < targetCapacity; i++)
        {
            slice.Add(sourceSlice[i]);
        }

        while (slice.Count < targetCapacity)
        {
            slice.Add(SpecificationRowViewModel.CreateBlank());
        }

        return slice;
    }

    private void UpdateCurrentSheetRows()
    {
        SheetRows.Clear();
        foreach (var row in GetRowsForSheet(CurrentPage))
        {
            SheetRows.Add(row);
        }
    }
}
