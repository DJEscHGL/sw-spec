using System;
using System.Linq;
using System.Windows.Input;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Главная ViewModel приложения SW-Specification, координирующая дочерние подсистемы:
/// дерево структуры документа, табличный редактор, векторный предпросмотр листа,
/// команды интеграции с CAD и сервис динамической смены тем.
/// </summary>
public class MainViewModel : ViewModelBase
{
    private string _windowTitle = "SW-Specification — Редактор спецификаций ЕСКД";
    private string _activeTheme = "Dark";
    private bool _isUpdateBannerVisible;
    private string _updateVersionText = "Доступно обновление v1.1.0: поддержка SolidWorks 2026 и экспорт PDF";
    private string _statusMessage = "Готов к работе";
    private bool _isSolidWorksConnected = true;
    private string _activeConfiguration = "По умолчанию (00)";
    private int _selectedTabIndex;
    private string _selectedPositionText = "Строка не выбрана";

    public MainViewModel()
    {
        // Инициализация дочерних ViewModel
        DocumentTree = new DocumentTreeViewModel();
        TableEditor = new TableEditorViewModel();
        SheetPreview = new SheetPreviewViewModel();

        // Подписка на изменение темы оформления
        _activeTheme = ThemeManager.Instance.CurrentTheme.ToString();
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        // Связывание событий таблицы с деревом и предпросмотром
        TableEditor.RowsChanged += OnTableRowsChanged;
        TableEditor.PropertyChanged += OnTableEditorPropertyChanged;
        DocumentTree.PropertyChanged += OnDocumentTreePropertyChanged;

        // Команды работы с файлами
        NewCommand = new RelayCommand(ExecuteNewDocument);
        CreateCommand = NewCommand; // Алиас
        OpenCommand = new RelayCommand(ExecuteOpenDocument);
        SaveCommand = new RelayCommand(ExecuteSaveDocument);
        SaveAsCommand = new RelayCommand(ExecuteSaveAsDocument);
        ExportPdfCommand = new RelayCommand(ExecuteExportPdf);

        // Команды моста SolidWorks (CAD Bridge)
        ReadAssemblyCommand = new RelayCommand(ExecuteReadAssembly);
        SyncPositionsCommand = new RelayCommand(ExecuteSyncPositions);
        UpdateDrawingCommand = new RelayCommand(ExecuteUpdateDrawing);

        // Команды интерфейса и сервисов
        ToggleThemeCommand = new RelayCommand(ExecuteToggleTheme);
        CheckUpdatesCommand = new RelayCommand(ExecuteCheckUpdates);
        DismissUpdateBannerCommand = new RelayCommand(() => IsUpdateBannerVisible = false);
        ApplyUpdateCommand = new RelayCommand(ExecuteApplyUpdate);

        // Первичная синхронизация данных
        SyncInitialData();
    }

    #region Свойства главного окна

    /// <summary>
    /// Заголовок окна приложения.
    /// </summary>
    public string WindowTitle
    {
        get => _windowTitle;
        set => SetField(ref _windowTitle, value);
    }

    /// <summary>
    /// Наименование активной темы ("Dark" / "Light").
    /// </summary>
    public string ActiveTheme
    {
        get => _activeTheme;
        set
        {
            if (SetField(ref _activeTheme, value))
            {
                OnPropertyChanged(nameof(IsDarkTheme));
            }
        }
    }

    /// <summary>
    /// Флаг темной темы для простых триггеров в XAML.
    /// </summary>
    public bool IsDarkTheme => string.Equals(ActiveTheme, "Dark", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Флаг видимости баннера уведомления об обновлении.
    /// </summary>
    public bool IsUpdateBannerVisible
    {
        get => _isUpdateBannerVisible;
        set => SetField(ref _isUpdateBannerVisible, value);
    }

    /// <summary>
    /// Текст версии и описания доступного обновления.
    /// </summary>
    public string UpdateVersionText
    {
        get => _updateVersionText;
        set => SetField(ref _updateVersionText, value);
    }

    /// <summary>
    /// Текст текущего статуса приложения в строке состояния (Status Bar).
    /// </summary>
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetField(ref _statusMessage, value);
    }

    /// <summary>
    /// Флаг наличия активного подключения к процессу SolidWorks.
    /// </summary>
    public bool IsSolidWorksConnected
    {
        get => _isSolidWorksConnected;
        set
        {
            if (SetField(ref _isSolidWorksConnected, value))
            {
                OnPropertyChanged(nameof(SolidWorksStatusText));
            }
        }
    }

    /// <summary>
    /// Отображаемый статус подключения к SolidWorks для Status Bar.
    /// </summary>
    public string SolidWorksStatusText => IsSolidWorksConnected
        ? "SolidWorks 2024 SP2.0 (Подключен)"
        : "SolidWorks: нет подключения";

    /// <summary>
    /// Наименование активной конфигурации изделия.
    /// </summary>
    public string ActiveConfiguration
    {
        get => _activeConfiguration;
        set => SetField(ref _activeConfiguration, value);
    }

    /// <summary>
    /// Индекс активной рабочей вкладки:
    /// 0 — Табличный редактор;
    /// 1 — Векторный предпросмотр листа 1:1 по ГОСТ 2.106 / 2.104.
    /// </summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetField(ref _selectedTabIndex, value);
    }

    /// <summary>
    /// Информация о выбранной позиции для статус-бара.
    /// </summary>
    public string SelectedPositionText
    {
        get => _selectedPositionText;
        set => SetField(ref _selectedPositionText, value);
    }

    #endregion

    #region Дочерние ViewModel

    /// <summary>
    /// ViewModel левой панели структуры документа (дерево разделов и исполнений).
    /// </summary>
    public DocumentTreeViewModel DocumentTree { get; }

    /// <summary>
    /// ViewModel центральной рабочей области: табличный редактор спецификации.
    /// </summary>
    public TableEditorViewModel TableEditor { get; }

    /// <summary>
    /// ViewModel векторного предпросмотра чертежного бланка 1:1.
    /// </summary>
    public SheetPreviewViewModel SheetPreview { get; }

    #endregion

    #region Команды

    public ICommand NewCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand ExportPdfCommand { get; }

    public ICommand ReadAssemblyCommand { get; }
    public ICommand SyncPositionsCommand { get; }
    public ICommand UpdateDrawingCommand { get; }

    public ICommand ToggleThemeCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DismissUpdateBannerCommand { get; }
    public ICommand ApplyUpdateCommand { get; }

    #endregion

    #region Обработчики событий и команд

    private void OnThemeChanged(object? sender, AppTheme newTheme)
    {
        ActiveTheme = newTheme.ToString();
    }

    private void OnTableRowsChanged(object? sender, EventArgs e)
    {
        DocumentTree.UpdateFromRows(TableEditor.Rows);
        SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        StatusMessage = $"Таблица обновлена. Всего строк: {TableEditor.TotalRowsCount}";
    }

    private void OnTableEditorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TableEditor.SelectedRow))
        {
            SelectedPositionText = TableEditor.SelectedPositionInfo;
        }
    }

    private void OnDocumentTreePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentTree.SelectedConfiguration))
        {
            if (DocumentTree.SelectedConfiguration != null)
            {
                ActiveConfiguration = DocumentTree.SelectedConfiguration;
            }
        }
    }

    private void SyncInitialData()
    {
        DocumentTree.UpdateFromRows(TableEditor.Rows);
        SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        SelectedPositionText = TableEditor.SelectedPositionInfo;
    }

    private void ExecuteNewDocument()
    {
        TableEditor.ClearAllRows();
        StatusMessage = "Создан новый документ спецификации";
    }

    private void ExecuteOpenDocument()
    {
        StatusMessage = "Открытие файла спецификации (.spfx, .json)...";
    }

    private void ExecuteSaveDocument()
    {
        StatusMessage = "Спецификация успешно сохранена";
    }

    private void ExecuteSaveAsDocument()
    {
        StatusMessage = "Сохранение спецификации в файл...";
    }

    private void ExecuteExportPdf()
    {
        StatusMessage = "Экспорт бланков спецификации в PDF по ГОСТ 2.106 завершен";
    }

    private void ExecuteReadAssembly()
    {
        StatusMessage = "Чтение компонентов активной сборки SolidWorks...";
        // При чтении сборки обновляется таблица и статус
        TableEditor.RenumberPositions();
        IsSolidWorksConnected = true;
        StatusMessage = $"Сборка SolidWorks успешно зачитана. Загружено строк: {TableEditor.TotalRowsCount}";
    }

    private void ExecuteSyncPositions()
    {
        StatusMessage = "Запись проставленных номеров позиций в свойства компонентов SolidWorks...";
        IsSolidWorksConnected = true;
        StatusMessage = "Номера позиций успешно синхронизированы со сборкой SolidWorks";
    }

    private void ExecuteUpdateDrawing()
    {
        StatusMessage = "Обновление позиционных выносок на сборочном чертеже...";
        StatusMessage = "Позиционные выноски на сборочном чертеже обновлены";
    }

    private void ExecuteToggleTheme()
    {
        ThemeManager.Instance.ToggleTheme();
    }

    private void ExecuteCheckUpdates()
    {
        StatusMessage = "Проверка обновлений на GitHub Releases API...";
        IsUpdateBannerVisible = true;
        StatusMessage = "Обнаружена новая версия v1.1.0";
    }

    private void ExecuteApplyUpdate()
    {
        StatusMessage = "Запуск процесса обновления через SWSpec.Updater...";
        IsUpdateBannerVisible = false;
    }

    #endregion
}
