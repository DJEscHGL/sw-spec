using System;
using System.IO;
using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class Stage1And2FeaturesTests
{
    [Fact]
    public void ConfigManager_ShouldResolveUserOverridesAndPersistUserSettings()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"swspec_cfg_test_{Guid.NewGuid():N}");
        var configDir = Path.Combine(tempRoot, "config");
        var userDir = Path.Combine(tempRoot, "user_config");
        Directory.CreateDirectory(configDir);
        Directory.CreateDirectory(userDir);

        try
        {
            File.WriteAllText(
                Path.Combine(configDir, "groups.json"),
                """{ "StandardProducts": { "Categories": [ { "Name": "Болты", "Keywords": ["Болт"] } ] } }""");
            File.WriteAllText(
                Path.Combine(userDir, "groups.json"),
                """{ "StandardProducts": { "Categories": [ { "Name": "Шайбы", "Keywords": ["Шайба", "Гайка"] } ] } }""");

            var mgr = new ConfigManager(configDir, null, userDir);
            var groups = mgr.LoadGroups();
            groups.StandardProducts.Categories.Should().ContainSingle(c => c.Name == "Шайбы");
            groups.FindStandardCategory("Гайка М10")!.Name.Should().Be("Шайбы");

            var mats = mgr.LoadMaterials();
            mats.Entries.Should().NotBeEmpty();

            var userSettings = new UserSettings
            {
                SelectedProfile     = "work",
                LastOpenedDirectory = @"C:\Temp\Specs",
                LastExportDirectory = @"C:\Temp\Pdf",
                PreviewZoomPercent  = 125.0,
                RecentFiles         = { @"C:\Temp\a.swspec", @"C:\Temp\b.swspec" }
            };
            mgr.SaveUserSettings(userSettings);

            var reloaded = mgr.LoadUserSettings();
            reloaded.SelectedProfile.Should().Be("work");
            reloaded.LastOpenedDirectory.Should().Be(@"C:\Temp\Specs");
            reloaded.LastExportDirectory.Should().Be(@"C:\Temp\Pdf");
            reloaded.PreviewZoomPercent.Should().Be(125.0);
            reloaded.RecentFiles.Should().Equal(@"C:\Temp\a.swspec", @"C:\Temp\b.swspec");
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void PreExportValidation_ShouldDetectDuplicatesMissingFieldsUnwrappedOverflowAndMissingSb()
    {
        var doc = new SpecificationDocument
        {
            Stamp = new StampData { Designation = "АБВГ.100.000", Name = "Узел" }
        };

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.Rows.Add(SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "АБВГ.100.001",
            name: "Кронштейн сварной усиленный повышенной жесткости для тяжелого привода",
            quantity: "2"));
        parts.Rows[0].Position = "1";
        parts.Rows[0].PositionNumber = 1;

        var rowDup = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "",
            name: "",
            quantity: "1");
        rowDup.Position = "1";
        rowDup.PositionNumber = 1;
        parts.Rows.Add(rowDup);

        var service = new PreExportValidationService();
        var result = service.Validate(doc, BlankDimensionsConfig.CreateDefault());

        result.HasWarningsOrErrors.Should().BeTrue();
        result.Issues.Should().Contain(i => i.Code == "DuplicatePosition");
        result.Issues.Should().Contain(i => i.Code == "MissingName");
        result.Issues.Should().Contain(i => i.Code == "MissingDesignation");
        result.Issues.Should().Contain(i => i.Code == "UnwrappedOverflow");
        result.Issues.Should().Contain(i => i.Code == "MissingAssemblyDrawing");
    }

    [Fact]
    public void CadFilePathResolver_ShouldFindModelAndAssemblySbDrawing()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"swspec_cad_path_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var partPath = Path.Combine(tempRoot, "Вал.sldprt");
            var partDrwPath = Path.Combine(tempRoot, "Вал.SLDDRW");
            var asmPath = Path.Combine(tempRoot, "Привод.SLDASM");
            var asmSbDrwPath = Path.Combine(tempRoot, "Привод СБ.SLDDRW");

            File.WriteAllText(partPath, "part");
            File.WriteAllText(partDrwPath, "drw");
            File.WriteAllText(asmPath, "asm");
            File.WriteAllText(asmSbDrwPath, "sb_drw");

            CadFilePathResolver.ResolveExistingModelPath(partPath).Should().Be(partPath);
            CadFilePathResolver.ResolveExistingDrawingPath(partPath).Should().Be(partDrwPath);
            CadFilePathResolver.ResolveExistingDrawingPath(asmPath).Should().Be(asmSbDrwPath);
            CadFilePathResolver.ResolveExistingModelPath(Path.Combine(tempRoot, "missing.sldprt")).Should().BeNull();
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void AssemblyMergeAndSerializer_ShouldPersistAndApplyManualSectionOverrides()
    {
        var doc = new SpecificationDocument
        {
            ManualSectionOverrides = { [@"C:\CAD\MysteryBracket.SLDPRT"] = SectionType.Parts }
        };

        var serializer = new SwSpecFileSerializer();
        var json = serializer.Serialize(doc);
        var restored = serializer.Deserialize(json);

        restored.ManualSectionOverrides.Should().ContainKey(@"C:\CAD\MysteryBracket.SLDPRT");
        restored.ManualSectionOverrides[@"C:\CAD\MysteryBracket.SLDPRT"].Should().Be(SectionType.Parts);

        var snapshot = new SwAssemblySnapshot
        {
            FilePath    = @"C:\CAD\Main.SLDASM",
            Designation = "АБВГ.500.000",
            Name        = "Сборка",
            Components  = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath   = @"C:\CAD\MysteryBracket.SLDPRT",
                    Designation = "АБВГ.500.001",
                    Name       = "Кронштейн",
                    SectionRaw = "",
                    Quantity   = 3
                }
            }
        };

        var mergeService = new AssemblyMergeService();
        var mergeResult = mergeService.MergeIntoDocument(restored, snapshot);

        mergeResult.UnclassifiedComponents.Should().BeEmpty();
        restored.GetOrCreateSection(SectionType.Parts).Rows
            .Should().ContainSingle(r => r.Name == "Кронштейн" && r.Quantity == "3");
    }

    [Fact]
    public void SolidWorksPreviewExtractor_ShouldReadPreviewPngFromOle2AndWrapRawDib()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"swspec_preview_{Guid.NewGuid():N}.sldprt");
        try
        {
            var fakePng = new byte[]
            {
                0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
                0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
                0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
                0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
                0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82
            };

            // Имитируем префикс и хвостовой мусор вокруг PreviewPNG
            var padded = new byte[4 + fakePng.Length + 4];
            padded[0] = 0x01;
            Buffer.BlockCopy(fakePng, 0, padded, 4, fakePng.Length);

            SolidWorksPreviewExtractor.WriteOle2PreviewFileForTest(tempFile, "PreviewPNG", padded);

            var extracted = SolidWorksPreviewExtractor.TryExtractPreviewImageBytes(tempFile);
            extracted.Should().NotBeNull();
            extracted.Should().Equal(fakePng);

            // Проверка DIB-обёртки в BMP
            var rawDib = new byte[40 + 4];
            BitConverter.GetBytes(40u).CopyTo(rawDib, 0);   // biSize
            BitConverter.GetBytes(1).CopyTo(rawDib, 4);     // biWidth
            BitConverter.GetBytes(1).CopyTo(rawDib, 8);     // biHeight
            BitConverter.GetBytes((ushort)1).CopyTo(rawDib, 12);  // biPlanes
            BitConverter.GetBytes((ushort)32).CopyTo(rawDib, 14); // biBitCount

            var bmp = SolidWorksPreviewExtractor.NormalizePreviewPayload(rawDib);
            bmp.Should().NotBeNull();
            bmp![0].Should().Be((byte)'B');
            bmp[1].Should().Be((byte)'M');
            bmp.Length.Should().Be(14 + rawDib.Length);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void UpdateSettings_DefaultShouldCheckUpdatesOnEveryStartupEvenSameDay()
    {
        var now = DateTime.UtcNow;
        var settings = new UpdateSettings
        {
            AutoCheckOnStartup = true,
            LastCheckDate      = now.AddMinutes(-5)
        };

        settings.CheckFrequencyDays.Should().Be(0);
        UpdateCheckerService.ShouldAutoCheckNow(settings, now).Should().BeTrue();
    }
}
