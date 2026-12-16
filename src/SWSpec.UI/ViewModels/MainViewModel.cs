using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Services;
using SWSpec.UI.Views;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Главная ViewModel приложения SW-Specification:
/// полный жизненный цикл документов .swspec v2.0 (создание, открытие, атомарное сохранение, IsDirty),
/// редактирование таблицы и основной надписи (штампа), навигация по дереву разделов,
/// Smart Merge снимков сборок SolidWorks, предпросмотр 1:1 и подсистема автоматического обновления.
/// </summary>
public class MainViewModel : ViewModelBase
{
    private static LocalizationManager Loc => LocalizationManager.Instance;

    private static string SwSpecFileFilter => Loc.GetString(
        "Dialogs.SwSpecFileFilter",
        Loc.IsRussian
            ? "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|Все файлы (*.*)|*.*"
            : "SW-Specification (*.swspec)|*.swspec|JSON (*.json)|*.json|All files (*.*)|*.*");

    private readonly SwSpecFileSerializer _serializer = new();
    private AssemblyMergeService _mergeService = new();
    private readonly UpdateCheckerService _updateChecker = new();
    private readonly PreExportValidationService _preExportValidation = new();
    private UserSettings _userSettings = new();
    private ICadBridgeService? _cadBridge;
    private SpecificationDocument _document = new();
    private StampProfile _activeStampProfile = StampProfile.CreateDefaultWhiteLabel();
    private string _currentFilePath = string.Empty;
    private bool _isDirty;
    private bool _isLoading;

    private string _windowTitle = "SW-Specification";
    private string _activeTheme = "Dark";
    private string _statusMessage = "Готов к работе";
    private bool _isSolidWorksConnected;
    private bool _isAddInActive;
    private string _solidWorksVersion = string.Empty;
    private bool _isBusy;
    private double _progressPercent;
    private string _progressMessage = string.Empty;
    private string _activeConfiguration = "По умолчанию (00)";
    private string _selectedStampProfileName = "default";
    private int _selectedTabIndex;
    private bool _isSplitViewEnabled;
    private string _selectedPositionText = "Строка не выбрана";

    private bool _isUpdateBannerVisible;
    private string _availableUpdateVersion = string.Empty;
    private UpdateCheckResult? _availableUpdateResult;

    public MainViewModel()
    {
        ConfigManager = TryCreateConfigManager();

        DocumentTree = new DocumentTreeViewModel();
        TableEditor  = new TableEditorViewModel();
        SheetPreview = new SheetPreviewViewModel();
        AvailableStampProfiles = new ObservableCollection<string>();
        RecentFiles = new ObservableCollection<RecentFileItem>();

        LoadStampProfiles();
        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
        ApplySavedSettings();
        _statusMessage = Loc.GetString("Main.Ready", Loc.IsRussian ? "Готов к работе" : "Ready");
        _activeConfiguration = Loc.GetString("Main.DefaultConfig", Loc.IsRussian ? "По умолчанию (00)" : "Default (00)");
        _selectedPositionText = TableEditor.SelectedPositionInfo;

        _activeTheme = ThemeManager.Instance.CurrentTheme.ToString();
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        TableEditor.RowsChanged += OnTableRowsChanged;
        TableEditor.PropertyChanged += OnTableEditorPropertyChanged;
        DocumentTree.PropertyChanged += OnDocumentTreePropertyChanged;
        DocumentTree.SectionNavigationRequested += OnSectionNavigationRequested;

        // Команды файлов (.swspec v2.0)
        NewCommand             = new RelayCommand(ExecuteNewDocument);
        OpenCommand            = new RelayCommand(ExecuteOpenDocument);
        OpenRecentFileCommand  = new RelayCommand(p => ExecuteOpenRecentFile(p as string ?? (p as RecentFileItem)?.FilePath));
        ClearRecentFilesCommand = new RelayCommand(ExecuteClearRecentFiles, () => RecentFiles.Count > 0);
        SaveCommand            = new RelayCommand(ExecuteSaveDocument);
        SaveAsCommand          = new RelayCommand(ExecuteSaveAsDocument);
        ExportPdfCommand       = new RelayCommand(ExecuteExportPdf);
        EditStampCommand       = new RelayCommand(ExecuteEditStamp);

        // Команды SolidWorks (чтение сборки, обновление выносок чертежа и макросы)
        ReadAssemblyCommand           = new RelayCommand(async _ => await ExecuteReadAssemblyAsync().ConfigureAwait(true));
        UpdateDrawingCommand          = new RelayCommand(async _ => await ExecuteUpdateDrawingAsync(null, false).ConfigureAwait(true));
        ApplyFileNameAsPropertiesCommand = new RelayCommand(async _ => await ExecuteApplyFileNameAsPropertiesAsync().ConfigureAwait(true));
        GenerateBuyTableCommand          = new RelayCommand(async _ => await ExecuteGenerateBuyTableAsync().ConfigureAwait(true));
        GenerateProductionTableCommand   = new RelayCommand(async _ => await ExecuteGenerateProductionTableAsync().ConfigureAwait(true));
        GenerateRoutingMatrixCommand     = new RelayCommand(async _ => await ExecuteGenerateRoutingMatrixAsync().ConfigureAwait(true));
        TableEditor.ApplyFileNameAsPropertiesCommand = ApplyFileNameAsPropertiesCommand;
        SelectConfigurationsCommand      = new RelayCommand(_ => SelectConfigurationsRequested?.Invoke(this, EventArgs.Empty));
        AssignUnclassifiedToSectionCommand = new RelayCommand(ExecuteAssignUnclassifiedToSection);
        OpenTreeNodeModelCommand         = new RelayCommand(p => OpenCadNodeModel(p as DocumentSectionNode ?? DocumentTree.SelectedSection));
        OpenTreeNodeDrawingCommand       = new RelayCommand(p => OpenCadNodeDrawing(p as DocumentSectionNode ?? DocumentTree.SelectedSection));
        RevealTreeNodeFileCommand        = new RelayCommand(p => RevealCadNodeFile(p as DocumentSectionNode ?? DocumentTree.SelectedSection));

        // Команды подсистемы обновлений
        CheckUpdatesCommand        = new RelayCommand(async _ => await CheckForUpdatesAsync(silent: false));
        InstallUpdateCommand       = new RelayCommand(async param => await ExecuteInstallUpdateAsync(param));
        DismissUpdateBannerCommand = new RelayCommand(_ => IsUpdateBannerVisible = false);

        SyncInitialData();
        UpdateWindowTitle();
        StartBackgroundUpdateCheck();
    }

    /// <summary>Подключает реализацию моста интеграции с SolidWorks и обновляет статус соединения.</summary>
    public void SetCadBridgeService(ICadBridgeService cadBridge)
    {
        _cadBridge = cadBridge ?? throw new ArgumentNullException(nameof(cadBridge));
        RefreshCadStatus();
    }

    public ConfigManager? ConfigManager { get; }

    public event EventHandler<StampData>? EditStampRequested;
    public event EventHandler<SpecificationRowViewModel>? ScrollToRowRequested;
    public event EventHandler? SelectConfigurationsRequested;
    public event EventHandler<UpdateCheckResult>? ShowUpdateDialogRequested;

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
        set => SetField(ref _activeTheme, value);
    }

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

    public bool IsAddInActive
    {
        get => _isAddInActive;
        set
        {
            if (SetField(ref _isAddInActive, value))
            {
                OnPropertyChanged(nameof(AddInStatusText));
            }
        }
    }

    public string SolidWorksStatusText
    {
        get
        {
            var loc = LocalizationManager.Instance;
            var isRu = !string.Equals(loc.CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
            if (!IsSolidWorksConnected)
            {
                return loc.GetString("Status.SwClosed", isRu ? "SolidWorks не запущен" : "SolidWorks not running");
            }
            return !string.IsNullOrWhiteSpace(_solidWorksVersion)
                ? $"{_solidWorksVersion} " + loc.GetString("Status.SwOpenedWord", isRu ? "открыт" : "open")
                : loc.GetString("Status.SwOpen", isRu ? "SolidWorks открыт" : "SolidWorks open");
        }
    }

    public string AddInStatusText
    {
        get
        {
            var loc = LocalizationManager.Instance;
            var isRu = !string.Equals(loc.CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
            return IsAddInActive
                ? loc.GetString("Status.AddinActive", isRu ? "Аддон активен" : "Add-in active")
                : loc.GetString("Status.AddinInactive", isRu ? "Аддон неактивен" : "Add-in inactive");
        }
    }

    public bool IsBusy { get => _isBusy; set => SetField(ref _isBusy, value); }
    public double ProgressPercent { get => _progressPercent; set => SetField(ref _progressPercent, value); }
    public string ProgressMessage { get => _progressMessage; set => SetField(ref _progressMessage, value); }

    public string ActiveConfiguration { get => _activeConfiguration; set => SetField(ref _activeConfiguration, value); }
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetField(ref _selectedTabIndex, value) && value == 1)
            {
                SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            }
        }
    }

    /// <summary>
    /// Включает параллельный режим отображения: табличный редактор и предпросмотр бланка 1:1 рядом в одном окне.
    /// </summary>
    public bool IsSplitViewEnabled
    {
        get => _isSplitViewEnabled;
        set
        {
            if (SetField(ref _isSplitViewEnabled, value) && value)
            {
                SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            }
        }
    }

    public string SelectedPositionText { get => _selectedPositionText; set => SetField(ref _selectedPositionText, value); }

    /// <summary>
    /// Список доступных JSON-профилей основной надписи из <c>config/profiles/</c>.
    /// </summary>
    public ObservableCollection<string> AvailableStampProfiles { get; }
    public ObservableCollection<RecentFileItem> RecentFiles { get; }
    public bool HasRecentFiles => RecentFiles.Count > 0;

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

    /// <summary>
    /// Признак видимости баннера доступного обновления в рабочей области.
    /// </summary>
    public bool IsUpdateBannerVisible
    {
        get => _isUpdateBannerVisible;
        set => SetField(ref _isUpdateBannerVisible, value);
    }

    /// <summary>
    /// Номер доступной версии обновления (например, «0.2.0-alpha»).
    /// </summary>
    public string AvailableUpdateVersion
    {
        get => _availableUpdateVersion;
        set => SetField(ref _availableUpdateVersion, value);
    }

    /// <summary>
    /// Полный результат проверки обновлений из GitHub Releases API.
    /// </summary>
    public UpdateCheckResult? AvailableUpdateResult
    {
        get => _availableUpdateResult;
        set => SetField(ref _availableUpdateResult, value);
    }

    /// <summary>
    /// Текущая версия установленного приложения.
    /// </summary>
    public string CurrentAppVersion => GetCurrentAppVersion();

    #endregion

    public DocumentTreeViewModel DocumentTree { get; }
    public TableEditorViewModel TableEditor { get; }
    public SheetPreviewViewModel SheetPreview { get; }

    #region Команды

    public ICommand NewCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand OpenRecentFileCommand { get; }
    public ICommand ClearRecentFilesCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand SaveAsCommand { get; }
    public ICommand ExportPdfCommand { get; }
    public ICommand EditStampCommand { get; }

    public ICommand ReadAssemblyCommand { get; }
    public ICommand UpdateDrawingCommand { get; }
    public ICommand ApplyFileNameAsPropertiesCommand { get; }
    public ICommand GenerateBuyTableCommand { get; }
    public ICommand GenerateProductionTableCommand { get; }
    public ICommand GenerateRoutingMatrixCommand { get; }
    public ICommand SelectConfigurationsCommand { get; }
    public ICommand AssignUnclassifiedToSectionCommand { get; }
    public ICommand OpenTreeNodeModelCommand { get; }
    public ICommand OpenTreeNodeDrawingCommand { get; }
    public ICommand RevealTreeNodeFileCommand { get; }

    public ICommand CheckUpdatesCommand { get; }
    public ICommand InstallUpdateCommand { get; }
    public ICommand DismissUpdateBannerCommand { get; }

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
        StatusMessage = Loc.Format(
            "Status.ProfileAppliedFmt",
            Loc.IsRussian ? "Применен профиль основной надписи «{0}»" : "Title block profile applied: \"{0}\"",
            profile.ProfileName);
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
            _activeStampProfile,
            removeAllMissingCadComponents: true,
            manualSectionOverrides: _document.ManualSectionOverrides);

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

        var baseStatus = Loc.Format(
            "Status.ReadDiffFmt",
            Loc.IsRussian ? "Сборка считана: +{0} / ~{1} / -{2}" : "Assembly read: +{0} / ~{1} / -{2}",
            result.AddedCount,
            result.UpdatedCount,
            result.RemovedCount);
        var lockedSuffix = result.SkippedLockedCount > 0
            ? Loc.Format("Status.LockedCountFmt", Loc.IsRussian ? " | Защищено замком: {0}" : " | Locked: {0}", result.SkippedLockedCount)
            : string.Empty;
        var unclassifiedSuffix = result.UnclassifiedComponents.Count > 0
            ? Loc.Format("Status.UnclassifiedCountFmt", Loc.IsRussian ? " | Не распределено: {0}" : " | Unclassified: {0}", result.UnclassifiedComponents.Count)
            : string.Empty;
        StatusMessage = baseStatus + lockedSuffix + unclassifiedSuffix;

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
        StatusMessage = Loc.Format(
            "Status.StampUpdatedCodeFmt",
            Loc.IsRussian ? "Основная надпись обновлена ({0})" : "Title block updated ({0})",
            _document.Stamp.Designation);
    }

    /// <summary>
    /// Обновляет список доступных профилей основной надписи после сохранения в редакторе.
    /// </summary>
    public void RefreshStampProfiles()
    {
        if (ConfigManager == null)
        {
            return;
        }

        var current = _selectedStampProfileName;
        AvailableStampProfiles.Clear();
        foreach (var profileName in ConfigManager.ListProfileNames())
        {
            AvailableStampProfiles.Add(profileName);
        }

        if (AvailableStampProfiles.Count == 0)
        {
            AvailableStampProfiles.Add("default");
        }

        if (!string.IsNullOrWhiteSpace(current) && AvailableStampProfiles.Contains(current))
        {
            _selectedStampProfileName = current;
            OnPropertyChanged(nameof(SelectedStampProfileName));
        }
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

        var loc = LocalizationManager.Instance;
        var isRu = !string.Equals(loc.CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);
        var title = loc.GetString("Dialogs.UnsavedTitle", isRu ? "Несохраненные изменения" : "Unsaved Changes");
        var prompt = loc.GetString(
            "Dialogs.UnsavedPrompt",
            isRu
                ? "В текущей спецификации есть несохраненные изменения. Сохранить перед продолжением?"
                : "The current specification has unsaved changes. Save before continuing?");

        var answer = ThemedMessageDialog.Show(
            prompt,
            title,
            ThemedMessageButtons.SaveDontSaveCancel,
            ThemedMessageKind.Question);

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
            DiagnosticLog.Warn("MainViewModel", $"Не удалось открыть '{filePath}': {string.Join("; ", validation.Errors)}");
            ThemedMessageDialog.Show(
                Loc.Format(
                    "Dialogs.OpenSwSpecErrorFmt",
                    Loc.IsRussian ? "Не удалось открыть файл спецификации:\n{0}" : "Failed to open specification file:\n{0}",
                    string.Join("\n", validation.Errors)),
                Loc.GetString("Dialogs.OpenSwSpecErrorTitle", Loc.IsRussian ? "Ошибка открытия .swspec" : "Error Opening .swspec"),
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Error);
            return false;
        }

        LoadDocument(loaded, filePath);
        RecordRecentFile(filePath);
        var openDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(openDir))
        {
            _userSettings.LastOpenedDirectory = openDir;
            SaveUserWorkspaceState();
        }

        var warnSuffix = validation.Warnings.Count > 0
            ? Loc.Format("Status.WarningsCountFmt", Loc.IsRussian ? " (предупреждений: {0})" : " (warnings: {0})", validation.Warnings.Count)
            : string.Empty;
        StatusMessage = Loc.Format(
            "Status.OpenedWithMetaFmt",
            Loc.IsRussian ? "Открыт файл {0} [v{1}]{2}" : "Opened {0} [v{1}]{2}",
            Path.GetFileName(filePath),
            validation.DetectedSchemaVersion,
            warnSuffix);
        return true;
    }

    /// <summary>
    /// Загружает переданный объект <see cref="SpecificationDocument"/> в редактор.
    /// </summary>
    public void LoadDocument(SpecificationDocument loaded, string filePath = "")
    {
        ArgumentNullException.ThrowIfNull(loaded);

        _isLoading = true;
        try
        {
            _document = loaded;
            SheetPreview.LoadFromStamp(_document.Stamp);
            TableEditor.LoadFromDocument(_document);
            DocumentTree.UpdateFromRows(TableEditor.Rows);
            SheetPreview.UpdateFromSpecification(TableEditor.Rows);
            CurrentFilePath = filePath ?? string.Empty;
            IsDirty = false;
        }
        finally
        {
            _isLoading = false;
        }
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
            RecordRecentFile(filePath);
            var saveDir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(saveDir))
            {
                _userSettings.LastOpenedDirectory = saveDir;
            }
            SaveUserWorkspaceState();
            StatusMessage = Loc.Format(
                "Status.SavedWithMetaFmt",
                Loc.IsRussian ? "Сохранено: {0} (.swspec v{1})" : "Saved: {0} (.swspec v{1})",
                Path.GetFileName(filePath),
                SwSpecFileSerializer.CurrentSchemaVersion);
            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("MainViewModel", $"Ошибка сохранения файла спецификации '{filePath}'.", ex);
            ThemedMessageDialog.Show(
                Loc.Format(
                    "Dialogs.SaveSwSpecErrorFmt",
                    Loc.IsRussian ? "Ошибка сохранения файла спецификации:\n{0}" : "Failed to save specification file:\n{0}",
                    ex.Message),
                Loc.GetString("Dialogs.SaveSwSpecErrorTitle", Loc.IsRussian ? "Ошибка сохранения" : "Save Error"),
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Error);
            return false;
        }
    }

    private void OnThemeChanged(object? sender, AppTheme newTheme) => ActiveTheme = newTheme.ToString();

    private void OnLanguageChanged(object? sender, string newLang)
    {
        DocumentTree.RefreshLanguage();
        TableEditor.RefreshLanguage();
        SheetPreview.RefreshLanguage();
        SelectedPositionText = TableEditor.SelectedPositionInfo;

        if (string.Equals(_activeConfiguration, "По умолчанию (00)", StringComparison.Ordinal) ||
            string.Equals(_activeConfiguration, "Default (00)", StringComparison.Ordinal))
        {
            ActiveConfiguration = Loc.GetString("Main.DefaultConfig", Loc.IsRussian ? "По умолчанию (00)" : "Default (00)");
        }

        if (string.Equals(_statusMessage, "Готов к работе", StringComparison.Ordinal) ||
            string.Equals(_statusMessage, "Ready", StringComparison.Ordinal))
        {
            StatusMessage = Loc.GetString("Main.Ready", Loc.IsRussian ? "Готов к работе" : "Ready");
        }

        OnPropertyChanged(nameof(SolidWorksStatusText));
        OnPropertyChanged(nameof(AddInStatusText));
        UpdateWindowTitle();
    }

    private void OnTableRowsChanged(object? sender, EventArgs e)
    {
        DocumentTree.UpdateFromRows(TableEditor.Rows);
        SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        if (!_isLoading)
        {
            IsDirty = true;
            StatusMessage = Loc.Format(
                "Status.TableSummaryFmt",
                Loc.IsRussian ? "Строк в таблице: {0} | Листов: {1}" : "Table rows: {0} | Sheets: {1}",
                TableEditor.TotalRowsCount,
                SheetPreview.TotalPages);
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
            StatusMessage = Loc.Format(
                "Status.NavSectionFmt",
                Loc.IsRussian ? "Переход к разделу «{0}»" : "Navigated to section \"{0}\"",
                sectionType.GetTitle(Loc.CurrentLanguage));
        }
    }

    private void SyncInitialData()
    {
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

        StatusMessage = Loc.GetString("Status.NewDoc", Loc.IsRussian ? "Создана новая спецификация" : "New specification created");
    }

    private void ExecuteOpenDocument()
    {
        if (!ConfirmDiscardUnsavedChanges()) return;

        var dialog = new OpenFileDialog
        {
            Title  = Loc.GetString("Dialogs.OpenSpecTitle", Loc.IsRussian ? "Открыть спецификацию (.swspec)" : "Open Specification (.swspec)"),
            Filter = SwSpecFileFilter
        };

        var initialDir = ResolveExistingDirectory(
            !string.IsNullOrWhiteSpace(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null,
            _userSettings.LastOpenedDirectory);
        if (!string.IsNullOrWhiteSpace(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        if (dialog.ShowDialog() == true)
        {
            OpenFile(dialog.FileName);
        }
    }

    private void ExecuteOpenRecentFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        if (!File.Exists(filePath))
        {
            RecentFiles.Remove(RecentFiles.FirstOrDefault(r => string.Equals(r.FilePath, filePath, StringComparison.OrdinalIgnoreCase))!);
            _userSettings.RecentFiles.RemoveAll(p => string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase));
            OnPropertyChanged(nameof(HasRecentFiles));
            (ClearRecentFilesCommand as RelayCommand)?.RaiseCanExecuteChanged();
            SaveUserWorkspaceState();
            ThemedMessageDialog.Show(
                Loc.Format(
                    "Dialogs.RecentMissingFmt",
                    Loc.IsRussian ? "Файл больше не найден на диске и удалён из списка:\n{0}" : "File was not found on disk and has been removed from recent files:\n{0}",
                    filePath),
                Loc.GetString("Dialogs.OpenSwSpecErrorTitle", Loc.IsRussian ? "Ошибка открытия .swspec" : "Error Opening .swspec"),
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        if (!ConfirmDiscardUnsavedChanges()) return;
        OpenFile(filePath);
    }

    private void ExecuteClearRecentFiles()
    {
        RecentFiles.Clear();
        _userSettings.RecentFiles.Clear();
        OnPropertyChanged(nameof(HasRecentFiles));
        (ClearRecentFilesCommand as RelayCommand)?.RaiseCanExecuteChanged();
        SaveUserWorkspaceState();
    }

    private void ExecuteSaveDocument() => SaveCurrentOrPrompt();

    private void ExecuteSaveAsDocument() => PromptAndSaveAs();

    private bool SaveCurrentOrPrompt() =>
        !string.IsNullOrWhiteSpace(CurrentFilePath)
            ? SaveToFile(CurrentFilePath)
            : PromptAndSaveAs();

    private string BuildDefaultDocumentFileBaseName()
    {
        var desig = (SheetPreview.DocumentDesignation ?? string.Empty).Trim();
        // Многострочное наименование штампа склеиваем в одну строку для имени файла
        var name = string.Join(" ", (SheetPreview.DocumentName ?? string.Empty)
            .Split(new[] { '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries));
        var baseName = (!string.IsNullOrEmpty(desig) && !string.IsNullOrEmpty(name))
            ? $"сп_{desig}_{name}"
            : (!string.IsNullOrEmpty(desig) ? $"сп_{desig}" : (!string.IsNullOrEmpty(name) ? $"сп_{name}" : "сп_Спецификация"));
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            baseName = baseName.Replace(ch, '_');
        }
        return baseName;
    }

    private bool PromptAndSaveAs()
    {
        var defaultName = $"{BuildDefaultDocumentFileBaseName()}.swspec";

        var dialog = new SaveFileDialog
        {
            Title      = Loc.GetString("Dialogs.SaveSpecTitle", Loc.IsRussian ? "Сохранить спецификацию (.swspec)" : "Save Specification (.swspec)"),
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
        var pdfTitle = Loc.GetString("Dialogs.PdfTitle", Loc.IsRussian ? "Экспорт в PDF" : "Export PDF");
        if (!ConfirmPreExportValidation(pdfTitle))
        {
            return;
        }

        var baseName = BuildDefaultDocumentFileBaseName();

        var dialog = new SaveFileDialog
        {
            Title = Loc.GetString("Dialogs.SavePdfTitle", Loc.IsRussian ? "Сохранить спецификацию в PDF" : "Save Specification as PDF"),
            Filter = Loc.GetString(
                "Dialogs.PdfFileFilter",
                Loc.IsRussian ? "PDF файлы (*.pdf)|*.pdf|Все файлы (*.*)|*.*" : "PDF files (*.pdf)|*.pdf|All files (*.*)|*.*"),
            DefaultExt = ".pdf",
            FileName = $"{baseName}.pdf"
        };

        var exportInitialDir = ResolveExistingDirectory(
            !string.IsNullOrWhiteSpace(CurrentFilePath) && File.Exists(CurrentFilePath) ? Path.GetDirectoryName(CurrentFilePath) : null,
            !string.IsNullOrWhiteSpace(_document.SourceAssemblyPath) && File.Exists(_document.SourceAssemblyPath) ? Path.GetDirectoryName(_document.SourceAssemblyPath) : null,
            _userSettings.LastExportDirectory);
        if (!string.IsNullOrWhiteSpace(exportInitialDir))
        {
            dialog.InitialDirectory = exportInitialDir;
        }

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var chosenExportDir = Path.GetDirectoryName(dialog.FileName);
        if (!string.IsNullOrWhiteSpace(chosenExportDir))
        {
            _userSettings.LastExportDirectory = chosenExportDir;
            SaveUserWorkspaceState();
        }

        if (_cadBridge == null)
        {
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.PdfServiceMissing", Loc.IsRussian ? "Сервис экспорта PDF не подключён." : "PDF export service is not connected."),
                pdfTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        _document.Stamp = SheetPreview.ExportToStamp();
        TableEditor.ExportToDocument(_document);
        StatusMessage = Loc.GetString("Status.PdfGenerating", Loc.IsRussian ? "Генерация PDF..." : "Generating PDF...");

        var (ok, err) = _cadBridge.ExportPdf(_document, dialog.FileName, LocalizationManager.Instance.CurrentLanguage);
        if (ok)
        {
            StatusMessage = Loc.Format(
                "Status.PdfSavedFmt",
                Loc.IsRussian ? "PDF сохранён: {0}" : "PDF saved: {0}",
                Path.GetFileName(dialog.FileName));
            try
            {
                Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("PdfExport", $"PDF сохранён, но не удалось автоматически открыть '{dialog.FileName}'.", ex);
            }
        }
        else
        {
            StatusMessage = Loc.GetString("Status.PdfError", Loc.IsRussian ? "Ошибка экспорта PDF" : "PDF export error");
            ThemedMessageDialog.Show(
                string.IsNullOrWhiteSpace(err)
                    ? Loc.GetString("Dialogs.PdfFailed", Loc.IsRussian ? "Не удалось сформировать PDF." : "PDF generation failed.")
                    : err,
                pdfTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Error);
        }
    }

    /// <summary>Считывает активную сборку SolidWorks (включая выбор исполнений) и объединяет данные с таблицей.</summary>
    public async Task ExecuteReadAssemblyAsync(string? preferredPath = null)
    {
        if (IsBusy) return;
        if (_cadBridge == null)
        {
            TableEditor.FormatSpecification();
            StatusMessage = Loc.Format(
                "Status.FormattedRowsFmt",
                Loc.IsRussian ? "Сборка оформлена. Строк: {0}" : "Specification formatted. Rows: {0}",
                TableEditor.TotalRowsCount);
            return;
        }

        RefreshCadStatus();
        IReadOnlyList<string>? chosenConfigs = null;

        var meta = await Task.Run(() => _cadBridge.TryGetMetadata(preferredPath)).ConfigureAwait(true);
        if (meta != null && meta.Ok && meta.Configurations.Count > 0)
        {
            chosenConfigs = PromptConfigurationsSelection(meta.Configurations, meta.ActiveConfiguration);
            if (chosenConfigs == null)
            {
                StatusMessage = Loc.GetString("Status.ReadCancelled", Loc.IsRussian ? "Чтение сборки отменено" : "Assembly read cancelled");
                return;
            }
        }
        else if (meta != null && !meta.Ok && !string.IsNullOrWhiteSpace(meta.ErrorMessage))
        {
            ThemedMessageDialog.Show(meta.ErrorMessage, "SW-Specification", ThemedMessageButtons.Ok, ThemedMessageKind.Warning);
            return;
        }

        IsBusy = true;
        ProgressPercent = 5;
        ProgressMessage = Loc.GetString("Status.SwConnecting", Loc.IsRussian ? "Подключение к SolidWorks..." : "Connecting to SolidWorks...");

        try
        {
            var progress = new Progress<(int Current, int Total, string Name)>(p =>
            {
                if (p.Total > 0)
                {
                    ProgressPercent = Math.Clamp(10.0 + (p.Current * 75.0 / p.Total), 10.0, 85.0);
                    ProgressMessage = Loc.Format(
                        "Status.SwReadingComponentFmt",
                        Loc.IsRussian ? "Чтение компонентов: {0} / {1} ({2})" : "Reading components: {0} / {1} ({2})",
                        p.Current,
                        p.Total,
                        p.Name);
                }
            });

            var res = await _cadBridge.ReadAssemblyAsync(preferredPath, chosenConfigs, progress).ConfigureAwait(true);
            if (!res.Ok || res.PrimarySnapshot == null)
            {
                ThemedMessageDialog.Show(
                    !string.IsNullOrWhiteSpace(res.ErrorMessage)
                        ? res.ErrorMessage
                        : Loc.GetString("Dialogs.NoAssemblyOpen", Loc.IsRussian ? "В SolidWorks не открыта активная сборка (.SLDASM)." : "No active assembly (.sldasm) is open in SolidWorks."),
                    "SW-Specification",
                    ThemedMessageButtons.Ok,
                    ThemedMessageKind.Warning);
                StatusMessage = Loc.GetString("Status.ReadFailed", Loc.IsRussian ? "Не удалось считать сборку" : "Failed to read assembly");
                return;
            }

            ProgressPercent = 90;
            ProgressMessage = Loc.GetString("Status.SwDistributing", Loc.IsRussian ? "Распределение по разделам и оформление..." : "Grouping into sections and formatting...");
            ApplyCadSnapshotResult(res, chosenConfigs);
            ProgressPercent = 100;
        }
        finally
        {
            IsBusy = false;
            ProgressPercent = 0;
            ProgressMessage = string.Empty;
        }
    }

    /// <summary>Загружает снимок сборки из переданного Named Pipe / IPC-файла SolidWorks.</summary>
    public async Task LoadTransferSnapshotAsync(string transferPath)
    {
        if (_cadBridge == null || string.IsNullOrWhiteSpace(transferPath) || !File.Exists(transferPath))
        {
            return;
        }

        var loaded = await Task.Run(() => _cadBridge.LoadTransferFile(transferPath)).ConfigureAwait(true);
        if (!loaded.Ok || loaded.PrimarySnapshot == null)
        {
            ThemedMessageDialog.Show(
                !string.IsNullOrWhiteSpace(loaded.ErrorMessage)
                    ? loaded.ErrorMessage
                    : Loc.GetString("Dialogs.TransferLoadFailed", Loc.IsRussian ? "Не удалось загрузить переданные данные из SolidWorks." : "Failed to load transferred data from SolidWorks."),
                "SW-Specification",
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        IReadOnlyList<string>? chosenConfigs = null;
        if (loaded.PrimarySnapshot.Configurations.Count > 1)
        {
            chosenConfigs = PromptConfigurationsSelection(loaded.PrimarySnapshot.Configurations, loaded.PrimarySnapshot.ActiveConfiguration);
            if (chosenConfigs == null)
            {
                StatusMessage = Loc.GetString("Status.ConfigsCancelled", Loc.IsRussian ? "Загрузка конфигураций отменена" : "Configuration loading cancelled");
                return;
            }

            var needReload = chosenConfigs.Any(c => !loaded.SnapshotsByConfig.ContainsKey(c));
            if (needReload)
            {
                IsBusy = true;
                ProgressPercent = 20;
                ProgressMessage = Loc.GetString("Status.SwReadingConfigs", Loc.IsRussian ? "Чтение выбранных конфигураций..." : "Reading selected configurations...");
                try
                {
                    var reloaded = await _cadBridge.ReadAssemblyAsync(loaded.PrimarySnapshot.FilePath, chosenConfigs, null).ConfigureAwait(true);
                    if (reloaded.Ok && reloaded.PrimarySnapshot != null)
                    {
                        loaded = reloaded;
                    }
                }
                finally
                {
                    IsBusy = false;
                    ProgressPercent = 0;
                    ProgressMessage = string.Empty;
                }
            }
        }

        ApplyCadSnapshotResult(loaded, chosenConfigs);
    }

    /// <summary>Синхронизирует номера позиций на выносках (Balloons) открытого чертежа SolidWorks с таблицей.</summary>
    public async Task<bool> ExecuteUpdateDrawingAsync(string? targetDrawingPath = null, bool fromSolidWorks = false)
    {
        if (_cadBridge == null)
        {
            StatusMessage = Loc.GetString("Status.BalloonsPrepared", Loc.IsRussian ? "Позиционные выноски подготовлены к обновлению" : "Drawing balloons prepared for update");
            return false;
        }

        if (!fromSolidWorks && !ConfirmPreExportValidation("SW-Specification"))
        {
            return false;
        }

        _document.Stamp = SheetPreview.ExportToStamp();
        TableEditor.ExportToDocument(_document);

        var res = await _cadBridge.UpdateDrawingBalloonsAsync(_document, targetDrawingPath, fromApp: !fromSolidWorks).ConfigureAwait(true);
        _cadBridge.ActivateSolidWorksWindow();

        if (!res.Success)
        {
            StatusMessage = Loc.GetString("Status.BalloonsFailed", Loc.IsRussian ? "Не удалось обновить выноски на чертеже" : "Failed to update drawing balloons");
            ThemedMessageDialog.Show(
                !string.IsNullOrWhiteSpace(res.Message)
                    ? res.Message
                    : Loc.GetString("Dialogs.BalloonsNoDrawing", Loc.IsRussian ? "В SolidWorks не найден открытый чертеж (.SLDDRW)." : "No open SolidWorks drawing (.slddrw) found."),
                "SW-Specification",
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning,
                showOverExternal: true);
            return false;
        }

        if (res.MissingItems.Count > 0)
        {
            StatusMessage = Loc.Format(
                "Status.BalloonsMissingFmt",
                Loc.IsRussian ? "Выноски обновлены ({0} / {1} / {2}), непроставлено: {3}" : "Balloons updated ({0} / {1} / {2}), missing: {3}",
                res.Updated,
                res.Unchanged,
                res.Unmatched,
                res.MissingItems.Count);
            MissingPositionsDialog.ShowReport(
                res.MissingItems,
                res.DrawingFilePath,
                res.Inspected,
                res.Updated,
                res.Unchanged,
                showOverExternal: true);
            return true;
        }

        if (res.Inspected == 0)
        {
            StatusMessage = Loc.GetString("Status.BalloonsNoneFound", Loc.IsRussian ? "На чертеже не найдены позиционные выноски" : "No balloons found on drawing");
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.BalloonsNoBalloonsFound", Loc.IsRussian ? "На открытом чертеже не найдено позиционных выносок (BOM Balloons)." : "No BOM balloons were found on the open drawing."),
                "SW-Specification",
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning,
                showOverExternal: true);
            return true;
        }

        StatusMessage = Loc.Format(
            "Status.BalloonsFullStatsFmt",
            Loc.IsRussian ? "Выноски обновлены: {0}, без изменений: {1}, не сопоставлено: {2}" : "Balloons updated: {0}, unchanged: {1}, unmatched: {2}",
            res.Updated,
            res.Unchanged,
            res.Unmatched);
        var drwLeaf = string.IsNullOrWhiteSpace(res.DrawingFilePath) ? "drawing.slddrw" : Path.GetFileName(res.DrawingFilePath);
        ThemedMessageDialog.Show(
            Loc.Format(
                "Dialogs.BalloonsAllPlacedFmt",
                Loc.IsRussian
                    ? "Все позиции спецификации проставлены на чертеже.\n\nЧертёж: {0}\nПроверено выносок: {1}\nОбновлено: {2}\nБез изменений: {3}"
                    : "All specification positions are placed on the drawing.\n\nDrawing: {0}\nBalloons inspected: {1}\nUpdated: {2}\nUnchanged: {3}",
                drwLeaf,
                res.Inspected,
                res.Updated,
                res.Unchanged),
            "SW-Specification",
            ThemedMessageButtons.Ok,
            ThemedMessageKind.Info,
            showOverExternal: true);
        return true;
    }

    /// <summary>Заполняет свойства «Обозначение» и «Наименование» моделей SolidWorks из имени файла для выделенных строк.</summary>
    public async Task ExecuteApplyFileNameAsPropertiesAsync()
    {
        if (IsBusy) return;
        var fnTitle = Loc.GetString("Dialogs.FileNamePropsTitle", Loc.IsRussian ? "Свойства из имени файла" : "Properties from File Name");
        if (_cadBridge == null)
        {
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.CadServiceMissing", Loc.IsRussian ? "Сервис интеграции SolidWorks не подключён." : "SolidWorks integration service is not connected."),
                fnTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        var rawSelected = TableEditor.SelectedRows.Count > 0
            ? TableEditor.SelectedRows
            : (TableEditor.SelectedRow != null ? new[] { TableEditor.SelectedRow } : Array.Empty<SpecificationRowViewModel>());

        var targetRows = rawSelected
            .Where(r => r.Kind == RowKind.Component && !string.IsNullOrWhiteSpace(r.CadFilePath))
            .ToList();

        if (targetRows.Count == 0)
        {
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.FileNamePropsSelectHint", Loc.IsRussian ? "Выделите в таблице хотя бы одну строку детали или сборки, связанную с файлом SolidWorks." : "Select at least one part or assembly row in the table linked to a SolidWorks file."),
                fnTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Info);
            return;
        }

        if (targetRows.Any(r => r.IsRowLocked))
        {
            var answer = ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.LockedRowsConfirm", Loc.IsRussian ? "Среди выделенных строк есть заблокированные (под замком).\nОбновить их свойства в SolidWorks и значения в таблице?" : "Some selected rows are locked.\nUpdate their SolidWorks properties and table values anyway?"),
                Loc.GetString("Dialogs.LockedRowsTitle", Loc.IsRussian ? "Заблокированные строки" : "Locked Rows"),
                ThemedMessageButtons.YesNoCancel,
                ThemedMessageKind.Question);

            if (answer == MessageBoxResult.Cancel || answer == MessageBoxResult.None)
            {
                return;
            }

            if (answer == MessageBoxResult.No)
            {
                targetRows = targetRows.Where(r => !r.IsRowLocked).ToList();
                if (targetRows.Count == 0)
                {
                    StatusMessage = Loc.GetString("Status.FileNamePropsCancelledLocked", Loc.IsRussian ? "Обработка отменена: все выделенные строки под замком." : "Cancelled: all selected rows are locked.");
                    return;
                }
            }
        }

        var uniquePaths = targetRows
            .Select(r => r.CadFilePath.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        StatusMessage = Loc.Format(
            "Status.FileNamePropsBusyFmt",
            Loc.IsRussian ? "Запись свойств из имён файлов ({0})..." : "Writing properties from file names ({0})...",
            uniquePaths.Count);
        CadFileNameAsPropResponse res;
        IsBusy = true;
        try
        {
            res = await _cadBridge.ApplyFileNameAsPropertiesAsync(uniquePaths).ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
        }

        if (!res.Success && !string.IsNullOrWhiteSpace(res.ErrorMessage))
        {
            StatusMessage = res.ErrorMessage;
            ThemedMessageDialog.Show(
                res.ErrorMessage,
                fnTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        var updatedSet = new HashSet<string>(res.UpdatedFiles, StringComparer.OrdinalIgnoreCase);
        var tableUpdates = new List<(SpecificationRowViewModel Row, string Designation, string Name)>();
        foreach (var row in targetRows)
        {
            if (!updatedSet.Contains(row.CadFilePath.Trim())) continue;
            var parsed = FileNamePropertyParser.Parse(row.CadFilePath);
            if (parsed == null) continue;

            var fullDes = FileNamePropertyParser.FormatDesignationForConfiguration(parsed.BaseDesignation, row.CadConfiguration);
            tableUpdates.Add((row, fullDes, parsed.BaseName));
        }

        if (tableUpdates.Count > 0)
        {
            TableEditor.ApplyFileNamePropertiesToRows(tableUpdates);
        }

        StatusMessage = Loc.Format(
            "Status.FileNamePropsDoneFmt",
            Loc.IsRussian
                ? "Свойства из имени файла: обновлено файлов {0}, пропущено {1}, ошибок {2}"
                : "Properties from file name: updated {0} file(s), skipped {1}, failed {2}",
            res.UpdatedFiles.Count,
            res.SkippedNoUnderscore.Count,
            res.FailedFiles.Count);

        var summaryLines = new List<string>
        {
            Loc.Format("Dialogs.FileNamePropsUpdatedFilesFmt", Loc.IsRussian ? "Обновлено файлов SolidWorks: {0}" : "SolidWorks files updated: {0}", res.UpdatedFiles.Count),
            Loc.Format("Dialogs.FileNamePropsUpdatedRowsFmt", Loc.IsRussian ? "Обновлено строк в таблице: {0}" : "Table rows updated: {0}", tableUpdates.Count)
        };

        if (res.SkippedNoUnderscore.Count > 0)
        {
            var skippedNames = string.Join(", ", res.SkippedNoUnderscore.Take(5).Select(Path.GetFileName));
            var more = res.SkippedNoUnderscore.Count > 5
                ? Loc.Format("Dialogs.FileNamePropsMoreFmt", Loc.IsRussian ? " и ещё {0}" : " and {0} more", res.SkippedNoUnderscore.Count - 5)
                : string.Empty;
            summaryLines.Add(Loc.Format(
                "Dialogs.FileNamePropsSkippedFmt",
                Loc.IsRussian ? "\nПропущено (нет «_» в имени файла): {0}\n{1}{2}" : "\nSkipped (no '_' in file name): {0}\n{1}{2}",
                res.SkippedNoUnderscore.Count,
                skippedNames,
                more));
        }

        if (res.FailedFiles.Count > 0)
        {
            var errDetails = string.Join("\n", res.FailedFiles.Take(5).Select(f => $"• {Path.GetFileName(f.FilePath)}: {f.Error}"));
            summaryLines.Add(Loc.Format(
                "Dialogs.FileNamePropsErrorsFmt",
                Loc.IsRussian ? "\nОшибки ({0}):\n{1}" : "\nErrors ({0}):\n{1}",
                res.FailedFiles.Count,
                errDetails));
        }

        ThemedMessageDialog.Show(
            string.Join("\n", summaryLines),
            fnTitle,
            ThemedMessageButtons.Ok,
            res.FailedFiles.Count > 0 ? ThemedMessageKind.Warning : ThemedMessageKind.Info);
    }

    /// <summary>Формирует ведомость покупных изделий (Excel) по активной сборке SolidWorks.</summary>
    public Task ExecuteGenerateBuyTableAsync() => ExecuteGenerateExcelReportAsync(productionOnly: false);

    /// <summary>Формирует ведомость заказных изделий (Excel) по активной сборке SolidWorks.</summary>
    public Task ExecuteGenerateProductionTableAsync() => ExecuteGenerateExcelReportAsync(productionOnly: true);

    private async Task ExecuteGenerateExcelReportAsync(bool productionOnly)
    {
        if (IsBusy) return;
        var reportTitle = productionOnly
            ? Loc.GetString("Dialogs.ProductionTableTitle", Loc.IsRussian ? "Ведомость заказных изделий" : "Manufactured Items Bill")
            : Loc.GetString("Dialogs.BuyTableTitle", Loc.IsRussian ? "Ведомость покупных изделий" : "Purchased Items Bill");

        if (_cadBridge == null)
        {
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.CadServiceMissing", Loc.IsRussian ? "Сервис интеграции SolidWorks не подключён." : "SolidWorks integration service is not connected."),
                reportTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        var stamp = SheetPreview.ExportToStamp();
        var defaultProjectName = !string.IsNullOrWhiteSpace(stamp.Designation)
            ? $"{stamp.Designation} {stamp.Name}".Trim()
            : stamp.Name;

        var initialMeta = new BuyTableMetadata(
            ProjectName: defaultProjectName,
            Note: Loc.GetString("BuyTable.NoteDefault", Loc.IsRussian ? "Заявка №" : "Req. No."),
            DateText: DateTime.Today.ToString("dd.MM.yyyy"),
            DevelopedBy: stamp.DevelopedBy,
            CheckedBy: stamp.CheckedBy,
            ProjectManager: string.Empty,
            Manager: stamp.ApprovedBy);

        var dialog = new Views.BuyTableDialog(initialMeta, reportTitle)
        {
            Owner = Application.Current?.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        if (dialog.ShowDialog() != true || dialog.ResultMetadata == null)
        {
            return;
        }

        var busyStatus = productionOnly
            ? Loc.GetString("Dialogs.ProductionTableBusy", Loc.IsRussian ? "Сбор заказных изделий из активной сборки SolidWorks..." : "Collecting manufactured items from active SolidWorks assembly...")
            : Loc.GetString("Dialogs.BuyTableBusy", Loc.IsRussian ? "Сбор покупных изделий из активной сборки SolidWorks..." : "Collecting purchased items from active SolidWorks assembly...");

        await RunCadReportOperationAsync(
            reportTitle,
            busyStatus,
            Loc.GetString("Dialogs.PositionsCountLabel", Loc.IsRussian ? "Позиций" : "Items"),
            bridge => productionOnly
                ? bridge.GenerateProductionTableAsync(dialog.ResultMetadata)
                : bridge.GenerateBuyTableAsync(dialog.ResultMetadata)).ConfigureAwait(true);
    }

    /// <summary>Формирует производственную таблицу («Шахматка») по активной сборке SolidWorks в Excel.</summary>
    public Task ExecuteGenerateRoutingMatrixAsync() =>
        RunCadReportOperationAsync(
            Loc.GetString("Dialogs.RoutingMatrixTitle", Loc.IsRussian ? "Производственная таблица" : "Production Routing Table"),
            Loc.GetString("Dialogs.RoutingMatrixBusy", Loc.IsRussian ? "Формирование производственной таблицы из SolidWorks..." : "Generating production routing table from SolidWorks..."),
            Loc.GetString("Dialogs.RowsCountLabel", Loc.IsRussian ? "Строк" : "Rows"),
            bridge => bridge.GenerateRoutingMatrixAsync());

    private async Task RunCadReportOperationAsync(
        string reportTitle,
        string busyStatus,
        string countLabel,
        Func<ICadBridgeService, Task<CadBuyTableResponse>> operation)
    {
        if (IsBusy) return;

        if (_cadBridge == null)
        {
            ThemedMessageDialog.Show(
                Loc.GetString("Dialogs.CadServiceMissing", Loc.IsRussian ? "Сервис интеграции SolidWorks не подключён." : "SolidWorks integration service is not connected."),
                reportTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        StatusMessage = busyStatus;
        CadBuyTableResponse res;
        IsBusy = true;
        try
        {
            res = await operation(_cadBridge).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("MainViewModel", $"Ошибка выполнения Excel-отчёта «{reportTitle}».", ex);
            res = new CadBuyTableResponse(
                false,
                Loc.Format("Dialogs.ExcelReportErrorFmt", Loc.IsRussian ? "Ошибка формирования отчёта: {0}" : "Report generation error: {0}", ex.Message),
                string.Empty,
                0);
        }
        finally
        {
            IsBusy = false;
        }

        HandleExcelReportResult(res, reportTitle, countLabel);
    }

    private void HandleExcelReportResult(CadBuyTableResponse res, string reportTitle, string countLabel)
    {
        if (!res.Success)
        {
            StatusMessage = res.ErrorMessage;
            ThemedMessageDialog.Show(
                res.ErrorMessage,
                reportTitle,
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Warning);
            return;
        }

        StatusMessage = Loc.Format("Status.ExcelReportReadyFmt", "{0}: {1} ({2})", reportTitle, Path.GetFileName(res.OutputFilePath), res.ItemCount);
        var openChoice = ThemedMessageDialog.Show(
            Loc.Format(
                "Dialogs.ExcelCreatedPromptFmt",
                Loc.IsRussian ? "Файл сформирован:\n{0}\n\n{1}: {2}\n\nОткрыть файл в Excel?" : "File created:\n{0}\n\n{1}: {2}\n\nOpen file in Excel?",
                res.OutputFilePath,
                countLabel,
                res.ItemCount),
            reportTitle,
            ThemedMessageButtons.YesNo,
            ThemedMessageKind.Info);

        if (openChoice == MessageBoxResult.Yes)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(res.OutputFilePath)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("MainViewModel", $"Не удалось открыть Excel-файл '{res.OutputFilePath}'.", ex);
                ThemedMessageDialog.Show(
                    Loc.Format("Dialogs.OpenFileErrorFmt", Loc.IsRussian ? "Не удалось открыть файл: {0}" : "Failed to open file: {0}", ex.Message),
                    reportTitle,
                    ThemedMessageButtons.Ok,
                    ThemedMessageKind.Warning);
            }
        }
    }

    /// <summary>Опрашивает состояние SolidWorks и активного COM Add-In для индикаторов в строке состояния.</summary>
    public void RefreshCadStatus()
    {
        if (_cadBridge == null) return;
        var status = _cadBridge.CheckStatus();
        _solidWorksVersion = status.SolidWorksVersion;
        IsSolidWorksConnected = status.IsSolidWorksOpen;
        IsAddInActive = status.IsAddInActive;
        OnPropertyChanged(nameof(SolidWorksStatusText));
        OnPropertyChanged(nameof(AddInStatusText));
    }

    private IReadOnlyList<string>? PromptConfigurationsSelection(IReadOnlyList<string> configs, string activeConfig)
    {
        if (configs == null || configs.Count == 0) return Array.Empty<string>();
        var vm = new ConfigurationSelectorViewModel(configs, activeConfig);
        var dlg = new ConfigurationSelectorWindow(vm);
        var mainWin = Application.Current?.MainWindow;
        if (mainWin != null && mainWin.IsLoaded && mainWin.IsVisible)
        {
            dlg.Owner = mainWin;
        }

        return dlg.ShowDialog() == true ? vm.GetSelectedConfigurationNames() : null;
    }

    private void ApplyCadSnapshotResult(CadReadAssemblyResponse readRes, IReadOnlyList<string>? chosenConfigs)
    {
        if (readRes.PrimarySnapshot == null) return;

        var primary = readRes.PrimarySnapshot;
        var cfgsToUse = (chosenConfigs != null && chosenConfigs.Count > 0)
            ? chosenConfigs
            : readRes.SelectedConfigurations;

        var selectedSnap = primary;
        if (cfgsToUse != null && cfgsToUse.Count == 1 &&
            readRes.SnapshotsByConfig.TryGetValue(cfgsToUse[0], out var singleSnap))
        {
            selectedSnap = singleSnap;
        }

        ApplyAssemblySnapshot(selectedSnap);
        TableEditor.FormatSpecification();

        if (cfgsToUse != null && cfgsToUse.Count > 0)
        {
            ApplySelectedConfigurations(cfgsToUse);
            DocumentTree.SetConfigurations(
                primary.Configurations.Count > 0 ? primary.Configurations : cfgsToUse,
                cfgsToUse[0]);
        }

        DocumentTree.UpdateFromRows(TableEditor.Rows);
        SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        IsDirty = true;
        UpdateWindowTitle();
    }

    private void ApplySavedSettings()
    {
        if (ConfigManager == null) return;
        try
        {
            var settings = ConfigManager.LoadSettings();
            if (!string.IsNullOrWhiteSpace(settings.General.Theme))
            {
                ThemeManager.Instance.SetThemeByName(settings.General.Theme);
            }
            if (!string.IsNullOrWhiteSpace(settings.General.Language))
            {
                LocalizationManager.Instance.SetLanguage(settings.General.Language);
            }

            DocumentTree.RefreshLanguage();
            TableEditor.RefreshLanguage();
            SheetPreview.RefreshLanguage();
            IsSplitViewEnabled = settings.General.SplitViewTableAndPreview;
            ApplyRuntimeConfigs(settings);

            _userSettings = ConfigManager.LoadUserSettings();
            RefreshRecentFilesCollection();
            if (_userSettings.PreviewZoomPercent >= 25.0 && _userSettings.PreviewZoomPercent <= 400.0)
            {
                SheetPreview.ZoomLevel = _userSettings.PreviewZoomPercent / 100.0;
            }
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("MainViewModel", "Не удалось применить сохранённые настройки при старте.", ex);
        }
    }

    /// <summary>
    /// Перезагружает настройки <c>settings.json</c>, правила <c>groups.json</c>, <c>property_mappings.json</c>,
    /// <c>materials.json</c> и параметры бланка <c>blank_dimensions.json</c> после изменения настроек.
    /// </summary>
    public void ReloadRuntimeSettings()
    {
        if (ConfigManager == null) return;
        try
        {
            var settings = ConfigManager.LoadSettings();
            IsSplitViewEnabled = settings.General.SplitViewTableAndPreview;
            ApplyRuntimeConfigs(settings);
            SheetPreview.UpdateFromSpecification(TableEditor.Rows);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("MainViewModel", "Не удалось перезагрузить runtime-конфигурацию.", ex);
        }
    }

    /// <summary>
    /// Сохраняет пользовательское состояние рабочей сессии (<c>user_settings.json</c>): масштаб превью, папки и недавние файлы.
    /// </summary>
    public void SaveUserWorkspaceState()
    {
        if (ConfigManager == null) return;
        try
        {
            _userSettings.SelectedProfile = SelectedStampProfileName;
            _userSettings.PreviewZoomPercent = Math.Round(SheetPreview.ZoomLevel * 100.0, 1);
            ConfigManager.SaveUserSettings(_userSettings);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("MainViewModel", "Не удалось сохранить user_settings.json.", ex);
        }
    }

    private void ApplyRuntimeConfigs(AppSettings settings)
    {
        if (ConfigManager == null) return;
        var groups = ConfigManager.LoadGroups();
        var mappings = ConfigManager.LoadPropertyMappings();
        var materials = ConfigManager.LoadMaterials();
        var blankDims = ConfigManager.LoadBlankDimensions();

        _mergeService.Configure(groups, mappings, materials);
        TableEditor.ConfigureRuntimeConfigs(settings, groups, materials, blankDims);
    }

    private void RecordRecentFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        var full = Path.GetFullPath(filePath);
        _userSettings.RecentFiles.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        _userSettings.RecentFiles.Insert(0, full);
        if (_userSettings.RecentFiles.Count > 10)
        {
            _userSettings.RecentFiles.RemoveRange(10, _userSettings.RecentFiles.Count - 10);
        }
        RefreshRecentFilesCollection();
    }

    private void RefreshRecentFilesCollection()
    {
        RecentFiles.Clear();
        foreach (var path in _userSettings.RecentFiles)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            RecentFiles.Add(new RecentFileItem(path, Path.GetFileName(path)));
        }
        OnPropertyChanged(nameof(HasRecentFiles));
        (ClearRecentFilesCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Переносит нераспределённый компонент из узла «Не распределено» в выбранный раздел ЕСКД
    /// и запоминает привязку пути к файлу в документе без записи в файлы SolidWorks.
    /// </summary>
    public void AssignUnclassifiedNodeToSection(DocumentSectionNode? node, SectionType targetSection)
    {
        if (node == null || !node.IsUnclassifiedComponentNode)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(node.CadFilePath))
        {
            var normalized = node.CadFilePath.Trim().Replace('/', '\\').TrimEnd('\\');
            try
            {
                if (Path.IsPathRooted(normalized))
                {
                    normalized = Path.GetFullPath(normalized).TrimEnd('\\');
                }
            }
            catch
            {
                // Используем исходную нормализацию при нестандартном пути.
            }

            _document.ManualSectionOverrides[normalized] = targetSection;
        }

        DocumentTree.RemoveUnclassifiedComponent(node);

        var name = !string.IsNullOrWhiteSpace(node.ComponentName)
            ? node.ComponentName.Trim()
            : (!string.IsNullOrWhiteSpace(node.CadFilePath) ? Path.GetFileNameWithoutExtension(node.CadFilePath) : node.Name);
        var qtyStr = targetSection == SectionType.Documentation
            ? string.Empty
            : Math.Max(1, node.Quantity).ToString(System.Globalization.CultureInfo.InvariantCulture);

        var coreRow = SpecificationRow.CreateComponent(
            section: targetSection,
            format: node.Format ?? string.Empty,
            designation: node.Designation ?? string.Empty,
            name: name,
            quantity: qtyStr,
            note: node.Note ?? string.Empty);
        coreRow.CadFilePath        = node.CadFilePath;
        coreRow.CadConfiguration   = node.CadConfiguration;
        coreRow.IsSolidWorksLinked = true;

        var inserted = TableEditor.InsertComponentIntoSection(coreRow);
        ScrollToRowRequested?.Invoke(this, inserted);

        StatusMessage = Loc.Format(
            "Status.AssignedSectionFmt",
            Loc.IsRussian ? "Компонент «{0}» добавлен в раздел «{1}»" : "Component \"{0}\" added to \"{1}\"",
            name,
            targetSection.GetTitle(Loc.CurrentLanguage));
    }

    private void ExecuteAssignUnclassifiedToSection(object? parameter)
    {
        SectionType targetSection;
        DocumentSectionNode? node = DocumentTree.SelectedSection;

        if (parameter is SectionType sec)
        {
            targetSection = sec;
        }
        else if (parameter is string str && SectionTypeExtensions.TryParseSection(str, out var parsed))
        {
            targetSection = parsed;
        }
        else
        {
            return;
        }

        AssignUnclassifiedNodeToSection(node, targetSection);
    }

    private void OpenCadNodeModel(DocumentSectionNode? node)
    {
        if (node == null) return;
        if (!CadFileLauncher.TryOpenModel(node.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            ThemedMessageDialog.Show(err, "SW-Specification", ThemedMessageButtons.Ok, ThemedMessageKind.Warning);
        }
    }

    private void OpenCadNodeDrawing(DocumentSectionNode? node)
    {
        if (node == null) return;
        if (!CadFileLauncher.TryOpenDrawing(node.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            ThemedMessageDialog.Show(err, "SW-Specification", ThemedMessageButtons.Ok, ThemedMessageKind.Warning);
        }
    }

    private void RevealCadNodeFile(DocumentSectionNode? node)
    {
        if (node == null) return;
        if (!CadFileLauncher.TryRevealInExplorer(node.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            ThemedMessageDialog.Show(err, "SW-Specification", ThemedMessageButtons.Ok, ThemedMessageKind.Warning);
        }
    }

    private bool ConfirmPreExportValidation(string dialogTitle)
    {
        _document.Stamp = SheetPreview.ExportToStamp();
        TableEditor.ExportToDocument(_document);

        var blankDims = ConfigManager?.LoadBlankDimensions();
        var validation = _preExportValidation.Validate(_document, blankDims);
        if (!validation.HasWarningsOrErrors)
        {
            return true;
        }

        var prompt = Loc.Format(
            "Dialogs.PreExportValidationFmt",
            Loc.IsRussian
                ? "Перед экспортом обнаружены замечания:\n\n{0}\n\nВсё равно продолжить?"
                : "Pre-export validation found warnings:\n\n{0}\n\nContinue anyway?",
            validation.FormatSummary());

        return ThemedMessageDialog.Show(
            prompt,
            dialogTitle,
            ThemedMessageButtons.YesNo,
            ThemedMessageKind.Warning) == MessageBoxResult.Yes;
    }

    private static string? ResolveExistingDirectory(params string?[] candidates)
    {
        foreach (var dir in candidates)
        {
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                return dir;
            }
        }
        return null;
    }

    private void UpdateWindowTitle()
    {
        var newDocLabel = Loc.GetString("Main.NewDocumentTitle", Loc.IsRussian ? "Новый документ" : "New document");
        var fileLabel = string.IsNullOrWhiteSpace(CurrentFilePath)
            ? (string.IsNullOrWhiteSpace(SheetPreview?.DocumentDesignation) ? newDocLabel : SheetPreview.DocumentDesignation)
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
            _document.FormType = SpecificationFormType.GroupVariantA;
            _document.Configurations.Clear();
            foreach (var cfg in selectedConfigs)
            {
                _document.Configurations.Add(new ConfigurationData
                {
                    Name = cfg,
                    Suffix = cfg,
                    IsBase = string.Equals(cfg, _document.ActiveConfiguration, StringComparison.OrdinalIgnoreCase),
                    IncludeInSpecification = true
                });
            }
            StatusMessage = Loc.Format(
                "Status.GroupModeActiveFmt",
                Loc.IsRussian ? "Включен режим групповой спецификации ({0} исполнений)" : "Group specification enabled ({0} executions)",
                selectedConfigs.Count);
        }
        else
        {
            _document.FormType = SpecificationFormType.Single;
            _document.ActiveConfiguration = selectedConfigs[0];
            StatusMessage = Loc.Format(
                "Status.ActiveConfigSetFmt",
                Loc.IsRussian ? "Активная конфигурация: {0}" : "Active configuration: {0}",
                selectedConfigs[0]);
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
                return new ConfigManager(
                    cfg,
                    Path.Combine(dir.FullName, "templates"),
                    ConfigManager.GetDefaultUserConfigDirectory());
            }

            dir = dir.Parent;
        }

        return null;
    }

    #region Подсистема обновлений

    /// <summary>
    /// Возвращает текущую версию сборки приложения (SemVer).
    /// </summary>
    public static string GetCurrentAppVersion()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(MainViewModel).Assembly;
        var infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            var plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        var ver = assembly.GetName().Version;
        return ver != null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.0.0-alpha";
    }

    /// <summary>
    /// Выполняет асинхронную проверку обновлений через GitHub Releases API.
    /// При <paramref name="silent"/> = true (на старте) не выводит информационных модальных окон при отсутствии обновлений.
    /// </summary>
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = false)
    {
        var settings = ConfigManager?.LoadSettings() ?? new AppSettings();
        var updateSettings = settings.Updates;
        var curVersion = GetCurrentAppVersion();

        if (!silent)
        {
            StatusMessage = Loc.GetString("Update.Checking", Loc.IsRussian ? "Проверка обновлений..." : "Checking for updates...");
        }

        var checkTitle = Loc.GetString("Update.CheckTitle", Loc.IsRussian ? "Проверка обновлений" : "Check for Updates");
        try
        {
            var result = await _updateChecker.CheckForUpdatesAsync(curVersion, updateSettings).ConfigureAwait(true);

            if (result.IsSuccess)
            {
                updateSettings.LastCheckDate = DateTime.UtcNow;
                try
                {
                    ConfigManager?.SaveSettings(settings);
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Warn("Update", "Не удалось обновить дату последней проверки обновлений в settings.json.", ex);
                }

                if (result.IsUpdateAvailable)
                {
                    AvailableUpdateResult = result;
                    AvailableUpdateVersion = result.LatestVersion;
                    IsUpdateBannerVisible = true;
                    StatusMessage = Loc.Format("Settings.UpdateAvailableFmt", Loc.IsRussian ? "Доступна новая версия: v{0}" : "New version available: v{0}", result.LatestVersion);

                    if (!silent && ShowUpdateDialog(result) == true)
                    {
                        await ExecuteInstallUpdateAsync(parameter: true).ConfigureAwait(true);
                    }
                }
                else
                {
                    AvailableUpdateResult = result;
                    AvailableUpdateVersion = string.Empty;
                    IsUpdateBannerVisible = false;
                    StatusMessage = Loc.GetString("Update.UpToDate", Loc.IsRussian ? "У вас установлена последняя версия" : "You are on the latest version");

                    if (!silent)
                    {
                        ThemedMessageDialog.Show(
                            Loc.GetString("Update.UpToDateDialog", Loc.IsRussian ? "У вас установлена последняя версия SW-Specification." : "You are running the latest version of SW-Specification."),
                            checkTitle,
                            ThemedMessageButtons.Ok,
                            ThemedMessageKind.Info);
                    }
                }
            }
            else
            {
                StatusMessage = Loc.Format("Update.CheckErrorFmt", Loc.IsRussian ? "Ошибка проверки обновлений: {0}" : "Update check error: {0}", result.ErrorMessage);

                if (!silent)
                {
                    ThemedMessageDialog.Show(
                        Loc.Format("Update.CheckErrorDialogFmt", Loc.IsRussian ? "Не удалось проверить обновления:\n{0}" : "Failed to check for updates:\n{0}", result.ErrorMessage),
                        checkTitle,
                        ThemedMessageButtons.Ok,
                        ThemedMessageKind.Warning);
                }
            }

            return result;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("Update", "Исключение при проверке обновлений.", ex);
            StatusMessage = Loc.Format("Update.CheckErrorFmt", Loc.IsRussian ? "Ошибка проверки обновлений: {0}" : "Update check error: {0}", ex.Message);

            if (!silent)
            {
                ThemedMessageDialog.Show(
                    Loc.Format("Update.CheckErrorFmt", Loc.IsRussian ? "Ошибка проверки обновлений: {0}" : "Update check error: {0}", ex.Message),
                    checkTitle,
                    ThemedMessageButtons.Ok,
                    ThemedMessageKind.Error);
            }

            return UpdateCheckResult.Failed(curVersion, ex.Message);
        }
    }

    /// <summary>
    /// Отображает диалоговое окно со сведениями об обновлении и списком изменений.
    /// </summary>
    public bool? ShowUpdateDialog(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (ShowUpdateDialogRequested != null)
        {
            ShowUpdateDialogRequested.Invoke(this, result);
            return true;
        }

        var vm = new UpdateAvailableViewModel(result);
        var dialog = new Views.UpdateAvailableDialog(vm)
        {
            Owner = Application.Current?.MainWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        return dialog.ShowDialog();
    }

    /// <summary>
    /// Загружает релизный пакет .zip во временный каталог с отображением прогресса
    /// и запускает автономный установщик SWSpec.Updater.exe, после чего завершает приложение.
    /// </summary>
    public async Task ExecuteInstallUpdateAsync(object? parameter = null)
    {
        var skipDialog = parameter is bool b && b;

        if (AvailableUpdateResult == null || !AvailableUpdateResult.IsUpdateAvailable)
        {
            var checkResult = await CheckForUpdatesAsync(silent: false).ConfigureAwait(true);
            if (!checkResult.IsUpdateAvailable || AvailableUpdateResult == null)
            {
                return;
            }
        }

        if (!skipDialog)
        {
            var confirmed = ShowUpdateDialog(AvailableUpdateResult);
            if (confirmed != true)
            {
                return;
            }
        }

        var settings = ConfigManager?.LoadSettings() ?? new AppSettings();
        var token = UpdateCheckerService.ResolveGitHubToken(settings.Updates);
        var targetVersion = AvailableUpdateResult.LatestVersion;

        if (!TryResolveUpdateDownloadTarget(AvailableUpdateResult, token, out var downloadUrl, out var isInstallerExe))
        {
            ShowMissingUpdateAssetDialog(AvailableUpdateResult);
            return;
        }

        var tempPackagePath = Path.Combine(
            Path.GetTempPath(),
            isInstallerExe ? $"SWSpec_Setup_{targetVersion}.exe" : $"swspec_update_{targetVersion}.zip");

        using var downloadCts = new CancellationTokenSource();
        UpdateDownloadDialog? downloadDialog = null;

        try
        {
            StatusMessage = Loc.Format("Update.DownloadingStatusFmt", Loc.IsRussian ? "Загрузка обновления {0}..." : "Downloading update {0}...", targetVersion);

            if (Application.Current?.MainWindow != null)
            {
                downloadDialog = new UpdateDownloadDialog(targetVersion, downloadCts)
                {
                    Owner = Application.Current.MainWindow
                };
                downloadDialog.Show();
            }

            await DownloadUpdatePackageWithRetriesAsync(
                downloadUrl,
                tempPackagePath,
                token,
                targetVersion,
                downloadDialog,
                downloadCts).ConfigureAwait(true);

            downloadDialog?.CompleteAndClose();
            LaunchUpdatePackage(tempPackagePath, isInstallerExe, targetVersion);
        }
        catch (OperationCanceledException)
        {
            downloadDialog?.CompleteAndClose();
            try
            {
                if (File.Exists(tempPackagePath)) File.Delete(tempPackagePath);
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("Update", $"Не удалось удалить недокачанный пакет '{tempPackagePath}'.", ex);
            }
            StatusMessage = Loc.GetString("Update.CancelledStatus", Loc.IsRussian ? "Загрузка обновления отменена" : "Update download cancelled");
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("Update", $"Ошибка загрузки/запуска пакета обновления '{targetVersion}'.", ex);
            downloadDialog?.CompleteAndClose();
            StatusMessage = Loc.Format("Update.DownloadErrorStatusFmt", Loc.IsRussian ? "Ошибка загрузки обновления: {0}" : "Update download failed: {0}", ex.Message);
            var updateErrorTitle = Loc.GetString("Update.ErrorTitle", Loc.IsRussian ? "Ошибка обновления" : "Update Error");
            if (!string.IsNullOrWhiteSpace(AvailableUpdateResult?.ReleasePageUrl))
            {
                var openBrowser = ThemedMessageDialog.Show(
                    Loc.Format(
                        "Update.DownloadTimeoutPromptFmt",
                        Loc.IsRussian
                            ? "Не удалось загрузить обновление автоматически:\n{0}\n\nВозможна блокировка или таймаут сервера файлов GitHub. Открыть страницу релиза в браузере, чтобы скачать установщик вручную?"
                            : "Automatic update download failed:\n{0}\n\nGitHub release storage may be blocked or timed out. Open the release page in your browser to download the installer manually?",
                        ex.Message),
                    updateErrorTitle,
                    ThemedMessageButtons.YesNo,
                    ThemedMessageKind.Error);
                if (openBrowser == MessageBoxResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(AvailableUpdateResult.ReleasePageUrl) { UseShellExecute = true });
                }
            }
            else
            {
                ThemedMessageDialog.Show(
                    Loc.Format("Update.DownloadFatalFmt", Loc.IsRussian ? "Не удалось загрузить или запустить обновление:\n{0}" : "Failed to download or launch the update:\n{0}", ex.Message),
                    updateErrorTitle,
                    ThemedMessageButtons.Ok,
                    ThemedMessageKind.Error);
            }
        }
    }

    private static bool TryResolveUpdateDownloadTarget(
        UpdateCheckResult update,
        string? token,
        out string downloadUrl,
        out bool isInstallerExe)
    {
        if (!string.IsNullOrWhiteSpace(update.UpdatePackageUrl))
        {
            isInstallerExe = false;
            downloadUrl = !string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(update.UpdatePackageApiUrl)
                ? update.UpdatePackageApiUrl
                : update.UpdatePackageUrl;
            return true;
        }

        var cleanBest = update.DownloadUrl.Split('?', '#')[0];
        var effectiveUrl = !string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(update.DownloadApiUrl)
            ? update.DownloadApiUrl
            : update.DownloadUrl;

        if (cleanBest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            isInstallerExe = false;
            downloadUrl = effectiveUrl;
            return true;
        }

        if (cleanBest.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            isInstallerExe = true;
            downloadUrl = effectiveUrl;
            return true;
        }

        isInstallerExe = false;
        downloadUrl = string.Empty;
        return false;
    }

    private static void ShowMissingUpdateAssetDialog(UpdateCheckResult update)
    {
        var title = Loc.GetString("Update.UpdaterTitle", Loc.IsRussian ? "Обновление SW-Specification" : "SW-Specification Update");
        if (!string.IsNullOrWhiteSpace(update.ReleasePageUrl))
        {
            var openPage = ThemedMessageDialog.Show(
                Loc.GetString(
                    "Update.NoAssetPrompt",
                    Loc.IsRussian
                        ? "В релизе не найден архив обновления (.zip) или установщик (.exe).\nОткрыть страницу релиза на GitHub в браузере?"
                        : "No update archive (.zip) or installer (.exe) was found in the release.\nOpen the GitHub release page in your browser?"),
                title,
                ThemedMessageButtons.YesNo,
                ThemedMessageKind.Warning);
            if (openPage == MessageBoxResult.Yes)
            {
                Process.Start(new ProcessStartInfo(update.ReleasePageUrl) { UseShellExecute = true });
            }
            return;
        }

        ThemedMessageDialog.Show(
            Loc.GetString("Update.NoDirectUrl", Loc.IsRussian ? "Не удалось определить прямую ссылку для загрузки пакета обновления." : "Could not determine a direct download URL for the update package."),
            title,
            ThemedMessageButtons.Ok,
            ThemedMessageKind.Warning);
    }

    private async Task DownloadUpdatePackageWithRetriesAsync(
        string downloadUrl,
        string tempPackagePath,
        string? token,
        string targetVersion,
        UpdateDownloadDialog? downloadDialog,
        CancellationTokenSource downloadCts)
    {
        const int maxAttempts = 3;
        Exception? lastDownloadEx = null;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            downloadCts.Token.ThrowIfCancellationRequested();
            downloadDialog?.UpdateProgress(0, null, 0, attempt);

            try
            {
                using var handler = new SocketsHttpHandler
                {
                    ConnectTimeout = TimeSpan.FromSeconds(20),
                    AllowAutoRedirect = true
                };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
                using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
                request.Headers.UserAgent.ParseAdd("SW-Specification-Updater/1.0");
                if (!string.IsNullOrWhiteSpace(token))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
                }

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, downloadCts.Token).ConfigureAwait(true);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength;
                await using var contentStream = await response.Content.ReadAsStreamAsync(downloadCts.Token).ConfigureAwait(true);
                await using var fileStream = new FileStream(tempPackagePath, FileMode.Create, FileAccess.Write, FileShare.None, 32768, true);

                var buffer = new byte[32768];
                long totalRead = 0;
                long lastUiBytes = 0;
                var sw = Stopwatch.StartNew();
                var lastUiMs = 0L;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, downloadCts.Token).ConfigureAwait(true)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), downloadCts.Token).ConfigureAwait(true);
                    totalRead += bytesRead;

                    var elapsedMs = sw.ElapsedMilliseconds;
                    if (elapsedMs - lastUiMs >= 100 || (totalBytes.HasValue && totalRead >= totalBytes.Value))
                    {
                        var deltaSec = Math.Max(0.05, (elapsedMs - lastUiMs) / 1000.0);
                        var speed = (totalRead - lastUiBytes) / deltaSec;
                        lastUiBytes = totalRead;
                        lastUiMs = elapsedMs;

                        downloadDialog?.UpdateProgress(totalRead, totalBytes, speed, attempt);

                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            var progress = (int)((totalRead * 100) / totalBytes.Value);
                            StatusMessage = Loc.Format("Update.DownloadingPctFmt", Loc.IsRussian ? "Загрузка обновления {0}: {1}%" : "Downloading update {0}: {1}%", targetVersion, progress);
                        }
                    }
                }

                return;
            }
            catch (OperationCanceledException) when (downloadCts.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                lastDownloadEx = ex;
                await Task.Delay(1200, downloadCts.Token).ConfigureAwait(true);
            }
        }

        if (lastDownloadEx != null)
        {
            throw lastDownloadEx;
        }
    }

    private void LaunchUpdatePackage(string tempPackagePath, bool isInstallerExe, string targetVersion)
    {
        var appDir = AppContext.BaseDirectory.TrimEnd('\\', '/');

        if (isInstallerExe)
        {
            StatusMessage = Loc.GetString("Update.LaunchingInstaller", Loc.IsRussian ? "Загружен установщик обновления. Запуск..." : "Update installer downloaded. Launching...");
            Process.Start(new ProcessStartInfo
            {
                FileName = tempPackagePath,
                Arguments = $"/dir=\"{appDir}\"",
                UseShellExecute = true
            });
            Application.Current?.Shutdown();
            return;
        }

        StatusMessage = Loc.GetString("Update.LaunchingUpdater", Loc.IsRussian ? "Пакет обновления загружен. Запуск программы обновления..." : "Update package downloaded. Launching updater...");

        var curVer = GetCurrentAppVersion();
        var updaterExe = FindUpdaterExecutable();

        if (!File.Exists(updaterExe))
        {
            ThemedMessageDialog.Show(
                Loc.Format(
                    "Update.UpdaterMissingFmt",
                    Loc.IsRussian
                        ? "Пакет обновления успешно загружен:\n{0}\n\nПрограмма установки SWSpec.Updater.exe не найдена по пути:\n{1}\n\nВы можете обновить приложение вручную, распаковав архив в каталог программы."
                        : "Update package downloaded successfully:\n{0}\n\nUpdater executable SWSpec.Updater.exe was not found at:\n{1}\n\nYou can update the application manually by extracting the archive into the application folder.",
                    tempPackagePath,
                    updaterExe),
                Loc.GetString("Update.UpdaterTitle", Loc.IsRussian ? "Обновление SW-Specification" : "SW-Specification Update"),
                ThemedMessageButtons.Ok,
                ThemedMessageKind.Info);
            return;
        }

        // Копируем updater в temp перед запуском, чтобы он мог безопасно перезаписать файлы в рабочем каталоге приложения.
        var stagedUpdaterExe = StageUpdaterToTemp(updaterExe);
        var psi = new ProcessStartInfo
        {
            FileName = stagedUpdaterExe,
            Arguments = $"--target-dir \"{appDir}\" --package \"{tempPackagePath}\" --current-version \"{curVer}\" --new-version \"{targetVersion}\" --auto-restart",
            UseShellExecute = true
        };
        if (!CanWriteToDirectory(appDir))
        {
            psi.Verb = "runas";
        }

        Process.Start(psi);
        Application.Current?.Shutdown();
    }

    private void StartBackgroundUpdateCheck()
    {
        var settings = ConfigManager?.LoadSettings() ?? new AppSettings();
        if (!UpdateCheckerService.ShouldAutoCheckNow(settings.Updates, DateTime.UtcNow))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(2000).ConfigureAwait(false);

            try
            {
                var curVersion = GetCurrentAppVersion();
                var result = await _updateChecker.CheckForUpdatesAsync(curVersion, settings.Updates).ConfigureAwait(false);

                if (result.IsSuccess && result.IsUpdateAvailable)
                {
                    Application.Current?.Dispatcher?.Invoke(() =>
                    {
                        AvailableUpdateResult = result;
                        AvailableUpdateVersion = result.LatestVersion;
                        IsUpdateBannerVisible = true;
                    });
                }
            }
            catch (Exception ex)
            {
                // Фоновая проверка не должна генерировать необработанных исключений
                DiagnosticLog.Warn("Update", "Ошибка фоновой проверки обновлений при запуске.", ex);
            }
        });
    }

    private static string FindUpdaterExecutable()
    {
        var baseDir = AppContext.BaseDirectory;
        var directPath = Path.Combine(baseDir, "SWSpec.Updater.exe");
        if (File.Exists(directPath))
        {
            return directPath;
        }

        var candidateDirs = new[]
        {
            Path.Combine(baseDir, "..", "SWSpec.Updater", "bin", "Debug", "net11.0-windows", "SWSpec.Updater.exe"),
            Path.Combine(baseDir, "..", "SWSpec.Updater", "bin", "Release", "net11.0-windows", "SWSpec.Updater.exe"),
            Path.Combine(baseDir, "..", "..", "..", "..", "src", "SWSpec.Updater", "bin", "Debug", "net11.0-windows", "SWSpec.Updater.exe"),
            Path.Combine(baseDir, "..", "..", "..", "..", "src", "SWSpec.Updater", "bin", "Release", "net11.0-windows", "SWSpec.Updater.exe")
        };

        foreach (var dir in candidateDirs)
        {
            var full = Path.GetFullPath(dir);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return directPath;
    }

    private static string StageUpdaterToTemp(string updaterExePath)
    {
        try
        {
            var sourceDir = Path.GetDirectoryName(updaterExePath);
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
            {
                return updaterExePath;
            }

            var tempDir = Path.Combine(Path.GetTempPath(), $"swspec_updater_run_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            string[] filesToCopy =
            {
                "SWSpec.Updater.exe",
                "SWSpec.Updater.dll",
                "SWSpec.Updater.deps.json",
                "SWSpec.Updater.runtimeconfig.json",
                "SWSpec.Core.dll",
                "SWSpec.UI.dll"
            };

            foreach (var fileName in filesToCopy)
            {
                var src = Path.Combine(sourceDir, fileName);
                if (File.Exists(src))
                {
                    File.Copy(src, Path.Combine(tempDir, fileName), overwrite: true);
                }
            }

            var stagedExe = Path.Combine(tempDir, "SWSpec.Updater.exe");
            return File.Exists(stagedExe) ? stagedExe : updaterExePath;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("Update", $"Не удалось скопировать SWSpec.Updater.exe во временную папку ({updaterExePath}).", ex);
            return updaterExePath;
        }
    }

    private static bool CanWriteToDirectory(string directoryPath)
    {
        try
        {
            var probePath = Path.Combine(directoryPath, $".swspec_write_probe_{Guid.NewGuid():N}");
            using (File.Create(probePath, 1, FileOptions.DeleteOnClose))
            {
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    #endregion
}

/// <summary>
/// Элемент списка недавно открытых спецификаций (<c>.swspec</c>).
/// </summary>
public sealed record RecentFileItem(string FilePath, string FileName);
