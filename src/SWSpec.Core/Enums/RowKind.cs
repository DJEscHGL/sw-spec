namespace SWSpec.Core.Enums;

/// <summary>
/// Тип строки спецификации.
/// </summary>
public enum RowKind
{
    /// <summary>Обычная строка компонента, документа или материала.</summary>
    Component = 0,

    /// <summary>Заголовок раздела спецификации (центрирован, подчеркнут).</summary>
    SectionHeader = 1,

    /// <summary>Пустая разделительная строка по ГОСТ 2.106.</summary>
    Blank = 2,

    /// <summary>Резервная строка в конце раздела (зарезервированный номер позиции).</summary>
    Reserve = 3,

    /// <summary>Строка продолжения многострочной ячейки после переноса текста.</summary>
    WrappedContinuation = 4,

    /// <summary>Заголовок блока «Переменные данные для исполнений» (Вариант А / Г).</summary>
    VariableDataHeader = 5,

    /// <summary>Заголовок конкретного исполнения (например, «АБВГ.301182.001-01»).</summary>
    ConfigurationHeader = 6
}
