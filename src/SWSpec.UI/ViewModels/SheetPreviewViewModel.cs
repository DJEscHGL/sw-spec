using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// ViewModel для векторного предпросмотра листа спецификации 1:1 по ГОСТ 2.104 / 2.106:
/// навигация по страницам (Форма 1 и 1а), масштабирование, параметры штампа,
/// боковые инвентарные графы и расчет 29/32 строк сетки спецификации.
/// </summary>
public class SheetPreviewViewModel : ViewModelBase
{
    public const int FirstSheetCapacity = 29;
    public const int SubsequentSheetCapacity = 32;

    private int _currentPage = 1;
    private int _totalPages = 1;
    private double _zoomLevel = 1.0;
    private List<SpecificationRowViewModel> _allRows = new();

    // Поля основной надписи (штамп ГОСТ 2.104-2006)
    private string _documentDesignation = "АБВГ.461122.001";
    private string _documentName = "Блок управления\nСпецификация";
    private string _developer = "Иванов";
    private string _checker = "Петров";
    private string _techControl = "Сидоров";
    private string _normControl = "Кузнецов";
    private string _approver = "Смирнов";
    private string _organization = "АО КБ \"АВТОМАТИКА\"";
    private string _letter1 = "О";
    private string _letter2 = "1";
    private string _letter3 = "";

    // Поля дополнительных и боковых инвентарных граф (ГОСТ 2.104, графы 19-25)
    private string _inventoryNumber = "";
    private string _signAndDate = "";
    private string _replInventoryNumber = "";
    private string _duplicateNumber = "";
    private string _duplicateSignAndDate = "";
    private string _referenceNumber = "";
    private string _firstApplication = "";

    public SheetPreviewViewModel()
    {
        SheetRows = new ObservableCollection<SpecificationRowViewModel>();

        // Команды постраничной навигации
        NextPageCommand = new RelayCommand(GoToNextPage, () => CanGoNext);
        PrevPageCommand = new RelayCommand(GoToPrevPage, () => CanGoPrev);
        FirstPageCommand = new RelayCommand(GoToFirstPage, () => CurrentPage > 1);
        LastPageCommand = new RelayCommand(GoToLastPage, () => CurrentPage < TotalPages);

        // Команды масштабирования
        ZoomInCommand = new RelayCommand(ZoomIn, () => ZoomLevel < 3.0);
        ZoomOutCommand = new RelayCommand(ZoomOut, () => ZoomLevel > 0.3);
        ResetZoomCommand = new RelayCommand(ResetZoom);
        FitToWidthCommand = new RelayCommand(FitToWidth);
        FitToPageCommand = new RelayCommand(FitToPage);

        // Экспорт и печать
        PrintCommand = new RelayCommand(ExecutePrint);
        ExportPdfCommand = new RelayCommand(ExecuteExportPdf);
    }

    /// <summary>
    /// Текущая отображаемая страница (1-based).
    /// </summary>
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

    /// <summary>
    /// Общее количество страниц спецификации.
    /// </summary>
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
                if (CurrentPage > _totalPages)
                {
                    CurrentPage = _totalPages;
                }
                (NextPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (PrevPageCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Масштаб отображения чертежного листа (1.0 = 100%).
    /// </summary>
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

    /// <summary>
    /// Текстовое представление масштаба: "100%", "125%".
    /// </summary>
    public string ZoomPercentageText => $"{Math.Round(ZoomLevel * 100)}%";

    /// <summary>
    /// Флаг первого листа (Форма 1 / Форма 2 с большим штампом 40 мм).
    /// </summary>
    public bool IsFirstSheet => CurrentPage == 1;

    /// <summary>
    /// Наименование формы бланка по ГОСТ 2.106.
    /// </summary>
    public string CurrentFormName => IsFirstSheet ? "Форма 1 (Лист 1)" : "Форма 1а (Последующий лист)";

    /// <summary>
    /// Строка состояния страницы: "Лист 1 из 2".
    /// </summary>
    public string PageStatusText => $"Лист {CurrentPage} из {TotalPages}";

    public bool CanGoNext => CurrentPage < TotalPages;
    public bool CanGoPrev => CurrentPage > 1;

    /// <summary>
    /// Коллекция строк спецификации, приходящихся на текущий лист (дополнена пустыми строками до полной сетки 29/32 строк).
    /// </summary>
    public ObservableCollection<SpecificationRowViewModel> SheetRows { get; }

    #region Свойства штампа (Основная надпись ГОСТ 2.104)

    public string DocumentDesignation
    {
        get => _documentDesignation;
        set => SetField(ref _documentDesignation, value);
    }

    public string DocumentName
    {
        get => _documentName;
        set => SetField(ref _documentName, value);
    }

    public string Developer
    {
        get => _developer;
        set => SetField(ref _developer, value);
    }

    public string Checker
    {
        get => _checker;
        set => SetField(ref _checker, value);
    }

    public string TechControl
    {
        get => _techControl;
        set => SetField(ref _techControl, value);
    }

    public string NormControl
    {
        get => _normControl;
        set => SetField(ref _normControl, value);
    }

    public string Approver
    {
        get => _approver;
        set => SetField(ref _approver, value);
    }

    public string Organization
    {
        get => _organization;
        set => SetField(ref _organization, value);
    }

    public string Letter1
    {
        get => _letter1;
        set => SetField(ref _letter1, value);
    }

    public string Letter2
    {
        get => _letter2;
        set => SetField(ref _letter2, value);
    }

    public string Letter3
    {
        get => _letter3;
        set => SetField(ref _letter3, value);
    }

    public string SheetNumber => CurrentPage.ToString();
    public string SheetsCount => TotalPages.ToString();

    #endregion

    #region Боковые и дополнительные инвентарные графы (ГОСТ 2.104)

    /// <summary>
    /// Графа 19: Инв. № подл.
    /// </summary>
    public string InventoryNumber
    {
        get => _inventoryNumber;
        set => SetField(ref _inventoryNumber, value);
    }

    /// <summary>
    /// Графа 20: Подп. и дата
    /// </summary>
    public string SignAndDate
    {
        get => _signAndDate;
        set => SetField(ref _signAndDate, value);
    }

    /// <summary>
    /// Графа 22: Взам. инв. №
    /// </summary>
    public string ReplInventoryNumber
    {
        get => _replInventoryNumber;
        set => SetField(ref _replInventoryNumber, value);
    }

    /// <summary>
    /// Графа 21: Инв. № дубл.
    /// </summary>
    public string DuplicateNumber
    {
        get => _duplicateNumber;
        set => SetField(ref _duplicateNumber, value);
    }

    /// <summary>
    /// Графа 23: Подп. и дата (дубликат)
    /// </summary>
    public string DuplicateSignAndDate
    {
        get => _duplicateSignAndDate;
        set => SetField(ref _duplicateSignAndDate, value);
    }

    /// <summary>
    /// Графа 24: Справ. №
    /// </summary>
    public string ReferenceNumber
    {
        get => _referenceNumber;
        set => SetField(ref _referenceNumber, value);
    }

    /// <summary>
    /// Графа 25: Перв. примен.
    /// </summary>
    public string FirstApplication
    {
        get => _firstApplication;
        set => SetField(ref _firstApplication, value);
    }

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

    public ICommand PrintCommand { get; }
    public ICommand ExportPdfCommand { get; }

    #endregion

    public void GoToNextPage()
    {
        if (CanGoNext)
        {
            CurrentPage++;
        }
    }

    public void GoToPrevPage()
    {
        if (CanGoPrev)
        {
            CurrentPage--;
        }
    }

    public void GoToFirstPage() => CurrentPage = 1;
    public void GoToLastPage() => CurrentPage = TotalPages;

    public void ZoomIn() => ZoomLevel = Math.Round(ZoomLevel + 0.1, 2);
    public void ZoomOut() => ZoomLevel = Math.Round(ZoomLevel - 0.1, 2);
    public void ResetZoom() => ZoomLevel = 1.0;
    public void FitToWidth() => ZoomLevel = 1.25;
    public void FitToPage() => ZoomLevel = 0.85;

    private void ExecutePrint()
    {
        // Печать активного листа
    }

    private void ExecuteExportPdf()
    {
        // Экспорт в PDF по ГОСТ 2.106
    }

    /// <summary>
    /// Обновляет структуру разбивки по листам при изменении таблицы спецификации.
    /// </summary>
    /// <param name="rows">Все строки спецификации.</param>
    public void UpdateFromSpecification(IEnumerable<SpecificationRowViewModel> rows)
    {
        _allRows = rows.ToList();

        if (_allRows.Count <= FirstSheetCapacity)
        {
            TotalPages = 1;
        }
        else
        {
            int remaining = _allRows.Count - FirstSheetCapacity;
            int additionalPages = (int)Math.Ceiling((double)remaining / SubsequentSheetCapacity);
            TotalPages = 1 + additionalPages;
        }

        UpdateCurrentSheetRows();
    }

    /// <summary>
    /// Заполняет отображаемые строки текущего листа данными и дополняет пустыми строками
    /// до полной высоты сетки по ГОСТ 2.106 (29 строк для 1-го листа, 32 строки для последующих).
    /// </summary>
    private void UpdateCurrentSheetRows()
    {
        SheetRows.Clear();

        int targetCapacity = IsFirstSheet ? FirstSheetCapacity : SubsequentSheetCapacity;
        int startIndex;
        int count;

        if (CurrentPage == 1)
        {
            startIndex = 0;
            count = Math.Min(FirstSheetCapacity, _allRows.Count);
        }
        else
        {
            startIndex = FirstSheetCapacity + (CurrentPage - 2) * SubsequentSheetCapacity;
            count = (startIndex < _allRows.Count)
                ? Math.Min(SubsequentSheetCapacity, _allRows.Count - startIndex)
                : 0;
        }

        // Добавляем реальные строки листа
        for (int i = 0; i < count; i++)
        {
            SheetRows.Add(_allRows[startIndex + i]);
        }

        // Дополняем сетку пустыми строками до полного бланка (29 или 32 строки)
        while (SheetRows.Count < targetCapacity)
        {
            SheetRows.Add(SpecificationRowViewModel.CreateBlank());
        }
    }
}
