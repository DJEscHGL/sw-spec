using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using SWSpec.Core.Configuration;
using SWSpec.Core.Models;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// ViewModel модального окна редактирования основной и дополнительной надписи (штампа) по ГОСТ 2.104-2006
/// с поддержкой White-Label JSON-профилей (<c>config/profiles/*.json</c>).
/// </summary>
public sealed class StampEditorViewModel : ViewModelBase
{
    private readonly ConfigManager? _configManager;
    private StampData _stamp;
    private string _selectedProfileName = "default";
    private string _newProfileName = string.Empty;
    private string _statusMessage = string.Empty;

    public StampEditorViewModel(StampData initialStamp, ConfigManager? configManager = null)
    {
        ArgumentNullException.ThrowIfNull(initialStamp);
        _stamp = initialStamp.Clone();
        _configManager = configManager;

        AvailableProfiles = new ObservableCollection<string>();
        LoadAvailableProfiles();

        ApplyProfileCommand = new RelayCommand(ExecuteApplyProfile);
        SaveAsProfileCommand = new RelayCommand(ExecuteSaveAsProfile);
        ClearPersonalFieldsCommand = new RelayCommand(ExecuteClearPersonalFields);
    }

    public ObservableCollection<string> AvailableProfiles { get; }

    public string SelectedProfileName
    {
        get => _selectedProfileName;
        set => SetField(ref _selectedProfileName, value);
    }

    public string NewProfileName
    {
        get => _newProfileName;
        set => SetField(ref _newProfileName, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetField(ref _statusMessage, value);
    }

    public string Designation { get => _stamp.Designation; set { _stamp.Designation = value; OnPropertyChanged(); } }
    public string Name { get => _stamp.Name; set { _stamp.Name = value; OnPropertyChanged(); } }
    public string Organization { get => _stamp.Organization; set { _stamp.Organization = value; OnPropertyChanged(); } }
    public string Department { get => _stamp.Department; set { _stamp.Department = value; OnPropertyChanged(); } }
    public string DevelopedBy { get => _stamp.DevelopedBy; set { _stamp.DevelopedBy = value; OnPropertyChanged(); } }
    public string DevelopedDate { get => _stamp.DevelopedDate; set { _stamp.DevelopedDate = value; OnPropertyChanged(); } }
    public string CheckedBy { get => _stamp.CheckedBy; set { _stamp.CheckedBy = value; OnPropertyChanged(); } }
    public string CheckedDate { get => _stamp.CheckedDate; set { _stamp.CheckedDate = value; OnPropertyChanged(); } }
    public string TechControlBy { get => _stamp.TechControlBy; set { _stamp.TechControlBy = value; OnPropertyChanged(); } }
    public string TechControlDate { get => _stamp.TechControlDate; set { _stamp.TechControlDate = value; OnPropertyChanged(); } }
    public string NormControlBy { get => _stamp.NormControlBy; set { _stamp.NormControlBy = value; OnPropertyChanged(); } }
    public string NormControlDate { get => _stamp.NormControlDate; set { _stamp.NormControlDate = value; OnPropertyChanged(); } }
    public string ApprovedBy { get => _stamp.ApprovedBy; set { _stamp.ApprovedBy = value; OnPropertyChanged(); } }
    public string ApprovedDate { get => _stamp.ApprovedDate; set { _stamp.ApprovedDate = value; OnPropertyChanged(); } }
    public string Letter1 { get => _stamp.Letter1; set { _stamp.Letter1 = value; OnPropertyChanged(); } }
    public string Letter2 { get => _stamp.Letter2; set { _stamp.Letter2 = value; OnPropertyChanged(); } }
    public string Letter3 { get => _stamp.Letter3; set { _stamp.Letter3 = value; OnPropertyChanged(); } }
    public string PrimaryApplication { get => _stamp.PrimaryApplication; set { _stamp.PrimaryApplication = value; OnPropertyChanged(); } }
    public string ReferenceNumber { get => _stamp.ReferenceNumber; set { _stamp.ReferenceNumber = value; OnPropertyChanged(); } }
    public string OriginalInventoryNumber { get => _stamp.OriginalInventoryNumber; set { _stamp.OriginalInventoryNumber = value; OnPropertyChanged(); } }
    public string ReplacedInventoryNumber { get => _stamp.ReplacedInventoryNumber; set { _stamp.ReplacedInventoryNumber = value; OnPropertyChanged(); } }
    public string DuplicateInventoryNumber { get => _stamp.DuplicateInventoryNumber; set { _stamp.DuplicateInventoryNumber = value; OnPropertyChanged(); } }

    public ICommand ApplyProfileCommand { get; }
    public ICommand SaveAsProfileCommand { get; }
    public ICommand ClearPersonalFieldsCommand { get; }

    public StampData GetEditedStamp() => _stamp.Clone();

    private void LoadAvailableProfiles()
    {
        AvailableProfiles.Clear();
        if (_configManager == null)
        {
            AvailableProfiles.Add("default");
            return;
        }

        foreach (var name in _configManager.ListProfileNames())
        {
            AvailableProfiles.Add(name);
        }

        if (AvailableProfiles.Count > 0 && !AvailableProfiles.Contains(SelectedProfileName))
        {
            SelectedProfileName = AvailableProfiles[0];
        }
    }

    private void ExecuteApplyProfile()
    {
        if (_configManager == null || string.IsNullOrWhiteSpace(SelectedProfileName))
        {
            return;
        }

        var profile = _configManager.LoadProfile(SelectedProfileName);
        profile.ApplyTo(_stamp, overwriteExisting: true);
        RaiseAllStampPropertiesChanged();
        StatusMessage = $"Применен профиль «{profile.ProfileName}»";
    }

    private void ExecuteSaveAsProfile()
    {
        if (_configManager == null)
        {
            return;
        }

        var targetName = string.IsNullOrWhiteSpace(NewProfileName) ? SelectedProfileName : NewProfileName.Trim();
        if (string.IsNullOrWhiteSpace(targetName) || string.Equals(targetName, "default", StringComparison.OrdinalIgnoreCase))
        {
            StatusMessage = "Укажите имя пользовательского профиля (профиль 'default' защищен как White-Label).";
            return;
        }

        var profile = new StampProfile
        {
            ProfileName = targetName,
            Description = $"Пользовательский профиль основной надписи ({targetName})",
            Stamp = new StampProfileData
            {
                DevelopedBy   = _stamp.DevelopedBy,
                CheckedBy     = _stamp.CheckedBy,
                TechControlBy = _stamp.TechControlBy,
                NormControlBy = _stamp.NormControlBy,
                ApprovedBy    = _stamp.ApprovedBy,
                Organization  = _stamp.Organization,
                Department    = _stamp.Department,
                Letter1       = _stamp.Letter1,
                Letter2       = _stamp.Letter2,
                Letter3       = _stamp.Letter3
            }
        };

        _configManager.SaveProfile(profile);
        LoadAvailableProfiles();
        SelectedProfileName = profile.ProfileName;
        NewProfileName = string.Empty;
        StatusMessage = $"Профиль «{profile.ProfileName}» сохранен в config/profiles/";
    }

    private void ExecuteClearPersonalFields()
    {
        _stamp.DevelopedBy = string.Empty;
        _stamp.CheckedBy = string.Empty;
        _stamp.TechControlBy = string.Empty;
        _stamp.NormControlBy = string.Empty;
        _stamp.ApprovedBy = string.Empty;
        _stamp.Organization = string.Empty;
        _stamp.Department = string.Empty;
        RaiseAllStampPropertiesChanged();
        StatusMessage = "Персональные и организационные поля очищены.";
    }

    private void RaiseAllStampPropertiesChanged()
    {
        OnPropertyChanged(nameof(Designation));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Organization));
        OnPropertyChanged(nameof(Department));
        OnPropertyChanged(nameof(DevelopedBy));
        OnPropertyChanged(nameof(DevelopedDate));
        OnPropertyChanged(nameof(CheckedBy));
        OnPropertyChanged(nameof(CheckedDate));
        OnPropertyChanged(nameof(TechControlBy));
        OnPropertyChanged(nameof(TechControlDate));
        OnPropertyChanged(nameof(NormControlBy));
        OnPropertyChanged(nameof(NormControlDate));
        OnPropertyChanged(nameof(ApprovedBy));
        OnPropertyChanged(nameof(ApprovedDate));
        OnPropertyChanged(nameof(Letter1));
        OnPropertyChanged(nameof(Letter2));
        OnPropertyChanged(nameof(Letter3));
        OnPropertyChanged(nameof(PrimaryApplication));
        OnPropertyChanged(nameof(ReferenceNumber));
        OnPropertyChanged(nameof(OriginalInventoryNumber));
        OnPropertyChanged(nameof(ReplacedInventoryNumber));
        OnPropertyChanged(nameof(DuplicateInventoryNumber));
    }
}
