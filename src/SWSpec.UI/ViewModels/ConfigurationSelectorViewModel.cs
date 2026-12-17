using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Input;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Элемент списка конфигураций сборки для диалога выбора исполнений.
/// </summary>
public sealed class ConfigurationItemViewModel : ViewModelBase
{
    private bool _isSelected;
    private string _suffix = "00";

    public ConfigurationItemViewModel(string name, bool isActive, bool isSelected = false, string? description = null, string? suffix = null)
    {
        Name = name ?? string.Empty;
        IsActive = isActive;
        _isSelected = isSelected;
        _suffix = string.IsNullOrWhiteSpace(suffix) ? InferSuffix(Name, isActive, 0) : suffix.Trim();
        var loc = LocalizationManager.Instance;
        Description = description ?? (isActive
            ? loc.GetString("ConfigSelector.ActiveItemDesc", loc.IsRussian ? "Активная конфигурация сборки" : "Active assembly configuration")
            : string.Empty);
    }

    public string Suffix
    {
        get => _suffix;
        set => SetProperty(ref _suffix, value ?? string.Empty);
    }

    internal static string InferSuffix(string name, bool isActive, int fallbackIndex)
    {
        if (string.Equals(name, "По умолчанию", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase))
        {
            return "00";
        }

        var match = Regex.Match(name ?? string.Empty, @"(?:^|[-_\s])(\d{2})$");
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        return isActive && fallbackIndex == 0 ? "00" : $"{fallbackIndex:00}";
    }

    /// <summary>
    /// Имя конфигурации SolidWorks.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Признак того, что конфигурация является активной в данный момент в CAD.
    /// </summary>
    public bool IsActive { get; }

    /// <summary>
    /// Описание или примечание конфигурации.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Выбрана ли конфигурация для включения в спецификацию.
    /// </summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// ViewModel диалогового окна выбора конфигураций (исполнений) сборки SolidWorks.
/// Поддерживает автоматическое определение типа спецификации (единичная / групповая).
/// </summary>
public sealed class ConfigurationSelectorViewModel : ViewModelBase
{
    private bool? _dialogResult;
    private SpecificationFormType _selectedGroupFormType = SpecificationFormType.GroupVariantA;
    private bool _mergeCommonDocumentation;

    public ConfigurationSelectorViewModel(
        IEnumerable<string> configurationNames,
        string? activeConfigurationName = null,
        SpecificationFormType initialGroupFormType = SpecificationFormType.GroupVariantA,
        bool initialMergeCommonDocumentation = false)
    {
        Configurations = new ObservableCollection<ConfigurationItemViewModel>();
        _selectedGroupFormType = initialGroupFormType is SpecificationFormType.GroupVariantB or SpecificationFormType.GroupVariantG
            ? SpecificationFormType.GroupVariantB
            : SpecificationFormType.GroupVariantA;
        _mergeCommonDocumentation = initialMergeCommonDocumentation;

        var active = activeConfigurationName?.Trim() ?? string.Empty;
        var names = configurationNames?.ToList() ?? new List<string>();

        if (names.Count == 0 && !string.IsNullOrEmpty(active))
        {
            names.Add(active);
        }

        var usedSuffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < names.Count; i++)
        {
            var trimmed = names[i].Trim();
            var isActive = string.Equals(trimmed, active, StringComparison.OrdinalIgnoreCase);
            // По умолчанию выбираем активную конфигурацию, либо первую, если активная не найдена
            var isSelected = isActive || (names.Count == 1);
            var suffix = ConfigurationItemViewModel.InferSuffix(trimmed, isActive, i);
            while (!usedSuffixes.Add(suffix))
            {
                suffix = $"{usedSuffixes.Count:00}";
            }

            var item = new ConfigurationItemViewModel(trimmed, isActive, isSelected, suffix: suffix);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ConfigurationItemViewModel.IsSelected))
                {
                    OnPropertyChanged(nameof(SelectedCount));
                    OnPropertyChanged(nameof(IsGroupSpecification));
                    OnPropertyChanged(nameof(SpecificationTypeSummary));
                    OnPropertyChanged(nameof(CanConfirm));
                }
            };

            Configurations.Add(item);
        }

        // Если ничего не выбрано, выбираем первую
        if (Configurations.Count > 0 && !Configurations.Any(c => c.IsSelected))
        {
            Configurations[0].IsSelected = true;
        }

        SelectAllCommand = new RelayCommand(_ => SetAllSelected(true));
        UnselectAllCommand = new RelayCommand(_ => SetAllSelected(false));
        SelectActiveOnlyCommand = new RelayCommand(_ => SetActiveOnly());
        ConfirmCommand = new RelayCommand(_ => Confirm(), _ => CanConfirm);
        CancelCommand = new RelayCommand(_ => Cancel());
    }

    /// <summary>
    /// Список доступных конфигураций сборки.
    /// </summary>
    public ObservableCollection<ConfigurationItemViewModel> Configurations { get; }

    /// <summary>
    /// Количество выбранных конфигураций.
    /// </summary>
    public int SelectedCount => Configurations.Count(c => c.IsSelected);

    /// <summary>
    /// Формируется ли групповая спецификация (выбрано 2 или более исполнений).
    /// </summary>
    public bool IsGroupSpecification => SelectedCount > 1;

    /// <summary>
    /// Выбранный вариант групповой спецификации (Вариант А или Вариант Б по ГОСТ 2.106).
    /// </summary>
    public SpecificationFormType SelectedGroupFormType
    {
        get => _selectedGroupFormType;
        set
        {
            if (SetProperty(ref _selectedGroupFormType, value))
            {
                OnPropertyChanged(nameof(IsVariantA));
                OnPropertyChanged(nameof(IsVariantB));
                OnPropertyChanged(nameof(SpecificationTypeSummary));
            }
        }
    }

    public bool IsVariantA
    {
        get => SelectedGroupFormType == SpecificationFormType.GroupVariantA;
        set
        {
            if (value) SelectedGroupFormType = SpecificationFormType.GroupVariantA;
        }
    }

    public bool IsVariantB
    {
        get => SelectedGroupFormType == SpecificationFormType.GroupVariantB;
        set
        {
            if (value) SelectedGroupFormType = SpecificationFormType.GroupVariantB;
        }
    }

    /// <summary>
    /// Объединять ли сборочные чертежи (СБ) выбранных исполнений в одну общую строку раздела «Документация».
    /// </summary>
    public bool MergeCommonDocumentation
    {
        get => _mergeCommonDocumentation;
        set => SetProperty(ref _mergeCommonDocumentation, value);
    }

    /// <summary>
    /// Текстовое резюме выбранного типа спецификации.
    /// </summary>
    public string SpecificationTypeSummary
    {
        get
        {
            var loc = LocalizationManager.Instance;
            var isRu = loc.IsRussian;
            if (SelectedCount == 0)
            {
                return loc.GetString("ConfigSelector.SelectAtLeastOne", isRu ? "Выберите хотя бы одно исполнение для спецификации" : "Please select at least one configuration");
            }
            if (SelectedCount == 1)
            {
                return loc.GetString("ConfigSelector.SummarySingle", isRu ? "Тип: Единичная спецификация (1 исполнение)" : "Type: Single specification (1 execution)");
            }

            var variantLabel = IsVariantB
                ? loc.GetString("ConfigSelector.VariantBShort", isRu ? "Вариант Б" : "Variant B")
                : loc.GetString("ConfigSelector.VariantAShort", isRu ? "Вариант А" : "Variant A");
            return loc.Format("ConfigSelector.SummaryGroupFmt", isRu ? "Тип: Групповая спецификация — {1} ({0} исполнений)" : "Type: Group specification — {1} ({0} executions)", SelectedCount, variantLabel);
        }
    }

    /// <summary>
    /// Признак возможности подтверждения выбора.
    /// </summary>
    public bool CanConfirm => SelectedCount > 0;

    /// <summary>
    /// Результат диалога для закрытия окна View.
    /// </summary>
    public bool? DialogResult
    {
        get => _dialogResult;
        set => SetProperty(ref _dialogResult, value);
    }

    public ICommand SelectAllCommand { get; }
    public ICommand UnselectAllCommand { get; }
    public ICommand SelectActiveOnlyCommand { get; }
    public ICommand ConfirmCommand { get; }
    public ICommand CancelCommand { get; }

    /// <summary>
    /// Возвращает список имен конфигураций, выбранных пользователем.
    /// </summary>
    public IReadOnlyList<string> GetSelectedConfigurationNames() =>
        Configurations
            .Where(c => c.IsSelected)
            .Select(c => c.Name)
            .ToList();

    /// <summary>Возвращает выбранные исполнения с их суффиксами и флагом базового исполнения.</summary>
    public List<ConfigurationData> GetSelectedConfigurations()
    {
        var selected = Configurations.Where(c => c.IsSelected).ToList();
        var hasExplicitActive = selected.Any(c => c.IsActive);
        return selected.Select((c, idx) => new ConfigurationData
        {
            Name = c.Name,
            Suffix = string.IsNullOrWhiteSpace(c.Suffix) ? $"{idx:00}" : c.Suffix.Trim(),
            IsBase = hasExplicitActive ? c.IsActive : idx == 0,
            IncludeInSpecification = true
        }).ToList();
    }

    /// <summary>Возвращает итоговую форму спецификации (единичная или выбранный групповой вариант).</summary>
    public SpecificationFormType GetEffectiveFormType() =>
        IsGroupSpecification ? SelectedGroupFormType : SpecificationFormType.Single;

    private void SetAllSelected(bool selected)
    {
        foreach (var config in Configurations)
        {
            config.IsSelected = selected;
        }
    }

    private void SetActiveOnly()
    {
        foreach (var config in Configurations)
        {
            config.IsSelected = config.IsActive;
        }

        // Если активной не было, выбираем первую
        if (Configurations.Count > 0 && !Configurations.Any(c => c.IsSelected))
        {
            Configurations[0].IsSelected = true;
        }
    }

    private void Confirm()
    {
        if (CanConfirm)
        {
            DialogResult = true;
        }
    }

    private void Cancel()
    {
        DialogResult = false;
    }
}
