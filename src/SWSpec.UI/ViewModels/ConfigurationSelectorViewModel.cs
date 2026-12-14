using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Элемент списка конфигураций сборки для диалога выбора исполнений.
/// </summary>
public sealed class ConfigurationItemViewModel : ViewModelBase
{
    private bool _isSelected;

    public ConfigurationItemViewModel(string name, bool isActive, bool isSelected = false, string? description = null)
    {
        Name = name ?? string.Empty;
        IsActive = isActive;
        _isSelected = isSelected;
        var loc = LocalizationManager.Instance;
        Description = description ?? (isActive
            ? loc.GetString("ConfigSelector.ActiveItemDesc", loc.IsRussian ? "Активная конфигурация сборки" : "Active assembly configuration")
            : string.Empty);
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

    public ConfigurationSelectorViewModel(
        IEnumerable<string> configurationNames,
        string? activeConfigurationName = null)
    {
        Configurations = new ObservableCollection<ConfigurationItemViewModel>();

        var active = activeConfigurationName?.Trim() ?? string.Empty;
        var names = configurationNames?.ToList() ?? new List<string>();

        if (names.Count == 0 && !string.IsNullOrEmpty(active))
        {
            names.Add(active);
        }

        foreach (var name in names)
        {
            var trimmed = name.Trim();
            var isActive = string.Equals(trimmed, active, StringComparison.OrdinalIgnoreCase);
            // По умолчанию выбираем активную конфигурацию, либо первую, если активная не найдена
            var isSelected = isActive || (names.Count == 1);

            var item = new ConfigurationItemViewModel(trimmed, isActive, isSelected);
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
    /// Текстовое резюме выбранного типа спецификации.
    /// </summary>
    public string SpecificationTypeSummary
    {
        get
        {
            var loc = LocalizationManager.Instance;
            var isRu = loc.IsRussian;
            return SelectedCount switch
            {
                0 => loc.GetString("ConfigSelector.SelectAtLeastOne", isRu ? "Выберите хотя бы одно исполнение для спецификации" : "Please select at least one configuration"),
                1 => loc.GetString("ConfigSelector.SummarySingle", isRu ? "Тип: Единичная спецификация (1 исполнение)" : "Type: Single specification (1 execution)"),
                _ => loc.Format("ConfigSelector.SummaryGroupFmt", isRu ? "Тип: Групповая спецификация ({0} исполнений)" : "Type: Group specification ({0} executions)", SelectedCount)
            };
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
