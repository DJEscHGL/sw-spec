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
    private readonly SortEngine _sortEngine = new();
    private readonly TextWrappingService _wrappingService = new();
    private readonly PositionNumberingService _numberingService = new();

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
        SortAllSectionsCommand     = new RelayCommand(SortAllSections);
        WrapLongLinesCommand       = new RelayCommand(WrapLongLines);
        RenumberCommand            = new RelayCommand(RenumberPositions);
        FormatSpecificationCommand = new RelayCommand(FormatSpecification);
        UndoCommand               = new RelayCommand(Undo, () => CanUndo);
        RedoCommand               = new RelayCommand(Redo, () => CanRedo);
        ClearAllCommand           = new RelayCommand(ClearAllRows);

        LoadSampleData();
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
            if (SelectedRow == null) return "Строка не выбрана";
            if (SelectedRow.IsSectionHeader) return $"Раздел: {SelectedRow.Name}";
            if (SelectedRow.IsReserveRow) return $"Резервная строка ({SelectedRow.Section})";
            if (SelectedRow.IsBlankRow) return "Пустая строка";
            if (SelectedRow.IsContinuationRow) return $"Продолжение: {SelectedRow.Name}";
            var posText = string.IsNullOrWhiteSpace(SelectedRow.Position) ? "б/н" : $"Поз. {SelectedRow.Position}";
            var lockMark = SelectedRow.IsPositionLocked ? " [фикс.]" : string.Empty;
            return $"{posText}{lockMark} — {SelectedRow.Name}";
        }
    }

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
    public ICommand SortAllSectionsCommand { get; }
    public ICommand WrapLongLinesCommand { get; }
    public ICommand RenumberCommand { get; }
    public ICommand FormatSpecificationCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand ClearAllCommand { get; }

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

    public void Undo()
    {
        if (!CanUndo) return;
        _redoStack.Push(Rows.Select(r => r.Clone()).ToList());
        RestoreSnapshot(_undoStack.Pop());
        RaiseUndoRedoState();
    }

    public void Redo()
    {
        if (!CanRedo) return;
        _undoStack.Push(Rows.Select(r => r.Clone()).ToList());
        RestoreSnapshot(_redoStack.Pop());
        RaiseUndoRedoState();
    }

    public void InsertRow()
    {
        PushUndoSnapshot();
        var targetSection = ResolveActiveSection();
        var defaultFmt = targetSection is SectionType.Parts or SectionType.AssemblyUnits ? "А4" : string.Empty;
        var newRow = SpecificationRowViewModel.CreateRow(defaultFmt, "", "", "", "", "1", "", targetSection.GetRussianTitle(), isLinked: false);
        InsertAtSelected(newRow);
    }

    public void DuplicateSelectedRow()
    {
        if (SelectedRow == null) return;
        PushUndoSnapshot();
        var copy = SelectedRow.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.IsModified = true;
        InsertAtSelected(copy);
    }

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

    public void MoveSelectedRowUp()
    {
        if (!CanMoveRowUp() || SelectedRow == null) return;
        PushUndoSnapshot();
        int index = Rows.IndexOf(SelectedRow);
        Rows.Move(index, index - 1);
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    private bool CanMoveRowUp() => SelectedRow != null && Rows.IndexOf(SelectedRow) > 0;

    public void MoveSelectedRowDown()
    {
        if (!CanMoveRowDown() || SelectedRow == null) return;
        PushUndoSnapshot();
        int index = Rows.IndexOf(SelectedRow);
        Rows.Move(index, index + 1);
        RecomputeRowSections();
        NotifyRowsChanged();
    }

    private bool CanMoveRowDown() => SelectedRow != null && Rows.IndexOf(SelectedRow) < Rows.Count - 1;

    public void AddSectionHeader() => AddSectionHeaderByParameter(SectionType.Parts);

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

    public void AddBlankRow()
    {
        PushUndoSnapshot();
        var blank = SpecificationRowViewModel.CreateBlank(ResolveActiveSection());
        blank.IsRowLocked = true; // Вручную добавленная пустая строка автоматически защищается замком от автоудаления
        InsertAtSelected(blank);
    }

    public void AddReserveRow()
    {
        PushUndoSnapshot();
        var reserve = SpecificationRowViewModel.CreateReserve(ResolveActiveSection());
        InsertAtSelected(reserve);
    }

    public void ToggleRowLock(object? parameter)
    {
        var target = parameter as SpecificationRowViewModel ?? SelectedRow;
        if (target == null) return;
        PushUndoSnapshot();
        target.IsRowLocked = !target.IsRowLocked;
        OnPropertyChanged(nameof(SelectedPositionInfo));
        NotifyRowsChanged();
    }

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
    /// 1) Объединение ранее перенесенных строк-продолжений (для идемпотентности);
    /// 2) Сортировка по обозначению и правилам ГОСТ 2.106 внутри каждого раздела;
    /// 3) Сквозная перенумерация позиций (с пропуском «Документации», резервами, #, |N);
    /// 4) Автоперенос длинных наименований/обозначений на несколько строк по ГОСТ 2.304.
    /// </summary>
    public void FormatSpecification()
    {
        PushUndoSnapshot();
        RecomputeRowSections();

        // Шаг 0: Склеиваем ранее перенесенные WrappedContinuation обратно к родительским строкам
        var unwrapped = new List<SpecificationRowViewModel>();
        foreach (var row in Rows)
        {
            if (row.Kind == RowKind.WrappedContinuation && unwrapped.Count > 0 && unwrapped[^1].Kind == RowKind.Component)
            {
                var parent = unwrapped[^1];
                if (!string.IsNullOrWhiteSpace(row.Designation))
                {
                    parent.Designation = string.IsNullOrWhiteSpace(parent.Designation)
                        ? row.Designation.Trim()
                        : $"{parent.Designation.Trim()} {row.Designation.Trim()}";
                }

                if (!string.IsNullOrWhiteSpace(row.Name))
                {
                    parent.Name = string.IsNullOrWhiteSpace(parent.Name)
                        ? row.Name.Trim()
                        : $"{parent.Name.Trim()} {row.Name.Trim()}";
                }

                if (!string.IsNullOrWhiteSpace(row.Note))
                {
                    parent.Note = string.IsNullOrWhiteSpace(parent.Note)
                        ? row.Note.Trim()
                        : $"{parent.Note.Trim()} {row.Note.Trim()}";
                }
            }
            else
            {
                unwrapped.Add(row);
            }
        }

        // Шаг 1: Удаляем лишние незаблокированные пустые строки и нормализуем отступы разделов по ГОСТ 2.106
        // (1 пустая после заголовка раздела, 1 пустая перед следующим разделом; заблокированные замком пустые строки и резервы сохраняются!)
        var cleaned = new List<SpecificationRowViewModel>();
        for (int i = 0; i < unwrapped.Count; i++)
        {
            var row = unwrapped[i];
            if (row.Kind == RowKind.Blank && !row.IsRowLocked)
            {
                // Незаблокированные пустые строки пересоздаются строго по правилам ниже
                continue;
            }

            if (row.IsSectionHeader)
            {
                // Перед новым разделом (если это не начало таблицы) добавляем 1 пустую строку, если перед ним нет пустой/резервной
                if (cleaned.Count > 0 && cleaned[^1].Kind is not (RowKind.Blank or RowKind.Reserve))
                {
                    cleaned.Add(SpecificationRowViewModel.CreateBlank(cleaned[^1].SectionType));
                }

                cleaned.Add(row);

                // После заголовка раздела добавляем 1 стандартную пустую строку, если следующая непустая/заблокированная не идет уже как пустая
                var nextIsLockedBlank = (i + 1 < unwrapped.Count) && unwrapped[i + 1].Kind == RowKind.Blank && unwrapped[i + 1].IsRowLocked;
                if (!nextIsLockedBlank)
                {
                    cleaned.Add(SpecificationRowViewModel.CreateBlank(row.SectionType));
                }

                continue;
            }

            cleaned.Add(row);
        }

        // Шаг 2: Сортировка по обозначению и правилам ГОСТ 2.106 внутри каждого раздела
        var sortedList = new List<SpecificationRowViewModel>();
        var sortBuffer = new List<SpecificationRowViewModel>();
        var currentSec = SectionType.Documentation;

        void FlushSort()
        {
            if (sortBuffer.Count == 0) return;
            var paired = sortBuffer.Select(r => (Vm: r, Core: r.ToCoreRow())).ToList();
            var comparer = _sortEngine.CreateRowComparer(currentSec);
            paired.Sort((a, b) => comparer.Compare(a.Core, b.Core));
            sortedList.AddRange(paired.Select(x => x.Vm));
            sortBuffer.Clear();
        }

        foreach (var row in cleaned)
        {
            if (row.Kind == RowKind.Component)
            {
                currentSec = row.SectionType;
                sortBuffer.Add(row);
            }
            else
            {
                FlushSort();
                sortedList.Add(row);
                if (row.IsSectionHeader) currentSec = row.SectionType;
            }
        }

        FlushSort();

        // Шаг 2: Сквозная перенумерация позиций
        var nextPos = 1;
        var sharedGroups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var numSec = SectionType.Documentation;
        var numBatch = new List<SpecificationRowViewModel>();

        void FlushNumbering()
        {
            if (numBatch.Count == 0) return;
            var coreSection = new SpecificationSection(numSec)
            {
                ReservePositions = numBatch.Count(r => r.IsReserveRow)
            };
            var map = new List<(SpecificationRowViewModel Vm, SpecificationRow Core)>();
            foreach (var vm in numBatch)
            {
                var core = vm.ToCoreRow();
                coreSection.Rows.Add(core);
                map.Add((vm, core));
            }

            nextPos = _numberingService.NumberSection(coreSection, nextPos, 1, null, sharedGroups);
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

            numBatch.Clear();
        }

        foreach (var row in sortedList)
        {
            if (row.IsSectionHeader)
            {
                FlushNumbering();
                numSec = row.SectionType;
            }
            else
            {
                numBatch.Add(row);
            }
        }

        FlushNumbering();

        // Шаг 3: Автоперенос длинных наименований/обозначений/примечаний на несколько строк
        var coreAfterNum = sortedList.Select(r => r.ToCoreRow()).ToList();
        var expanded = _wrappingService.ExpandWrappedRows(coreAfterNum, BlankDimensionsConfig.CreateDefault());
        ReplaceAllRows(expanded.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Сортирует строки компонентов внутри каждого раздела по правилам ГОСТ 2.106 (<see cref="SortEngine"/>).
    /// </summary>
    public void SortAllSections()
    {
        PushUndoSnapshot();
        RecomputeRowSections();

        var rebuilt = new List<SpecificationRowViewModel>();
        var currentBuffer = new List<SpecificationRowViewModel>();
        var currentSec = SectionType.Documentation;

        void FlushBuffer()
        {
            if (currentBuffer.Count == 0) return;
            var coreRows = currentBuffer.Select(r => (Vm: r, Core: r.ToCoreRow())).ToList();
            var comparer = _sortEngine.CreateRowComparer(currentSec);
            coreRows.Sort((a, b) => comparer.Compare(a.Core, b.Core));
            rebuilt.AddRange(coreRows.Select(x => x.Vm));
            currentBuffer.Clear();
        }

        foreach (var row in Rows)
        {
            if (row.Kind == RowKind.Component)
            {
                currentSec = row.SectionType;
                currentBuffer.Add(row);
            }
            else
            {
                FlushBuffer();
                rebuilt.Add(row);
                if (row.IsSectionHeader)
                {
                    currentSec = row.SectionType;
                }
            }
        }

        FlushBuffer();
        ReplaceAllRows(rebuilt);
    }

    /// <summary>
    /// Автоматически переносит длинные строки граф «Обозначение», «Наименование», «Примечание» по ГОСТ 2.304.
    /// </summary>
    public void WrapLongLines()
    {
        PushUndoSnapshot();
        var coreRows = Rows.Select(r => r.ToCoreRow()).ToList();
        var expanded = _wrappingService.ExpandWrappedRows(coreRows, BlankDimensionsConfig.CreateDefault());
        ReplaceAllRows(expanded.Select(SpecificationRowViewModel.FromCoreRow).ToList());
    }

    /// <summary>
    /// Перенумеровывает позиции через <see cref="PositionNumberingService"/> (пропуск «Документации», резервы, #, |N).
    /// </summary>
    public void RenumberPositions()
    {
        PushUndoSnapshot();
        RecomputeRowSections();

        var nextPos = 1;
        var sharedGroups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var currentSection = SectionType.Documentation;
        var sectionBatch = new List<SpecificationRowViewModel>();

        void FlushSection()
        {
            if (sectionBatch.Count == 0) return;
            var coreSection = new SpecificationSection(currentSection)
            {
                ReservePositions = sectionBatch.Count(r => r.IsReserveRow)
            };

            var map = new List<(SpecificationRowViewModel Vm, SpecificationRow Core)>();
            foreach (var vm in sectionBatch)
            {
                var core = vm.ToCoreRow();
                coreSection.Rows.Add(core);
                map.Add((vm, core));
            }

            nextPos = _numberingService.NumberSection(coreSection, nextPos, 1, null, sharedGroups);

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

            sectionBatch.Clear();
        }

        foreach (var row in Rows)
        {
            if (row.IsSectionHeader)
            {
                FlushSection();
                currentSection = row.SectionType;
            }
            else
            {
                sectionBatch.Add(row);
            }
        }

        FlushSection();
        NotifyRowsChanged();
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

    private void RaiseCommandStates()
    {
        (DeleteRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DuplicateRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowUpCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (MoveRowDownCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (TogglePositionLockCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void RaiseUndoRedoState()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        (UndoCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RedoCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void LoadSampleData()
    {
        var sample = new List<SpecificationRowViewModel>
        {
            SpecificationRowViewModel.CreateHeader(SectionType.Documentation),
            SpecificationRowViewModel.CreateBlank(SectionType.Documentation),
            SpecificationRowViewModel.CreateRow("", "", "", "АБВГ.301182.001СБ", "Сборочный чертеж", "", "", "Документация"),
            SpecificationRowViewModel.CreateBlank(SectionType.Documentation),

            SpecificationRowViewModel.CreateHeader(SectionType.AssemblyUnits),
            SpecificationRowViewModel.CreateBlank(SectionType.AssemblyUnits),
            SpecificationRowViewModel.CreateRow("А4", "", "1", "АБВГ.301182.010", "Рукоятка", "1", "", "Сборочные единицы"),
            SpecificationRowViewModel.CreateBlank(SectionType.AssemblyUnits),

            SpecificationRowViewModel.CreateHeader(SectionType.Parts),
            SpecificationRowViewModel.CreateBlank(SectionType.Parts),
            SpecificationRowViewModel.CreateRow("А4", "", "2", "АБВГ.713141.001", "Вилка наружная", "1", "", "Детали"),
            SpecificationRowViewModel.CreateRow("А4", "", "3", "АБВГ.713141.002", "Вилка внутренняя", "1", "", "Детали"),
            SpecificationRowViewModel.CreateRow("БЧ", "", "4", "АБВГ.715112.003", "Ось", "2", "", "Детали"),
            SpecificationRowViewModel.CreateBlank(SectionType.Parts),

            SpecificationRowViewModel.CreateHeader(SectionType.StandardProducts),
            SpecificationRowViewModel.CreateBlank(SectionType.StandardProducts),
            SpecificationRowViewModel.CreateRow("", "", "5", "", "Болт М8х25 ГОСТ 7805-70", "4", "", "Стандартные изделия"),
            SpecificationRowViewModel.CreateRow("", "", "6", "", "Шайба 8 ГОСТ 11371-78", "4", "", "Стандартные изделия"),
            SpecificationRowViewModel.CreateBlank(SectionType.StandardProducts),

            SpecificationRowViewModel.CreateHeader(SectionType.Materials),
            SpecificationRowViewModel.CreateBlank(SectionType.Materials),
            SpecificationRowViewModel.CreateRow("", "", "7", "", "Сталь 45 ГОСТ 1050-88", "", "1.2 кг", "Материалы")
        };

        ReplaceAllRows(sample);
    }
}
