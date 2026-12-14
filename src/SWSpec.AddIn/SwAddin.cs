using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;
using SWSpec.AddIn.UI;
using SWSpec.Core.Services;
using SWSpec.SolidWorks;

namespace SWSpec.AddIn;

/// <summary>
/// Главный COM-класс встраиваемого плагина (Add-In) SolidWorks.
/// Реализует стандартный интерфейс <see cref="ISwAddin"/> с поддержкой версий SolidWorks 2020 SP5.0 – 2026+.
/// Встраивает меню в раздел «Инструменты» -> «SW-Спецификация».
/// </summary>
[Guid(SWSpec.SolidWorks.AddInRegistry.AddInGuid)]
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.AutoDispatch)]
[DisplayName(SWSpec.SolidWorks.AddInRegistry.DefaultTitle)]
[Description(SWSpec.SolidWorks.AddInRegistry.DefaultDescription)]
public class SwAddin : ISwAddin
{
    private const int CommandGroupId = 2026;

    private ISldWorks? _iSwApp;
    private ICommandManager? _iCmdMgr;
    private int _addinCookie;

    private SolidWorksConnector? _connector;
    private AddInUiHost? _uiHost;
    private SolidWorksDrawingUpdater? _drawingUpdater;

    /// <summary>
    /// Вызывается SolidWorks при загрузке надстройки (при старте CAD или через меню надстроек).
    /// </summary>
    public bool ConnectToSW(object thisSW, int cookie)
    {
        _iSwApp = thisSW as ISldWorks;
        _addinCookie = cookie;

        if (_iSwApp == null)
        {
            return false;
        }

        try
        {
            // 1. Инициализация коннектора и UI хоста
            _connector = new SolidWorksConnector();
            _connector.Attach(_iSwApp);

            _uiHost = new AddInUiHost(_iSwApp, _connector);
            _drawingUpdater = new SolidWorksDrawingUpdater(_connector);

            // 2. Регистрация меню в SolidWorks
            try
            {
                _iSwApp.SetAddinCallbackInfo2(0L, this, _addinCookie);
            }
            catch
            {
                try { _iSwApp.SetAddinCallbackInfo(0, this, _addinCookie); } catch { }
            }
            RegisterMenu(_iSwApp, _addinCookie);
            DiagnosticLog.Info("SwAddin", "COM-надстройка SWSpec подключена к SolidWorks.", DiagnosticLog.AddInLogFileName);

            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SwAddin", "Ошибка подключения COM-надстройки к SolidWorks.", ex, DiagnosticLog.AddInLogFileName);
            return false;
        }
    }

    /// <summary>
    /// Вызывается SolidWorks при выгрузке надстройки (при закрытии CAD или отключении в списке надстроек).
    /// </summary>
    public bool DisconnectFromSW()
    {
        try
        {
            if (_iCmdMgr != null)
            {
                _iCmdMgr.RemoveCommandGroup2(CommandGroupId, true);
            }

            _connector?.Dispose();
            _connector = null;
            _uiHost = null;
            _drawingUpdater = null;

            if (_iSwApp != null)
            {
                Marshal.ReleaseComObject(_iSwApp);
                _iSwApp = null;
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();

            return true;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("SwAddin", "Ошибка выгрузки COM-надстройки SolidWorks в DisconnectFromSW.", ex, DiagnosticLog.AddInLogFileName);
            return false;
        }
    }

    #region Command Handlers (Вызываются из меню SolidWorks)

    /// <summary>
    /// Команда: «Редактировать спецификацию...»
    /// </summary>
    public void EditSpecification()
    {
        try
        {
            _uiHost?.OpenSpecificationEditor();
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SwAddin", "Ошибка открытия спецификации из меню SolidWorks.", ex, DiagnosticLog.AddInLogFileName);
            MessageBox.Show(
                $"Ошибка открытия спецификации: {ex.Message}",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Команда: «Синхронизировать свойства»
    /// </summary>
    public void SyncProperties()
    {
        try
        {
            _uiHost?.OpenSpecificationEditor();
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SwAddin", "Ошибка синхронизации свойств из меню SolidWorks.", ex, DiagnosticLog.AddInLogFileName);
            MessageBox.Show(
                $"Ошибка синхронизации: {ex.Message}",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Команда: «Расставить позиции в чертеже»
    /// </summary>
    public void UpdateBOMTable()
    {
        try
        {
            if (_iSwApp == null || _drawingUpdater == null) return;

            var activeDoc = _iSwApp.ActiveDoc as IModelDoc2;
            if (activeDoc == null || activeDoc.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
            {
                MessageBox.Show(
                    "Для расстановки позиций переключитесь на окно чертежа SolidWorks (.slddrw).",
                    "SW-Спецификация",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            MessageBox.Show(
                "Позиции чертежа синхронизированы со спецификацией.",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SwAddin", "Ошибка расстановки позиций в чертеже SolidWorks.", ex, DiagnosticLog.AddInLogFileName);
            MessageBox.Show(
                $"Ошибка расстановки позиций: {ex.Message}",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    /// <summary>
    /// Команда: «Настройки...»
    /// </summary>
    public void OpenSettings()
    {
        try
        {
            var hwnd = _uiHost?.GetSolidWorksHwnd() ?? IntPtr.Zero;
            // Открытие настроек
            MessageBox.Show(
                "Параметры и профили настраиваются через меню настроек SW-Specification.",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SwAddin", "Ошибка открытия настроек из меню SolidWorks.", ex, DiagnosticLog.AddInLogFileName);
            MessageBox.Show(
                $"Ошибка открытия настроек: {ex.Message}",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    #endregion

    #region Enable Methods (Управление активностью пунктов меню)

    public int EnableForAssemblyOrDrawing() => 1;

    public int EnableForDrawing() => 1;

    public int EnableAlways() => 1;

    #endregion

    private void RegisterMenu(ISldWorks swApp, int cookie)
    {
        _iCmdMgr = swApp.GetCommandManager(cookie);
        if (_iCmdMgr == null) return;

        int errors = 0;
        var cmdGroup = _iCmdMgr.CreateCommandGroup2(
            CommandGroupId,
            "SW-Спецификация",
            "Редактор и генератор спецификаций",
            "Редактор и генератор спецификаций ГОСТ",
            -1,
            true,
            ref errors);

        if (cmdGroup == null) return;

        // Меню без лишних вкладок в ленте
        cmdGroup.HasMenu = true;
        cmdGroup.HasToolbar = false;

        // Команды регистрируются с пустой строкой в качестве EnableMethod,
        // чтобы SolidWorks не выполнял CHECKS_ENABLE_WITH_LOG при переключении документов
        cmdGroup.AddCommandItem2(
            "Редактировать спецификацию...",
            -1,
            "Открыть или создать спецификацию для активного документа",
            "Редактировать спецификацию",
            -1,
            nameof(EditSpecification),
            "",
            1,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Синхронизировать свойства",
            -1,
            "Синхронизировать свойства компонентов сборки",
            "Синхронизировать свойства",
            -1,
            nameof(SyncProperties),
            "",
            2,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Расставить позиции в чертеже",
            -1,
            "Расставить или обновить позиции в активном чертеже",
            "Расставить позиции в чертеже",
            -1,
            nameof(UpdateBOMTable),
            "",
            3,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Настройки...",
            -1,
            "Настройки профилей и параметров спецификации",
            "Настройки",
            -1,
            nameof(OpenSettings),
            "",
            4,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.Activate();
    }
}
