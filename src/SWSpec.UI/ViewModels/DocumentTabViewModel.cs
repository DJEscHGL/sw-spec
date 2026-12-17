using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Состояние одной открытой вкладки документа спецификации (.swspec):
/// модель документа, дерево структуры, табличный редактор (с собственным Undo/Redo) и предпросмотр 1:1.
/// </summary>
public sealed class DocumentTabViewModel : ViewModelBase
{
    private SpecificationDocument _document = new();
    private string _currentFilePath = string.Empty;
    private bool _isDirty;
    private bool _isLoading;
    private bool _isActive;
    private string _activeConfiguration;
    private SwAssemblySnapshot? _lastAssemblySnapshot;
    private bool _mergeCommonDocumentation;

    public DocumentTabViewModel()
    {
        var loc = LocalizationManager.Instance;
        _activeConfiguration = loc.GetString("Main.DefaultConfig", loc.IsRussian ? "По умолчанию (00)" : "Default (00)");

        DocumentTree = new DocumentTreeViewModel();
        TableEditor  = new TableEditorViewModel();
        SheetPreview = new SheetPreviewViewModel();
        SheetPreview.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SheetPreviewViewModel.DocumentDesignation) or nameof(SheetPreviewViewModel.DocumentName))
            {
                NotifyTabMetadataChanged();
            }
        };
        SnapshotsByConfig = new Dictionary<string, SwAssemblySnapshot>(StringComparer.OrdinalIgnoreCase);
    }

    public string TabId { get; } = Guid.NewGuid().ToString("N");

    public DocumentTreeViewModel DocumentTree { get; }

    public TableEditorViewModel TableEditor { get; }

    public SheetPreviewViewModel SheetPreview { get; }

    public Dictionary<string, SwAssemblySnapshot> SnapshotsByConfig { get; }

    public SwAssemblySnapshot? LastAssemblySnapshot
    {
        get => _lastAssemblySnapshot;
        set => _lastAssemblySnapshot = value;
    }

    public bool MergeCommonDocumentation
    {
        get => _mergeCommonDocumentation;
        set => _mergeCommonDocumentation = value;
    }

    public SpecificationDocument Document
    {
        get => _document;
        set => SetField(ref _document, value);
    }

    public string CurrentFilePath
    {
        get => _currentFilePath;
        set
        {
            if (SetField(ref _currentFilePath, value))
            {
                NotifyTabMetadataChanged();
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
                OnPropertyChanged(nameof(TitleWithDirty));
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetField(ref _isLoading, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetField(ref _isActive, value);
    }

    public string ActiveConfiguration
    {
        get => _activeConfiguration;
        set => SetField(ref _activeConfiguration, value);
    }

    /// <summary>Короткий заголовок вкладки (имя файла / обозначение + наименование документа или «Новый документ»).</summary>
    public string Title
    {
        get
        {
            var desig = NormalizeSingleLine(SheetPreview?.DocumentDesignation);
            var name = NormalizeSingleLine(SheetPreview?.DocumentName);
            bool hasCustomName = !string.IsNullOrWhiteSpace(name) &&
                                 !string.Equals(name, "Спецификация", StringComparison.OrdinalIgnoreCase) &&
                                 !string.Equals(name, "Specification", StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(CurrentFilePath))
            {
                var fileName = Path.GetFileName(CurrentFilePath);
                var fileStem = Path.GetFileNameWithoutExtension(CurrentFilePath);
                if (hasCustomName && !fileStem.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    return !string.IsNullOrWhiteSpace(desig) && !fileStem.Contains(desig, StringComparison.OrdinalIgnoreCase)
                        ? $"{fileName} — {desig} {name}"
                        : $"{fileName} — {name}";
                }

                return fileName;
            }

            if (!string.IsNullOrWhiteSpace(desig) && hasCustomName)
            {
                return $"{desig} — {name}";
            }

            if (!string.IsNullOrWhiteSpace(desig))
            {
                return desig;
            }

            if (hasCustomName)
            {
                return name;
            }

            var loc = LocalizationManager.Instance;
            return loc.GetString("Main.NewDocumentTitle", loc.IsRussian ? "Новый документ" : "New document");
        }
    }

    public string TitleWithDirty => IsDirty ? $"{Title} *" : Title;

    public string ToolTipText => !string.IsNullOrWhiteSpace(CurrentFilePath)
        ? $"{Title}\n{CurrentFilePath}"
        : Title;

    private static string NormalizeSingleLine(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : string.Join(" ", value.Split(new[] { '\r', '\n', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Возвращает true, если вкладка представляет собой пустой немодифицированный черновик без файла.</summary>
    public bool IsPristineBlankDraft =>
        !IsDirty &&
        string.IsNullOrWhiteSpace(CurrentFilePath) &&
        string.IsNullOrWhiteSpace(Document.SourceAssemblyPath) &&
        !TableEditor.Rows.Any(r => r.Kind == RowKind.Component);

    public void NotifyTabMetadataChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(TitleWithDirty));
        OnPropertyChanged(nameof(ToolTipText));
    }
}
