using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using SWSpec.Core.Enums;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Элемент дерева структуры документа, представляющий раздел ЕСКД (ГОСТ 2.106-96).
/// </summary>
public class DocumentSectionNode : ViewModelBase
{
    private string _name = string.Empty;
    private int _itemCount;
    private bool _isExpanded = true;
    private bool _isSelected;
    private string _icon = "Folder";

    public DocumentSectionNode(SectionType sectionType, string name, string icon = "Folder")
    {
        SectionType = sectionType;
        _name = name;
        _icon = icon;
        Children = new ObservableCollection<DocumentSectionNode>();
    }

    public SectionType SectionType { get; }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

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

    public string DisplayName => ItemCount > 0 ? $"{Name} ({ItemCount})" : Name;

    public string Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetField(ref _isExpanded, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public ObservableCollection<DocumentSectionNode> Children { get; }
}

/// <summary>
/// ViewModel для левой панели структуры документа: иерархия 8 разделов ЕСКД, список исполнений и навигация.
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
    /// Событие навигации при выборе раздела пользователем в дереве.
    /// </summary>
    public event EventHandler<SectionType>? SectionNavigationRequested;

    public ObservableCollection<DocumentSectionNode> Sections { get; }

    public DocumentSectionNode? SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (SetField(ref _selectedSection, value) && value != null)
            {
                SectionNavigationRequested?.Invoke(this, value.SectionType);
            }
        }
    }

    public ObservableCollection<string> Configurations { get; }

    public string? SelectedConfiguration
    {
        get => _selectedConfiguration;
        set => SetField(ref _selectedConfiguration, value);
    }

    public int LineCount
    {
        get => _lineCount;
        set
        {
            if (SetField(ref _lineCount, value))
            {
                OnPropertyChanged(nameof(TotalLineCount));
            }
        }
    }

    public int TotalLineCount => LineCount;

    private void InitializeDefaultSections()
    {
        Sections.Clear();
        var defaultSections = new (SectionType Type, string Icon)[]
        {
            (SectionType.Documentation,    "Document"),
            (SectionType.Complexes,        "Boxes"),
            (SectionType.AssemblyUnits,    "Package"),
            (SectionType.Parts,            "Cog"),
            (SectionType.StandardProducts, "Nut"),
            (SectionType.OtherProducts,    "Layers"),
            (SectionType.Materials,        "Cube"),
            (SectionType.Kits,             "Archive")
        };

        foreach (var (secType, icon) in defaultSections)
        {
            Sections.Add(new DocumentSectionNode(secType, secType.GetRussianTitle(), icon));
        }
    }

    private void InitializeDefaultConfigurations()
    {
        Configurations.Clear();
        Configurations.Add("По умолчанию (00)");
        SelectedConfiguration = Configurations.FirstOrDefault();
    }

    public void UpdateFromRows(IEnumerable<SpecificationRowViewModel> rows)
    {
        var rowList = rows.ToList();
        LineCount = rowList.Count(r => !r.IsSectionHeader && !r.IsBlankRow && !r.IsReserveRow);

        foreach (var section in Sections)
        {
            section.ItemCount = rowList.Count(r =>
                !r.IsSectionHeader &&
                !r.IsBlankRow &&
                !r.IsReserveRow &&
                r.SectionType == section.SectionType);
        }

        OnPropertyChanged(nameof(TotalLineCount));
    }
}
