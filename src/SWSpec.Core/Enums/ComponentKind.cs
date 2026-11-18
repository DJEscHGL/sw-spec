namespace SWSpec.Core.Enums;

/// <summary>
/// Тип компонента САПР / изделия для классификации ЕСКД.
/// </summary>
public enum ComponentKind
{
    /// <summary>Не определён (требуется автоматическая классификация).</summary>
    Unknown = 0,

    /// <summary>Документ (сборочный чертеж, схема, ТУ и т.д.).</summary>
    Document = 1,

    /// <summary>Комплекс.</summary>
    Complex = 2,

    /// <summary>Сборочная единица (.sldasm).</summary>
    Assembly = 3,

    /// <summary>Деталь с чертежом (.sldprt).</summary>
    Part = 4,

    /// <summary>Деталь без чертежа (БЧ).</summary>
    PartWithoutDrawing = 5,

    /// <summary>Стандартное изделие (ГОСТ, ОСТ, ISO, DIN).</summary>
    StandardProduct = 6,

    /// <summary>Прочее (покупное) изделие.</summary>
    OtherProduct = 7,

    /// <summary>Материал.</summary>
    Material = 8,

    /// <summary>Комплект (ЗИП, монтажный комплект и т.д.).</summary>
    Kit = 9
}
