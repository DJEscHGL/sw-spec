using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Представляет отдельную строку таблицы спецификации по ГОСТ 2.106.
/// Поддерживает обычные строки компонентов, строки-заголовки разделов и пустые резервные строки.
/// </summary>
public class SpecificationRowViewModel : ViewModelBase
{
    private string _format = string.Empty;
    private string _zone = string.Empty;
    private string _position = string.Empty;
    private string _designation = string.Empty;
    private string _name = string.Empty;
    private string _quantity = string.Empty;
    private string _note = string.Empty;
    private string _section = string.Empty;
    private bool _isSectionHeader;
    private bool _isBlankRow;
    private bool _isModified;
    private bool _isSelected;
    private bool _isSolidWorksLinked;
    private int _rowNumber;

    /// <summary>
    /// Номер строки по порядку в таблице.
    /// </summary>
    public int RowNumber
    {
        get => _rowNumber;
        set => SetField(ref _rowNumber, value);
    }

    /// <summary>
    /// Графа 1: «Формат» (например, "A4", "A3", "БЧ", "*").
    /// </summary>
    public string Format
    {
        get => _format;
        set => SetField(ref _format, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 2: «Зона» (обозначение зоны чертежа по ГОСТ 2.104).
    /// </summary>
    public string Zone
    {
        get => _zone;
        set => SetField(ref _zone, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 3: «Поз.» (порядковый номер позиции в спецификации).
    /// </summary>
    public string Position
    {
        get => _position;
        set => SetField(ref _position, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 4: «Обозначение» (децимальный номер документа, детали или сборочной единицы).
    /// </summary>
    public string Designation
    {
        get => _designation;
        set => SetField(ref _designation, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 5: «Наименование» (наименование изделия или заголовок документа/стандарта).
    /// </summary>
    public string Name
    {
        get => _name;
        set => SetField(ref _name, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 6: «Кол.» (количество единиц на сборку).
    /// </summary>
    public string Quantity
    {
        get => _quantity;
        set => SetField(ref _quantity, value, () => IsModified = true);
    }

    /// <summary>
    /// Графа 7: «Примеч.» (дополнительные сведения: масса, длина, покупное и т.п.).
    /// </summary>
    public string Note
    {
        get => _note;
        set => SetField(ref _note, value, () => IsModified = true);
    }

    /// <summary>
    /// Наименование раздела ЕСКД, к которому относится строка.
    /// </summary>
    public string Section
    {
        get => _section;
        set => SetField(ref _section, value);
    }

    /// <summary>
    /// Флаг, указывающий, что строка является заголовком раздела (выделяется подчеркиванием/жирным шрифтом).
    /// </summary>
    public bool IsSectionHeader
    {
        get => _isSectionHeader;
        set => SetField(ref _isSectionHeader, value);
    }

    /// <summary>
    /// Флаг пустой разделительной строки по ГОСТ 2.106.
    /// </summary>
    public bool IsBlankRow
    {
        get => _isBlankRow;
        set => SetField(ref _isBlankRow, value);
    }

    /// <summary>
    /// Флаг изменений пользователем.
    /// </summary>
    public bool IsModified
    {
        get => _isModified;
        set => SetField(ref _isModified, value);
    }

    /// <summary>
    /// Флаг выбора строки в интерфейсе.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    /// <summary>
    /// Флаг привязки к активной детали/компоненту SolidWorks.
    /// </summary>
    public bool IsSolidWorksLinked
    {
        get => _isSolidWorksLinked;
        set => SetField(ref _isSolidWorksLinked, value);
    }

    /// <summary>
    /// Создает заголовок раздела спецификации.
    /// </summary>
    public static SpecificationRowViewModel CreateHeader(string sectionName)
    {
        return new SpecificationRowViewModel
        {
            Section = sectionName,
            Name = sectionName,
            IsSectionHeader = true
        };
    }

    /// <summary>
    /// Создает пустую разделительную строку.
    /// </summary>
    public static SpecificationRowViewModel CreateBlank(string sectionName = "")
    {
        return new SpecificationRowViewModel
        {
            Section = sectionName,
            IsBlankRow = true
        };
    }

    /// <summary>
    /// Создает строку компонента спецификации.
    /// </summary>
    public static SpecificationRowViewModel CreateRow(
        string format,
        string zone,
        string position,
        string designation,
        string name,
        string quantity,
        string note,
        string section,
        bool isLinked = true)
    {
        return new SpecificationRowViewModel
        {
            Format = format,
            Zone = zone,
            Position = position,
            Designation = designation,
            Name = name,
            Quantity = quantity,
            Note = note,
            Section = section,
            IsSolidWorksLinked = isLinked
        };
    }
}

/// <summary>
/// ViewModel для табличного редактора спецификации: управление строками, редактирование ячеек, вставка и удаление.
/// </summary>
public class TableEditorViewModel : ViewModelBase
{
    private SpecificationRowViewModel? _selectedRow;
    private int _selectedIndex = -1;
    private bool _isCellEditing;

    public TableEditorViewModel()
    {
        Rows = new ObservableCollection<SpecificationRowViewModel>();

        // Команды управления таблицей
        InsertRowCommand = new RelayCommand(InsertRow, () => true);
        DeleteRowCommand = new RelayCommand(DeleteSelectedRow, () => SelectedRow != null);
        MoveRowUpCommand = new RelayCommand(MoveSelectedRowUp, CanMoveRowUp);
        MoveRowDownCommand = new RelayCommand(MoveSelectedRowDown, CanMoveRowDown);
        AddSectionHeaderCommand = new RelayCommand(AddSectionHeader);
        AddBlankRowCommand = new RelayCommand(AddBlankRow);
        RenumberCommand = new RelayCommand(RenumberPositions);
        ClearAllCommand = new RelayCommand(ClearAllRows);

        LoadSampleData();
    }

    /// <summary>
    /// Событие изменения набора строк таблицы для синхронизации с деревом и предпросмотром.
    /// </summary>
    public event EventHandler? RowsChanged;

    /// <summary>
    /// Коллекция строк спецификации (компоненты, заголовки разделов, пустые строки).
    /// </summary>
    public ObservableCollection<SpecificationRowViewModel> Rows { get; }

    /// <summary>
    /// Текущая выбранная строка в таблице.
    /// </summary>
    public SpecificationRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetField(ref _selectedRow, value))
            {
                OnPropertyChanged(nameof(HasSelectedRow));
                OnPropertyChanged(nameof(SelectedPositionInfo));
                (DeleteRowCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (MoveRowUpCommand as RelayCommand)?.RaiseCanExecuteChanged();
                (MoveRowDownCommand as RelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Индекс выбранной строки в таблице.
    /// </summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SetField(ref _selectedIndex, value);
    }

    /// <summary>
    /// Флаг наличия выбранной строки.
    /// </summary>
    public bool HasSelectedRow => SelectedRow != null;

    /// <summary>
    /// Флаг режима редактирования ячейки.
    /// </summary>
    public bool IsCellEditing
    {
        get => _isCellEditing;
        set => SetField(ref _isCellEditing, value);
    }

    /// <summary>
    /// Информационная строка о выбранной позиции для статус-бара.
    /// </summary>
    public string SelectedPositionInfo
    {
        get
        {
            if (SelectedRow == null) return "Строка не выбрана";
            if (SelectedRow.IsSectionHeader) return $"Заголовок: {SelectedRow.Name}";
            if (SelectedRow.IsBlankRow) return "Пустая строка";
            return $"Поз. {SelectedRow.Position} — {SelectedRow.Name}";
        }
    }

    /// <summary>
    /// Общее количество строк.
    /// </summary>
    public int TotalRowsCount => Rows.Count;

    // Команды
    public ICommand InsertRowCommand { get; }
    public ICommand DeleteRowCommand { get; }
    public ICommand MoveRowUpCommand { get; }
    public ICommand MoveRowDownCommand { get; }
    public ICommand AddSectionHeaderCommand { get; }
    public ICommand AddBlankRowCommand { get; }
    public ICommand RenumberCommand { get; }
    public ICommand ClearAllCommand { get; }

    /// <summary>
    /// Вставляет новую пустую строку компонента после текущей выбранной или в конец таблицы.
    /// </summary>
    public void InsertRow()
    {
        var targetSection = SelectedRow?.Section ?? "Детали";
        var newRow = SpecificationRowViewModel.CreateRow("A4", "", "", "", "Новый компонент", "1", "", targetSection, false);

        int insertIndex = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        if (insertIndex < 0 || insertIndex > Rows.Count)
        {
            insertIndex = Rows.Count;
        }

        Rows.Insert(insertIndex, newRow);
        SelectedRow = newRow;
        UpdateRowNumbers();
        NotifyRowsChanged();
    }

    /// <summary>
    /// Удаляет выбранную строку из таблицы.
    /// </summary>
    public void DeleteSelectedRow()
    {
        if (SelectedRow == null) return;

        int index = Rows.IndexOf(SelectedRow);
        Rows.Remove(SelectedRow);

        if (Rows.Count > 0)
        {
            SelectedRow = Rows[Math.Min(index, Rows.Count - 1)];
        }
        else
        {
            SelectedRow = null;
        }

        UpdateRowNumbers();
        NotifyRowsChanged();
    }

    /// <summary>
    /// Перемещает выбранную строку вверх.
    /// </summary>
    public void MoveSelectedRowUp()
    {
        if (SelectedRow == null) return;
        int index = Rows.IndexOf(SelectedRow);
        if (index > 0)
        {
            Rows.Move(index, index - 1);
            UpdateRowNumbers();
            NotifyRowsChanged();
        }
    }

    private bool CanMoveRowUp() => SelectedRow != null && Rows.IndexOf(SelectedRow) > 0;

    /// <summary>
    /// Перемещает выбранную строку вниз.
    /// </summary>
    public void MoveSelectedRowDown()
    {
        if (SelectedRow == null) return;
        int index = Rows.IndexOf(SelectedRow);
        if (index >= 0 && index < Rows.Count - 1)
        {
            Rows.Move(index, index + 1);
            UpdateRowNumbers();
            NotifyRowsChanged();
        }
    }

    private bool CanMoveRowDown() => SelectedRow != null && Rows.IndexOf(SelectedRow) < Rows.Count - 1;

    /// <summary>
    /// Добавляет строку заголовка раздела.
    /// </summary>
    public void AddSectionHeader()
    {
        var header = SpecificationRowViewModel.CreateHeader("Новый раздел");
        int index = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        Rows.Insert(index, header);
        SelectedRow = header;
        UpdateRowNumbers();
        NotifyRowsChanged();
    }

    /// <summary>
    /// Добавляет пустую разделительную строку.
    /// </summary>
    public void AddBlankRow()
    {
        var blank = SpecificationRowViewModel.CreateBlank(SelectedRow?.Section ?? "");
        int index = SelectedRow != null ? Rows.IndexOf(SelectedRow) + 1 : Rows.Count;
        Rows.Insert(index, blank);
        SelectedRow = blank;
        UpdateRowNumbers();
        NotifyRowsChanged();
    }

    /// <summary>
    /// Пересчитывает сквозную нумерацию позиций по правилам ГОСТ 2.106.
    /// </summary>
    public void RenumberPositions()
    {
        int currentPos = 1;
        foreach (var row in Rows)
        {
            if (row.IsSectionHeader || row.IsBlankRow)
            {
                continue;
            }

            // В разделе Документация позиции не проставляются по ГОСТ 2.106
            if (string.Equals(row.Section, "Документация", StringComparison.OrdinalIgnoreCase))
            {
                row.Position = string.Empty;
                continue;
            }

            row.Position = currentPos.ToString();
            currentPos++;
        }

        NotifyRowsChanged();
    }

    /// <summary>
    /// Очищает все строки таблицы.
    /// </summary>
    public void ClearAllRows()
    {
        Rows.Clear();
        SelectedRow = null;
        NotifyRowsChanged();
    }

    /// <summary>
    /// Перенумеровывает порядковые номера строк.
    /// </summary>
    private void UpdateRowNumbers()
    {
        for (int i = 0; i < Rows.Count; i++)
        {
            Rows[i].RowNumber = i + 1;
        }
        OnPropertyChanged(nameof(TotalRowsCount));
    }

    private void NotifyRowsChanged()
    {
        UpdateRowNumbers();
        RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Загружает реалистичный типовой набор данных спецификации по ГОСТ 2.106.
    /// </summary>
    private void LoadSampleData()
    {
        Rows.Clear();

        // 1. Документация
        Rows.Add(SpecificationRowViewModel.CreateHeader("Документация"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A3", "", "", "АБВГ.461122.001 СБ", "Сборочный чертеж", "", "", "Документация"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A4", "", "", "АБВГ.461122.001 ТУ", "Технические условия", "", "", "Документация"));
        Rows.Add(SpecificationRowViewModel.CreateBlank("Документация"));

        // 2. Сборочные единицы
        Rows.Add(SpecificationRowViewModel.CreateHeader("Сборочные единицы"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A4", "", "1", "АБВГ.468111.002", "Блок питания", "1", "", "Сборочные единицы"));
        Rows.Add(SpecificationRowViewModel.CreateBlank("Сборочные единицы"));

        // 3. Детали
        Rows.Add(SpecificationRowViewModel.CreateHeader("Детали"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A4", "", "2", "АБВГ.732111.003", "Корпус", "1", "", "Детали"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A4", "", "3", "АБВГ.732111.004", "Крышка", "1", "", "Детали"));
        Rows.Add(SpecificationRowViewModel.CreateRow("A4", "", "4", "АБВГ.713141.005", "Втулка дистанционная", "4", "", "Детали"));
        Rows.Add(SpecificationRowViewModel.CreateRow("БЧ", "", "5", "АБВГ.758111.006", "Пластина опорная", "2", "Лист 2.0 ГОСТ 19903-74", "Детали"));
        Rows.Add(SpecificationRowViewModel.CreateBlank("Детали"));

        // 4. Стандартные изделия
        Rows.Add(SpecificationRowViewModel.CreateHeader("Стандартные изделия"));
        Rows.Add(SpecificationRowViewModel.CreateRow("", "", "6", "", "Болт М6-6gх20.58 ГОСТ 7798-70", "8", "", "Стандартные изделия"));
        Rows.Add(SpecificationRowViewModel.CreateRow("", "", "7", "", "Гайка М6-6H.5 ГОСТ 5915-70", "8", "", "Стандартные изделия"));
        Rows.Add(SpecificationRowViewModel.CreateRow("", "", "8", "", "Шайба 6.01 ГОСТ 11371-78", "8", "", "Стандартные изделия"));
        Rows.Add(SpecificationRowViewModel.CreateBlank("Стандартные изделия"));

        // 5. Материалы
        Rows.Add(SpecificationRowViewModel.CreateHeader("Материалы"));
        Rows.Add(SpecificationRowViewModel.CreateRow("", "", "", "", "Смазка ЦИАТИМ-201 ГОСТ 6267-74", "0.05 кг", "", "Материалы"));

        UpdateRowNumbers();
        SelectedRow = Rows.FirstOrDefault(r => !r.IsSectionHeader && !r.IsBlankRow);
    }
}
