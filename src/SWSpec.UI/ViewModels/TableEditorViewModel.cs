using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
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
    private string _designation = string.Empty;
    private string _name = string.Empty;
    private string _quantity = string.Empty;
    private string _unit = string.Empty;
    private string _note = string.Empty;
    private string _section = "Детали";
    private string _cadFilePath = string.Empty;
    private string _cadConfiguration = string.Empty;
    private string _wrapBreaksRaw = string.Empty;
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
        IsModified = true;
        ContentEdited?.Invoke(this, EventArgs.Empty);
    }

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
        _designation        = _designation,
        _name               = _name,
        _quantity           = _quantity,
        _unit               = _unit,
        _note               = _note,
        _section            = _section,
        _cadFilePath        = _cadFilePath,
        _cadConfiguration   = _cadConfiguration,
        _wrapBreaksRaw      = _wrapBreaksRaw,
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
            Designation        = Designation,
            Name               = Name,
            Quantity           = Quantity,
            NumericQuantity    = numQty,
            Unit               = Unit,
            Note               = Note,
            CadFilePath        = CadFilePath,
            CadConfiguration   = CadConfiguration,
            WrapBreaksRaw      = WrapBreaksRaw,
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
            _designation        = row.Designation ?? string.Empty,
            _name               = row.Name ?? string.Empty,
            _quantity           = row.Quantity ?? string.Empty,
            _unit               = row.Unit ?? string.Empty,
            _note               = row.Note ?? string.Empty,
            _cadFilePath        = row.CadFilePath ?? string.Empty,
            _cadConfiguration   = row.CadConfiguration ?? string.Empty,
            _wrapBreaksRaw      = row.WrapBreaksRaw ?? string.Empty,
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

    public TableEditorViewModel()
    {
        Rows = new ObservableCollection<SpecificationRowViewModel>();

        InsertRowCommand          = new RelayCommand(InsertRow);
        DeleteRowCommand          = new RelayCommand(DeleteSelectedRow, () => SelectedRow != null);
        DuplicateRowCommand       = new RelayCommand(DuplicateSelectedRow, () => SelectedRow != null);
        MoveRowUpCommand          = new RelayCommand(MoveSelectedRowUp, CanMoveRowUp);
        MoveRowDownCommand        = new RelayCommand(MoveSelectedRowDown, CanMoveRowDown);
        AddSectionHeaderCommand    = new RelayCommand(AddSectionHeaderByParameter);
        AddBlankRowCommand         = new RelayCommand(AddBlankRow);
        AddReserveRowCommand       = new RelayCommand(AddReserveRow);
        ToggleRowLockCommand       = new RelayCommand(ToggleRowLock);
        TogglePositionLockCommand  = new RelayCommand(TogglePositionLockOnSelectedRow, () => SelectedRow != null && SelectedRow.Kind == RowKind.Component);
        OpenSelectedModelCommand   = new RelayCommand(OpenSelectedModel, CanOpenSelectedCadFile);
        OpenSelectedDrawingCommand = new RelayCommand(OpenSelectedDrawing, CanOpenSelectedCadFile);
        RevealSelectedFileCommand  = new RelayCommand(RevealSelectedFile, CanOpenSelectedCadFile);
        SortAllSectionsCommand     = new RelayCommand(SortAllSections);
        WrapLongLinesCommand       = new RelayCommand(WrapLongLines);
        RenumberCommand            = new RelayCommand(RenumberPositions);
        FormatSpecificationCommand = new RelayCommand(FormatSpecification);
        UndoCommand               = new RelayCommand(Undo, () => CanUndo);
        RedoCommand               = new RelayCommand(Redo, () => CanRedo);
        ClearAllCommand           = new RelayCommand(ClearAllRows);
    }

    public event EventHandler? RowsChanged;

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
                return loc.Format("Table.SelectedSectionFmt", isRu ? "Раздел: {0}" : "Section: {0}", SelectedRow.Name);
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
    public void RefreshLanguage() => OnPropertyChanged(nameof(SelectedPositionInfo));

    public int TotalRowsCount => Rows.Count;

    public ICommand InsertRowCommand { get; }
    public ICommand DeleteRowCommand { get; }
    public ICommand DuplicateRowCommand { get; }
    public ICommand MoveRowUpCommand { get; }
    public ICommand MoveRowDownCommand { get; }
    public ICommand AddSectionHeaderCommand { get; }
    public ICommand AddBlankRowCommand { get; }
    public ICommand AddReserveRowCommand { get; }
    public ICommand ToggleRowLockCommand { get; }
    public ICommand TogglePositionLockCommand { get; }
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
    }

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
        var newRow = SpecificationRowViewModel.CreateRow(defaultFmt, "", "", "", "", "1", "", targetSection.GetRussianTitle(), isLinked: false);
        InsertAtSelected(newRow);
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

    /// <summary>Удаляет выделенную строку таблицы.</summary>
    public void DeleteSelectedRow()
    {
        if (SelectedRow == null) return;
        PushUndoSnapshot();

        int index = Rows.IndexOf(SelectedRow);
        DetachRow(SelectedRow);
        Rows.Remove(SelectedRow);

        SelectedRow = Rows.Count > 0 ? Rows[Math.Min(index, Rows.Count - 1)] : null;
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

    /// <summary>Вставляет заголовок указанного раздела ЕСКД после текущей строки.</summary>
    public void AddSectionHeaderByParameter(object? parameter)
    {
        PushUndoSnapshot();
        var secType = parameter switch
        {
            SectionType st => st,
            string s when SectionTypeExtensions.TryParseSection(s, out var parsed) => parsed,
            _ => SectionType.Parts
        };

        var header = SpecificationRowViewModel.CreateHeader(secType);
        InsertAtSelected(header);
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

    /// <summary>Переключает защиту строки замком (<c>IsRowLocked</c>) от автоочистки и автонумерации.</summary>
    public void ToggleRowLock(object? parameter)
    {
        var target = parameter as SpecificationRowViewModel ?? SelectedRow;
        if (target == null) return;
        PushUndoSnapshot();
        target.IsRowLocked = !target.IsRowLocked;
        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
    }

    /// <summary>Переключает фиксацию номера позиции для выделенной строки компонента.</summary>
    public void TogglePositionLockOnSelectedRow()
    {
        if (SelectedRow == null || SelectedRow.Kind != RowKind.Component) return;
        PushUndoSnapshot();
        SelectedRow.IsPositionLocked = !SelectedRow.IsPositionLocked;
        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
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
        var expanded = _formattingSettings.AutoWrapText
            ? _wrappingService.ExpandWrappedRows(coreAfterNum, _blankDimensions)
            : coreAfterNum;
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

    private static string JoinTrimmedSegment(string existing, string continuation) =>
        string.IsNullOrWhiteSpace(existing)
            ? continuation.Trim()
            : $"{existing.Trim()} {continuation.Trim()}";

    private static List<SpecificationRowViewModel> CollapseWrappedContinuations(IEnumerable<SpecificationRowViewModel> sourceRows)
    {
        var result = new List<SpecificationRowViewModel>();
        foreach (var row in sourceRows)
        {
            if (row.Kind == RowKind.WrappedContinuation && result.Count > 0 && result[^1].Kind == RowKind.Component)
            {
                var parent = result[^1];
                if (!string.IsNullOrWhiteSpace(row.Designation))
                {
                    parent.Designation = JoinTrimmedSegment(parent.Designation, row.Designation);
                }

                if (!string.IsNullOrWhiteSpace(row.Name))
                {
                    parent.Name = JoinTrimmedSegment(parent.Name, row.Name);
                }

                if (!string.IsNullOrWhiteSpace(row.Note))
                {
                    parent.Note = JoinTrimmedSegment(parent.Note, row.Note);
                }
            }
            else
            {
                result.Add(row);
            }
        }

        return result;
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
            if (coreRow.Kind == RowKind.SectionHeader)
            {
                activeSection = document.GetOrCreateSection(coreRow.Section);
                if (!string.IsNullOrWhiteSpace(coreRow.Name))
                {
                    activeSection.Title = coreRow.Name;
                }
            }
            else if (coreRow.Kind is RowKind.Component or RowKind.WrappedContinuation or RowKind.ConfigurationHeader or RowKind.VariableDataHeader)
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
        var current = SectionType.Documentation;
        foreach (var row in Rows)
        {
            if (row.IsSectionHeader)
            {
                if (SectionTypeExtensions.TryParseSection(row.Name, out var parsed))
                {
                    row.SectionType = parsed;
                }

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
        UpdateRowNumbers();
        RaiseCommandStates();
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
        (DeleteRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DuplicateRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowUpCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowDownCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (TogglePositionLockCommand as RelayCommand)?.RaiseCanExecuteChanged();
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
