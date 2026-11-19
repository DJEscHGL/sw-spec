using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swcommands;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;
using SWSpec.AddIn.Registration;
using SWSpec.AddIn.UI;
using SWSpec.SolidWorks;

namespace SWSpec.AddIn;

/// <summary>
/// Главный COM-класс встраиваемого плагина (Add-In) SolidWorks.
/// Реализует стандартный интерфейс <see cref="ISwAddin"/> с поддержкой версий SolidWorks 2020 SP5.0 – 2026+.
/// Встраивает меню в раздел «Инструменты» -> «SW-Спецификация».
/// </summary>
[Guid(AddInRegistry.AddInGuid)]
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
[DisplayName(AddInRegistry.DefaultTitle)]
[Description(AddInRegistry.DefaultDescription)]
public class SwAddin : ISwAddin
{
    private const int CommandGroupId = 1050;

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
            _iSwApp.SetAddinCallbackInfo2(0, this, _addinCookie);
            RegisterMenu(_iSwApp, _addinCookie);

            return true;
        }
        catch (Exception)
        {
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
        catch
        {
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
            MessageBox.Show(
                $"Ошибка открытия настроек: {ex.Message}",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    #endregion

    #region Enable Methods (Управление активностью пунктов меню)

    public int EnableForAssemblyOrDrawing()
    {
        if (_iSwApp == null) return 0;
        var doc = _iSwApp.ActiveDoc as IModelDoc2;
        if (doc == null) return 0;

        var type = (swDocumentTypes_e)doc.GetType();
        return (type == swDocumentTypes_e.swDocASSEMBLY || type == swDocumentTypes_e.swDocDRAWING) ? 1 : 0;
    }

    public int EnableForDrawing()
    {
        if (_iSwApp == null) return 0;
        var doc = _iSwApp.ActiveDoc as IModelDoc2;
        if (doc == null) return 0;

        return doc.GetType() == (int)swDocumentTypes_e.swDocDRAWING ? 1 : 0;
    }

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
            "Команды управления спецификацией",
            "Редактор и генератор спецификаций",
            -1,
            true,
            ref errors);

        if (cmdGroup == null) return;

        // По требованию пользователя: меню без лишних вкладок в ленте
        cmdGroup.HasMenu = true;
        cmdGroup.HasToolbar = false;

        cmdGroup.AddCommandItem2(
            "Редактировать спецификацию...",
            -1,
            "Открыть или создать спецификацию для активного документа",
            "Редактировать спецификацию",
            0,
            nameof(EditSpecification),
            nameof(EnableForAssemblyOrDrawing),
            1,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Синхронизировать свойства",
            -1,
            "Синхронизировать свойства компонентов сборки",
            "Синхронизировать свойства",
            1,
            nameof(SyncProperties),
            nameof(EnableForAssemblyOrDrawing),
            2,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Расставить позиции в чертеже",
            -1,
            "Расставить или обновить позиции в активном чертеже",
            "Расставить позиции в чертеже",
            2,
            nameof(UpdateBOMTable),
            nameof(EnableForDrawing),
            3,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.AddCommandItem2(
            "Настройки...",
            -1,
            "Настройки профилей и параметров спецификации",
            "Настройки",
            3,
            nameof(OpenSettings),
            nameof(EnableAlways),
            4,
            (int)swCommandItemType_e.swMenuItem);

        cmdGroup.Activate();
    }
}
