using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// ViewModel отдельной строки таблицы спецификации по ГОСТ 2.106 с прямой связью с моделью ядра <see cref="SpecificationRow"/>.
/// </summary>
public class SpecificationRowViewModel : ViewModelBase
{
    private string _id = Guid.NewGuid().ToString("N");
    private RowKind _kind = RowKind.Component;
    private SectionType _sectionType = SectionType.Parts;
    private string _format = string.Empty;
    private string _zone = string.Empty;
    private string _position = string.Empty;
    private string _positionDirective = string.Empty;
    private bool _isPositionLocked;
    private bool _isRowLocked;
    private bool _isManualWrap;
    private bool _pageBreakBefore;
    private string _designation = string.Empty;
    private string _name = string.Empty;
    private string _quantity = string.Empty;
    private string _unit = string.Empty;
    private string _note = string.Empty;
    private string _section = "Детали";
    private string _cadFilePath = string.Empty;
    private string _cadConfiguration = string.Empty;
    private string _wrapBreaksRaw = string.Empty;
    private string _groupKey = string.Empty;
    private string? _executionSuffix;
    private Dictionary<string, string> _configurationQuantities = new(StringComparer.OrdinalIgnoreCase);
    private bool _isModified;
    private bool _isSelected;
    private bool _isSolidWorksLinked;
    private int _rowNumber;

    public event EventHandler? ContentEdited;

    public string Id { get => _id; set => SetField(ref _id, value); }
    public int RowNumber { get => _rowNumber; set => SetField(ref _rowNumber, value); }

    public RowKind Kind
    {
        get => _kind;
        set
        {
            if (SetField(ref _kind, value))
            {
                OnPropertyChanged(nameof(IsSectionHeader));
                OnPropertyChanged(nameof(IsBlankRow));
                OnPropertyChanged(nameof(IsReserveRow));
                OnPropertyChanged(nameof(IsContinuationRow));
            }
        }
    }

    public SectionType SectionType
    {
        get => _sectionType;
        set
        {
            if (SetField(ref _sectionType, value))
            {
                _section = value.GetRussianTitle();
                OnPropertyChanged(nameof(Section));
            }
        }
    }

    public string Format
    {
        get => _format;
        set => SetField(ref _format, value, OnCellMutated);
    }

    public string Zone
    {
        get => _zone;
        set => SetField(ref _zone, value, OnCellMutated);
    }

    public string Position
    {
        get => _position;
        set => SetField(ref _position, value, OnCellMutated);
    }

    public string PositionDirective
    {
        get => _positionDirective;
        set => SetField(ref _positionDirective, value, OnCellMutated);
    }

    public bool IsPositionLocked
    {
        get => _isPositionLocked;
        set => SetField(ref _isPositionLocked, value, OnCellMutated);
    }

    public bool IsRowLocked
    {
        get => _isRowLocked;
        set => SetField(ref _isRowLocked, value, OnCellMutated);
    }

    public bool IsManualWrap
    {
        get => _isManualWrap;
        set => SetField(ref _isManualWrap, value, OnCellMutated);
    }

    public bool PageBreakBefore
    {
        get => _pageBreakBefore;
        set => SetField(ref _pageBreakBefore, value, OnCellMutated);
    }

    public string Designation
    {
        get => _designation;
        set => SetField(ref _designation, value, OnCellMutated);
    }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value, OnCellMutated);
    }

    public string Quantity
    {
        get => _quantity;
        set => SetField(ref _quantity, value, OnCellMutated);
    }

    public string Unit
    {
        get => _unit;
        set => SetField(ref _unit, value, OnCellMutated);
    }

    public string Note
    {
        get => _note;
        set => SetField(ref _note, value, OnCellMutated);
    }

    public string Section
    {
        get => _section;
        set
        {
            if (SetField(ref _section, value))
            {
                if (SectionTypeExtensions.TryParseSection(value, out var parsed))
                {
                    _sectionType = parsed;
                    OnPropertyChanged(nameof(SectionType));
                }
            }
        }
    }

    public string CadFilePath { get => _cadFilePath; set => SetField(ref _cadFilePath, value); }
    public string CadConfiguration { get => _cadConfiguration; set => SetField(ref _cadConfiguration, value); }
    public string WrapBreaksRaw { get => _wrapBreaksRaw; set => SetField(ref _wrapBreaksRaw, value); }
    public string GroupKey { get => _groupKey; set => SetField(ref _groupKey, value); }
    public string? ExecutionSuffix { get => _executionSuffix; set => SetField(ref _executionSuffix, value); }

    /// <summary>Количества по колонкам исполнений для групповой спецификации (Вариант Б/Г).</summary>
    public Dictionary<string, string> ConfigurationQuantities => _configurationQuantities;

    /// <summary>Индексатор для двусторонней привязки динамических колонок исполнений в DataGrid (<c>[colHeader]</c>).</summary>
    public string this[string configKey]
    {
        get => !string.IsNullOrEmpty(configKey) && _configurationQuantities.TryGetValue(configKey, out var val)
            ? val
            : string.Empty;
        set
        {
            if (string.IsNullOrEmpty(configKey)) return;
            var normalized = value ?? string.Empty;
            if (_configurationQuantities.TryGetValue(configKey, out var existing) &&
                string.Equals(existing, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _configurationQuantities[configKey] = normalized;
            OnPropertyChanged("Item[]");
            OnCellMutated();
        }
    }

    public bool IsSectionHeader
    {
        get => Kind is RowKind.SectionHeader or RowKind.VariableDataHeader or RowKind.ConfigurationHeader;
        set => Kind = value ? RowKind.SectionHeader : RowKind.Component;
    }

    public bool IsBlankRow
    {
        get => Kind == RowKind.Blank;
        set => Kind = value ? RowKind.Blank : RowKind.Component;
    }

    public bool IsReserveRow => Kind == RowKind.Reserve;
    public bool IsContinuationRow => Kind == RowKind.WrappedContinuation;

    public bool IsModified { get => _isModified; set => SetField(ref _isModified, value); }
    public bool IsSelected { get => _isSelected; set => SetField(ref _isSelected, value); }
    public bool IsSolidWorksLinked { get => _isSolidWorksLinked; set => SetField(ref _isSolidWorksLinked, value); }

    private void OnCellMutated()
    {
        if (_kind is RowKind.Blank or RowKind.Reserve && HasAnyCellContent())
        {
            _kind = RowKind.Component;
            OnPropertyChanged(nameof(Kind));
            OnPropertyChanged(nameof(IsSectionHeader));
            OnPropertyChanged(nameof(IsBlankRow));
            OnPropertyChanged(nameof(IsReserveRow));
            OnPropertyChanged(nameof(IsContinuationRow));
        }

        IsModified = true;
        ContentEdited?.Invoke(this, EventArgs.Empty);
    }

    private bool HasAnyCellContent() =>
        !string.IsNullOrWhiteSpace(_format)
        || !string.IsNullOrWhiteSpace(_zone)
        || !string.IsNullOrWhiteSpace(_position)
        || !string.IsNullOrWhiteSpace(_designation)
        || !string.IsNullOrWhiteSpace(_name)
        || !string.IsNullOrWhiteSpace(_quantity)
        || !string.IsNullOrWhiteSpace(_unit)
        || !string.IsNullOrWhiteSpace(_note);

    public SpecificationRowViewModel Clone() => new()
    {
        _id                 = _id,
        _kind               = _kind,
        _sectionType        = _sectionType,
        _format             = _format,
        _zone               = _zone,
        _position           = _position,
        _positionDirective  = _positionDirective,
        _isPositionLocked   = _isPositionLocked,
        _isRowLocked        = _isRowLocked,
        _isManualWrap       = _isManualWrap,
        _pageBreakBefore    = _pageBreakBefore,
        _designation        = _designation,
        _name               = _name,
        _quantity           = _quantity,
        _unit               = _unit,
        _note               = _note,
        _section            = _section,
        _cadFilePath        = _cadFilePath,
        _cadConfiguration   = _cadConfiguration,
        _wrapBreaksRaw      = _wrapBreaksRaw,
        _groupKey           = _groupKey,
        _executionSuffix    = _executionSuffix,
        _configurationQuantities = new Dictionary<string, string>(_configurationQuantities, StringComparer.OrdinalIgnoreCase),
        _isModified         = _isModified,
        _isSolidWorksLinked = _isSolidWorksLinked,
        _rowNumber          = _rowNumber
    };

    public SpecificationRow ToCoreRow()
    {
        int? posNum = int.TryParse(Position, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : null;
        double? numQty = double.TryParse(Quantity.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var q) ? q : null;

        return new SpecificationRow
        {
            Id                 = Id,
            RowIndex           = RowNumber,
            Kind               = Kind,
            Section            = SectionType,
            Format             = Format,
            Zone               = Zone,
            Position           = Position,
            PositionNumber     = posNum,
            PositionDirective  = PositionDirective,
            IsPositionLocked   = IsPositionLocked,
            IsRowLocked        = IsRowLocked,
            IsManualWrap       = IsManualWrap,
            PageBreakBefore    = PageBreakBefore,
            Designation        = Designation,
            Name               = Name,
            Quantity           = Quantity,
            NumericQuantity    = numQty,
            Unit               = Unit,
            Note               = Note,
            CadFilePath        = CadFilePath,
            CadConfiguration   = CadConfiguration,
            WrapBreaksRaw      = WrapBreaksRaw,
            GroupKey           = GroupKey,
            ExecutionSuffix    = ExecutionSuffix,
            ConfigurationQuantities = new Dictionary<string, string>(_configurationQuantities, StringComparer.OrdinalIgnoreCase),
            IsModified         = IsModified,
            IsSolidWorksLinked = IsSolidWorksLinked
        };
    }

    public static SpecificationRowViewModel FromCoreRow(SpecificationRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new SpecificationRowViewModel
        {
            _id                 = string.IsNullOrWhiteSpace(row.Id) ? Guid.NewGuid().ToString("N") : row.Id,
            _kind               = row.Kind,
            _sectionType        = row.Section,
            _section            = row.Section.GetRussianTitle(),
            _format             = row.Format ?? string.Empty,
            _zone               = row.Zone ?? string.Empty,
            _position           = row.Position ?? string.Empty,
            _positionDirective  = row.PositionDirective ?? string.Empty,
            _isPositionLocked   = row.IsPositionLocked,
            _isRowLocked        = row.IsRowLocked,
            _isManualWrap       = row.IsManualWrap,
            _pageBreakBefore    = row.PageBreakBefore,
            _designation        = row.Designation ?? string.Empty,
            _name               = row.Name ?? string.Empty,
            _quantity           = row.Quantity ?? string.Empty,
            _unit               = row.Unit ?? string.Empty,
            _note               = row.Note ?? string.Empty,
            _cadFilePath        = row.CadFilePath ?? string.Empty,
            _cadConfiguration   = row.CadConfiguration ?? string.Empty,
            _wrapBreaksRaw      = row.WrapBreaksRaw ?? string.Empty,
            _groupKey           = row.GroupKey ?? string.Empty,
            _executionSuffix    = row.ExecutionSuffix,
            _configurationQuantities = new Dictionary<string, string>(row.ConfigurationQuantities, StringComparer.OrdinalIgnoreCase),
            _isModified         = row.IsModified,
            _isSolidWorksLinked = row.IsSolidWorksLinked,
            _rowNumber          = row.RowIndex
        };
    }

    public static SpecificationRowViewModel CreateHeader(SectionType sectionType, string? customTitle = null) => new()
    {
        _kind        = RowKind.SectionHeader,
        _sectionType = sectionType,
        _section     = sectionType.GetRussianTitle(),
        _name        = string.IsNullOrWhiteSpace(customTitle) ? sectionType.GetRussianTitle() : customTitle
    };

    public static SpecificationRowViewModel CreateHeader(string sectionName)
    {
        var secType = SectionTypeExtensions.TryParseSection(sectionName, out var parsed)
            ? parsed
            : SectionType.Parts;
        return CreateHeader(secType, sectionName);
    }

    public static SpecificationRowViewModel CreateBlank(SectionType sectionType = SectionType.Parts) => new()
    {
        _kind        = RowKind.Blank,
        _sectionType = sectionType,
        _section     = sectionType.GetRussianTitle()
    };

    public static SpecificationRowViewModel CreateBlank(string sectionName)
    {
        var secType = SectionTypeExtensions.TryParseSection(sectionName, out var parsed)
            ? parsed
            : SectionType.Parts;
        return CreateBlank(secType);
    }

    public static SpecificationRowViewModel CreateReserve(SectionType sectionType = SectionType.Parts) => new()
    {
        _kind        = RowKind.Reserve,
        _sectionType = sectionType,
        _section     = sectionType.GetRussianTitle()
    };

    public static SpecificationRowViewModel CreateRow(
        string format,
        string zone,
        string position,
        string designation,
        string name,
        string quantity,
        string note,
        string section,
        bool isLinked = false)
    {
        var secType = SectionTypeExtensions.TryParseSection(section, out var parsed)
            ? parsed
            : SectionType.Parts;

        return new SpecificationRowViewModel
        {
            _kind               = RowKind.Component,
            _sectionType        = secType,
            _section            = secType.GetRussianTitle(),
            _format             = format,
            _zone               = zone,
            _position           = position,
            _designation        = designation,
            _name               = name,
            _quantity           = quantity,
            _note               = note,
            _isSolidWorksLinked = isLinked
        };
    }
}

/// <summary>
/// Полноценный табличный редактор спецификации с поддержкой Undo/Redo, 8 разделов ГОСТ 2.106,
/// резервных строк, сортировки, автопереноса длинных строк, блокировки строк и прямой интеграции с <see cref="SWSpec.Core"/>.
/// </summary>
public class TableEditorViewModel : ViewModelBase
{
    private const int MaxUndoDepth = 50;

    private readonly Stack<List<SpecificationRowViewModel>> _undoStack = new();
    private readonly Stack<List<SpecificationRowViewModel>> _redoStack = new();
    private SortEngine _sortEngine = new();
    private readonly TextWrappingService _wrappingService = new();
    private readonly PositionNumberingService _numberingService = new();
    private PaginationSettings _paginationSettings = new();
    private FormattingSettings _formattingSettings = new();
    private BlankDimensionsConfig _blankDimensions = BlankDimensionsConfig.CreateDefault();

    private SpecificationRowViewModel? _selectedRow;
    private int _selectedIndex = -1;
    private bool _isCellEditing;
    private bool _suppressCellNotifications;
    private bool _isSearchOpen;
    private string _searchQuery = string.Empty;
    private int _currentSearchMatchIndex = -1;
    private List<SpecificationRowViewModel> _searchMatches = new();

    public TableEditorViewModel()
    {
        Rows = new ObservableCollection<SpecificationRowViewModel>();

        InsertRowCommand                = new RelayCommand(InsertRow);
        InsertManualBreakCommand        = new RelayCommand(InsertManualBreakRow, CanInsertManualBreak);
        DeleteRowCommand                = new RelayCommand(DeleteSelectedRow, HasAnySelectedRow);
        DuplicateRowCommand             = new RelayCommand(DuplicateSelectedRow, () => SelectedRow != null);
        MoveRowUpCommand                = new RelayCommand(MoveSelectedRowUp, CanMoveRowUp);
        MoveRowDownCommand              = new RelayCommand(MoveSelectedRowDown, CanMoveRowDown);
        AddSectionHeaderCommand         = new RelayCommand(AddSectionHeaderByParameter);
        MoveSelectedToSectionCommand    = new RelayCommand(MoveSelectedRowsToSectionByParameter, _ => HasAnySelectedRow());
        AddBlankRowCommand              = new RelayCommand(AddBlankRow);
        AddReserveRowCommand            = new RelayCommand(AddReserveRow);
        ToggleRowLockCommand            = new RelayCommand(ToggleRowLock);
        TogglePositionLockCommand       = new RelayCommand(TogglePositionLockOnSelectedRow, CanTogglePositionLock);
        TogglePageBreakCommand          = new RelayCommand(ToggleSectionPageBreak, CanToggleSectionPageBreak);
        MergeDocumentationRowsCommand   = new RelayCommand(MergeSelectedDocumentationRows, CanMergeSelectedDocumentationRows);
        CopyRowsCommand                 = new RelayCommand(CopySelectedRowsToClipboard, HasAnySelectedRow);
        PasteRowsCommand                = new RelayCommand(PasteRowsFromClipboard);
        OpenSearchCommand               = new RelayCommand(OpenSearch);
        CloseSearchCommand              = new RelayCommand(CloseSearch);
        FindNextCommand                 = new RelayCommand(FindNextMatch, () => _searchMatches.Count > 0);
        FindPrevCommand                 = new RelayCommand(FindPreviousMatch, () => _searchMatches.Count > 0);
        OpenSelectedModelCommand        = new RelayCommand(OpenSelectedModel, CanOpenSelectedCadFile);
        OpenSelectedDrawingCommand      = new RelayCommand(OpenSelectedDrawing, CanOpenSelectedCadFile);
        RevealSelectedFileCommand       = new RelayCommand(RevealSelectedFile, CanOpenSelectedCadFile);
        SortAllSectionsCommand          = new RelayCommand(SortAllSections);
        WrapLongLinesCommand            = new RelayCommand(WrapLongLines);
        RenumberCommand                 = new RelayCommand(RenumberPositions);
        FormatSpecificationCommand      = new RelayCommand(FormatSpecification);
        UndoCommand                     = new RelayCommand(Undo, () => CanUndo);
        RedoCommand                     = new RelayCommand(Redo, () => CanRedo);
        ClearAllCommand                 = new RelayCommand(ClearAllRows);
    }

    public event EventHandler? RowsChanged;
    public event EventHandler? ExecutionConfigurationsChanged;
    public event Action<SpecificationRowViewModel>? ScrollToRowRequested;
    public event Action<SpecificationRowViewModel, string>? EditCellRequested;

    public SpecificationFormType FormType { get; private set; } = SpecificationFormType.Single;
    public IReadOnlyList<ConfigurationData> ExecutionConfigurations { get; private set; } = Array.Empty<ConfigurationData>();

    /// <summary>Устанавливает форму спецификации и список исполнений для отображения колонок Варианта Б.</summary>
    public void SetGroupConfigurationMode(SpecificationFormType formType, IReadOnlyList<ConfigurationData>? configurations)
    {
        FormType = formType;
        ExecutionConfigurations = configurations?.Where(c => c.IncludeInSpecification).ToList()
            ?? (IReadOnlyList<ConfigurationData>)Array.Empty<ConfigurationData>();
        ExecutionConfigurationsChanged?.Invoke(this, EventArgs.Empty);
    }

    public ObservableCollection<SpecificationRowViewModel> Rows { get; }

    public SpecificationRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelectedRow));
                OnPropertyChanged(nameof(SelectedPositionInfo));
                RaiseCommandStates();
            }
        }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SetField(ref _selectedIndex, value);
    }

    public bool HasSelectedRow => SelectedRow != null;

    public bool IsCellEditing
    {
        get => _isCellEditing;
        set => SetField(ref _isCellEditing, value);
    }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public string SelectedPositionInfo
    {
        get
        {
            var loc = LocalizationManager.Instance;
            var isRu = loc.IsRussian;
            if (SelectedRow == null)
            {
                return loc.GetString("Table.SelectedNone", isRu ? "Строка не выбрана" : "No row selected");
            }
            if (SelectedRow.IsSectionHeader)
            {
                var breakMark = SelectedRow.PageBreakBefore
                    ? loc.GetString("Table.PageBreakSuffix", isRu ? " [с новой стр.]" : " [new page]")
                    : string.Empty;
                return loc.Format("Table.SelectedSectionFmt", isRu ? "Раздел: {0}" : "Section: {0}", SelectedRow.Name) + breakMark;
            }
            if (SelectedRow.IsReserveRow)
            {
                return loc.Format("Table.SelectedReserveFmt", isRu ? "Резервная строка ({0})" : "Reserve row ({0})", SelectedRow.Section);
            }
            if (SelectedRow.IsBlankRow)
            {
                return loc.GetString("Table.SelectedBlank", isRu ? "Пустая строка" : "Blank row");
            }
            if (SelectedRow.IsContinuationRow)
            {
                return loc.Format("Table.SelectedContFmt", isRu ? "Продолжение: {0}" : "Continuation: {0}", SelectedRow.Name);
            }
            var posText = string.IsNullOrWhiteSpace(SelectedRow.Position)
                ? loc.GetString("Table.NoPosShort", isRu ? "б/н" : "n/n")
                : loc.Format("Table.PosFmt", isRu ? "Поз. {0}" : "Pos. {0}", SelectedRow.Position);
            var lockMark = SelectedRow.IsPositionLocked
                ? loc.GetString("Table.PosLockedSuffix", isRu ? " [фикс.]" : " [locked]")
                : string.Empty;
            return $"{posText}{lockMark} — {SelectedRow.Name}";
        }
    }

    /// <summary>
    /// Уведомляет UI об обновлении локализованной информации о выбранной строке.
    /// </summary>
    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(SelectedPositionInfo));
        OnPropertyChanged(nameof(SearchResultText));
    }

    public int TotalRowsCount => Rows.Count;

    public bool IsSearchOpen
    {
        get => _isSearchOpen;
        set
        {
            if (SetField(ref _isSearchOpen, value))
            {
                if (!value)
                {
                    SearchQuery = string.Empty;
                }
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetField(ref _searchQuery, value))
            {
                UpdateSearchMatches(scrollToFirst: true);
            }
        }
    }

    public string SearchResultText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SearchQuery))
            {
                return string.Empty;
            }

            if (_searchMatches.Count == 0)
            {
                var loc = LocalizationManager.Instance;
                return loc.GetString("Search.NoMatches", loc.IsRussian ? "Не найдено" : "No matches");
            }

            return $"{_currentSearchMatchIndex + 1} / {_searchMatches.Count}";
        }
    }

    public bool HasSearchMatches => _searchMatches.Count > 0;

    public ICommand InsertRowCommand { get; }
    public ICommand InsertManualBreakCommand { get; }
    public ICommand DeleteRowCommand { get; }
    public ICommand DuplicateRowCommand { get; }
    public ICommand MoveRowUpCommand { get; }
    public ICommand MoveRowDownCommand { get; }
    public ICommand AddSectionHeaderCommand { get; }
    public ICommand MoveSelectedToSectionCommand { get; }
    public ICommand AddBlankRowCommand { get; }
    public ICommand AddReserveRowCommand { get; }
    public ICommand ToggleRowLockCommand { get; }
    public ICommand TogglePositionLockCommand { get; }
    public ICommand TogglePageBreakCommand { get; }
    public ICommand MergeDocumentationRowsCommand { get; }
    public ICommand CopyRowsCommand { get; }
    public ICommand PasteRowsCommand { get; }
    public ICommand OpenSearchCommand { get; }
    public ICommand CloseSearchCommand { get; }
    public ICommand FindNextCommand { get; }
    public ICommand FindPrevCommand { get; }
    public ICommand OpenSelectedModelCommand { get; }
    public ICommand OpenSelectedDrawingCommand { get; }
    public ICommand RevealSelectedFileCommand { get; }
    public ICommand SortAllSectionsCommand { get; }
    public ICommand WrapLongLinesCommand { get; }
    public ICommand RenumberCommand { get; }
    public ICommand FormatSpecificationCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand? ApplyFileNameAsPropertiesCommand { get; set; }

    public IReadOnlyList<SpecificationRowViewModel> SelectedRows { get; private set; } = Array.Empty<SpecificationRowViewModel>();

    /// <summary>Сохраняет текущий список выделенных пользователем строк таблицы (для пакетных операций).</summary>
    public void UpdateSelectedRows(IEnumerable<SpecificationRowViewModel> selectedRows)
    {
        SelectedRows = selectedRows?.ToList() ?? new List<SpecificationRowViewModel>();
        RaiseCommandStates();
    }

    private IReadOnlyList<SpecificationRowViewModel> GetEffectiveSelectedRows()
    {
        if (SelectedRows.Count > 0)
        {
            var selectedSet = new HashSet<SpecificationRowViewModel>(SelectedRows);
            var ordered = Rows.Where(selectedSet.Contains).ToList();
            if (ordered.Count > 0)
            {
                return ordered;
            }
        }

        return SelectedRow != null ? new[] { SelectedRow } : Array.Empty<SpecificationRowViewModel>();
    }

    private bool HasAnySelectedRow() => SelectedRow != null || SelectedRows.Count > 0;

    private bool CanTogglePositionLock() =>
        GetEffectiveSelectedRows().Any(r => r.Kind == RowKind.Component);

    private bool CanInsertManualBreak() =>
        SelectedRow != null && SelectedRow.Kind is RowKind.Component or RowKind.WrappedContinuation;

    /// <summary>Пакетно записывает значения «Обозначение» и «Наименование» в указанные строки за один шаг Undo.</summary>
    public void ApplyFileNamePropertiesToRows(IEnumerable<(SpecificationRowViewModel Row, string Designation, string Name)> updates)
    {
        var list = updates.ToList();
        if (list.Count == 0) return;

        PushUndoSnapshot();
        _suppressCellNotifications = true;
        try
        {
            foreach (var (row, designation, name) in list)
            {
                row.Designation = designation;
                row.Name = name;
            }
        }
        finally
        {
            _suppressCellNotifications = false;
        }

        NotifyRowsChanged();
    }

    /// <summary>Сохраняет снимок состояния строк в стек отмены (с ограничением глубины <c>MaxUndoDepth</c>).</summary>
    public void PushUndoSnapshot()
    {
        var snapshot = Rows.Select(r => r.Clone()).ToList();
        _undoStack.Push(snapshot);
        if (_undoStack.Count > MaxUndoDepth)
        {
            var trimmed = _undoStack.Take(MaxUndoDepth).Reverse().ToList();
            _undoStack.Clear();
            foreach (var item in trimmed)
            {
                _undoStack.Push(item);
            }
        }

        _redoStack.Clear();
        RaiseUndoRedoState();
    }

    /// <summary>Отменяет последнее изменение таблицы.</summary>
    public void Undo()
    {
        if (!CanUndo) return;
        _redoStack.Push(Rows.Select(r => r.Clone()).ToList());
        RestoreSnapshot(_undoStack.Pop());
        RaiseUndoRedoState();
    }

    /// <summary>Повторяет ранее отменённое изменение таблицы.</summary>
    public void Redo()
    {
        if (!CanRedo) return;
        _undoStack.Push(Rows.Select(r => r.Clone()).ToList());
        RestoreSnapshot(_redoStack.Pop());
        RaiseUndoRedoState();
    }

    /// <summary>Вставляет новую пустую строку компонента после выделенной позиции.</summary>
    public void InsertRow()
    {
        PushUndoSnapshot();
        var targetSection = ResolveActiveSection();
        var defaultFmt = targetSection is SectionType.Parts or SectionType.AssemblyUnits ? "А4" : string.Empty;
        var newRow = SpecificationRowViewModel.CreateRow(defaultFmt, "", "", "", "", targetSection is SectionType.Documentation or SectionType.Materials ? "" : "1", "", targetSection.GetRussianTitle(), isLinked: false);

        AttachRow(newRow);
        int insertIndex = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        if (insertIndex < 0 || insertIndex > Rows.Count)
        {
            insertIndex = Rows.Count;
        }

        if (SelectedRow != null && SelectedRow.IsSectionHeader)
        {
            while (insertIndex < Rows.Count && Rows[insertIndex].Kind == RowKind.Blank)
            {
                insertIndex++;
            }
        }

        Rows.Insert(insertIndex, newRow);
        SelectedRow = newRow;
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    /// <summary>Дублирует выделенную строку с новым уникальным идентификатором.</summary>
    public void DuplicateSelectedRow()
    {
        if (SelectedRow == null) return;
        PushUndoSnapshot();
        var copy = SelectedRow.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.IsModified = true;
        InsertAtSelected(copy);
    }

    /// <summary>Удаляет выделенную строку или пакет выделенных строк таблицы.</summary>
    public void DeleteSelectedRow()
    {
        var targets = GetEffectiveSelectedRows();
        if (targets.Count == 0) return;
        PushUndoSnapshot();

        int firstIndex = Rows.IndexOf(targets[0]);
        foreach (var target in targets)
        {
            DetachRow(target);
            Rows.Remove(target);
        }

        SelectedRows = Array.Empty<SpecificationRowViewModel>();
        SelectedRow = Rows.Count > 0 ? Rows[Math.Clamp(firstIndex, 0, Rows.Count - 1)] : null;
        NotifyRowsChanged();
    }

    /// <summary>Вставляет строку ручного переноса (<see cref="RowKind.WrappedContinuation"/>) ниже текущей строки.</summary>
    public void InsertManualBreakRow()
    {
        if (SelectedRow == null || SelectedRow.Kind is not (RowKind.Component or RowKind.WrappedContinuation))
        {
            return;
        }

        PushUndoSnapshot();
        var cont = new SpecificationRowViewModel
        {
            Kind = RowKind.WrappedContinuation,
            SectionType = SelectedRow.SectionType,
            Section = SelectedRow.Section,
            IsManualWrap = true,
            IsModified = true
        };
        InsertAtSelected(cont);
        EditCellRequested?.Invoke(cont, nameof(SpecificationRowViewModel.Name));
    }

    /// <summary>
    /// Разделяет текст редактируемой ячейки по позиции каретки на текущую строку и новую строку ручного переноса.
    /// </summary>
    public void SplitCellToManualContinuation(
        SpecificationRowViewModel row,
        string? columnBindingPath,
        string? fullText,
        int caretIndex)
    {
        if (row.Kind is not (RowKind.Component or RowKind.WrappedContinuation))
        {
            return;
        }

        var text = fullText ?? string.Empty;
        var safeCaret = Math.Clamp(caretIndex, 0, text.Length);
        var leftText = text[..safeCaret].TrimEnd();
        var rightText = text[safeCaret..].TrimStart();

        PushUndoSnapshot();
        _suppressCellNotifications = true;
        try
        {
            switch (columnBindingPath)
            {
                case nameof(SpecificationRowViewModel.Designation):
                    row.Designation = leftText;
                    break;
                case nameof(SpecificationRowViewModel.Note):
                    row.Note = leftText;
                    break;
                default:
                    row.Name = leftText;
                    break;
            }
            row.IsModified = true;
        }
        finally
        {
            _suppressCellNotifications = false;
        }

        var cont = new SpecificationRowViewModel
        {
            Kind = RowKind.WrappedContinuation,
            SectionType = row.SectionType,
            Section = row.Section,
            IsManualWrap = true,
            IsModified = true
        };

        switch (columnBindingPath)
        {
            case nameof(SpecificationRowViewModel.Designation):
                cont.Designation = rightText;
                break;
            case nameof(SpecificationRowViewModel.Note):
                cont.Note = rightText;
                break;
            default:
                cont.Name = rightText;
                break;
        }

        AttachRow(cont);
        int idx = Rows.IndexOf(row);
        int insertIndex = idx >= 0 ? idx + 1 : Rows.Count;
        Rows.Insert(insertIndex, cont);
        SelectedRow = cont;
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    /// <summary>Перемещает выделенную строку на одну позицию вверх.</summary>
    public void MoveSelectedRowUp() => MoveSelectedRowBy(-1);

    private bool CanMoveRowUp() => SelectedRow != null && Rows.IndexOf(SelectedRow) > 0;

    /// <summary>Перемещает выделенную строку на одну позицию вниз.</summary>
    public void MoveSelectedRowDown() => MoveSelectedRowBy(1);

    private bool CanMoveRowDown() => SelectedRow != null && Rows.IndexOf(SelectedRow) < Rows.Count - 1;

    private void MoveSelectedRowBy(int delta)
    {
        if (SelectedRow == null) return;
        int index = Rows.IndexOf(SelectedRow);
        int targetIndex = index + delta;
        if (index < 0 || targetIndex < 0 || targetIndex >= Rows.Count) return;

        PushUndoSnapshot();
        Rows.Move(index, targetIndex);
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    /// <summary>
    /// Вставляет заголовок указанного раздела ЕСКД с полями оформления ГОСТ 2.106 (пустая строка до и после заголовка)
    /// и автоматически переносит под него последующие строки данных при их наличии.
    /// </summary>
    public void AddSectionHeaderByParameter(object? parameter)
    {
        PushUndoSnapshot();
        var secType = parameter switch
        {
            SectionType st => st,
            string s when SectionTypeExtensions.TryParseSection(s, out var parsed) => parsed,
            _ => SectionType.Parts
        };

        int insertIndex = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        if (insertIndex < 0 || insertIndex > Rows.Count)
        {
            insertIndex = Rows.Count;
        }

        // Разделительная пустая строка перед разделом (если выше есть непустые строки)
        int betweenCount = Math.Clamp(_paginationSettings.EmptyLinesBetweenSections, 1, 5);
        if (insertIndex > 0 && Rows[insertIndex - 1].Kind is not (RowKind.Blank or RowKind.Reserve))
        {
            var prevSection = Rows[insertIndex - 1].SectionType;
            for (int b = 0; b < betweenCount; b++)
            {
                var preBlank = SpecificationRowViewModel.CreateBlank(prevSection);
                AttachRow(preBlank);
                Rows.Insert(insertIndex++, preBlank);
            }
        }

        var header = SpecificationRowViewModel.CreateHeader(secType);
        AttachRow(header);
        Rows.Insert(insertIndex++, header);

        // Обязательная пустая строка оформления после заголовка раздела по ГОСТ 2.106
        int afterHeaderCount = Math.Clamp(_paginationSettings.EmptyLinesAfterHeader, 1, 5);
        int existingBlanksAfter = 0;
        for (int k = insertIndex; k < Rows.Count && Rows[k].Kind == RowKind.Blank; k++)
        {
            existingBlanksAfter++;
        }

        for (int b = existingBlanksAfter; b < afterHeaderCount; b++)
        {
            var afterBlank = SpecificationRowViewModel.CreateBlank(secType);
            AttachRow(afterBlank);
            Rows.Insert(insertIndex++, afterBlank);
        }

        // Проверяем, есть ли ниже строки данных этого блока (до следующего заголовка)
        bool hasDataBelow = false;
        for (int k = insertIndex; k < Rows.Count; k++)
        {
            if (Rows[k].IsSectionHeader) break;
            if (Rows[k].Kind is RowKind.Component or RowKind.WrappedContinuation)
            {
                hasDataBelow = true;
                break;
            }
        }

        if (!hasDataBelow)
        {
            var editableBlank = SpecificationRowViewModel.CreateBlank(secType);
            AttachRow(editableBlank);
            Rows.Insert(insertIndex, editableBlank);
            SelectedRow = editableBlank;
        }
        else
        {
            SelectedRow = header;
        }

        RecomputeRowSections();
        NotifyRowsChanged();
    }

    /// <summary>Перемещает выделенные строки в указанный раздел ЕСКД (создавая заголовок раздела при необходимости).</summary>
    public void MoveSelectedRowsToSectionByParameter(object? parameter)
    {
        var secType = parameter switch
        {
            SectionType st => st,
            string s when SectionTypeExtensions.TryParseSection(s, out var parsed) => parsed,
            _ => SectionType.Parts
        };
        MoveSelectedRowsToSection(secType);
    }

    /// <summary>Пакетно переносит выделенные строки в указанный раздел ЕСКД за один шаг Undo.</summary>
    public void MoveSelectedRowsToSection(SectionType targetSection)
    {
        var targets = GetEffectiveSelectedRows()
            .Where(r => !r.IsSectionHeader)
            .ToList();
        if (targets.Count == 0) return;

        PushUndoSnapshot();
        RecomputeRowSections();

        foreach (var row in targets)
        {
            Rows.Remove(row);
        }

        int headerIdx = -1;
        for (int i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].IsSectionHeader && Rows[i].SectionType == targetSection)
            {
                headerIdx = i;
                break;
            }
        }

        if (headerIdx < 0)
        {
            var insertHeaderIdx = Rows.Count;
            for (int i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].IsSectionHeader && (int)Rows[i].SectionType > (int)targetSection)
                {
                    insertHeaderIdx = i;
                    break;
                }
            }

            if (insertHeaderIdx > 0 && Rows[insertHeaderIdx - 1].Kind is not (RowKind.Blank or RowKind.Reserve))
            {
                var preBlank = SpecificationRowViewModel.CreateBlank(Rows[insertHeaderIdx - 1].SectionType);
                AttachRow(preBlank);
                Rows.Insert(insertHeaderIdx++, preBlank);
            }

            var header = SpecificationRowViewModel.CreateHeader(targetSection);
            AttachRow(header);
            Rows.Insert(insertHeaderIdx, header);
            headerIdx = insertHeaderIdx;

            var afterBlank = SpecificationRowViewModel.CreateBlank(targetSection);
            AttachRow(afterBlank);
            Rows.Insert(headerIdx + 1, afterBlank);
        }

        int insertIdx = headerIdx + 1;
        while (insertIdx < Rows.Count && !Rows[insertIdx].IsSectionHeader)
        {
            insertIdx++;
        }

        while (insertIdx > headerIdx + 1 && Rows[insertIdx - 1].Kind == RowKind.Blank)
        {
            insertIdx--;
        }

        foreach (var row in targets)
        {
            row.SectionType = targetSection;
            row.IsModified = true;
            Rows.Insert(insertIdx++, row);
        }

        SelectedRow = targets[0];
        NotifyRowsChanged();
    }

    /// <summary>
    /// Вставляет CAD-строку компонента в конец указанного раздела ЕСКД (создавая заголовок раздела, если его нет)
    /// в один шаг отмены (Undo).
    /// </summary>
    public SpecificationRowViewModel InsertComponentIntoSection(SpecificationRow coreRow)
    {
        ArgumentNullException.ThrowIfNull(coreRow);
        PushUndoSnapshot();
        RecomputeRowSections();

        int headerIdx = -1;
        for (int i = 0; i < Rows.Count; i++)
        {
            if (Rows[i].IsSectionHeader && Rows[i].SectionType == coreRow.Section)
            {
                headerIdx = i;
                break;
            }
        }

        int insertIdx;
        if (headerIdx >= 0)
        {
            insertIdx = headerIdx + 1;
            int lastComponentOrCont = headerIdx;
            for (int i = headerIdx + 1; i < Rows.Count; i++)
            {
                if (Rows[i].IsSectionHeader)
                {
                    break;
                }

                if (Rows[i].Kind is RowKind.Component or RowKind.WrappedContinuation)
                {
                    lastComponentOrCont = i;
                }
            }

            if (lastComponentOrCont > headerIdx)
            {
                insertIdx = lastComponentOrCont + 1;
            }
            else if (insertIdx < Rows.Count && Rows[insertIdx].IsBlankRow)
            {
                insertIdx++;
            }
        }
        else
        {
            int targetOrd = (int)coreRow.Section;
            int nextSectionIdx = Rows.Count;
            for (int i = 0; i < Rows.Count; i++)
            {
                if (Rows[i].IsSectionHeader && (int)Rows[i].SectionType > targetOrd)
                {
                    nextSectionIdx = i;
                    break;
                }
            }

            int pos = nextSectionIdx;
            if (pos > 0 && !Rows[pos - 1].IsBlankRow)
            {
                var preBlank = SpecificationRowViewModel.CreateBlank(Rows[pos - 1].SectionType);
                AttachRow(preBlank);
                Rows.Insert(pos, preBlank);
                pos++;
            }

            var header = SpecificationRowViewModel.CreateHeader(coreRow.Section);
            AttachRow(header);
            Rows.Insert(pos, header);
            pos++;

            var afterBlank = SpecificationRowViewModel.CreateBlank(coreRow.Section);
            AttachRow(afterBlank);
            Rows.Insert(pos, afterBlank);
            insertIdx = pos + 1;
        }

        var vmRow = SpecificationRowViewModel.FromCoreRow(coreRow);
        AttachRow(vmRow);
        Rows.Insert(insertIdx, vmRow);
        SelectedRow = vmRow;
        NotifyRowsChanged();
        return vmRow;
    }

    /// <summary>Добавляет защищённую замком пустую строку-разделитель.</summary>
    public void AddBlankRow()
    {
        PushUndoSnapshot();
        var blank = SpecificationRowViewModel.CreateBlank(ResolveActiveSection());
        blank.IsRowLocked = true; // Вручную добавленная пустая строка автоматически защищается замком от автоудаления
        InsertAtSelected(blank);
    }

    /// <summary>Добавляет резервную строку для резервирования номера позиции по ГОСТ.</summary>
    public void AddReserveRow()
    {
        PushUndoSnapshot();
        var reserve = SpecificationRowViewModel.CreateReserve(ResolveActiveSection());
        InsertAtSelected(reserve);
    }

    /// <summary>Переключает защиту строки замком (<c>IsRowLocked</c>) для выбранной строки или группы выделенных строк.</summary>
    public void ToggleRowLock(object? parameter)
    {
        var targets = parameter is SpecificationRowViewModel explicitRow
            ? new[] { explicitRow }
            : GetEffectiveSelectedRows();
        if (targets.Count == 0) return;

        PushUndoSnapshot();
        bool lockTarget = targets.Any(r => !r.IsRowLocked);
        foreach (var row in targets)
        {
            row.IsRowLocked = lockTarget;
        }

        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
    }

    /// <summary>Переключает фиксацию номера позиции для выбранной строки или группы выделенных компонентов.</summary>
    public void TogglePositionLockOnSelectedRow()
    {
        var targets = GetEffectiveSelectedRows()
            .Where(r => r.Kind == RowKind.Component)
            .ToList();
        if (targets.Count == 0) return;

        PushUndoSnapshot();
        bool lockTarget = targets.Any(r => !r.IsPositionLocked);
        foreach (var row in targets)
        {
            row.IsPositionLocked = lockTarget;
        }

        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
    }

    private SpecificationRowViewModel? FindOwningSectionHeader(SpecificationRowViewModel? fromRow)
    {
        if (fromRow == null) return null;
        int startIdx = Rows.IndexOf(fromRow);
        if (startIdx < 0) return null;

        for (int i = startIdx; i >= 0; i--)
        {
            if (Rows[i].IsSectionHeader)
            {
                return Rows[i];
            }
        }

        return null;
    }

    private bool CanToggleSectionPageBreak()
    {
        var header = FindOwningSectionHeader(SelectedRow);
        return header != null && Rows.IndexOf(header) > 0;
    }

    /// <summary>Переключает перенос выбранного раздела на новую страницу бланка спецификации (<see cref="SpecificationRow.PageBreakBefore"/>).</summary>
    public void ToggleSectionPageBreak()
    {
        var header = FindOwningSectionHeader(SelectedRow);
        if (header == null) return;

        PushUndoSnapshot();
        header.PageBreakBefore = !header.PageBreakBefore;
        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
    }

    private bool CanMergeSelectedDocumentationRows() =>
        GetEffectiveSelectedRows().Count(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation) >= 2;

    /// <summary>
    /// Объединяет выделенные строки раздела «Документация» (например, СБ разных исполнений)
    /// в одну общую строку документации с переносом в постоянную часть при необходимости.
    /// </summary>
    public void MergeSelectedDocumentationRows()
    {
        RecomputeRowSections();
        var targets = GetEffectiveSelectedRows()
            .Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation)
            .ToList();
        if (targets.Count < 2)
        {
            return;
        }

        PushUndoSnapshot();

        int varHeaderIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);

        static bool HasExecutionSuffixBeforeSb(string? designation) =>
            !string.IsNullOrWhiteSpace(designation) &&
            Regex.IsMatch(designation.Trim(), @"-\d{2}(?:\s*СБ)?$", RegexOptions.IgnoreCase);

        var keeper = targets
            .OrderBy(r => varHeaderIdx >= 0 && Rows.IndexOf(r) > varHeaderIdx ? 1 : 0)
            .ThenBy(r => HasExecutionSuffixBeforeSb(r.Designation) ? 1 : 0)
            .ThenBy(r => (r.Designation ?? string.Empty).Trim().Length)
            .ThenBy(r => Rows.IndexOf(r))
            .First();

        bool anyInVariableData = varHeaderIdx >= 0 && targets.Any(r => Rows.IndexOf(r) > varHeaderIdx);
        var coveredSuffixes = new List<string>();

        foreach (var row in targets)
        {
            if (string.IsNullOrWhiteSpace(keeper.Format) && !string.IsNullOrWhiteSpace(row.Format))
                keeper.Format = row.Format;
            if (string.IsNullOrWhiteSpace(keeper.Zone) && !string.IsNullOrWhiteSpace(row.Zone))
                keeper.Zone = row.Zone;
            if (string.IsNullOrWhiteSpace(keeper.CadFilePath) && !string.IsNullOrWhiteSpace(row.CadFilePath))
                keeper.CadFilePath = row.CadFilePath;
            if (string.IsNullOrWhiteSpace(keeper.CadConfiguration) && !string.IsNullOrWhiteSpace(row.CadConfiguration))
                keeper.CadConfiguration = row.CadConfiguration;

            var execSuffix = ResolveOwningExecutionSuffix(row);
            if (!string.IsNullOrWhiteSpace(execSuffix) &&
                !coveredSuffixes.Contains(execSuffix, StringComparer.OrdinalIgnoreCase))
            {
                coveredSuffixes.Add(execSuffix);
            }
        }

        foreach (var row in targets)
        {
            if (!ReferenceEquals(row, keeper))
            {
                Rows.Remove(row);
            }
        }

        if (anyInVariableData)
        {
            int currentVarIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
            if (currentVarIdx >= 0 && Rows.IndexOf(keeper) > currentVarIdx)
            {
                Rows.Remove(keeper);
                keeper.ExecutionSuffix = null;
                InsertIntoCommonDocumentationSection(keeper);
            }
            else
            {
                keeper.ExecutionSuffix = null;
            }

            CleanupEmptyVariableBlocks();

            int remainingVarIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
            bool hasRemainingVariableDocs = remainingVarIdx >= 0 &&
                Rows.Skip(remainingVarIdx + 1).Any(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation);

            if (hasRemainingVariableDocs && string.IsNullOrWhiteSpace(keeper.Note) && coveredSuffixes.Count > 0)
            {
                var prefix = LocalizationManager.Instance.IsRussian ? "Исп. " : "Exec. ";
                keeper.Note = prefix + string.Join(", ", coveredSuffixes);
            }
        }

        var normalized = NormalizeSectionSpacing(
            Rows.ToList(),
            _paginationSettings.EmptyLinesAfterHeader,
            _paginationSettings.EmptyLinesBetweenSections);
        ReplaceAllRows(normalized);

        SelectedRow = Rows.FirstOrDefault(r => string.Equals(r.Id, keeper.Id, StringComparison.Ordinal))
            ?? Rows.FirstOrDefault(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation);
    }

    private int FindFirstRowIndex(Predicate<SpecificationRowViewModel> predicate)
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            if (predicate(Rows[i]))
            {
                return i;
            }
        }
        return -1;
    }

    private string? ResolveOwningExecutionSuffix(SpecificationRowViewModel row)
    {
        if (!string.IsNullOrWhiteSpace(row.ExecutionSuffix))
        {
            return row.ExecutionSuffix.Trim();
        }

        int idx = Rows.IndexOf(row);
        for (int i = idx - 1; i >= 0; i--)
        {
            if (Rows[i].Kind == RowKind.VariableDataHeader)
            {
                break;
            }
            if (Rows[i].Kind == RowKind.ConfigurationHeader)
            {
                return !string.IsNullOrWhiteSpace(Rows[i].ExecutionSuffix)
                    ? Rows[i].ExecutionSuffix!.Trim()
                    : Rows[i].Name?.Trim();
            }
        }

        return null;
    }

    private void InsertIntoCommonDocumentationSection(SpecificationRowViewModel docRow)
    {
        AttachRow(docRow);
        docRow.SectionType = SectionType.Documentation;

        int varIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
        int searchLimit = varIdx >= 0 ? varIdx : Rows.Count;
        int docHeaderIdx = -1;

        for (int i = 0; i < searchLimit; i++)
        {
            if (Rows[i].Kind == RowKind.SectionHeader && Rows[i].SectionType == SectionType.Documentation)
            {
                docHeaderIdx = i;
                break;
            }
        }

        if (docHeaderIdx < 0)
        {
            var docHeader = SpecificationRowViewModel.FromCoreRow(
                SpecificationRow.CreateSectionHeader(SectionType.Documentation, languageCode: LocalizationManager.Instance.CurrentLanguage));
            AttachRow(docHeader);
            Rows.Insert(0, docHeader);
            Rows.Insert(1, docRow);
            return;
        }

        int insertAt = docHeaderIdx + 1;
        for (int i = docHeaderIdx + 1; i < searchLimit; i++)
        {
            if (Rows[i].IsSectionHeader)
            {
                break;
            }
            if (Rows[i].Kind is RowKind.Component or RowKind.WrappedContinuation)
            {
                insertAt = i + 1;
            }
        }

        Rows.Insert(insertAt, docRow);
    }

    private void CleanupEmptyVariableBlocks()
    {
        int varIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
        if (varIdx < 0)
        {
            return;
        }

        // 1. Удаляем пустые подзаголовки разделов внутри «Переменные данные»
        for (int i = Rows.Count - 1; i > varIdx; i--)
        {
            if (Rows[i].Kind != RowKind.SectionHeader) continue;

            bool hasData = false;
            for (int j = i + 1; j < Rows.Count; j++)
            {
                if (Rows[j].IsSectionHeader) break;
                if (Rows[j].Kind is RowKind.Component or RowKind.WrappedContinuation)
                {
                    hasData = true;
                    break;
                }
            }

            if (!hasData)
            {
                Rows.RemoveAt(i);
            }
        }

        // 2. Удаляем пустые заголовки исполнений, под которыми не осталось данных
        varIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
        if (varIdx < 0) return;

        for (int i = Rows.Count - 1; i > varIdx; i--)
        {
            if (Rows[i].Kind != RowKind.ConfigurationHeader) continue;

            bool hasData = false;
            for (int j = i + 1; j < Rows.Count; j++)
            {
                if (Rows[j].Kind is RowKind.ConfigurationHeader or RowKind.VariableDataHeader) break;
                if (Rows[j].Kind is RowKind.Component or RowKind.WrappedContinuation)
                {
                    hasData = true;
                    break;
                }
            }

            if (!hasData)
            {
                Rows.RemoveAt(i);
            }
        }

        // 3. Если в «Переменные данные для исполнений» не осталось ни одного компонента — удаляем сам заголовок блока
        varIdx = FindFirstRowIndex(r => r.Kind == RowKind.VariableDataHeader);
        if (varIdx >= 0)
        {
            bool anyVariableData = Rows.Skip(varIdx + 1)
                .Any(r => r.Kind is RowKind.Component or RowKind.WrappedContinuation);
            if (!anyVariableData)
            {
                for (int i = Rows.Count - 1; i >= varIdx; i--)
                {
                    if (Rows[i].Kind is RowKind.VariableDataHeader or RowKind.Blank or RowKind.ConfigurationHeader or RowKind.SectionHeader)
                    {
                        Rows.RemoveAt(i);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Единая операция автооформления спецификации (в один шаг Undo):
    /// 1) Склейка перенесённых строк-продолжений обратно к родителям (идемпотентность);
    /// 2) Нормализация пустых строк между разделами (сохранение строк под замком и резервов);
    /// 3) Сортировка по ГОСТ 2.106 внутри каждого раздела с учётом замков;
    /// 4) Сквозная перенумерация позиций и автоперенос длинных строк по ГОСТ 2.304.
    /// </summary>
    /// <summary>
    /// Подключает загруженные конфигурации (<c>settings.json</c>, <c>groups.json</c>, <c>materials.json</c>, <c>blank_dimensions.json</c>)
    /// к сортировщику, переносу строк и правилам отступов.
    /// </summary>
    public void ConfigureRuntimeConfigs(
        AppSettings? settings,
        GroupsConfig? groups,
        MaterialsDatabase? materials,
        BlankDimensionsConfig? blankDimensions)
    {
        _sortEngine         = new SortEngine(groups, materials);
        _paginationSettings = settings?.Pagination ?? new PaginationSettings();
        _formattingSettings = settings?.Formatting ?? new FormattingSettings();
        _blankDimensions    = blankDimensions ?? BlankDimensionsConfig.CreateDefault();
    }

    /// <summary>
    /// Возвращает актуальные настройки форматирования строк.
    /// </summary>
    public FormattingSettings CurrentFormattingSettings => _formattingSettings;

    /// <summary>
    /// Возвращает актуальные настройки пагинации и отступов.
    /// </summary>
    public PaginationSettings CurrentPaginationSettings => _paginationSettings;

    public void FormatSpecification()
    {
        PushUndoSnapshot();
        RecomputeRowSections();

        var unwrapped = CollapseWrappedContinuations(Rows);
        var cleaned = NormalizeSectionSpacing(
            unwrapped,
            _paginationSettings.EmptyLinesAfterHeader,
            _paginationSettings.EmptyLinesBetweenSections);
        var sorted = SortRowsBySectionCore(cleaned);
        RenumberRowsCore(sorted);

        var coreAfterNum = sorted.Select(r => r.ToCoreRow()).ToList();
        var expanded = _wrappingService.ExpandWrappedRows(
            coreAfterNum,
            _blankDimensions,
            manualBreaksOnly: !_formattingSettings.AutoWrapText);
        ReplaceAllRows(expanded.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Сортирует строки компонентов внутри каждого раздела по правилам ГОСТ 2.106 (<see cref="SortEngine"/>).
    /// </summary>
    public void SortAllSections()
    {
        PushUndoSnapshot();
        RecomputeRowSections();
        ReplaceAllRows(SortRowsBySectionCore(Rows));
    }

    /// <summary>
    /// Автоматически переносит длинные строки граф «Обозначение», «Наименование», «Примечание» по ГОСТ 2.304.
    /// </summary>
    public void WrapLongLines()
    {
        PushUndoSnapshot();
        var coreRows = Rows.Select(r => r.ToCoreRow()).ToList();
        var expanded = _wrappingService.ExpandWrappedRows(coreRows, _blankDimensions);
        ReplaceAllRows(expanded.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Перенумеровывает позиции через <see cref="PositionNumberingService"/> (пропуск «Документации», резервы, #, |N).
    /// </summary>
    public void RenumberPositions()
    {
        PushUndoSnapshot();
        RecomputeRowSections();
        RenumberRowsCore(Rows);
        NotifyRowsChanged();
    }

    private static string JoinTrimmedSegment(string existing, string continuation, bool manualBreak = false)
    {
        var trimmedCont = continuation.Trim();
        if (string.IsNullOrWhiteSpace(existing))
        {
            return trimmedCont;
        }

        if (string.IsNullOrWhiteSpace(trimmedCont))
        {
            return existing.Trim();
        }

        return manualBreak
            ? $"{existing.Trim()} | {trimmedCont}"
            : $"{existing.Trim()} {trimmedCont}";
    }

    private static List<SpecificationRowViewModel> CollapseWrappedContinuations(IEnumerable<SpecificationRowViewModel> sourceRows)
    {
        var result = new List<SpecificationRowViewModel>();
        foreach (var row in sourceRows)
        {
            if (row.Kind == RowKind.WrappedContinuation && result.Count > 0 && result[^1].Kind == RowKind.Component)
            {
                var parent = result[^1];
                var manual = row.IsManualWrap;
                if (!string.IsNullOrWhiteSpace(row.Designation))
                {
                    parent.Designation = JoinTrimmedSegment(parent.Designation, row.Designation, manual);
                }

                if (!string.IsNullOrWhiteSpace(row.Name))
                {
                    parent.Name = JoinTrimmedSegment(parent.Name, row.Name, manual);
                }

                if (!string.IsNullOrWhiteSpace(row.Note))
                {
                    parent.Note = JoinTrimmedSegment(parent.Note, row.Note, manual);
                }
            }
            else
            {
                result.Add(row);
            }
        }

        return result;
    }

    /// <summary>Открывает панель быстрого поиска по таблице (<c>Ctrl+F</c>).</summary>
    public void OpenSearch()
    {
        IsSearchOpen = true;
        UpdateSearchMatches(scrollToFirst: true);
    }

    /// <summary>Закрывает панель быстрого поиска.</summary>
    public void CloseSearch()
    {
        IsSearchOpen = false;
    }

    /// <summary>Переходит к следующему найденному совпадению (<c>F3</c>).</summary>
    public void FindNextMatch()
    {
        if (_searchMatches.Count == 0) return;
        _currentSearchMatchIndex = (_currentSearchMatchIndex + 1) % _searchMatches.Count;
        FocusCurrentSearchMatch();
    }

    /// <summary>Переходит к предыдущему найденному совпадению (<c>Shift+F3</c>).</summary>
    public void FindPreviousMatch()
    {
        if (_searchMatches.Count == 0) return;
        _currentSearchMatchIndex = (_currentSearchMatchIndex - 1 + _searchMatches.Count) % _searchMatches.Count;
        FocusCurrentSearchMatch();
    }

    private void UpdateSearchMatches(bool scrollToFirst)
    {
        var q = (SearchQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q))
        {
            _searchMatches = new List<SpecificationRowViewModel>();
            _currentSearchMatchIndex = -1;
        }
        else
        {
            _searchMatches = Rows
                .Where(r => RowMatchesQuery(r, q))
                .ToList();
            _currentSearchMatchIndex = _searchMatches.Count > 0 ? 0 : -1;
        }

        OnPropertyChanged(nameof(SearchResultText));
        OnPropertyChanged(nameof(HasSearchMatches));
        (FindNextCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (FindPrevCommand as RelayCommand)?.RaiseCanExecuteChanged();

        if (scrollToFirst && _currentSearchMatchIndex >= 0)
        {
            FocusCurrentSearchMatch();
        }
    }

    private void FocusCurrentSearchMatch()
    {
        if (_currentSearchMatchIndex < 0 || _currentSearchMatchIndex >= _searchMatches.Count)
        {
            return;
        }

        var row = _searchMatches[_currentSearchMatchIndex];
        SelectedRow = row;
        ScrollToRowRequested?.Invoke(row);
        OnPropertyChanged(nameof(SearchResultText));
    }

    private static bool RowMatchesQuery(SpecificationRowViewModel row, string query) =>
        row.Position.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Designation.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Note.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Format.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Zone.Contains(query, StringComparison.OrdinalIgnoreCase)
        || row.Quantity.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>Копирует выделенные строки таблицы в буфер обмена в формате TSV.</summary>
    public void CopySelectedRowsToClipboard()
    {
        var targets = GetEffectiveSelectedRows();
        if (targets.Count == 0) return;

        var text = SerializeRowsToClipboardText(targets);
        try
        {
            System.Windows.Clipboard.SetText(text);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn(nameof(TableEditorViewModel), "Не удалось записать строки в буфер обмена.", ex);
        }
    }

    /// <summary>Вставляет строки из буфера обмена (включая таблицы из Excel/TSV).</summary>
    public void PasteRowsFromClipboard()
    {
        string text;
        try
        {
            if (!System.Windows.Clipboard.ContainsText()) return;
            text = System.Windows.Clipboard.GetText();
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn(nameof(TableEditorViewModel), "Не удалось прочитать буфер обмена.", ex);
            return;
        }

        PasteRowsFromText(text);
    }

    /// <summary>Форматирует список строк в табулированный текст TSV для буфера обмена.</summary>
    public static string SerializeRowsToClipboardText(IEnumerable<SpecificationRowViewModel> rows)
    {
        var lines = new List<string>();
        foreach (var row in rows)
        {
            lines.Add(string.Join('\t',
                row.Format ?? string.Empty,
                row.Zone ?? string.Empty,
                row.Position ?? string.Empty,
                row.Designation ?? string.Empty,
                row.Name ?? string.Empty,
                row.Quantity ?? string.Empty,
                row.Note ?? string.Empty));
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Разбирает TSV-текст из буфера обмена (или Excel) в строки спецификации.</summary>
    public static List<SpecificationRowViewModel> ParseRowsFromClipboardText(string? text, SectionType defaultSection)
    {
        var parsed = new List<SpecificationRowViewModel>();
        if (string.IsNullOrWhiteSpace(text)) return parsed;

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) continue;
            var cols = rawLine.Split('\t');
            var row = cols.Length switch
            {
                >= 7 => SpecificationRowViewModel.CreateRow(cols[0].Trim(), cols[1].Trim(), cols[2].Trim(), cols[3].Trim(), cols[4].Trim(), cols[5].Trim(), cols[6].Trim(), defaultSection.GetRussianTitle()),
                >= 4 => SpecificationRowViewModel.CreateRow(string.Empty, string.Empty, string.Empty, cols[0].Trim(), cols[1].Trim(), cols[2].Trim(), cols[3].Trim(), defaultSection.GetRussianTitle()),
                3    => SpecificationRowViewModel.CreateRow(string.Empty, string.Empty, string.Empty, cols[0].Trim(), cols[1].Trim(), cols[2].Trim(), string.Empty, defaultSection.GetRussianTitle()),
                2    => SpecificationRowViewModel.CreateRow(string.Empty, string.Empty, string.Empty, cols[0].Trim(), cols[1].Trim(), "1", string.Empty, defaultSection.GetRussianTitle()),
                _    => SpecificationRowViewModel.CreateRow(string.Empty, string.Empty, string.Empty, string.Empty, cols[0].Trim(), "1", string.Empty, defaultSection.GetRussianTitle())
            };
            row.IsModified = true;
            parsed.Add(row);
        }

        return parsed;
    }

    /// <summary>Вставляет разобранные из текста строки после текущей выделенной строки за один шаг Undo.</summary>
    public int PasteRowsFromText(string? text)
    {
        var activeSection = ResolveActiveSection();
        var newRows = ParseRowsFromClipboardText(text, activeSection);
        if (newRows.Count == 0) return 0;

        PushUndoSnapshot();
        int insertIndex = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        if (insertIndex < 0 || insertIndex > Rows.Count)
        {
            insertIndex = Rows.Count;
        }

        foreach (var row in newRows)
        {
            AttachRow(row);
            Rows.Insert(insertIndex++, row);
        }

        SelectedRow = newRows[^1];
        RecomputeRowSections();
        NotifyRowsChanged();
        return newRows.Count;
    }

    private static List<SpecificationRowViewModel> NormalizeSectionSpacing(
        IReadOnlyList<SpecificationRowViewModel> sourceRows,
        int emptyLinesAfterHeader = 1,
        int emptyLinesBetweenSections = 1)
    {
        var afterHeaderCount = Math.Clamp(emptyLinesAfterHeader, 0, 5);
        var betweenSectionsCount = Math.Clamp(emptyLinesBetweenSections, 0, 5);

        // Между разделами и сразу после заголовка раздела поддерживается заданное число пустых строк;
        // пустые/резервные строки под замком сохраняются без удаления.
        var cleaned = new List<SpecificationRowViewModel>(sourceRows.Count);
        for (int i = 0; i < sourceRows.Count; i++)
        {
            var row = sourceRows[i];
            if (row.Kind == RowKind.Blank && !row.IsRowLocked)
            {
                continue;
            }

            if (row.IsSectionHeader)
            {
                if (cleaned.Count > 0 && cleaned[^1].Kind is not (RowKind.Blank or RowKind.Reserve))
                {
                    var prevSection = cleaned[^1].SectionType;
                    for (int b = 0; b < betweenSectionsCount; b++)
                    {
                        cleaned.Add(SpecificationRowViewModel.CreateBlank(prevSection));
                    }
                }

                cleaned.Add(row);

                var lockedBlanksAfterHeader = 0;
                for (int j = i + 1; j < sourceRows.Count && sourceRows[j].Kind == RowKind.Blank && sourceRows[j].IsRowLocked; j++)
                {
                    lockedBlanksAfterHeader++;
                }

                var missingAfterHeader = Math.Max(0, afterHeaderCount - lockedBlanksAfterHeader);
                for (int b = 0; b < missingAfterHeader; b++)
                {
                    cleaned.Add(SpecificationRowViewModel.CreateBlank(row.SectionType));
                }

                continue;
            }

            cleaned.Add(row);
        }

        return cleaned;
    }

    private List<SpecificationRowViewModel> SortRowsBySectionCore(IEnumerable<SpecificationRowViewModel> sourceRows)
    {
        var sortedList = new List<SpecificationRowViewModel>();
        var buffer = new List<SpecificationRowViewModel>();
        var currentSec = SectionType.Documentation;

        void FlushBuffer()
        {
            if (buffer.Count == 0) return;
            var paired = buffer.Select(r => (Vm: r, Core: r.ToCoreRow())).ToList();
            var sorted = _sortEngine.SortWithLockedPositions(currentSec, paired, x => x.Core);
            sortedList.AddRange(sorted.Select(x => x.Vm));
            buffer.Clear();
        }

        foreach (var row in sourceRows)
        {
            if (row.Kind == RowKind.Component)
            {
                currentSec = row.SectionType;
                buffer.Add(row);
            }
            else
            {
                FlushBuffer();
                sortedList.Add(row);
                if (row.IsSectionHeader)
                {
                    currentSec = row.SectionType;
                }
            }
        }

        FlushBuffer();
        return sortedList;
    }

    private void RenumberRowsCore(IEnumerable<SpecificationRowViewModel> targetRows)
    {
        var nextPos = 1;
        var sharedGroups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var currentSection = SectionType.Documentation;
        var batch = new List<SpecificationRowViewModel>();

        void FlushSection()
        {
            if (batch.Count == 0) return;
            var coreSection = new SpecificationSection(currentSection)
            {
                ReservePositions = batch.Count(r => r.IsReserveRow)
            };

            var map = new List<(SpecificationRowViewModel Vm, SpecificationRow Core)>(batch.Count);
            foreach (var vm in batch)
            {
                var core = vm.ToCoreRow();
                coreSection.Rows.Add(core);
                map.Add((vm, core));
            }

            nextPos = _numberingService.NumberSection(coreSection, nextPos, 1, null, sharedGroups);

            // Подавляем уведомления ContentEdited, чтобы автонумерация не сбрасывала стек изменений ячеек.
            _suppressCellNotifications = true;
            try
            {
                foreach (var (vm, core) in map)
                {
                    vm.Position = core.Position;
                }
            }
            finally
            {
                _suppressCellNotifications = false;
            }

            batch.Clear();
        }

        foreach (var row in targetRows)
        {
            if (row.IsSectionHeader)
            {
                FlushSection();
                currentSection = row.SectionType;
            }
            else
            {
                batch.Add(row);
            }
        }

        FlushSection();
    }

    public void ClearAllRows()
    {
        PushUndoSnapshot();
        foreach (var r in Rows) DetachRow(r);
        Rows.Clear();
        SelectedRow = null;
        NotifyRowsChanged();
    }

    /// <summary>
    /// Применяет результат слияния сборки SolidWorks (Smart Merge) в таблицу в один шаг Undo.
    /// </summary>
    public void ApplyMergedRows(IEnumerable<SpecificationRow> coreRows)
    {
        ArgumentNullException.ThrowIfNull(coreRows);
        PushUndoSnapshot();
        ReplaceAllRows(coreRows.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Загружает строки в таблицу из корневого документа <see cref="SpecificationDocument"/>.
    /// </summary>
    public void LoadFromDocument(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _undoStack.Clear();
        _redoStack.Clear();
        RaiseUndoRedoState();

        var flat = document.GetAllFlatRows();
        SetGroupConfigurationMode(document.FormType, document.Configurations);
        ReplaceAllRows(flat.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Записывает текущее содержимое таблицы обратно в <see cref="SpecificationDocument"/> (обновляя Sections и Pages).
    /// </summary>
    public void ExportToDocument(SpecificationDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        RecomputeRowSections();

        var flatCoreRows = Rows.Select(r => r.ToCoreRow()).ToList();
        document.Sections.Clear();

        SpecificationSection? activeSection = null;
        foreach (var coreRow in flatCoreRows)
        {
            if (coreRow.Kind == RowKind.VariableDataHeader)
            {
                activeSection = new SpecificationSection
                {
                    SectionType = SectionType.Kits,
                    IsVariableDataSection = true,
                    Title = string.IsNullOrWhiteSpace(coreRow.Name) ? "Переменные данные для исполнений" : coreRow.Name
                };
                document.Sections.Add(activeSection);
            }
            else if (coreRow.Kind == RowKind.SectionHeader)
            {
                if (activeSection?.IsVariableDataSection == true)
                {
                    activeSection.Rows.Add(coreRow);
                }
                else
                {
                    activeSection = document.GetOrCreateSection(coreRow.Section);
                    if (!string.IsNullOrWhiteSpace(coreRow.Name))
                    {
                        activeSection.Title = coreRow.Name;
                    }
                }
            }
            else if (coreRow.Kind is RowKind.Component or RowKind.WrappedContinuation or RowKind.ConfigurationHeader)
            {
                activeSection ??= document.GetOrCreateSection(coreRow.Section);
                activeSection.Rows.Add(coreRow);
            }
        }

        document.AutoWrapText = _formattingSettings.AutoWrapText;
        document.Pagination = new PaginationSettings
        {
            EmptyLinesAfterHeader     = _paginationSettings.EmptyLinesAfterHeader,
            EmptyLinesBetweenSections = _paginationSettings.EmptyLinesBetweenSections,
            MaxLinesFirstPage         = _paginationSettings.MaxLinesFirstPage,
            MaxLinesSubsequentPages   = _paginationSettings.MaxLinesSubsequentPages,
            ReservePositionsPerSection = new Dictionary<string, int>(_paginationSettings.ReservePositionsPerSection, StringComparer.OrdinalIgnoreCase)
        };
        document.ReservePositionsBySection.Clear();
        foreach (var pair in _paginationSettings.ReservePositionsPerSection)
        {
            if (Enum.TryParse<SectionType>(pair.Key, ignoreCase: true, out var sec))
            {
                document.ReservePositionsBySection[sec] = Math.Max(0, pair.Value);
            }
        }

        var pagination = new PaginationEngine(document.Pagination);
        document.Pages = pagination.PaginateFlatRows(flatCoreRows, document.Stamp);
        document.Stamp.SheetNumber = 1;
        document.Stamp.TotalSheets = document.Pages.Count;
    }

    /// <summary>
    /// Находит первую строку указанного раздела для навигации из левого дерева документа.
    /// </summary>
    public SpecificationRowViewModel? FindSectionHeaderRow(SectionType sectionType) =>
        Rows.FirstOrDefault(r => r.IsSectionHeader && r.SectionType == sectionType)
        ?? Rows.FirstOrDefault(r => r.SectionType == sectionType);

    private SectionType ResolveActiveSection()
    {
        if (SelectedRow != null)
        {
            return SelectedRow.SectionType;
        }

        return Rows.LastOrDefault()?.SectionType ?? SectionType.Parts;
    }

    private void RecomputeRowSections()
    {
        var current = Rows.FirstOrDefault() is { IsSectionHeader: false } firstRow
            ? firstRow.SectionType
            : SectionType.Documentation;
        foreach (var row in Rows)
        {
            if (row.Kind == RowKind.SectionHeader)
            {
                if (SectionTypeExtensions.TryParseSection(row.Name, out var parsed))
                {
                    row.SectionType = parsed;
                }

                current = row.SectionType;
            }
            else if (row.IsSectionHeader)
            {
                current = row.SectionType;
            }
            else
            {
                row.SectionType = current;
            }
        }
    }

    private void InsertAtSelected(SpecificationRowViewModel newRow)
    {
        AttachRow(newRow);
        int insertIndex = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        if (insertIndex < 0 || insertIndex > Rows.Count)
        {
            insertIndex = Rows.Count;
        }

        Rows.Insert(insertIndex, newRow);
        SelectedRow = newRow;
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    private void RestoreSnapshot(List<SpecificationRowViewModel> snapshot)
    {
        ReplaceAllRows(snapshot.Select(r => r.Clone()).ToList());
    }

    private void ReplaceAllRows(List<SpecificationRowViewModel> newRows)
    {
        foreach (var old in Rows) DetachRow(old);
        Rows.Clear();
        foreach (var item in newRows)
        {
            AttachRow(item);
            Rows.Add(item);
        }

        SelectedRow = Rows.FirstOrDefault(r => r.Kind == RowKind.Component) ?? Rows.FirstOrDefault();
        NotifyRowsChanged();
    }

    private void AttachRow(SpecificationRowViewModel row) => row.ContentEdited += OnRowContentEdited;
    private void DetachRow(SpecificationRowViewModel row) => row.ContentEdited -= OnRowContentEdited;

    private void OnRowContentEdited(object? sender, EventArgs e)
    {
        if (_suppressCellNotifications) return;
        RecomputeRowSections();
        OnPropertyChanged(nameof(SelectedPositionInfo));
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateRowNumbers()
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            Rows[i].RowNumber = i + 1;
        }

        OnPropertyChanged(nameof(TotalRowsCount));
    }

    public void NotifyDocumentModified() => NotifyRowsChanged();

    private void NotifyRowsChanged()
    {
        RecomputeRowSections();
        UpdateRowNumbers();
        RaiseCommandStates();
        if (IsSearchOpen)
        {
            UpdateSearchMatches(scrollToFirst: false);
        }
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool CanOpenSelectedCadFile() =>
        SelectedRow != null && !string.IsNullOrWhiteSpace(SelectedRow.CadFilePath);

    private void OpenSelectedModel()
    {
        if (!CadFileLauncher.TryOpenModel(SelectedRow?.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            Views.ThemedMessageDialog.Show(err, "SW-Specification", Views.ThemedMessageButtons.Ok, Views.ThemedMessageKind.Warning);
        }
    }

    private void OpenSelectedDrawing()
    {
        if (!CadFileLauncher.TryOpenDrawing(SelectedRow?.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            Views.ThemedMessageDialog.Show(err, "SW-Specification", Views.ThemedMessageButtons.Ok, Views.ThemedMessageKind.Warning);
        }
    }

    private void RevealSelectedFile()
    {
        if (!CadFileLauncher.TryRevealInExplorer(SelectedRow?.CadFilePath, out _, out var err) && !string.IsNullOrWhiteSpace(err))
        {
            Views.ThemedMessageDialog.Show(err, "SW-Specification", Views.ThemedMessageButtons.Ok, Views.ThemedMessageKind.Warning);
        }
    }

    private void RaiseCommandStates()
    {
        (InsertManualBreakCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DeleteRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DuplicateRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowUpCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowDownCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveSelectedToSectionCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CopyRowsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (TogglePositionLockCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (TogglePageBreakCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MergeDocumentationRowsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenSelectedModelCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenSelectedDrawingCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RevealSelectedFileCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void RaiseUndoRedoState()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RedoCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }
}
