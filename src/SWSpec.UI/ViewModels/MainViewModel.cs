using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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
/// редактирование таблицы и основной надписи (штампа), навигация по дереву разделов,
/// Smart Merge снимков сборок SolidWorks и предпросмотр 1:1.
/// </summary>
public class MainViewModel : ViewModelBase
{
    private const string SwSpecFileFilter = "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|Все файлы (*.*)|*.*";

    private readonly SwSpecFileSerializer _serializer = new();
    private readonly AssemblyMergeService _mergeService = new();
    private SpecificationDocument _document = new();
    private StampProfile _activeStampProfile = StampProfile.CreateDefaultWhiteLabel();
    private string _currentFilePath = string.Empty;
    private bool _isDirty;
    private bool _isLoading;

    private string _windowTitle = "SW-Specification";
    private string _activeTheme = "Dark";
    private string _statusMessage = "Готов к работе";
    private bool _isSolidWorksConnected;
    private string _activeConfiguration = "По умолчанию (00)";
    private string _selectedStampProfileName = "default";
    private int _selectedTabIndex;
    private string _selectedPositionText = "Строка не выбрана";

    public MainViewModel()
    {
        ConfigManager = TryCreateConfigManager();

        DocumentTree = new DocumentTreeViewModel();
        TableEditor  = new TableEditorViewModel();
        SheetPreview = new SheetPreviewViewModel();
        AvailableStampProfiles = new ObservableCollection<string>();

        LoadStampProfiles();

        _activeTheme = ThemeManager.Instance.CurrentTheme.ToString();
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        TableEditor.RowsChanged += OnTableRowsChanged;
        TableEditor.PropertyChanged += OnTableEditorPropertyChanged;
        DocumentTree.PropertyChanged += OnDocumentTreePropertyChanged;
        DocumentTree.SectionNavigationRequested += OnSectionNavigationRequested;

        // Команды файлов (.swspec v2.0)
        NewCommand       = new RelayCommand(ExecuteNewDocument);
        OpenCommand      = new RelayCommand(ExecuteOpenDocument);
        SaveCommand      = new RelayCommand(ExecuteSaveDocument);
        SaveAsCommand    = new RelayCommand(ExecuteSaveAsDocument);
        ExportPdfCommand = new RelayCommand(ExecuteExportPdf);
        EditStampCommand = new RelayCommand(ExecuteEditStamp);

        // Команды SolidWorks (чтение сборки и обновление выносок чертежа)
        ReadAssemblyCommand  = new RelayCommand(ExecuteReadAssembly);
        UpdateDrawingCommand = new RelayCommand(ExecuteUpdateDrawing);
        SelectConfigurationsCommand = new RelayCommand(_ => SelectConfigurationsRequested?.Invoke(this, EventArgs.Empty));

        SyncInitialData();
        UpdateWindowTitle();
    }

    public ConfigManager? ConfigManager { get; }

    public event EventHandler<StampData>? EditStampRequested;
    public event EventHandler<SpecificationRowViewModel>? ScrollToRowRequested;
    public event EventHandler? SelectConfigurationsRequested;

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

    /// <summary>
    /// Список доступных JSON-профилей основной надписи из <c>config/profiles/</c>.
    /// </summary>
    public ObservableCollection<string> AvailableStampProfiles { get; }

    /// <summary>
    /// Имя активного профиля основной надписи по умолчанию.
    /// </summary>
    public string SelectedStampProfileName
    {
        get => _selectedStampProfileName;
        set
        {
            if (SetField(ref _selectedStampProfileName, value) && !string.IsNullOrWhiteSpace(value))
            {
                var loaded = ConfigManager?.LoadProfile(value) ?? StampProfile.CreateDefaultWhiteLabel();
                ApplyDefaultStampProfile(loaded);
            }
        }
    }

    #endregion

    public DocumentTreeViewModel DocumentTree { get; }
    public TableEditorViewModel TableEditor { get; }
    public SheetPreviewViewModel SheetPreview { get; }

    #region Команды

    public ICommand NewCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand ExportPdfCommand { get; }
    public ICommand EditStampCommand { get; }

    public ICommand ReadAssemblyCommand { get; }
    public ICommand UpdateDrawingCommand { get; }
    public ICommand SelectConfigurationsCommand { get; }

    #endregion

    /// <summary>
    /// Обновляет активный профиль основной надписи по умолчанию и применяет его поля
    /// (подписанты, организация, литеры) к текущему документу и предпросмотру 1:1.
    /// </summary>
    public void ApplyDefaultStampProfile(StampProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _activeStampProfile = profile;
        _document.ProfileName = profile.ProfileName;

        var currentStamp = SheetPreview.ExportToStamp();
        profile.ApplyTo(currentStamp, overwriteExisting: true);
        _document.Stamp = currentStamp;
        SheetPreview.LoadFromStamp(_document.Stamp);
        StatusMessage = $"Применен профиль основной надписи «{profile.ProfileName}»";
    }

    /// <summary>
    /// Выполняет Smart Merge снимка сборки SolidWorks <paramref name="snapshot"/> в текущий документ:
    /// обновляет штамп и строку «Сборочный чертеж», защищает заблокированные строки (<c>IsRowLocked</c>),
    /// обновляет таблицу, предпросмотр 1:1 и зеленые/красные статусы дерева документа.
    /// </summary>
    public AssemblyMergeResult ApplyAssemblySnapshot(SwAssemblySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var currentStamp = SheetPreview.ExportToStamp();
        var existingFlatRows = TableEditor.Rows.Select(r => r.ToCoreRow()).ToList();

        var (mergedRows, result) = _mergeService.MergeFlatRows(
            existingFlatRows,
            currentStamp,
            snapshot,
            _activeStampProfile);

        _isLoading = true;
        try
        {
            _document.SourceAssemblyPath  = snapshot.FilePath;
            _document.ActiveConfiguration = snapshot.ActiveConfiguration;
            _document.SolidWorksVersion   = snapshot.SolidWorksVersion;
            _document.LastSyncedAt        = DateTime.Now;
            _document.Stamp               = currentStamp;

            SheetPreview.LoadFromStamp(_document.Stamp);
            TableEditor.ApplyMergedRows(mergedRows);
            TableEditor.ExportToDocument(_document);

            if (snapshot.Configurations.Count > 0 || !string.IsNullOrWhiteSpace(snapshot.ActiveConfiguration))
            {
                DocumentTree.SetConfigurations(snapshot.Configurations, snapshot.ActiveConfiguration);
                if (!string.IsNullOrWhiteSpace(snapshot.ActiveConfiguration))
                {
                    ActiveConfiguration = snapshot.ActiveConfiguration;
                }
            }

            DocumentTree.RefreshFromMerge(TableEditor.Rows, result.UnclassifiedComponents);
            SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            IsSolidWorksConnected = !string.IsNullOrWhiteSpace(snapshot.SolidWorksVersion);
            IsDirty = true;
            UpdateWindowTitle();
        }
        finally
        {
            _isLoading = false;
        }

        StatusMessage =
            $"Сборка считана: +{result.AddedCount} / ~{result.UpdatedCount} / -{result.RemovedCount}" +
            (result.SkippedLockedCount > 0 ? $" | Защищено замком: {result.SkippedLockedCount}" : string.Empty) +
            (result.UnclassifiedComponents.Count > 0 ? $" | Не распределено: {result.UnclassifiedComponents.Count}" : string.Empty);

        return result;
    }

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
                ProfileName = _activeStampProfile.ProfileName,
                Stamp       = new StampData { Name = "Спецификация" }
            };
            _activeStampProfile.ApplyTo(_document.Stamp, overwriteExisting: true);
            SheetPreview.LoadFromStamp(_document.Stamp);
            TableEditor.ClearAllRows();
            TableEditor.AddSectionHeaderByParameter(SectionType.Documentation);
            TableEditor.AddBlankRow();
            DocumentTree.RefreshFromMerge(TableEditor.Rows, Array.Empty<UnclassifiedComponentInfo>());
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
        StatusMessage = "Экспорт бланков спецификации в PDF...";
    }

    private void ExecuteReadAssembly()
    {
        TableEditor.FormatSpecification();
        StatusMessage = $"Сборка зачитана и оформлена. Строк: {TableEditor.TotalRowsCount}";
    }

    private void ExecuteUpdateDrawing() =>
        StatusMessage = "Позиционные выноски подготовлены к обновлению";

    private void UpdateWindowTitle()
    {
        var fileLabel = string.IsNullOrWhiteSpace(CurrentFilePath)
            ? (string.IsNullOrWhiteSpace(SheetPreview?.DocumentDesignation) ? "Новый документ" : SheetPreview.DocumentDesignation)
            : Path.GetFileName(CurrentFilePath);
        var dirtyStar = IsDirty ? "*" : string.Empty;
        WindowTitle = $"SW-Specification — [{fileLabel}{dirtyStar}]";
    }

    private void LoadStampProfiles()
    {
        AvailableStampProfiles.Clear();
        if (ConfigManager == null)
        {
            AvailableStampProfiles.Add("default");
            _selectedStampProfileName = "default";
            _activeStampProfile = StampProfile.CreateDefaultWhiteLabel();
            return;
        }

        foreach (var profileName in ConfigManager.ListProfileNames())
        {
            AvailableStampProfiles.Add(profileName);
        }

        if (AvailableStampProfiles.Count == 0)
        {
            AvailableStampProfiles.Add("default");
        }

        var settings = ConfigManager.LoadSettings();
        var preferred = !string.IsNullOrWhiteSpace(settings.General.ActiveProfileName) &&
                        AvailableStampProfiles.Contains(settings.General.ActiveProfileName)
            ? settings.General.ActiveProfileName
            : AvailableStampProfiles[0];

        _selectedStampProfileName = preferred;
        _activeStampProfile = ConfigManager.LoadProfile(preferred);
    }

    /// <summary>
    /// Применяет список выбранных пользователем конфигураций (исполнений) сборки:
    /// переключает между единичной (1 исполнение) и групповой (>1 исполнения) спецификацией.
    /// </summary>
    public void ApplySelectedConfigurations(IReadOnlyList<string> selectedConfigs)
    {
        if (selectedConfigs == null || selectedConfigs.Count == 0) return;

        if (selectedConfigs.Count > 1)
        {
            _document.FormType = SpecificationFormType.GroupA;
            _document.Configurations.Clear();
            foreach (var cfg in selectedConfigs)
            {
                _document.Configurations.Add(new ConfigurationData
                {
                    Name = cfg,
                    DesignationSuffix = cfg,
                    IsActive = string.Equals(cfg, _document.ActiveConfiguration, StringComparison.OrdinalIgnoreCase)
                });
            }
            StatusMessage = $"Включен режим групповой спецификации ({selectedConfigs.Count} исполнений)";
        }
        else
        {
            _document.FormType = SpecificationFormType.Single;
            _document.ActiveConfiguration = selectedConfigs[0];
            StatusMessage = $"Активная конфигурация: {selectedConfigs[0]}";
        }

        DocumentTree.SetConfigurations(selectedConfigs, selectedConfigs[0]);
        TableEditor.NotifyDocumentModified();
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
