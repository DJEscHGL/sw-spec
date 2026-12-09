using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SWSpec.Core.Models;
using SWSpec.Core.Services;

namespace SWSpec.UI.Services;

/// <summary>
/// Состояние подключения к SolidWorks и внутрипроцессному Add-In.
/// </summary>
public sealed record CadConnectionStatus(
    bool IsSolidWorksOpen,
    bool IsAddInActive,
    string SolidWorksVersion = "");

/// <summary>
/// Метаданные и список конфигураций активной сборки SolidWorks.
/// </summary>
public sealed record CadMetadataResponse(
    bool Ok,
    string ErrorCode,
    string ErrorMessage,
    string FilePath,
    string ActiveConfiguration,
    string SolidWorksVersion,
    IReadOnlyList<string> Configurations);

/// <summary>
/// Непроставленная позиция спецификации на чертеже SolidWorks.
/// </summary>
public sealed record CadBalloonMissingItem(
    string Pos,
    string Designation,
    string Name);

/// <summary>
/// Результат синхронизации выносок чертежа SolidWorks.
/// </summary>
public sealed record CadBalloonSyncResponse(
    bool Success,
    string DrawingFilePath,
    int Inspected,
    int Updated,
    int Unchanged,
    int Unmatched,
    string Message,
    IReadOnlyList<CadBalloonMissingItem> MissingItems);

/// <summary>
/// Результат чтения сборки SolidWorks с поддержкой нескольких конфигураций.
/// </summary>
public sealed record CadReadAssemblyResponse(
    bool Ok,
    string ErrorCode,
    string ErrorMessage,
    SwAssemblySnapshot? PrimarySnapshot,
    IReadOnlyDictionary<string, SwAssemblySnapshot> SnapshotsByConfig,
    IReadOnlyList<string> SelectedConfigurations);

/// <summary>
/// Результат пакетного применения свойств из имени файла (FileNameAsProp).
/// </summary>
public sealed record CadFileNameAsPropResponse(
    bool Success,
    string ErrorMessage,
    IReadOnlyList<string> UpdatedFiles,
    IReadOnlyList<string> SkippedNoUnderscore,
    IReadOnlyList<(string FilePath, string Error)> FailedFiles);

/// <summary>
/// Результат формирования ведомости покупных изделий (BuyTable) в Excel.
/// </summary>
public sealed record CadBuyTableResponse(
    bool Success,
    string ErrorMessage,
    string OutputFilePath,
    int ItemCount);

/// <summary>
/// Контракт моста между UI/ViewModel и интеграцией SolidWorks + внешними инструментами (PDF-экспорт).
/// </summary>
public interface ICadBridgeService
{
    CadConnectionStatus CheckStatus();

    CadMetadataResponse? TryGetMetadata(string? preferredPath = null);

    Task<CadReadAssemblyResponse> ReadAssemblyAsync(
        string? preferredPath,
        IReadOnlyList<string>? selectedConfigs,
        IProgress<(int Current, int Total, string Name)>? progress);

    CadReadAssemblyResponse LoadTransferFile(string transferFilePath);

    Task<CadBalloonSyncResponse> UpdateDrawingBalloonsAsync(
        SpecificationDocument document,
        string? targetDrawingPath,
        bool fromApp);

    /// <summary>
    /// Записывает свойства «Наименование» и «Обозначение» из имени файла в модели SolidWorks (FileNameAsProp).
    /// </summary>
    Task<CadFileNameAsPropResponse> ApplyFileNameAsPropertiesAsync(IReadOnlyList<string> filePaths);

    /// <summary>
    /// Формирует ведомость покупных изделий по активной сборке SolidWorks и сохраняет в Excel.
    /// </summary>
    Task<CadBuyTableResponse> GenerateBuyTableAsync(BuyTableMetadata metadata);

    /// <summary>
    /// Формирует ведомость заказных изделий по активной сборке SolidWorks и сохраняет в Excel.
    /// </summary>
    Task<CadBuyTableResponse> GenerateProductionTableAsync(BuyTableMetadata metadata);

    /// <summary>
    /// Формирует маршрутную ведомость («Шахматка») по активной сборке SolidWorks и сохраняет в Excel.
    /// </summary>
    Task<CadBuyTableResponse> GenerateRoutingMatrixAsync();

    (bool Success, string? ErrorMessage) ExportPdf(
        SpecificationDocument document,
        string outputPdfPath,
        string languageCode);

    bool ActivateSolidWorksWindow();
}
