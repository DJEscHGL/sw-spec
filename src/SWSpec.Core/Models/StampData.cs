namespace SWSpec.Core.Models;

/// <summary>
/// Данные основной и дополнительной надписей по ГОСТ 2.104-2006 (Форма 2 и Форма 2а).
/// Полностью White-Label: все значения по умолчанию пусты и заполняются из JSON-профиля или документа.
/// </summary>
public sealed class StampData
{
    /// <summary>Графа 1: Обозначение документа (например, «АБВГ.301182.001»).</summary>
    public string Designation { get; set; } = string.Empty;

    /// <summary>Графа 2: Наименование изделия.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Графа 9: Наименование или различительный индекс организации.</summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>Подразделение / отдел (дополнительный мета-атрибут профиля).</summary>
    public string Department { get; set; } = string.Empty;

    /// <summary>Графа 11: Разработал (фамилия).</summary>
    public string DevelopedBy { get; set; } = string.Empty;

    /// <summary>Дата подписи «Разработал».</summary>
    public string DevelopedDate { get; set; } = string.Empty;

    /// <summary>Графа 11: Проверил (фамилия).</summary>
    public string CheckedBy { get; set; } = string.Empty;

    /// <summary>Дата подписи «Проверил».</summary>
    public string CheckedDate { get; set; } = string.Empty;

    /// <summary>Графа 11: Технический контроль (фамилия).</summary>
    public string TechControlBy { get; set; } = string.Empty;

    /// <summary>Дата подписи «Т.контр.».</summary>
    public string TechControlDate { get; set; } = string.Empty;

    /// <summary>Графа 11: Нормоконтроль (фамилия).</summary>
    public string NormControlBy { get; set; } = string.Empty;

    /// <summary>Дата подписи «Н.контр.».</summary>
    public string NormControlDate { get; set; } = string.Empty;

    /// <summary>Графа 11: Утвердил (фамилия).</summary>
    public string ApprovedBy { get; set; } = string.Empty;

    /// <summary>Дата подписи «Утв.».</summary>
    public string ApprovedDate { get; set; } = string.Empty;

    /// <summary>Графа 4: Литера 1 (например, «О», «А»).</summary>
    public string Letter1 { get; set; } = string.Empty;

    /// <summary>Графа 4: Литера 2.</summary>
    public string Letter2 { get; set; } = string.Empty;

    /// <summary>Графа 4: Литера 3.</summary>
    public string Letter3 { get; set; } = string.Empty;

    /// <summary>Графа 25: Первичная применяемость (свойство ППрим).</summary>
    public string PrimaryApplication { get; set; } = string.Empty;

    /// <summary>Графа 24: Справочный номер.</summary>
    public string ReferenceNumber { get; set; } = string.Empty;

    /// <summary>Графа 19: Инвентарный номер подлинника.</summary>
    public string OriginalInventoryNumber { get; set; } = string.Empty;

    /// <summary>Графа 21: Взамен инвентарного номера.</summary>
    public string ReplacedInventoryNumber { get; set; } = string.Empty;

    /// <summary>Графа 22: Инвентарный номер дубликата.</summary>
    public string DuplicateInventoryNumber { get; set; } = string.Empty;

    /// <summary>Графа 7: Порядковый номер листа.</summary>
    public int SheetNumber { get; set; } = 1;

    /// <summary>Графа 8: Общее количество листов документа.</summary>
    public int TotalSheets { get; set; } = 1;

    /// <summary>Формат листа спецификации (по ГОСТ 2.106 — «А4»).</summary>
    public string SheetFormat { get; set; } = "А4";

    /// <summary>
    /// Создает глубокую копию объекта основной надписи (используется при пагинации листов).
    /// </summary>
    public StampData Clone() => new()
    {
        Designation              = Designation,
        Name                     = Name,
        Organization             = Organization,
        Department               = Department,
        DevelopedBy              = DevelopedBy,
        DevelopedDate            = DevelopedDate,
        CheckedBy                = CheckedBy,
        CheckedDate              = CheckedDate,
        TechControlBy            = TechControlBy,
        TechControlDate          = TechControlDate,
        NormControlBy            = NormControlBy,
        NormControlDate          = NormControlDate,
        ApprovedBy               = ApprovedBy,
        ApprovedDate             = ApprovedDate,
        Letter1                  = Letter1,
        Letter2                  = Letter2,
        Letter3                  = Letter3,
        PrimaryApplication       = PrimaryApplication,
        ReferenceNumber          = ReferenceNumber,
        OriginalInventoryNumber  = OriginalInventoryNumber,
        ReplacedInventoryNumber  = ReplacedInventoryNumber,
        DuplicateInventoryNumber = DuplicateInventoryNumber,
        SheetNumber              = SheetNumber,
        TotalSheets              = TotalSheets,
        SheetFormat              = SheetFormat
    };
}
