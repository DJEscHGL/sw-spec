using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using FluentAssertions;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.Behaviors;
using SWSpec.UI.Controls;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class Stage3To5FeaturesTests
{
    private static void RunSta(Action action)
    {
        ExceptionDispatchInfo? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        captured?.Throw();
    }

    // -------------------------------------------------------------------------
    // Этап 5: Мульти-документные вкладки
    // -------------------------------------------------------------------------

    [Fact]
    public void MultiDocumentTabs_ShouldIsolateUndoAndReuseOrActivateByFilePath()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"swspec_tabs_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var serializer = new SwSpecFileSerializer();
            var docA = new SpecificationDocument { Stamp = new StampData { Designation = "АБВГ.001", Name = "Узел А" } };
            docA.GetOrCreateSection(SectionType.Parts).Rows.Add(
                SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "1", "АБВГ.001.01", "Корпус", "1", ""));
            var pathA = Path.Combine(tempDir, "spec_a.swspec");
            serializer.SaveToFile(docA, pathA);

            var docB = new SpecificationDocument { Stamp = new StampData { Designation = "АБВГ.002", Name = "Узел Б" } };
            docB.GetOrCreateSection(SectionType.Parts).Rows.Add(
                SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "1", "АБВГ.002.01", "Крышка", "2", ""));
            var pathB = Path.Combine(tempDir, "spec_b.swspec");
            serializer.SaveToFile(docB, pathB);

            var vm = new MainViewModel();
            vm.Tabs.Should().HaveCount(1);

            // Открытие spec_a переиспользует чистую начальную вкладку
            vm.OpenFile(pathA).Should().BeTrue();
            vm.Tabs.Should().HaveCount(1);
            vm.CurrentFilePath.Should().Be(pathA);

            // Изменяем spec_a -> IsDirty = true, поэтому spec_b открывается в новой вкладке
            vm.TableEditor.InsertRow();
            vm.IsDirty.Should().BeTrue();
            vm.TableEditor.CanUndo.Should().BeTrue();

            vm.OpenFile(pathB).Should().BeTrue();
            vm.Tabs.Should().HaveCount(2);
            vm.CurrentFilePath.Should().Be(pathB);
            vm.TableEditor.CanUndo.Should().BeFalse(); // Стек Undo второй вкладки независим

            // Повторное открытие spec_a переключает на уже открытую вкладку без дублирования
            vm.OpenFile(pathA).Should().BeTrue();
            vm.Tabs.Should().HaveCount(2);
            vm.CurrentFilePath.Should().Be(pathA);
            vm.TableEditor.CanUndo.Should().BeTrue();

            // Циклическое переключение Ctrl+Tab / Ctrl+Shift+Tab
            vm.NextTabCommand.Execute(null);
            vm.CurrentFilePath.Should().Be(pathB);
            vm.PrevTabCommand.Execute(null);
            vm.CurrentFilePath.Should().Be(pathA);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    // -------------------------------------------------------------------------
    // Этап 3A: Ручной перенос строки в таблице (IsManualWrap)
    // -------------------------------------------------------------------------

    [Fact]
    public void ManualLineBreak_ShouldSplitAtCaretAndSurviveFormatAndRoundtrip()
    {
        var editor = new TableEditorViewModel();
        editor.ClearAllRows();
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));

        var row = SpecificationRowViewModel.CreateRow("А4", "", "1", "АБВГ.711111.001", "Кронштейн сварной усиленный", "2", "", "Детали");
        editor.Rows.Add(row);

        // Имитируем нажатие Shift+Enter перед словом «усиленный»
        int splitPos = "Кронштейн сварной ".Length;
        editor.SplitCellToManualContinuation(row, nameof(SpecificationRowViewModel.Name), row.Name, splitPos);

        editor.Rows.Should().HaveCount(3); // SectionHeader + Parent + ManualContinuation
        editor.Rows[1].Name.Should().Be("Кронштейн сварной");
        editor.Rows[2].Kind.Should().Be(RowKind.WrappedContinuation);
        editor.Rows[2].IsManualWrap.Should().BeTrue();
        editor.Rows[2].Name.Should().Be("усиленный");

        // «Оформить» (FormatSpecification) не должен склеивать ручной перенос обратно в одну строку
        editor.FormatSpecification();
        var parts = editor.Rows.Where(r => r.Kind == RowKind.Component).ToList();
        var conts = editor.Rows.Where(r => r.Kind == RowKind.WrappedContinuation).ToList();
        parts.Should().ContainSingle(r => r.Name == "Кронштейн сварной");
        conts.Should().ContainSingle(r => r.Name == "усиленный" && r.IsManualWrap);

        // Повторное нажатие «Оформить» идемпотентно
        editor.FormatSpecification();
        editor.Rows.Where(r => r.Kind == RowKind.WrappedContinuation && r.IsManualWrap && r.Name == "усиленный")
            .Should().HaveCount(1);

        // Сериализация .swspec v2.0 полностью сохраняет IsManualWrap
        var doc = new SpecificationDocument();
        editor.ExportToDocument(doc);
        var serializer = new SwSpecFileSerializer();
        var json = serializer.Serialize(doc);
        var restored = serializer.Deserialize(json);
        restored.GetAllFlatRows()
            .Should().ContainSingle(r => r.Kind == RowKind.WrappedContinuation && r.IsManualWrap && r.Name == "усиленный");
    }

    // -------------------------------------------------------------------------
    // Этап 3B: Быстрый поиск, буфер обмена и пакетные операции
    // -------------------------------------------------------------------------

    [Fact]
    public void SearchClipboardAndBatchOperations_ShouldWorkWithUndo()
    {
        var editor = new TableEditorViewModel();
        editor.ClearAllRows();
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
        var r1 = SpecificationRowViewModel.CreateRow("А4", "", "1", "Д-001", "Вал приводной", "1", "", "Детали");
        var r2 = SpecificationRowViewModel.CreateRow("А4", "", "2", "Д-002", "Фланец верхний", "2", "", "Детали");
        var r3 = SpecificationRowViewModel.CreateRow("А4", "", "3", "Д-003", "Вал ведомый", "1", "", "Детали");
        editor.Rows.Add(r1);
        editor.Rows.Add(r2);
        editor.Rows.Add(r3);

        // Поиск Ctrl+F
        editor.OpenSearch();
        editor.SearchQuery = "Вал";
        editor.HasSearchMatches.Should().BeTrue();
        editor.SearchResultText.Should().Be("1 / 2");
        editor.SelectedRow.Should().BeSameAs(r1);

        editor.FindNextMatch();
        editor.SearchResultText.Should().Be("2 / 2");
        editor.SelectedRow.Should().BeSameAs(r3);

        editor.FindPreviousMatch();
        editor.SelectedRow.Should().BeSameAs(r1);
        editor.CloseSearch();
        editor.IsSearchOpen.Should().BeFalse();

        // Пакетная блокировка и перенос в раздел «Сборочные единицы»
        editor.UpdateSelectedRows(new[] { r1, r3 });
        editor.TogglePositionLockOnSelectedRow();
        r1.IsPositionLocked.Should().BeTrue();
        r3.IsPositionLocked.Should().BeTrue();

        editor.MoveSelectedRowsToSection(SectionType.AssemblyUnits);
        r1.SectionType.Should().Be(SectionType.AssemblyUnits);
        r3.SectionType.Should().Be(SectionType.AssemblyUnits);
        editor.Rows.Should().Contain(r => r.IsSectionHeader && r.SectionType == SectionType.AssemblyUnits);

        // Буфер обмена TSV (включая строки из Excel)
        var tsv = TableEditorViewModel.SerializeRowsToClipboardText(new[] { r1, r2 });
        tsv.Should().Contain("Д-001\tВал приводной");
        editor.SelectedRow = r2;
        int pasted = editor.PasteRowsFromText("А3\t\t\tИМ-100\tКронштейн из Excel\t4\tПрим.\nВИНТ-М6\tВинт по 2 колонкам");
        pasted.Should().Be(2);
        editor.Rows.Should().Contain(r => r.Designation == "ИМ-100" && r.Quantity == "4");
        editor.Rows.Should().Contain(r => r.Designation == "ВИНТ-М6" && r.Name == "Винт по 2 колонкам");

        // Пакетное удаление + Undo
        int beforeDeleteCount = editor.Rows.Count;
        var toDelete = editor.Rows.Where(r => r.Designation is "ИМ-100" or "ВИНТ-М6").ToList();
        editor.UpdateSelectedRows(toDelete);
        editor.DeleteSelectedRow();
        editor.Rows.Should().HaveCount(beforeDeleteCount - 2);

        editor.Undo();
        editor.Rows.Should().HaveCount(beforeDeleteCount);
    }

    // -------------------------------------------------------------------------
    // Этап 3C: Автосохранение (AutosaveService) и векторная печать (DocumentPaginator)
    // -------------------------------------------------------------------------

    [Fact]
    public void AutosaveServiceAndPaginator_ShouldPersistRecoverAndRenderVectorPages()
    {
        var autosaveDir = Path.Combine(Path.GetTempPath(), $"swspec_autosave_test_{Guid.NewGuid():N}");
        try
        {
            var svc = new AutosaveService(autosaveDir);

            // Проверяем цикл Autosave в MainViewModel
            var vm = new MainViewModel();
            vm.TableEditor.InsertRow();
            vm.TableEditor.SelectedRow!.Name = "Шкив клиноременный несохранённый";
            vm.IsDirty.Should().BeTrue();

            int saved = vm.RunAutosavePass(svc);
            saved.Should().Be(1);
            var drafts = svc.ListDrafts();
            drafts.Should().ContainSingle(d => d.TabId == vm.ActiveTab.TabId);

            // Новый экземпляр MainViewModel восстанавливает черновик
            var recoveredVm = new MainViewModel();
            int recovered = recoveredVm.RecoverAutosaveDraftsIfPresent(svc, autoAcceptForTests: true);
            recovered.Should().Be(1);
            recoveredVm.IsDirty.Should().BeTrue();
            recoveredVm.TableEditor.Rows.Should().Contain(r => r.Name == "Шкив клиноременный несохранённый");
            svc.ListDrafts().Should().BeEmpty(); // После восстановления черновик удаляется из пула

            // Векторный пагинатор печати Ctrl+P (26 + 10 строк => 2 листа A4)
            RunSta(() =>
            {
                var sheetVm = new SheetPreviewViewModel();
                var rows = new List<SpecificationRowViewModel>();
                rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
                for (int i = 1; i <= 35; i++)
                {
                    rows.Add(SpecificationRowViewModel.CreateRow("А4", "", i.ToString(), $"Д-{i:D3}", $"Деталь {i}", "1", "", "Детали"));
                }

                sheetVm.UpdateFromSpecification(rows);
                var paginator = new SpecificationDocumentPaginator(sheetVm);
                paginator.IsPageCountValid.Should().BeTrue();
                paginator.PageCount.Should().Be(2);
                paginator.PageSize.Width.Should().BeInRange(790, 800);
                paginator.PageSize.Height.Should().BeInRange(1115, 1130);

                using var page0 = paginator.GetPage(0);
                using var page1 = paginator.GetPage(1);
                page0.Visual.Should().NotBeNull();
                page1.Visual.Should().NotBeNull();
            });
        }
        finally
        {
            if (Directory.Exists(autosaveDir)) Directory.Delete(autosaveDir, recursive: true);
        }
    }

    // -------------------------------------------------------------------------
    // Этап 4: Групповые спецификации ГОСТ 2.106 (Вариант А и Вариант Б) + PDF
    // -------------------------------------------------------------------------

    [Fact]
    public void GroupSpecifications_VariantAAndB_ShouldProcessSerializeAndExportPdf()
    {
        var selectorVm = new ConfigurationSelectorViewModel(
            new[] { "По умолчанию", "Исполнение-01", "Исполнение-02" },
            activeConfigurationName: "По умолчанию");
        selectorVm.Configurations[1].IsSelected = true;
        selectorVm.Configurations[2].IsSelected = true;
        selectorVm.IsGroupSpecification.Should().BeTrue();
        selectorVm.IsVariantB = true;
        selectorVm.GetEffectiveFormType().Should().Be(SpecificationFormType.GroupVariantB);
        var configs = selectorVm.GetSelectedConfigurations();
        configs.Select(c => c.Suffix).Should().Equal("00", "01", "02");

        // Строим 2 снимка с разными количествами деталей в исполнениях 00, 01, 02
        static SwAssemblySnapshot BuildSnap(string cfgName, int screwQty, string extraPartName) => new()
        {
            FilePath = @"D:\CAD\Assembly.SLDASM",
            ActiveConfiguration = cfgName,
            Configurations = new[] { "По умолчанию", "Исполнение-01", "Исполнение-02" },
            Designation = "АБВГ.301182.001",
            Name = "Шарнир приводной",
            Format = "А3",
            SolidWorksVersion = "SOLIDWORKS 2024",
            Components = new SwComponentSnapshot[]
            {
                new SwComponentSnapshot
                {
                    FilePath = @"D:\CAD\Frame.SLDPRT",
                    Configuration = cfgName,
                    Designation = "АБВГ.301182.002",
                    Name = "Корпус основной",
                    Quantity = 1,
                    SectionRaw = "Детали"
                },
                new SwComponentSnapshot
                {
                    FilePath = @"D:\CAD\Screw.SLDPRT",
                    Configuration = cfgName,
                    Designation = "",
                    Name = "Болт М8х20 ГОСТ 7798-70",
                    Quantity = screwQty,
                    SectionRaw = "Стандартные изделия"
                },
                new SwComponentSnapshot
                {
                    FilePath = $@"D:\CAD\{extraPartName}.SLDPRT",
                    Configuration = cfgName,
                    Designation = extraPartName == "Крышка" ? "АБВГ.301182.010" : "АБВГ.301182.011",
                    Name = extraPartName,
                    Quantity = 2,
                    SectionRaw = "Детали"
                }
            }
        };

        var vm = new MainViewModel();
        vm.ActiveTab.SnapshotsByConfig["По умолчанию"] = BuildSnap("По умолчанию", 4, "Крышка");
        vm.ActiveTab.SnapshotsByConfig["Исполнение-01"] = BuildSnap("Исполнение-01", 6, "Фланец");
        vm.ActiveTab.SnapshotsByConfig["Исполнение-02"] = BuildSnap("Исполнение-02", 8, "Фланец");
        vm.ActiveTab.LastAssemblySnapshot = vm.ActiveTab.SnapshotsByConfig["По умолчанию"];

        // 1. Проверка Варианта А: постоянная часть + блоки переменных данных
        vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantA);
        vm.CurrentFormType.Should().Be(SpecificationFormType.GroupVariantA);
        vm.TableEditor.Rows.Should().Contain(r => r.Kind == RowKind.VariableDataHeader);
        vm.TableEditor.Rows.Should().Contain(r => r.Kind == RowKind.ConfigurationHeader);
        vm.TableEditor.Rows.Should().Contain(r => r.Kind == RowKind.Component && r.Name == "Корпус основной");

        // 2. Проверка Варианта Б: матрица количеств 00 / 01 / 02
        vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantB);
        vm.CurrentFormType.Should().Be(SpecificationFormType.GroupVariantB);
        vm.SheetPreview.IsVariantBMatrix.Should().BeTrue();
        vm.SheetPreview.GetExecutionColumnsForSheet(1).Select(c => c.GetColumnHeader())
            .Should().Equal("00", "01", "02");

        var boltRow = vm.TableEditor.Rows.FirstOrDefault(r => r.Name == "Болт М8х20 ГОСТ 7798-70");
        boltRow.Should().NotBeNull();
        boltRow!["00"].Should().Be("4");
        boltRow["01"].Should().Be("6");
        boltRow["02"].Should().Be("8");

        var tempPdfA = Path.Combine(Path.GetTempPath(), $"swspec_groupA_{Guid.NewGuid():N}.pdf");
        var tempPdfB = Path.Combine(Path.GetTempPath(), $"swspec_groupB_{Guid.NewGuid():N}.pdf");
        try
        {
            // Сохранение и чтение Варианта Б через .swspec + экспорт PDF
            var docB = new SpecificationDocument
            {
                FormType = SpecificationFormType.GroupVariantB,
                Configurations = configs,
                Stamp = vm.SheetPreview.ExportToStamp()
            };
            vm.TableEditor.ExportToDocument(docB);
            var serializer = new SwSpecFileSerializer();
            var roundtripB = serializer.Deserialize(serializer.Serialize(docB));
            roundtripB.FormType.Should().Be(SpecificationFormType.GroupVariantB);
            roundtripB.Configurations.Should().HaveCount(3);
            roundtripB.GetAllFlatRows()
                .First(r => r.Name == "Болт М8х20 ГОСТ 7798-70")
                .ConfigurationQuantities["02"].Should().Be("8");

            RunSta(() =>
            {
                NativePdfExporter.Export(roundtripB, tempPdfB);
                var pdfBytesB = File.ReadAllBytes(tempPdfB);
                pdfBytesB.Length.Should().BeGreaterThan(2000);
                Encoding.ASCII.GetString(pdfBytesB, 0, 5).Should().Be("%PDF-");

                // То же для Варианта А
                vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantA);
                var docA = new SpecificationDocument
                {
                    FormType = SpecificationFormType.GroupVariantA,
                    Configurations = configs,
                    Stamp = vm.SheetPreview.ExportToStamp()
                };
                vm.TableEditor.ExportToDocument(docA);
                NativePdfExporter.Export(docA, tempPdfA);
                File.Exists(tempPdfA).Should().BeTrue();
                new FileInfo(tempPdfA).Length.Should().BeGreaterThan(2000);
            });
        }
        finally
        {
            if (File.Exists(tempPdfA)) File.Delete(tempPdfA);
            if (File.Exists(tempPdfB)) File.Delete(tempPdfB);
        }
    }

    [Fact]
    public void SectionHeaders_MaterialsAndBlankEditing_ShouldFormatWithSpacingAndPreserveDataBelow()
    {
        var vm = new MainViewModel();
        vm.TableEditor.ClearAllRows();
        vm.TableEditor.AddSectionHeaderByParameter(SectionType.Parts);

        // Автопромоут пустой стартовой строки при вводе текста
        var starterRow = vm.TableEditor.SelectedRow!;
        starterRow.Kind.Should().Be(RowKind.Blank);
        starterRow.Name = "Втулка бронзовая";
        starterRow.Quantity = "2";
        starterRow.Kind.Should().Be(RowKind.Component);
        starterRow.SectionType.Should().Be(SectionType.Parts);

        // Добавляем раздел «Материалы» — должен появиться разделитель до, заголовок и пустая строка после
        vm.TableEditor.AddSectionHeaderByParameter(SectionType.Materials);
        var matHeaderIdx = vm.TableEditor.Rows
            .Select((r, idx) => (r, idx))
            .First(x => x.r.IsSectionHeader && x.r.SectionType == SectionType.Materials)
            .idx;
        matHeaderIdx.Should().BeGreaterThan(0);
        vm.TableEditor.Rows[matHeaderIdx - 1].Kind.Should().Be(RowKind.Blank);
        vm.TableEditor.Rows[matHeaderIdx + 1].Kind.Should().Be(RowKind.Blank);

        // Вводим материал в выделенную строку под «Материалы»
        var matRow = vm.TableEditor.SelectedRow!;
        matRow.Name = "Сталь 45 ГОСТ 1050-88";
        matRow.Note = "1.2 кг";
        matRow.Kind.Should().Be(RowKind.Component);
        matRow.SectionType.Should().Be(SectionType.Materials);
        vm.SheetPreview.SheetRows.Should().Contain(r => r.Kind == RowKind.Component && r.Name == "Сталь 45 ГОСТ 1050-88");

        // Вставка нового раздела НАД существующей строкой данных переносит секцию строки и сохраняет оформление
        vm.TableEditor.SelectedRow = starterRow;
        vm.TableEditor.AddSectionHeaderByParameter(SectionType.StandardProducts);
        var stdHeaderIdx = vm.TableEditor.Rows
            .Select((r, idx) => (r, idx))
            .First(x => x.r.IsSectionHeader && x.r.SectionType == SectionType.StandardProducts)
            .idx;
        vm.TableEditor.Rows[stdHeaderIdx + 1].Kind.Should().Be(RowKind.Blank);

        // Добавляем строку под «Стандартные изделия» и проверяем «Оформить» (FormatSpecification)
        var extraRow = SpecificationRowViewModel.CreateRow("", "", "", "", "Болт М8х20", "4", "", "Стандартные изделия");
        vm.TableEditor.Rows.Insert(stdHeaderIdx + 2, extraRow);
        vm.TableEditor.FormatSpecification();

        vm.TableEditor.Rows.Should().Contain(r => r.Kind == RowKind.Component && r.Name == "Сталь 45 ГОСТ 1050-88" && r.SectionType == SectionType.Materials);
        vm.TableEditor.Rows.Should().Contain(r => r.Kind == RowKind.Component && r.Name == "Болт М8х20" && r.SectionType == SectionType.StandardProducts);
        vm.SheetPreview.SheetRows.Should().Contain(r => r.Kind == RowKind.Component && r.Name == "Сталь 45 ГОСТ 1050-88");
        vm.DocumentTree.Sections.First(s => s.SectionType == SectionType.Materials).ItemCount.Should().Be(1);
    }

    [Fact]
    public void Pagination_ShouldPreventOrphanSectionHeadersAndSupportManualPageBreak()
    {
        var vm = new MainViewModel();
        vm.TableEditor.ClearAllRows();
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        // 23 детали -> всего 25 строк на Листе 1 (1 свободная строка)
        for (int i = 1; i <= 23; i++)
        {
            vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateRow("А4", "", i.ToString(), $"Д-{i:D3}", $"Деталь {i}", "1", "", "Детали"));
        }

        // Добавляем «Материалы» — без переноса заголовок оказался бы один внизу 1-го листа!
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        var matHeader = SpecificationRowViewModel.CreateHeader(SectionType.Materials);
        vm.TableEditor.Rows.Add(matHeader);
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Materials));
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateRow("", "", "24", "", "Сталь 45 ГОСТ 1050-88", "", "1.2 кг", "Материалы"));

        vm.TableEditor.NotifyDocumentModified();

        // Лист 1 не должен заканчиваться заголовком «Материалы»; заголовок и материал переносятся на Лист 2
        vm.SheetPreview.TotalPages.Should().Be(2);
        var sheet1 = vm.SheetPreview.GetRowsForSheet(1);
        var sheet2 = vm.SheetPreview.GetRowsForSheet(2);
        sheet1.Should().NotContain(r => r.IsSectionHeader && r.SectionType == SectionType.Materials);
        sheet2[0].IsSectionHeader.Should().BeTrue();
        sheet2[0].SectionType.Should().Be(SectionType.Materials);
        sheet2.Should().Contain(r => r.Name == "Сталь 45 ГОСТ 1050-88");

        // Ручной перенос другого раздела на новую страницу (PageBreakBefore) + round-trip .swspec
        var vm2 = new MainViewModel();
        vm2.TableEditor.ClearAllRows();
        vm2.TableEditor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
        vm2.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        vm2.TableEditor.Rows.Add(SpecificationRowViewModel.CreateRow("А4", "", "1", "Д-001", "Деталь 1", "1", "", "Детали"));
        vm2.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        var manualMatHeader = SpecificationRowViewModel.CreateHeader(SectionType.Materials);
        vm2.TableEditor.Rows.Add(manualMatHeader);
        vm2.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Materials));
        var steelRow = SpecificationRowViewModel.CreateRow("", "", "2", "", "Сталь 45 ГОСТ 1050-88", "", "1.2 кг", "Материалы");
        vm2.TableEditor.Rows.Add(steelRow);

        // Вызываем команду со строки материала (должна найти родительский заголовок «Материалы»)
        vm2.TableEditor.SelectedRow = steelRow;
        vm2.TableEditor.TogglePageBreakCommand.Execute(null);
        manualMatHeader.PageBreakBefore.Should().BeTrue();
        vm2.SheetPreview.TotalPages.Should().Be(2);
        vm2.SheetPreview.GetRowsForSheet(2)[0].SectionType.Should().Be(SectionType.Materials);

        var doc = new SpecificationDocument();
        vm2.TableEditor.ExportToDocument(doc);
        var serializer = new SwSpecFileSerializer();
        var roundtrip = serializer.Deserialize(serializer.Serialize(doc));
        roundtrip.GetAllFlatRows()
            .Should().ContainSingle(r => r.Kind == RowKind.SectionHeader && r.Section == SectionType.Materials && r.PageBreakBefore);
    }

    [Fact]
    public void SelectionSync_ShouldHighlightAcrossTreeTableAndSheetPreview()
    {
        var vm = new MainViewModel();
        vm.TableEditor.ClearAllRows();
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
        vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        for (int i = 1; i <= 26; i++)
        {
            vm.TableEditor.Rows.Add(SpecificationRowViewModel.CreateRow("А4", "", i.ToString(), $"Д-{i:D3}", $"Деталь {i}", "1", "", "Детали"));
        }
        vm.TableEditor.NotifyDocumentModified();

        // Деталь 25 оказывается на Листе 2 (строка 27 в плоском списке)
        var page2Row = vm.TableEditor.Rows.First(r => r.Name == "Деталь 25");

        // Выделение строки в таблице -> подсвечивает узел в дереве и перелистывает превью на Лист 2 с HighlightedRowId
        vm.TableEditor.SelectedRow = page2Row;
        vm.SheetPreview.HighlightedRowId.Should().Be(page2Row.Id);
        vm.SheetPreview.CurrentPage.Should().Be(2);
        vm.DocumentTree.SelectedSection.Should().NotBeNull();
        vm.DocumentTree.SelectedSection!.RowId.Should().Be(page2Row.Id);

        // Выделение другого узла в дереве -> выделяет строку в таблице и перелистывает превью обратно на Лист 1
        var partsNode = vm.DocumentTree.Sections.First(s => s.SectionType == SectionType.Parts);
        var child1 = partsNode.Children.First(c => c.ComponentName == "Деталь 1");
        vm.DocumentTree.SelectedSection = child1;
        vm.TableEditor.SelectedRow!.Name.Should().Be("Деталь 1");
        vm.SheetPreview.CurrentPage.Should().Be(1);
        vm.SheetPreview.HighlightedRowId.Should().Be(vm.TableEditor.SelectedRow.Id);
    }

    [Fact]
    public void GroupSpecification_MergeCommonDocumentationOption_ShouldCombineAssemblyDrawings()
    {
        var vm = new MainViewModel();
        var configs = new List<ConfigurationData>
        {
            new() { Name = "00", Suffix = "00", IsBase = true, IncludeInSpecification = true },
            new() { Name = "01", Suffix = "01", IsBase = false, IncludeInSpecification = true }
        };

        vm.ActiveTab.SnapshotsByConfig["00"] = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Asm.SLDASM",
            ActiveConfiguration = "00",
            Designation = "АБВГ.123456.001",
            Name = "Узел привода",
            Format = "А1",
            Components = new List<SwComponentSnapshot>
            {
                new SwComponentSnapshot
                {
                    FilePath = @"C:\CAD\PartA.SLDPRT",
                    Designation = "АБВГ.711111.001",
                    Name = "Корпус",
                    SectionRaw = "Детали",
                    Quantity = 1
                }
            }
        };

        vm.ActiveTab.SnapshotsByConfig["01"] = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Asm.SLDASM",
            ActiveConfiguration = "01",
            Designation = "АБВГ.123456.001-01",
            Name = "Узел привода",
            Format = "А1",
            Components = new List<SwComponentSnapshot>
            {
                new SwComponentSnapshot
                {
                    FilePath = @"C:\CAD\PartA.SLDPRT",
                    Designation = "АБВГ.711111.001",
                    Name = "Корпус",
                    SectionRaw = "Детали",
                    Quantity = 1
                }
            }
        };

        // Без объединения: в Варианте А создаются две отдельные строки СБ в блоках исполнений
        vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantA, mergeCommonDocumentation: false);
        var unmergedDocs = vm.TableEditor.Rows
            .Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation)
            .ToList();
        unmergedDocs.Should().HaveCount(2);
        unmergedDocs.Should().Contain(r => r.Designation == "АБВГ.123456.001СБ");
        unmergedDocs.Should().Contain(r => r.Designation == "АБВГ.123456.001-01СБ");

        // С опцией объединения: одна общая строка СБ в постоянной части раздела «Документация»
        vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantA, mergeCommonDocumentation: true);
        var mergedDocsA = vm.TableEditor.Rows
            .Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation)
            .ToList();
        mergedDocsA.Should().ContainSingle();
        mergedDocsA[0].Designation.Should().Be("АБВГ.123456.001СБ");
        vm.TableEditor.Rows.Should().NotContain(r => r.Kind == RowKind.VariableDataHeader);

        // И в Варианте Б также остаётся ровно одна строка СБ
        vm.ApplySelectedConfigurations(configs, SpecificationFormType.GroupVariantB, mergeCommonDocumentation: true);
        var mergedDocsB = vm.TableEditor.Rows
            .Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation)
            .ToList();
        mergedDocsB.Should().ContainSingle();
        mergedDocsB[0].Designation.Should().Be("АБВГ.123456.001СБ");
    }

    [Fact]
    public void TableEditor_MergeSelectedDocumentationRows_ShouldCombineAndSupportPartialAndUndo()
    {
        // Сценарий 1: Вариант А с 2 исполнениями -> объединение СБ переносит строку в постоянную часть и убирает пустой блок переменных данных
        var editor = new TableEditorViewModel();
        editor.ClearAllRows();
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Parts));
        editor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));
        editor.Rows.Add(SpecificationRowViewModel.CreateRow("А4", "", "1", "АБВГ.001", "Деталь", "1", "", "Детали"));
        editor.Rows.Add(SpecificationRowViewModel.CreateBlank(SectionType.Parts));

        editor.Rows.Add(SpecificationRowViewModel.FromCoreRow(SpecificationRow.CreateVariableDataHeader()));
        editor.Rows.Add(SpecificationRowViewModel.FromCoreRow(SpecificationRow.CreateConfigurationHeader("АБВГ.100", "00")));
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Documentation));
        var sb00 = SpecificationRowViewModel.CreateRow("А1", "", "", "АБВГ.100 СБ", "Сборочный чертеж", "", "", "Документация");
        sb00.ExecutionSuffix = "00";
        editor.Rows.Add(sb00);

        editor.Rows.Add(SpecificationRowViewModel.FromCoreRow(SpecificationRow.CreateConfigurationHeader("АБВГ.100-01", "01")));
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Documentation));
        var sb01 = SpecificationRowViewModel.CreateRow("А1", "", "", "АБВГ.100-01 СБ", "Сборочный чертеж", "", "", "Документация");
        sb01.ExecutionSuffix = "01";
        editor.Rows.Add(sb01);

        editor.UpdateSelectedRows(new[] { sb00, sb01 });
        editor.MergeDocumentationRowsCommand.CanExecute(null).Should().BeTrue();
        editor.MergeDocumentationRowsCommand.Execute(null);

        var docsAfter = editor.Rows.Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation).ToList();
        docsAfter.Should().ContainSingle();
        docsAfter[0].Designation.Should().Be("АБВГ.100 СБ");
        docsAfter[0].Note.Should().BeEmpty();
        editor.Rows.Should().NotContain(r => r.Kind == RowKind.VariableDataHeader);
        editor.Rows[0].Kind.Should().Be(RowKind.SectionHeader);
        editor.Rows[0].SectionType.Should().Be(SectionType.Documentation);

        // Undo должен полностью вернуть исходные две строки СБ по исполнениям
        editor.Undo();
        editor.Rows.Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation).Should().HaveCount(2);
        editor.Rows.Should().Contain(r => r.Kind == RowKind.VariableDataHeader);

        // Сценарий 2: 3 исполнения (00, 01, 02) — объединяем 00 и 01, а 02 остаётся со своим СБ
        editor.Rows.Add(SpecificationRowViewModel.FromCoreRow(SpecificationRow.CreateConfigurationHeader("АБВГ.100-02", "02")));
        editor.Rows.Add(SpecificationRowViewModel.CreateHeader(SectionType.Documentation));
        var sb02 = SpecificationRowViewModel.CreateRow("А1", "", "", "АБВГ.100-02 СБ", "Сборочный чертеж", "", "", "Документация");
        sb02.ExecutionSuffix = "02";
        editor.Rows.Add(sb02);

        var r00 = editor.Rows.First(r => r.Designation == "АБВГ.100 СБ");
        var r01 = editor.Rows.First(r => r.Designation == "АБВГ.100-01 СБ");
        editor.UpdateSelectedRows(new[] { r00, r01 });
        editor.MergeDocumentationRowsCommand.Execute(null);

        var partialDocs = editor.Rows.Where(r => r.Kind == RowKind.Component && r.SectionType == SectionType.Documentation).ToList();
        partialDocs.Should().HaveCount(2);
        partialDocs.Should().Contain(r => r.Designation == "АБВГ.100 СБ" && r.Note.Contains("00") && r.Note.Contains("01"));
        partialDocs.Should().Contain(r => r.Designation == "АБВГ.100-02 СБ");
    }

    [Fact]
    public void SpecificationDataGrid_AutoFitTextBlock_ShouldShrinkToFitCellWidth()
    {
        RunSta(() =>
        {
            var tb = new System.Windows.Controls.TextBlock
            {
                Text = "Переменные данные для исполнений",
                FontFamily = new System.Windows.Media.FontFamily("ГОСТ тип А, Segoe UI"),
                FontSize = 18.0,
                FontStyle = System.Windows.FontStyles.Italic,
                FontWeight = System.Windows.FontWeights.Bold,
                Width = 262.0,
                Padding = new System.Windows.Thickness(2, 0, 2, 0)
            };

            TextBlockAutoFit.SetBaseFontSize(tb, 18.0);
            TextBlockAutoFit.SetMinFontSize(tb, 9.5);
            TextBlockAutoFit.SetFitToCellWidth(tb, true);
            TextBlockAutoFit.UpdateFontSize(tb);

            tb.FontSize.Should().BeLessThan(18.0);
            tb.FontSize.Should().BeGreaterThanOrEqualTo(9.5);

            var ft = new System.Windows.Media.FormattedText(
                tb.Text,
                System.Globalization.CultureInfo.CurrentUICulture,
                System.Windows.FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch),
                tb.FontSize,
                System.Windows.Media.Brushes.Black,
                1.0);
            (ft.WidthIncludingTrailingWhitespace + tb.FontSize * 0.20).Should().BeLessThanOrEqualTo(262.0);
        });
    }

    [Fact]
    public void TabAndWindowTitle_ShouldIncludeDesignationAndDocumentName()
    {
        var vm = new MainViewModel();

        // 1. Новый документ: без файла, только заглушка "Спецификация" -> "Новый документ"
        vm.ActiveTab.Title.Should().Be("Новый документ");

        // 2. После чтения сборки или заполнения штампа -> "Обозначение — Наименование"
        vm.ApplyEditedStamp(new StampData
        {
            Designation = "АБВГ.301182.001",
            Name = "Привод\nшарнирный"
        });
        vm.ActiveTab.Title.Should().Be("АБВГ.301182.001 — Привод шарнирный");
        vm.WindowTitle.Should().Contain("АБВГ.301182.001 — Привод шарнирный");

        // 3. Сохранённый файл только с обозначением в имени -> добавляется наименование
        vm.CurrentFilePath = @"C:\Specs\АБВГ.301182.001.swspec";
        vm.ActiveTab.Title.Should().Be("АБВГ.301182.001.swspec — Привод шарнирный");
        vm.WindowTitle.Should().Contain("АБВГ.301182.001.swspec — Привод шарнирный");

        // 4. Сохранённый файл уже содержит и обозначение, и наименование -> без дублирования
        vm.CurrentFilePath = @"C:\Specs\сп_АБВГ.301182.001_Привод шарнирный.swspec";
        vm.ActiveTab.Title.Should().Be("сп_АБВГ.301182.001_Привод шарнирный.swspec");
    }

    [Fact]
    public void SpecificationSheetViewer_ShouldOpenInFitToPageModeByDefault()
    {
        RunSta(() =>
        {
            var previewVm = new SheetPreviewViewModel { ZoomLevel = 1.0 };
            var viewer = new SpecificationSheetViewer
            {
                DataContext = previewVm,
                Width = 900,
                Height = 760
            };

            viewer.Measure(new System.Windows.Size(900, 760));
            viewer.Arrange(new System.Windows.Rect(0, 0, 900, 760));
            viewer.UpdateLayout();

            // Прокачиваем очередь диспетчера (DispatcherPriority.Loaded)
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ApplicationIdle,
                () => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);

            // В окне 900x760 лист А4 в режиме «Вписать» ограничивается по высоте (~0.58-0.64),
            // а не по ширине (~1.07).
            previewVm.ZoomLevel.Should().BeLessThan(0.75);
            previewVm.ZoomLevel.Should().BeGreaterThanOrEqualTo(0.25);
        });
    }

    [Fact]
    public void RoutingMatrix_MaterialAndThicknessFormatting_ShouldCleanSwMarkupAndAppendThickness()
    {
        // 1. Очистка SolidWorks-разметки <FONT>/<STACK> и нераскрытых ссылок/заглушек
        RoutingMatrixExcelWriter.CleanMaterialName("<не указано>").Should().BeEmpty();
        RoutingMatrixExcelWriter.CleanMaterialName("Material <not specified>").Should().BeEmpty();
        RoutingMatrixExcelWriter.CleanMaterialName("\"SW-Material@Деталь.SLDPRT\"").Should().BeEmpty();
        RoutingMatrixExcelWriter.CleanMaterialName("$PRP:\"SW-Material\"").Should().BeEmpty();
        RoutingMatrixExcelWriter.CleanMaterialName("<FONT size=3.5>Лист <STACK size=0.5>3<OVER>Ст3пс</STACK></FONT>")
            .Should().Be("Лист 3 / Ст3пс");

        // 2. Парсинг толщины из разных строковых форматов
        RoutingMatrixExcelWriter.TryParseThicknessMm("2,5 мм", out var t1).Should().BeTrue();
        t1.Should().BeApproximately(2.5, 0.001);
        RoutingMatrixExcelWriter.TryParseThicknessMm("3.0 mm", out var t2).Should().BeTrue();
        t2.Should().BeApproximately(3.0, 0.001);
        RoutingMatrixExcelWriter.TryParseThicknessMm("$PRP:\"SW-Sheet Metal Thickness\"", out _).Should().BeFalse();

        // 3. Форматирование материала с толщиной листа (целой, дробной и при отсутствии имени материала)
        RoutingMatrixExcelWriter.FormatMaterialWithThickness("Лист Ст3пс", 3.0).Should().Be("Лист Ст3пс, S=3 мм");
        RoutingMatrixExcelWriter.FormatMaterialWithThickness("Лист АМг2М", 1.5).Should().Be("Лист АМг2М, S=1.5 мм");
        RoutingMatrixExcelWriter.FormatMaterialWithThickness("", 2.0).Should().Be("S=2 мм");
        RoutingMatrixExcelWriter.FormatMaterialWithThickness("Лист Ст3пс, S=3 мм", 3.0).Should().Be("Лист Ст3пс, S=3 мм");
    }

    [Fact]
    public void SortEngine_BaseDesignationWithoutSuffix_ShouldSortBeforeExecutionVariants()
    {
        // 1. В спецификации: базовое обозначение (и с кодом документа) идёт строго до -01, -02, -10
        var engine = new SortEngine();
        var docs = new[]
        {
            SpecificationRow.CreateComponent(SectionType.Documentation, "А1", "", "", "АБВГ.301182.001-02 СБ", "Сборочный чертеж"),
            SpecificationRow.CreateComponent(SectionType.Documentation, "А1", "", "", "АБВГ.301182.001-01 СБ", "Сборочный чертеж"),
            SpecificationRow.CreateComponent(SectionType.Documentation, "А1", "", "", "АБВГ.301182.001 СБ", "Сборочный чертеж")
        };
        var sortedDocs = engine.SortSectionRows(SectionType.Documentation, docs);
        sortedDocs.Select(r => r.Designation).Should().ContainInOrder(
            "АБВГ.301182.001 СБ",
            "АБВГ.301182.001-01 СБ",
            "АБВГ.301182.001-02 СБ");

        var parts = new[]
        {
            SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "", "ДМТ-233.00.00.001-10", "Кронштейн"),
            SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "", "ДМТ-233.00.00.001-01", "Кронштейн"),
            SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "", "ДМТ-233.00.00.002", "Втулка"),
            SpecificationRow.CreateComponent(SectionType.Parts, "А4", "", "", "ДМТ-233.00.00.001", "Кронштейн")
        };
        var sortedParts = engine.SortSectionRows(SectionType.Parts, parts);
        sortedParts.Select(r => r.Designation).Should().ContainInOrder(
            "ДМТ-233.00.00.001",
            "ДМТ-233.00.00.001-01",
            "ДМТ-233.00.00.001-10",
            "ДМТ-233.00.00.002");

        // 2. В производственной / покупной таблице (Обозначение_Наименование):
        // ранее '-' (45) был меньше '_' (95), из-за чего -01 оказывался выше базового номера!
        var compositeKeys = new[]
        {
            "АБВГ.301182.001-02_Кронштейн",
            "АБВГ.301182.001-01_Адаптер",
            "АБВГ.301182.001_Якорь"
        };
        var sortedComposite = compositeKeys
            .OrderBy(k => k, Comparer<string>.Create(SortEngine.CompareCompositeDisplayKey))
            .ToList();
        sortedComposite.Should().ContainInOrder(
            "АБВГ.301182.001_Якорь",
            "АБВГ.301182.001-01_Адаптер",
            "АБВГ.301182.001-02_Кронштейн");

        // 3. Строки с '_' внутри наименования не должны уходить выше латинских/кириллических позиций без '_'
        var buyKeys = new[]
        {
            "Петля накладная Mesan_01",
            "Амортизатор GS-1270",
            "YB400",
            "Microtest 6632 series",
            "DIN-рейка 35x7,5",
            "Петля накладная Mesan"
        };
        var sortedBuy = buyKeys
            .OrderBy(k => k, Comparer<string>.Create(SortEngine.CompareCompositeDisplayKey))
            .ToList();
        sortedBuy.Should().ContainInOrder(
            "DIN-рейка 35x7,5",
            "Microtest 6632 series",
            "YB400",
            "Амортизатор GS-1270",
            "Петля накладная Mesan",
            "Петля накладная Mesan_01");

        SortEngine.CompareNatural("A   B", "A B C").Should().BeLessThan(0);
    }
}
