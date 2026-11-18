using System;
using SWSpec.Core.Models;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Профиль заполнения основной надписи (соответствует файлам config/profiles/*.json).
/// Строго White-Label: профиль по умолчанию не содержит никаких фамилий или названий организаций.
/// </summary>
public sealed class StampProfile
{
    public string ProfileName { get; set; } = "default";
    public string Description { get; set; } = "Профиль основной надписи по умолчанию (White-Label)";
    public StampProfileData Stamp { get; set; } = new();

    /// <summary>
    /// Применяет непустые поля профиля к объекту основной надписи <see cref="StampData"/>.
    /// </summary>
    /// <param name="target">Целевой объект основной надписи.</param>
    /// <param name="overwriteExisting">Если false, заполняет только пустые поля целевой надписи.</param>
    public void ApplyTo(StampData target, bool overwriteExisting = false)
    {
        ArgumentNullException.ThrowIfNull(target);

        target.DevelopedBy   = MergeField(target.DevelopedBy, Stamp.DevelopedBy, overwriteExisting);
        target.CheckedBy     = MergeField(target.CheckedBy, Stamp.CheckedBy, overwriteExisting);
        target.TechControlBy = MergeField(target.TechControlBy, Stamp.TechControlBy, overwriteExisting);
        target.NormControlBy = MergeField(target.NormControlBy, Stamp.NormControlBy, overwriteExisting);
        target.ApprovedBy    = MergeField(target.ApprovedBy, Stamp.ApprovedBy, overwriteExisting);
        target.Organization  = MergeField(target.Organization, Stamp.Organization, overwriteExisting);
        target.Department    = MergeField(target.Department, Stamp.Department, overwriteExisting);
        target.Letter1       = MergeField(target.Letter1, Stamp.Letter1, overwriteExisting);
        target.Letter2       = MergeField(target.Letter2, Stamp.Letter2, overwriteExisting);
        target.Letter3       = MergeField(target.Letter3, Stamp.Letter3, overwriteExisting);
    }

    /// <summary>
    /// Проверяет, что профиль не содержит заполненных персональных или организационных данных (чистый White-Label).
    /// </summary>
    public bool IsBlankWhiteLabel() =>
        string.IsNullOrWhiteSpace(Stamp.DevelopedBy) &&
        string.IsNullOrWhiteSpace(Stamp.CheckedBy) &&
        string.IsNullOrWhiteSpace(Stamp.TechControlBy) &&
        string.IsNullOrWhiteSpace(Stamp.NormControlBy) &&
        string.IsNullOrWhiteSpace(Stamp.ApprovedBy) &&
        string.IsNullOrWhiteSpace(Stamp.Organization) &&
        string.IsNullOrWhiteSpace(Stamp.Department);

    public static StampProfile CreateDefaultWhiteLabel() => new();

    private static string MergeField(string currentValue, string profileValue, bool overwriteExisting)
    {
        if (string.IsNullOrWhiteSpace(profileValue))
        {
            return currentValue;
        }

        if (overwriteExisting || string.IsNullOrWhiteSpace(currentValue))
        {
            return profileValue.Trim();
        }

        return currentValue;
    }
}

/// <summary>
/// Поля исполнителей, организации и литер, сохраняемые в JSON-профиле основной надписи.
/// </summary>
public sealed class StampProfileData
{
    public string DevelopedBy { get; set; } = string.Empty;
    public string CheckedBy { get; set; } = string.Empty;
    public string TechControlBy { get; set; } = string.Empty;
    public string NormControlBy { get; set; } = string.Empty;
    public string ApprovedBy { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public string Department { get; set; } = string.Empty;
    public string Letter1 { get; set; } = string.Empty;
    public string Letter2 { get; set; } = string.Empty;
    public string Letter3 { get; set; } = string.Empty;
}
