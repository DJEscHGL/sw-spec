using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Главная ViewModel приложения SW-Specification:
/// полный жизненный цикл документов .swspec v2.0 (создание, открытие, атомарное сохранение, IsDirty),
/// редактирование таблицы и основной надписи (штампа), навигация по дереву разделов и предпросмотр 1:1.
/// </summary>
public class MainViewModel : ViewModelBase
{
    private const string SwSpecFileFilter = "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|Все файлы (*.*)|*.*";

    private readonly SwSpecFileSerializer _serializer = new();
    private SpecificationDocument _document = new();
    private string _currentFilePath = string.Empty;
    private bool _isDirty;
    private bool _isLoading;

    private string _windowTitle = "SW-Specification";
    private string _activeTheme = "Dark";
    private bool _isUpdateBannerVisible;
    private string _updateVersionText = string.Empty;
    private string _statusMessage = "Готов к работе";
    private bool _isSolidWorksConnected;
    private string _activeConfiguration = "По умолчанию (00)";
    private int _selectedTabIndex;
    private string _selectedPositionText = "Строка не выбрана";

    public MainViewModel()
    {
        ConfigManager = TryCreateConfigManager();

        DocumentTree = new DocumentTreeViewModel();
        TableEditor  = new TableEditorViewModel();
        SheetPreview = new SheetPreviewViewModel();

        _activeTheme = ThemeManager.Instance.CurrentTheme.ToString();
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        TableEditor.RowsChanged += OnTableRowsChanged;
        TableEditor.PropertyChanged += OnTableEditorPropertyChanged;
        DocumentTree.PropertyChanged += OnDocumentTreePropertyChanged;
        DocumentTree.SectionNavigationRequested += OnSectionNavigationRequested;

        // Команды файлов (.swspec v2.0)
        NewCommand       = new RelayCommand(ExecuteNewDocument);
        CreateCommand    = NewCommand;
        OpenCommand      = new RelayCommand(ExecuteOpenDocument);
        SaveCommand      = new RelayCommand(ExecuteSaveDocument);
        SaveAsCommand    = new RelayCommand(ExecuteSaveAsDocument);
        ExportPdfCommand = new RelayCommand(ExecuteExportPdf);
        EditStampCommand = new RelayCommand(ExecuteEditStamp);

        // Команды SolidWorks
        ReadAssemblyCommand  = new RelayCommand(ExecuteReadAssembly);
        SyncPositionsCommand = new RelayCommand(ExecuteSyncPositions);
        UpdateDrawingCommand = new RelayCommand(ExecuteUpdateDrawing);

        // Команды интерфейса
        ToggleThemeCommand         = new RelayCommand(ExecuteToggleTheme);
        CheckUpdatesCommand        = new RelayCommand(ExecuteCheckUpdates);
        DismissUpdateBannerCommand = new RelayCommand(() => IsUpdateBannerVisible = false);
        ApplyUpdateCommand         = new RelayCommand(ExecuteApplyUpdate);

        SyncInitialData();
        UpdateWindowTitle();
    }

    public ConfigManager? ConfigManager { get; }

    public event EventHandler<StampData>? EditStampRequested;
    public event EventHandler<SpecificationRowViewModel>? ScrollToRowRequested;

    #region Свойства главного окна

    public string WindowTitle { get => _windowTitle; set => SetField(ref _windowTitle, value); }

    public string CurrentFilePath
    {
        get => _currentFilePath;
        set
        {
            if (SetField(ref _currentFilePath, value))
            {
                UpdateWindowTitle();
            }
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        set
        {
            if (SetField(ref _isDirty, value))
            {
                UpdateWindowTitle();
            }
        }
    }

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

    public bool IsDarkTheme => string.Equals(ActiveTheme, "Dark", StringComparison.OrdinalIgnoreCase);
    public bool IsUpdateBannerVisible { get => _isUpdateBannerVisible; set => SetField(ref _isUpdateBannerVisible, value); }
    public string UpdateVersionText { get => _updateVersionText; set => SetField(ref _updateVersionText, value); }
    public string StatusMessage { get => _statusMessage; set => SetField(ref _statusMessage, value); }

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

    public string SolidWorksStatusText => IsSolidWorksConnected
        ? "SolidWorks подключен"
        : "Автономный режим";

    public string ActiveConfiguration { get => _activeConfiguration; set => SetField(ref _activeConfiguration, value); }
    public int SelectedTabIndex { get => _selectedTabIndex; set => SetField(ref _selectedTabIndex, value); }
    public string SelectedPositionText { get => _selectedPositionText; set => SetField(ref _selectedPositionText, value); }

    #endregion

    public DocumentTreeViewModel DocumentTree { get; }
    public TableEditorViewModel TableEditor { get; }
    public SheetPreviewViewModel SheetPreview { get; }

    #region Команды

    public ICommand NewCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand ExportPdfCommand { get; }
    public ICommand EditStampCommand { get; }

    public ICommand ReadAssemblyCommand { get; }
    public ICommand SyncPositionsCommand { get; }
    public ICommand UpdateDrawingCommand { get; }

    public ICommand ToggleThemeCommand { get; }
    public ICommand CheckUpdatesCommand { get; }
    public ICommand DismissUpdateBannerCommand { get; }
    public ICommand ApplyUpdateCommand { get; }

    #endregion

    /// <summary>
    /// Применяет обновленные данные штампа после закрытия окна редактирования основной надписи.
    /// </summary>
    public void ApplyEditedStamp(StampData updatedStamp)
    {
        ArgumentNullException.ThrowIfNull(updatedStamp);
        _document.Stamp = updatedStamp.Clone();
        SheetPreview.LoadFromStamp(_document.Stamp);
        IsDirty = true;
        StatusMessage = $"Основная надпись обновлена ({_document.Stamp.Designation})";
    }

    /// <summary>
    /// Запрашивает у пользователя подтверждение при наличии несохраненных изменений.
    /// Возвращает true, если действие можно продолжить.
    /// </summary>
    public bool ConfirmDiscardUnsavedChanges()
    {
        if (!IsDirty)
        {
            return true;
        }

        var answer = MessageBox.Show(
            "В текущей спецификации есть несохраненные изменения. Сохранить перед продолжением?",
            "SW-Specification",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Cancel)
        {
            return false;
        }

        if (answer == MessageBoxResult.Yes)
        {
            return SaveCurrentOrPrompt();
        }

        return true;
    }

    /// <summary>
    /// Загружает документ из указанного файла <c>.swspec</c> с предварительной валидацией.
    /// </summary>
    public bool OpenFile(string filePath)
    {
        var (loaded, validation) = _serializer.ValidateAndLoadFromFile(filePath);
        if (!validation.IsValid || loaded == null)
        {
            MessageBox.Show(
                "Не удалось открыть файл спецификации:\n" + string.Join("\n", validation.Errors),
                "Ошибка открытия .swspec",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }

        _isLoading = true;
        try
        {
            _document = loaded;
            SheetPreview.LoadFromStamp(_document.Stamp);
            TableEditor.LoadFromDocument(_document);
            DocumentTree.UpdateFromRows(TableEditor.Rows);
            SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            CurrentFilePath = filePath;
            IsDirty = false;
        }
        finally
        {
            _isLoading = false;
        }

        var warnSuffix = validation.Warnings.Count > 0 ? $" (предупреждений: {validation.Warnings.Count})" : string.Empty;
        StatusMessage = $"Открыт файл {Path.GetFileName(filePath)} [v{validation.DetectedSchemaVersion}]{warnSuffix}";
        return true;
    }

    /// <summary>
    /// Атомарно сохраняет текущий документ в указанный путь <c>.swspec</c>.
    /// </summary>
    public bool SaveToFile(string filePath)
    {
        try
        {
            _document.Stamp = SheetPreview.ExportToStamp();
            TableEditor.ExportToDocument(_document);
            _serializer.SaveToFile(_document, filePath, createBackup: true);

            CurrentFilePath = filePath;
            IsDirty = false;
            StatusMessage = $"Сохранено: {Path.GetFileName(filePath)} (.swspec v{SwSpecFileSerializer.CurrentSchemaVersion})";
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Ошибка сохранения файла спецификации:\n{ex.Message}",
                "Ошибка сохранения",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return false;
        }
    }

    private void OnThemeChanged(object? sender, AppTheme newTheme) => ActiveTheme = newTheme.ToString();

    private void OnTableRowsChanged(object? sender, EventArgs e)
    {
        DocumentTree.UpdateFromRows(TableEditor.Rows);
        SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        if (!_isLoading)
        {
            IsDirty = true;
            StatusMessage = $"Строк в таблице: {TableEditor.TotalRowsCount} | Листов: {SheetPreview.TotalPages}";
        }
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
        if (e.PropertyName == nameof(DocumentTree.SelectedConfiguration) &&
            DocumentTree.SelectedConfiguration != null)
        {
            ActiveConfiguration = DocumentTree.SelectedConfiguration;
        }
    }

    private void OnSectionNavigationRequested(object? sender, SectionType sectionType)
    {
        var targetRow = TableEditor.FindSectionHeaderRow(sectionType);
        if (targetRow != null)
        {
            TableEditor.SelectedRow = targetRow;
            ScrollToRowRequested?.Invoke(this, targetRow);
            StatusMessage = $"Переход к разделу «{sectionType.GetRussianTitle()}»";
        }
    }

    private void SyncInitialData()
    {
        _isLoading = true;
        try
        {
            _document.Stamp = SheetPreview.ExportToStamp();
            DocumentTree.UpdateFromRows(TableEditor.Rows);
            SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            SelectedPositionText = TableEditor.SelectedPositionInfo;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void ExecuteNewDocument()
    {
        if (!ConfirmDiscardUnsavedChanges()) return;

        _isLoading = true;
        try
        {
            _document = new SpecificationDocument
            {
                Stamp = new StampData { Name = "Спецификация" }
            };
            ConfigManager?.LoadProfile("default").ApplyTo(_document.Stamp, overwriteExisting: false);
            SheetPreview.LoadFromStamp(_document.Stamp);
            TableEditor.ClearAllRows();
            TableEditor.AddSectionHeaderByParameter(SectionType.Documentation);
            TableEditor.AddBlankRow();
            CurrentFilePath = string.Empty;
            IsDirty = false;
        }
        finally
        {
            _isLoading = false;
        }

        StatusMessage = "Создана новая спецификация";
    }

    private void ExecuteOpenDocument()
    {
        if (!ConfirmDiscardUnsavedChanges()) return;

        var dialog = new OpenFileDialog
        {
            Title  = "Открыть спецификацию (.swspec)",
            Filter = SwSpecFileFilter
        };

        if (dialog.ShowDialog() == true)
        {
            OpenFile(dialog.FileName);
        }
    }

    private void ExecuteSaveDocument() => SaveCurrentOrPrompt();

    private void ExecuteSaveAsDocument() => PromptAndSaveAs();

    private bool SaveCurrentOrPrompt() =>
        !string.IsNullOrWhiteSpace(CurrentFilePath)
            ? SaveToFile(CurrentFilePath)
            : PromptAndSaveAs();

    private bool PromptAndSaveAs()
    {
        var defaultName = string.IsNullOrWhiteSpace(SheetPreview.DocumentDesignation)
            ? "specification.swspec"
            : $"{SheetPreview.DocumentDesignation.Trim()}.swspec";

        var dialog = new SaveFileDialog
        {
            Title      = "Сохранить спецификацию (.swspec)",
            Filter     = SwSpecFileFilter,
            DefaultExt = SwSpecFileSerializer.FileExtension,
            FileName   = !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetFileName(CurrentFilePath) : defaultName
        };

        return dialog.ShowDialog() == true && SaveToFile(dialog.FileName);
    }

    private void ExecuteEditStamp()
    {
        var currentStamp = SheetPreview.ExportToStamp();
        EditStampRequested?.Invoke(this, currentStamp);
    }

    private void ExecuteExportPdf()
    {
        StatusMessage = "Экспорт бланков спецификации в PDF по ГОСТ 2.106...";
    }

    private void ExecuteReadAssembly()
    {
        TableEditor.RenumberPositions();
        StatusMessage = $"Таблица обновлена. Строк: {TableEditor.TotalRowsCount}";
    }

    private void ExecuteSyncPositions() =>
        StatusMessage = "Позиции подготовлены к синхронизации с SolidWorks";

    private void ExecuteUpdateDrawing() =>
        StatusMessage = "Позиционные выноски подготовлены к обновлению";

    private void ExecuteToggleTheme() => ThemeManager.Instance.ToggleTheme();

    private void ExecuteCheckUpdates()
    {
        StatusMessage = "Проверка обновлений GitHub Releases...";
    }

    private void ExecuteApplyUpdate()
    {
        IsUpdateBannerVisible = false;
    }

    private void UpdateWindowTitle()
    {
        var fileLabel = string.IsNullOrWhiteSpace(CurrentFilePath)
            ? (string.IsNullOrWhiteSpace(SheetPreview?.DocumentDesignation) ? "Новый документ" : SheetPreview.DocumentDesignation)
            : Path.GetFileName(CurrentFilePath);
        var dirtyStar = IsDirty ? "*" : string.Empty;
        WindowTitle = $"SW-Specification — [{fileLabel}{dirtyStar}]";
    }

    private static ConfigManager? TryCreateConfigManager()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var cfg = Path.Combine(dir.FullName, "config");
            if (Directory.Exists(cfg))
            {
                return new ConfigManager(cfg, Path.Combine(dir.FullName, "templates"));
            }

            dir = dir.Parent;
        }

        return null;
    }
}
