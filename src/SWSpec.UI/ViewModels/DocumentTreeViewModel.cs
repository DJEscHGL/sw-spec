using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Статус размещения элемента в дереве структуры документа:
/// <see cref="Neutral"/> — заголовок раздела;
/// <see cref="Placed"/> — компонент размещен в спецификации (зеленый индикатор);
/// <see cref="Unclassified"/> — компонент не распределен (красный индикатор).
/// </summary>
public enum TreeItemPlacementStatus
{
    Neutral = 0,
    Placed = 1,
    Unclassified = 2
}

/// <summary>
/// Элемент дерева структуры документа, представляющий раздел ЕСКД (ГОСТ 2.106-96),
/// размещенный компонент или нераспределенный элемент сборки.
/// </summary>
public class DocumentSectionNode : ViewModelBase
{
    private string _name = string.Empty;
    private int _itemCount;
    private bool _isExpanded = true;
    private bool _isSelected;
    private string _icon = "Folder";
    private TreeItemPlacementStatus _placementStatus = TreeItemPlacementStatus.Neutral;
    private string _toolTipText = string.Empty;
    private ImageSource? _previewImage;
    private bool _isPreviewLoading;
    private string _previewStatusText = string.Empty;

    public DocumentSectionNode(
        SectionType sectionType,
        string name,
        string icon = "Folder",
        TreeItemPlacementStatus placementStatus = TreeItemPlacementStatus.Neutral,
        bool isSectionGroup = true,
        bool isUnclassifiedGroup = false)
    {
        SectionType = sectionType;
        _name = name;
        _icon = icon;
        _placementStatus = placementStatus;
        IsSectionGroup = isSectionGroup;
        IsUnclassifiedGroup = isUnclassifiedGroup;
        Children = new ObservableCollection<DocumentSectionNode>();
    }

    public SectionType SectionType { get; }

    public bool IsSectionGroup { get; }

    public bool IsUnclassifiedGroup { get; }

    public bool IsComponentNode => !IsSectionGroup && !IsUnclassifiedGroup;

    public bool IsUnclassifiedComponentNode => IsComponentNode && PlacementStatus == TreeItemPlacementStatus.Unclassified;

    public string? RowId { get; set; }

    public string CadFilePath { get; set; } = string.Empty;

    public string CadConfiguration { get; set; } = string.Empty;

    public string Designation { get; set; } = string.Empty;

    public string ComponentName { get; set; } = string.Empty;

    public string Format { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public int Quantity { get; set; } = 1;

    public string UnclassifiedReason { get; set; } = string.Empty;

    public bool HasCadFile => !string.IsNullOrWhiteSpace(CadFilePath);

    public string PreviewFileName => string.IsNullOrWhiteSpace(CadFilePath) ? string.Empty : Path.GetFileName(CadFilePath);

    public string PreviewTitle => !string.IsNullOrWhiteSpace(ComponentName) ? ComponentName : Name;

    public bool HasUnclassifiedReason => !string.IsNullOrWhiteSpace(UnclassifiedReason);

    public bool HasConfigurationText => !string.IsNullOrWhiteSpace(CadConfiguration);

    public ImageSource? PreviewImage
    {
        get => _previewImage;
        set
        {
            if (SetField(ref _previewImage, value))
            {
                OnPropertyChanged(nameof(HasPreviewImage));
            }
        }
    }

    public bool HasPreviewImage => _previewImage != null;

    public bool IsPreviewLoading
    {
        get => _isPreviewLoading;
        set => SetField(ref _isPreviewLoading, value);
    }

    public string PreviewStatusText
    {
        get => _previewStatusText;
        set => SetField(ref _previewStatusText, value);
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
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

    public string DisplayName => (IsSectionGroup || IsUnclassifiedGroup) && ItemCount > 0
        ? $"{Name} ({ItemCount})"
        : Name;

    public string Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public TreeItemPlacementStatus PlacementStatus
    {
        get => _placementStatus;
        set => SetField(ref _placementStatus, value);
    }

    public string ToolTipText
    {
        get => _toolTipText;
        set => SetField(ref _toolTipText, value);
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
/// ViewModel для левой панели структуры документа: иерархия 8 разделов ЕСКД с зелеными индикаторами
/// размещенных компонентов, красный узел «Не распределено», список исполнений и навигация.
/// </summary>
public class DocumentTreeViewModel : ViewModelBase
{
    private DocumentSectionNode? _selectedSection;
    private string? _selectedConfiguration;
    private int _lineCount;
    private int _unclassifiedCount;
    private IReadOnlyList<UnclassifiedComponentInfo> _lastUnclassified = Array.Empty<UnclassifiedComponentInfo>();
    private readonly TreeNodePreviewProvider _previewProvider = new();
    private bool _suppressSelectionNavigation;

    /// <summary>Признак программного обновления/синхронизации выделения дерева (подавляет обратную навигацию).</summary>
    public bool IsSuppressingNavigation => _suppressSelectionNavigation;

    public DocumentTreeViewModel()
    {
        Sections = new ObservableCollection<DocumentSectionNode>();
        Configurations = new ObservableCollection<string>();
        UnclassifiedComponents = new ObservableCollection<UnclassifiedComponentInfo>();

        InitializeDefaultSections();
        InitializeDefaultConfigurations();
    }

    /// <summary>
    /// Событие навигации при выборе раздела пользователем в дереве.
    /// </summary>
    public event EventHandler<SectionType>? SectionNavigationRequested;

    /// <summary>
    /// Событие навигации при выборе конкретного компонента в дереве.
    /// </summary>
    public event EventHandler<DocumentSectionNode>? RowNavigationRequested;

    public ObservableCollection<DocumentSectionNode> Sections { get; }

    public ObservableCollection<string> Configurations { get; }

    public ObservableCollection<UnclassifiedComponentInfo> UnclassifiedComponents { get; }

    public DocumentSectionNode? SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (SetField(ref _selectedSection, value) &&
                !_suppressSelectionNavigation &&
                value != null &&
                !value.IsUnclassifiedGroup &&
                value.PlacementStatus != TreeItemPlacementStatus.Unclassified)
            {
                if (value.IsComponentNode)
                {
                    RowNavigationRequested?.Invoke(this, value);
                }
                else
                {
                    SectionNavigationRequested?.Invoke(this, value.SectionType);
                }
            }
        }
    }

    /// <summary>Синхронно выделяет в дереве узел, соответствующий строке таблицы, не вызывая обратную навигацию.</summary>
    public void SelectNodeForRow(SpecificationRowViewModel? row)
    {
        _suppressSelectionNavigation = true;
        try
        {
            DocumentSectionNode? matched = null;
            DocumentSectionNode? matchedParent = null;

            foreach (var sec in Sections)
            {
                sec.IsSelected = false;
                foreach (var child in sec.Children)
                {
                    child.IsSelected = false;
                }
            }

            if (row == null)
            {
                SetField(ref _selectedSection, null, nameof(SelectedSection));
                return;
            }

            foreach (var sec in Sections)
            {
                if (!sec.IsSectionGroup) continue;

                if (row.IsSectionHeader)
                {
                    if (sec.SectionType == row.SectionType)
                    {
                        matched = sec;
                        break;
                    }
                    continue;
                }

                var childMatch = sec.Children.FirstOrDefault(c =>
                    (!string.IsNullOrWhiteSpace(row.Id) && string.Equals(c.RowId, row.Id, StringComparison.Ordinal)) ||
                    (sec.SectionType == row.SectionType &&
                     string.Equals(c.ComponentName, row.Name, StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(c.Designation, row.Designation, StringComparison.OrdinalIgnoreCase)));

                if (childMatch != null)
                {
                    matchedParent = sec;
                    matched = childMatch;
                    break;
                }
            }

            if (matched == null && !row.IsSectionHeader)
            {
                matched = Sections.FirstOrDefault(s => s.IsSectionGroup && s.SectionType == row.SectionType);
            }

            if (matched != null)
            {
                if (matchedParent != null)
                {
                    matchedParent.IsExpanded = true;
                }

                matched.IsSelected = true;
                SetField(ref _selectedSection, matched, nameof(SelectedSection));
            }
        }
        finally
        {
            _suppressSelectionNavigation = false;
        }
    }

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

    public int UnclassifiedCount
    {
        get => _unclassifiedCount;
        private set => SetField(ref _unclassifiedCount, value);
    }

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

        var lang = LocalizationManager.Instance.CurrentLanguage;
        foreach (var (secType, icon) in defaultSections)
        {
            Sections.Add(new DocumentSectionNode(secType, secType.GetTitle(lang), icon));
        }
    }

    private static string GetDefaultConfigLabel()
    {
        var loc = LocalizationManager.Instance;
        return loc.GetString("Main.DefaultConfig", loc.IsRussian ? "По умолчанию (00)" : "Default (00)");
    }

    private void InitializeDefaultConfigurations()
    {
        Configurations.Clear();
        Configurations.Add(GetDefaultConfigLabel());
        SelectedConfiguration = Configurations.FirstOrDefault();
    }

    /// <summary>
    /// Обновляет локализованные подписи разделов и заглушек при смене языка интерфейса.
    /// </summary>
    public void RefreshLanguage()
    {
        var loc = LocalizationManager.Instance;
        foreach (var section in Sections)
        {
            if (section.IsSectionGroup)
            {
                section.Name = section.SectionType.GetTitle(loc.CurrentLanguage);
            }
            else if (section.IsUnclassifiedGroup)
            {
                section.Name = loc.GetString("Tree.Unclassified", loc.IsRussian ? "Не распределено" : "Unclassified");
                section.ToolTipText = loc.GetString(
                    "Tree.UnclassifiedTip",
                    loc.IsRussian
                        ? "Компоненты без заполненного свойства «Раздел» не добавлены в спецификацию"
                        : "Components without a filled Section property are not placed in the specification");
            }
        }

        if (Configurations.Count == 1 &&
            (Configurations[0] == "По умолчанию (00)" || Configurations[0] == "Default (00)"))
        {
            var defaultLabel = GetDefaultConfigLabel();
            if (!string.Equals(Configurations[0], defaultLabel, StringComparison.Ordinal))
            {
                Configurations[0] = defaultLabel;
                SelectedConfiguration = defaultLabel;
            }
        }
    }

    /// <summary>
    /// Обновляет список доступных конфигураций сборки в выпадающем списке левой панели.
    /// </summary>
    public void SetConfigurations(IEnumerable<string>? configurations, string? activeConfiguration = null)
    {
        Configurations.Clear();
        if (configurations != null)
        {
            foreach (var cfg in configurations.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Configurations.Add(cfg.Trim());
            }
        }

        if (Configurations.Count == 0)
        {
            Configurations.Add(string.IsNullOrWhiteSpace(activeConfiguration) ? GetDefaultConfigLabel() : activeConfiguration.Trim());
        }

        SelectedConfiguration = !string.IsNullOrWhiteSpace(activeConfiguration) && Configurations.Contains(activeConfiguration.Trim())
            ? activeConfiguration.Trim()
            : Configurations.FirstOrDefault();
    }

    /// <summary>
    /// Асинхронно подгружает миниатюру SolidWorks при наведении курсора на узел компонента в дереве.
    /// </summary>
    public async Task EnsurePreviewLoadedAsync(DocumentSectionNode? node)
    {
        if (node == null || !node.IsComponentNode)
        {
            return;
        }

        if (!node.HasCadFile)
        {
            node.PreviewStatusText = LocalizationManager.Instance.IsRussian
                ? "Нет привязки к файлу SolidWorks"
                : "Not linked to a SolidWorks file";
            return;
        }

        if (node.HasPreviewImage || node.IsPreviewLoading)
        {
            return;
        }

        if (_previewProvider.TryGetCached(node.CadFilePath, out var cached))
        {
            node.PreviewImage = cached;
            node.PreviewStatusText = cached == null ? GetUnavailablePreviewText() : string.Empty;
            return;
        }

        node.IsPreviewLoading = true;
        node.PreviewStatusText = LocalizationManager.Instance.IsRussian
            ? "Загрузка превью..."
            : "Loading preview...";

        try
        {
            var image = await _previewProvider.GetPreviewAsync(node.CadFilePath).ConfigureAwait(true);
            node.PreviewImage = image;
            node.PreviewStatusText = image == null ? GetUnavailablePreviewText() : string.Empty;
        }
        finally
        {
            node.IsPreviewLoading = false;
        }
    }

    /// <summary>
    /// Удаляет указанный нераспределённый компонент из внутреннего списка перед добавлением его в раздел спецификации.
    /// </summary>
    public void RemoveUnclassifiedComponent(DocumentSectionNode? node)
    {
        if (node == null || _lastUnclassified.Count == 0)
        {
            return;
        }

        var filtered = _lastUnclassified
            .Where(item => !IsSameUnclassifiedItem(item, node))
            .ToList();

        _lastUnclassified = filtered;
        UnclassifiedComponents.Clear();
        foreach (var item in filtered)
        {
            UnclassifiedComponents.Add(item);
        }
        UnclassifiedCount = filtered.Count;
    }

    private static bool IsSameUnclassifiedItem(UnclassifiedComponentInfo item, DocumentSectionNode node)
    {
        if (!string.IsNullOrWhiteSpace(node.CadFilePath) &&
            !string.IsNullOrWhiteSpace(item.FilePath))
        {
            return string.Equals(item.FilePath.Trim(), node.CadFilePath.Trim(), StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(item.Configuration?.Trim() ?? string.Empty, node.CadConfiguration?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(item.DisplayName?.Trim() ?? string.Empty, node.ComponentName?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetUnavailablePreviewText() =>
        LocalizationManager.Instance.IsRussian
            ? "Превью отсутствует в файле"
            : "No embedded preview in file";

    /// <summary>
    /// Обновляет счетчики разделов и зеленые дочерние элементы по текущим строкам таблицы,
    /// сохраняя ранее обнаруженные нераспределенные компоненты.
    /// </summary>
    public void UpdateFromRows(IEnumerable<SpecificationRowViewModel> rows)
    {
        RefreshFromMerge(rows, _lastUnclassified);
    }

    /// <summary>
    /// Полностью обновляет дерево документа после чтения сборки / Smart Merge:
    /// размещенные компоненты получают статус <see cref="TreeItemPlacementStatus.Placed"/> (зеленый),
    /// а нераспределенные группируются в корневой узел «Не распределено» со статусом
    /// <see cref="TreeItemPlacementStatus.Unclassified"/> (красный).
    /// </summary>
    public void RefreshFromMerge(
        IEnumerable<SpecificationRowViewModel> rows,
        IReadOnlyList<UnclassifiedComponentInfo>? unclassifiedComponents)
    {
        _suppressSelectionNavigation = true;
        try
        {
            RefreshFromMergeCore(rows, unclassifiedComponents);
        }
        finally
        {
            _suppressSelectionNavigation = false;
        }
    }

    private void RefreshFromMergeCore(
        IEnumerable<SpecificationRowViewModel> rows,
        IReadOnlyList<UnclassifiedComponentInfo>? unclassifiedComponents)
    {
        // Сбрасываем выделение до Clear(), чтобы WPF TreeView не перебрасывал SelectedItem на родительский раздел
        foreach (var sec in Sections)
        {
            sec.IsSelected = false;
            foreach (var c in sec.Children)
            {
                c.IsSelected = false;
            }
        }
        SetField(ref _selectedSection, null, nameof(SelectedSection));

        var rowList = rows.ToList();
        var unclassifiedList = unclassifiedComponents ?? Array.Empty<UnclassifiedComponentInfo>();
        _lastUnclassified = unclassifiedList;

        UnclassifiedComponents.Clear();
        foreach (var item in unclassifiedList)
        {
            UnclassifiedComponents.Add(item);
        }

        UnclassifiedCount = unclassifiedList.Count;

        // Убираем предыдущий узел «Не распределено», если был
        for (int i = Sections.Count - 1; i >= 0; i--)
        {
            if (Sections[i].IsUnclassifiedGroup)
            {
                Sections.RemoveAt(i);
            }
        }

        var componentRows = rowList
            .Where(r => !r.IsSectionHeader && !r.IsBlankRow && !r.IsReserveRow && !r.IsContinuationRow)
            .ToList();

        LineCount = componentRows.Count;

        foreach (var section in Sections)
        {
            var matched = componentRows.Where(r => r.SectionType == section.SectionType).ToList();
            section.ItemCount = matched.Count;
            section.Children.Clear();

            foreach (var row in matched)
            {
                var label = BuildPlacedRowLabel(row);
                var qtyVal = int.TryParse((row.Quantity ?? string.Empty).Trim(), out var parsedQty) && parsedQty > 0 ? parsedQty : 1;
                var child = new DocumentSectionNode(
                    section.SectionType,
                    label,
                    icon: "Component",
                    placementStatus: TreeItemPlacementStatus.Placed,
                    isSectionGroup: false,
                    isUnclassifiedGroup: false)
                {
                    IsExpanded       = false,
                    RowId            = row.Id,
                    CadFilePath      = row.CadFilePath,
                    CadConfiguration = row.CadConfiguration,
                    Designation      = row.Designation,
                    ComponentName    = row.Name,
                    Format           = row.Format,
                    Note             = row.Note,
                    Quantity         = qtyVal,
                    ToolTipText      = string.IsNullOrWhiteSpace(row.CadFilePath)
                        ? label
                        : $"{label}\n{row.CadFilePath}"
                };
                if (!string.IsNullOrWhiteSpace(row.CadFilePath) &&
                    _previewProvider.TryGetCached(row.CadFilePath, out var cachedImg))
                {
                    child.PreviewImage = cachedImg;
                }
                section.Children.Add(child);
            }
        }

        if (unclassifiedList.Count > 0)
        {
            var loc = LocalizationManager.Instance;
            var unclassifiedNode = new DocumentSectionNode(
                SectionType.Parts,
                loc.GetString("Tree.Unclassified", loc.IsRussian ? "Не распределено" : "Unclassified"),
                icon: "Warning",
                placementStatus: TreeItemPlacementStatus.Unclassified,
                isSectionGroup: false,
                isUnclassifiedGroup: true)
            {
                ItemCount = unclassifiedList.Count,
                IsExpanded = true,
                ToolTipText = loc.GetString(
                    "Tree.UnclassifiedTip",
                    loc.IsRussian
                        ? "Компоненты без заполненного свойства «Раздел» не добавлены в спецификацию"
                        : "Components without a filled Section property are not placed in the specification")
            };

            foreach (var item in unclassifiedList)
            {
                var qtySuffix = item.Quantity > 1 ? $" (x{item.Quantity})" : string.Empty;
                var child = new DocumentSectionNode(
                    SectionType.Parts,
                    $"{item.DisplayName}{qtySuffix}",
                    icon: "Warning",
                    placementStatus: TreeItemPlacementStatus.Unclassified,
                    isSectionGroup: false,
                    isUnclassifiedGroup: false)
                {
                    IsExpanded         = false,
                    CadFilePath        = item.FilePath,
                    CadConfiguration   = item.Configuration,
                    ComponentName      = item.DisplayName,
                    Quantity           = Math.Max(1, item.Quantity),
                    UnclassifiedReason = item.Reason,
                    ToolTipText        = string.IsNullOrWhiteSpace(item.FilePath)
                        ? item.Reason
                        : $"{item.Reason}\n{item.FilePath}"
                };
                if (!string.IsNullOrWhiteSpace(item.FilePath) &&
                    _previewProvider.TryGetCached(item.FilePath, out var cachedImg))
                {
                    child.PreviewImage = cachedImg;
                }
                unclassifiedNode.Children.Add(child);
            }

            Sections.Add(unclassifiedNode);
        }

        OnPropertyChanged(nameof(TotalLineCount));
    }

    private static string BuildPlacedRowLabel(SpecificationRowViewModel row)
    {
        var name = string.IsNullOrWhiteSpace(row.Name) ? row.Designation : row.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            var loc = LocalizationManager.Instance;
            name = loc.GetString("Tree.UnnamedRow", loc.IsRussian ? "(без наименования)" : "(unnamed)");
        }

        var posPrefix = string.IsNullOrWhiteSpace(row.Position) ? string.Empty : $"{row.Position}. ";
        var qtySuffix = !string.IsNullOrWhiteSpace(row.Quantity) && row.Quantity != "1"
            ? $" (x{row.Quantity})"
            : string.Empty;

        return $"{posPrefix}{name}{qtySuffix}";
    }
}
