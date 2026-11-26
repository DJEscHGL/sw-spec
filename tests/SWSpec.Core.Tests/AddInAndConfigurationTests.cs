using System;
using System.IO;
using System.Linq;
using FluentAssertions;
using SWSpec.AddIn.Registration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using SWSpec.UI.ViewModels;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class AddInAndConfigurationTests
{
    [Fact]
    public void ConfigurationSelector_SingleActiveSelected_ShouldBeSingleSpecification()
    {
        var configs = new[] { "00", "01", "02" };
        var vm = new ConfigurationSelectorViewModel(configs, "00");

        vm.SelectedCount.Should().Be(1);
        vm.IsGroupSpecification.Should().BeFalse();
        vm.CanConfirm.Should().BeTrue();
        vm.GetSelectedConfigurationNames().Should().ContainSingle().Which.Should().Be("00");
    }

    [Fact]
    public void ConfigurationSelector_MultipleSelected_ShouldBeGroupSpecification()
    {
        var configs = new[] { "00", "01", "02" };
        var vm = new ConfigurationSelectorViewModel(configs, "00");

        vm.SelectAllCommand.Execute(null);

        vm.SelectedCount.Should().Be(3);
        vm.IsGroupSpecification.Should().BeTrue();
        vm.CanConfirm.Should().BeTrue();
        vm.SpecificationTypeSummary.Should().Contain("3");
    }

    [Fact]
    public void ConfigurationSelector_NoneSelected_CannotConfirm()
    {
        var configs = new[] { "00", "01" };
        var vm = new ConfigurationSelectorViewModel(configs, "00");

        vm.UnselectAllCommand.Execute(null);

        vm.SelectedCount.Should().Be(0);
        vm.CanConfirm.Should().BeFalse();
    }

    [Fact]
    public void AssemblyMerge_Deleted3DComponent_ShouldBeAutomaticallyRemovedFromTable()
    {
        var mergeService = new AssemblyMergeService();
        var doc = new SpecificationDocument();

        // 1. Начальный снимок с двумя деталями
        var snapshot1 = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Unit.SLDASM",
            ActiveConfiguration = "00",
            Designation = "АБВГ.301182.001",
            Name = "Узел",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath = @"C:\CAD\Part1.SLDPRT",
                    FileNameWithoutExt = "Part1",
                    Name = "Втулка",
                    Designation = "АБВГ.711141.001",
                    SectionRaw = "Детали",
                    Quantity = 2
                },
                new SwComponentSnapshot
                {
                    FilePath = @"C:\CAD\Part2.SLDPRT",
                    FileNameWithoutExt = "Part2",
                    Name = "Корпус",
                    Designation = "АБВГ.711141.002",
                    SectionRaw = "Детали",
                    Quantity = 1
                }
            }
        };

        mergeService.MergeIntoDocument(doc, snapshot1);
        var initialComponents = doc.GetAllFlatRows().Where(r => r.Kind == RowKind.Component).ToList();
        initialComponents.Should().HaveCount(3); // Сборочный чертеж + 2 детали

        // 2. В сборке удалили Part2
        var snapshot2 = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Unit.SLDASM",
            ActiveConfiguration = "00",
            Designation = "АБВГ.301182.001",
            Name = "Узел",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath = @"C:\CAD\Part1.SLDPRT",
                    FileNameWithoutExt = "Part1",
                    Name = "Втулка",
                    Designation = "АБВГ.711141.001",
                    SectionRaw = "Детали",
                    Quantity = 3 // Количество изменилось
                }
            }
        };

        var mergeResult = mergeService.MergeIntoDocument(doc, snapshot2, removeAllMissingCadComponents: true);

        var finalComponents = doc.GetAllFlatRows().Where(r => r.Kind == RowKind.Component).ToList();
        // В таблице должен остаться Сборочный чертеж и Part1, а Part2 должна быть удалена
        finalComponents.Any(r => r.Designation.Contains("АБВГ.711141.002")).Should().BeFalse();
        finalComponents.First(r => r.Designation.Contains("АБВГ.711141.001")).NumericQuantity.Should().Be(3);
        mergeResult.RemovedCount.Should().Be(1);
    }

    [Fact]
    public void AddInRegistry_GenerateRegistryScripts_ShouldCreateValidRegFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "swspec_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            AddInRegistry.GenerateRegistryScripts(tempDir, @"C:\Program Files\SWSpec\SWSpec.AddIn.comhost.dll");

            var installPath = Path.Combine(tempDir, "install_addin.reg");
            var uninstallPath = Path.Combine(tempDir, "uninstall_addin.reg");

            File.Exists(installPath).Should().BeTrue();
            File.Exists(uninstallPath).Should().BeTrue();

            var installContent = File.ReadAllText(installPath);
            installContent.Should().Contain(AddInRegistry.AddInGuid);
            installContent.Should().Contain(AddInRegistry.DefaultTitle);
            installContent.Should().Contain("InprocServer32");

            var uninstallContent = File.ReadAllText(uninstallPath);
            uninstallContent.Should().Contain(AddInRegistry.AddInGuid);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
