using System;
using SolidWorks.Interop.sldworks;

namespace SWSpec.SolidWorks;

/// <summary>
/// Контракт безопасного COM-подключения к запущенному экземпляру SolidWorks (2020–2026+).
/// Поддерживает как внешнее подключение (Standalone), так и привязку к экземпляру Add-In.
/// </summary>
public interface ISolidWorksConnector : IDisposable
{
    /// <summary>Активная COM-ссылка на приложение SolidWorks или <c>null</c>, если подключение отсутствует.</summary>
    ISldWorks? Application { get; }

    /// <summary>Признак активного и живого COM-соединения с экземпляром SolidWorks.</summary>
    bool IsConnected { get; }

    /// <summary>Читаемое представление версии SolidWorks (например, <c>SolidWorks 2024 SP2.0 (32.2.0)</c>).</summary>
    string SolidWorksVersion { get; }

    /// <summary>Исходная строка ревизии, возвращенная <c>ISldWorks.RevisionNumber()</c> (например, <c>28.5.0</c>).</summary>
    string RawRevisionNumber { get; }

    /// <summary>Описание последней ошибки подключения (или <c>null</c>, если ошибок не было).</summary>
    string? LastError { get; }

    /// <summary>
    /// Безопасно пытается подключиться к запущенному экземпляру <c>SldWorks.Application</c> через ROT.
    /// Никогда не выбрасывает необработанных исключений, если SolidWorks не установлен или не запущен.
    /// </summary>
    bool TryConnect(out string? errorMessage);

    /// <summary>
    /// Безопасно пытается подключиться к запущенному экземпляру <c>SldWorks.Application</c>.
    /// </summary>
    bool TryConnect();

    /// <summary>
    /// Привязывает коннектор к уже существующему экземпляру SolidWorks (используется в режиме Add-In).
    /// </summary>
    void Attach(ISldWorks application);

    /// <summary>
    /// Освобождает текущее подключение к SolidWorks без завершения работы самого приложения САПР.
    /// </summary>
    void Disconnect();

    /// <summary>Возвращает текущий активный документ SolidWorks или <c>null</c>.</summary>
    IModelDoc2? GetActiveDocument();

    /// <summary>Возвращает активный документ сборки (.SLDASM) или <c>null</c>, если открыт иной тип документа.</summary>
    IModelDoc2? GetActiveAssemblyDocument();

    /// <summary>Возвращает активный документ чертежа (.SLDDRW) или <c>null</c>, если открыт иной тип документа.</summary>
    IModelDoc2? GetActiveDrawingDocument();
}
