using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SWSpec.Core.Configuration;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.SolidWorks;
using SWSpec.UI.ViewModels;
using SWSpec.UI.Views;

namespace SWSpec.AddIn.UI;

/// <summary>
/// Управляет жизненным циклом и отображением окон редактора спецификации,
/// привязывая дескриптор владельца к главному окну SolidWorks (Owner = HWND)
/// и обеспечивая автоматическое связывание файлов .swspec рядом со сборкой.
/// </summary>
public sealed class AddInUiHost
{
    private readonly ISldWorks _swApp;
    private readonly ISolidWorksConnector _connector;
    private readonly SolidWorksAssemblyReader _assemblyReader;
    private readonly AssemblyMergeService _mergeService;
    private readonly SwSpecFileSerializer _serializer = new();
    private Window? _activeEditorWindow;

    public AddInUiHost(ISldWorks swApp, ISolidWorksConnector connector)
    {
        _swApp = swApp ?? throw new ArgumentNullException(nameof(swApp));
        _connector = connector ?? throw new ArgumentNullException(nameof(connector));
        _assemblyReader = new SolidWorksAssemblyReader(_connector);
        _mergeService = new AssemblyMergeService();
    }

    /// <summary>
    /// Получает дескриптор главного окна SolidWorks (HWND x64).
    /// </summary>
    public IntPtr GetSolidWorksHwnd()
    {
        try
        {
            var frame = (IFrame)_swApp.IFrameObject();
            if (frame != null)
            {
                return new IntPtr(frame.GetHWndx64());
            }
        }
        catch
        {
            // Подавление ошибок при получении фрейма SolidWorks
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Открывает или активирует полноэкранный редактор спецификации для активного документа CAD.
    /// </summary>
    public void OpenSpecificationEditor()
    {
        // Если окно уже открыто — выводим на передний план
        if (_activeEditorWindow != null && _activeEditorWindow.IsLoaded)
        {
            if (_activeEditorWindow.WindowState == WindowState.Minimized)
            {
                _activeEditorWindow.WindowState = WindowState.Maximized;
            }
            _activeEditorWindow.Activate();
            return;
        }

        var activeDoc = _swApp.ActiveDoc as IModelDoc2;
        if (activeDoc == null)
        {
            MessageBox.Show(
                "Нет активного документа SolidWorks.\nОткройте сборку (.sldasm) или чертеж (.slddrw).",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        IModelDoc2? assemblyDoc = null;
        var docType = (swDocumentTypes_e)activeDoc.GetType();

        if (docType == swDocumentTypes_e.swDocASSEMBLY)
        {
            assemblyDoc = activeDoc;
        }
        else if (docType == swDocumentTypes_e.swDocDRAWING)
        {
            assemblyDoc = ResolveAssemblyFromDrawing(activeDoc as IDrawingDoc);
            if (assemblyDoc == null)
            {
                MessageBox.Show(
                    "В активном чертеже не найдена ссылка на модель сборки.\nУбедитесь, что на чертеже размещен хотя бы один вид сборки.",
                    "SW-Спецификация",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
        }
        else
        {
            MessageBox.Show(
                "Спецификация формируется для сборок (.sldasm) или чертежей сборок (.slddrw).\nТекущий документ является деталью.",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var assemblyPath = assemblyDoc.GetPathName();
        if (string.IsNullOrWhiteSpace(assemblyPath) || !File.Exists(assemblyPath))
        {
            MessageBox.Show(
                "Пожалуйста, сохраните файл сборки перед созданием спецификации.",
                "SW-Спецификация",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var swspecPath = Path.ChangeExtension(assemblyPath, ".swspec");
        SpecificationDocument specDoc;

        var parentHwnd = GetSolidWorksHwnd();

        if (File.Exists(swspecPath))
        {
            // 1. Файл спецификации уже существует рядом со сборкой: загружаем и выполняем Smart Merge
            try
            {
                var json = File.ReadAllText(swspecPath);
                specDoc = _serializer.Deserialize(json);
            }
            catch (Exception ex)
            {
                var result = MessageBox.Show(
                    $"Не удалось прочитать существующий файл спецификации:\n{ex.Message}\n\nСоздать новую спецификацию?",
                    "SW-Спецификация",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Error);

                if (result != MessageBoxResult.Yes) return;
                specDoc = new SpecificationDocument();
            }

            var snapshot = _assemblyReader.ReadAssembly(assemblyDoc);
            _mergeService.MergeIntoDocument(specDoc, snapshot);
        }
        else
        {
            // 2. Первичное создание: показываем диалог выбора конфигураций (исполнений)
            var configNames = GetAssemblyConfigurationNames(assemblyDoc);
            var activeConfigName = assemblyDoc.ConfigurationManager?.ActiveConfiguration?.Name ?? string.Empty;

            var selectorVm = new ConfigurationSelectorViewModel(configNames, activeConfigName);
            var selectorWnd = new ConfigurationSelectorWindow(selectorVm);

            if (parentHwnd != IntPtr.Zero)
            {
                new WindowInteropHelper(selectorWnd).Owner = parentHwnd;
            }

            var confirmed = selectorWnd.ShowDialog();
            if (confirmed != true)
            {
                return;
            }

            var selectedConfigs = selectorVm.GetSelectedConfigurationNames();
            specDoc = CreateNewSpecification(assemblyDoc, selectedConfigs);

            // Автоматически сохраняем начальный файл .swspec рядом со сборкой
            try
            {
                var json = _serializer.Serialize(specDoc);
                File.WriteAllText(swspecPath, json);
            }
            catch
            {
                // Подавление ошибок начального автосохранения
            }
        }

        // 3. Открытие главного окна редактора
        LaunchEditorWindow(specDoc, swspecPath, parentHwnd);
    }

    /// <summary>
    /// Находит модель сборки, на которую ссылается первый вид чертежа.
    /// </summary>
    private static IModelDoc2? ResolveAssemblyFromDrawing(IDrawingDoc? drawingDoc)
    {
        if (drawingDoc == null) return null;

        try
        {
            var sheet = (ISheet)drawingDoc.GetCurrentSheet();
            var views = (object[])sheet.GetViews();
            if (views != null)
            {
                foreach (IView view in views.Cast<IView>())
                {
                    var refDoc = view.ReferencedDocument as IModelDoc2;
                    if (refDoc != null && refDoc.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
                    {
                        return refDoc;
                    }
                }
            }
        }
        catch
        {
            // Подавление ошибок обхода видов
        }

        return null;
    }

    private static IReadOnlyList<string> GetAssemblyConfigurationNames(IModelDoc2 modelDoc)
    {
        try
        {
            var names = modelDoc.GetConfigurationNames() as string[];
            if (names != null && names.Length > 0)
            {
                return names;
            }
        }
        catch
        {
            // Подавление ошибок чтения имен конфигураций
        }

        return new List<string> { "00" };
    }

    private SpecificationDocument CreateNewSpecification(IModelDoc2 assemblyDoc, IReadOnlyList<string> selectedConfigs)
    {
        var doc = new SpecificationDocument
        {
            SourceAssemblyPath = assemblyDoc.GetPathName(),
            ActiveConfiguration = selectedConfigs.FirstOrDefault() ?? string.Empty
        };

        // Если выбрано несколько конфигураций — настраиваем групповую спецификацию
        if (selectedConfigs.Count > 1)
        {
            doc.FormType = SWSpec.Core.Enums.SpecificationFormType.GroupVariantA;
            foreach (var cfg in selectedConfigs)
            {
                doc.Configurations.Add(new ConfigurationData
                {
                    Name = cfg,
                    Suffix = cfg,
                    IsBase = string.Equals(cfg, doc.ActiveConfiguration, StringComparison.OrdinalIgnoreCase),
                    IncludeInSpecification = true
                });
            }
        }

        var snapshot = _assemblyReader.ReadAssembly(assemblyDoc);
        _mergeService.MergeIntoDocument(doc, snapshot);

        return doc;
    }

    private void LaunchEditorWindow(SpecificationDocument specDoc, string swspecPath, IntPtr parentHwnd)
    {
        // Создаем MainViewModel и инициализируем загруженный документ
        var mainVm = new MainViewModel();
        mainVm.LoadDocument(specDoc, swspecPath);

        // Создаем окно MainWindow
        var editorWnd = new Window
        {
            Title = $"SW-Specification - [{Path.GetFileName(swspecPath)}]",
            WindowState = WindowState.Maximized,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        if (parentHwnd != IntPtr.Zero)
        {
            new WindowInteropHelper(editorWnd).Owner = parentHwnd;
        }

        // Сохраняем ссылку на активное окно
        _activeEditorWindow = editorWnd;
        editorWnd.Closed += (_, _) => _activeEditorWindow = null;

        // При закрытии окна автоматически сохраняем спецификацию рядом со сборкой
        editorWnd.Closing += (_, _) =>
        {
            try
            {
                var json = _serializer.Serialize(specDoc);
                File.WriteAllText(swspecPath, json);
            }
            catch
            {
                // Подавление ошибок автосохранения при закрытии
            }
        };

        editorWnd.Show();
    }
}
