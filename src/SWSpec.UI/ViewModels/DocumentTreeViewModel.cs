using System;
using System.Collections.ObjectModel;
using System.Linq;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Элемент дерева структуры документа, представляющий раздел ЕСКД или группировку.
/// </summary>
public class DocumentSectionNode : ViewModelBase
{
    private string _name = string.Empty;
    private int _itemCount;
    private bool _isExpanded = true;
    private bool _isSelected;
    private string _icon = "Folder";

    public DocumentSectionNode(string name, string icon = "Folder")
    {
        _name = name;
        _icon = icon;
        Children = new ObservableCollection<DocumentSectionNode>();
    }

    /// <summary>
    /// Наименование раздела (например: "Документация", "Сборочные единицы", "Детали").
    /// </summary>
    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    /// <summary>
    /// Количество записей/строк в данном разделе.
    /// </summary>
    public int ItemCount
    {
        get => _itemCount;
        set
        {
            if (SetField(ref _itemCount, value))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    }

    /// <summary>
    /// Строковое представление с указанием количества строк: "Детали (12)".
    /// </summary>
    public string DisplayName => ItemCount > 0 ? $"{Name} ({ItemCount})" : Name;

    /// <summary>
    /// Иконка раздела для отображения в дереве.
    /// </summary>
    public string Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    /// <summary>
    /// Развернут ли узел в дереве.
    /// </summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    /// <summary>
    /// Выбран ли данный узел.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    /// <summary>
    /// Вложенные подразделы или компоненты.
    /// </summary>
    public ObservableCollection<DocumentSectionNode> Children { get; }
}

/// <summary>
/// ViewModel для левой панели структуры документа: иерархия разделов ЕСКД, список исполнений и счетчик строк.
/// </summary>
public class DocumentTreeViewModel : ViewModelBase
{
    private DocumentSectionNode? _selectedSection;
    private string? _selectedConfiguration;
    private int _lineCount;

    public DocumentTreeViewModel()
    {
        Sections = new ObservableCollection<DocumentSectionNode>();
        Configurations = new ObservableCollection<string>();

        InitializeDefaultSections();
        InitializeDefaultConfigurations();
    }

    /// <summary>
    /// Иерархическая коллекция разделов спецификации по ГОСТ 2.106.
    /// </summary>
    public ObservableCollection<DocumentSectionNode> Sections { get; }

    /// <summary>
    /// Выбранный раздел в дереве.
    /// </summary>
    public DocumentSectionNode? SelectedSection
    {
        get => _selectedSection;
        set => SetField(ref _selectedSection, value);
    }

    /// <summary>
    /// Список доступных конфигураций/исполнений сборочной единицы.
    /// </summary>
    public ObservableCollection<string> Configurations { get; }

    /// <summary>
    /// Активная выбранная конфигурация.
    /// </summary>
    public string? SelectedConfiguration
    {
        get => _selectedConfiguration;
        set => SetField(ref _selectedConfiguration, value);
    }

    /// <summary>
    /// Общее количество строк во всем документе спецификации.
    /// </summary>
    public int LineCount
    {
        get => _lineCount;
        set => SetField(ref _lineCount, value);
    }

    /// <summary>
    /// Псевдоним для совместимости привязок общего числа строк.
    /// </summary>
    public int TotalLineCount => LineCount;

    /// <summary>
    /// Инициализирует стандартную иерархию разделов ГОСТ 2.106-96.
    /// </summary>
    private void InitializeDefaultSections()
    {
        Sections.Clear();
        var defaultSections = new[]
        {
            ("Документация", "Document", 2),
            ("Комплексы", "Boxes", 0),
            ("Сборочные единицы", "Package", 1),
            ("Детали", "Cog", 4),
            ("Стандартные изделия", "Nut", 3),
            ("Прочие изделия", "Layers", 0),
            ("Материалы", "Cube", 1),
            ("Комплекты", "Archive", 0)
        };

        int total = 0;
        foreach (var (name, icon, count) in defaultSections)
        {
            var node = new DocumentSectionNode(name, icon)
            {
                ItemCount = count
            };
            Sections.Add(node);
            total += count;
        }

        LineCount = total;
        SelectedSection = Sections.FirstOrDefault();
    }

    /// <summary>
    /// Инициализирует базовый список исполнений.
    /// </summary>
    private void InitializeDefaultConfigurations()
    {
        Configurations.Clear();
        Configurations.Add("По умолчанию (00)");
        Configurations.Add("Исполнение -01");
        Configurations.Add("Исполнение -02");
        SelectedConfiguration = Configurations.FirstOrDefault();
    }

    /// <summary>
    /// Обновляет счетчики строк и разделов на основе коллекции строк таблицы.
    /// </summary>
    /// <param name="rows">Коллекция строк таблицы спецификации.</param>
    public void UpdateFromRows(System.Collections.Generic.IEnumerable<SpecificationRowViewModel> rows)
    {
        var rowList = rows.ToList();
        LineCount = rowList.Count(r => !r.IsSectionHeader && !r.IsBlankRow);

        foreach (var section in Sections)
        {
            section.ItemCount = rowList.Count(r => 
                !r.IsSectionHeader && 
                !r.IsBlankRow && 
                string.Equals(r.Section, section.Name, StringComparison.OrdinalIgnoreCase));
        }

        OnPropertyChanged(nameof(TotalLineCount));
    }
}
