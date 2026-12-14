using System.Net;
using System.Text;
using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class MaterialsAndConfigTests
{
    private static string? TryFindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "config")) &&
                Directory.Exists(Path.Combine(dir.FullName, "templates")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    [Fact]
    public void ConfigManager_ValidateAll_RepositoryConfigsShouldBeValidAndWhiteLabel()
    {
        var repoRoot = TryFindRepoRoot();
        repoRoot.Should().NotBeNull("конфигурации config/ и templates/ должны существовать в репозитории");

        var manager = new ConfigManager(
            Path.Combine(repoRoot!, "config"),
            Path.Combine(repoRoot!, "templates"));

        var validation = manager.ValidateAll();

        validation.IsValid.Should().BeTrue(string.Join("; ", validation.Errors));

        var defaultProfile = manager.LoadProfile("default");
        defaultProfile.IsBlankWhiteLabel().Should().BeTrue("профиль default.json обязан быть строго White-Label");

        var settings = manager.LoadSettings();
        settings.Pagination.MaxLinesFirstPage.Should().Be(26);
        settings.Pagination.MaxLinesSubsequentPages.Should().Be(30);

        var mappings = manager.LoadPropertyMappings();
        mappings.GetCandidates("PrimaryApplication").Should().Contain("ППрим");
        mappings.GetCandidates("BlankType").Should().Contain("Заготовка");
    }

    [Fact]
    public void StampProfile_ApplyTo_ShouldFillEmptyFieldsWithoutOverwritingExplicitData()
    {
        var profile = new StampProfile
        {
            ProfileName = "custom",
            Stamp = new StampProfileData
            {
                DevelopedBy   = "Иванов",
                CheckedBy     = "Петров",
                NormControlBy = "Сидоров",
                Organization  = "КБ Механика"
            }
        };

        var stamp = new StampData
        {
            Designation = "АБВГ.301182.001",
            DevelopedBy = "Смирнов" // Уже заполнено в документе
        };

        profile.ApplyTo(stamp, overwriteExisting: false);

        stamp.DevelopedBy.Should().Be("Смирнов");
        stamp.CheckedBy.Should().Be("Петров");
        stamp.NormControlBy.Should().Be("Сидоров");
        stamp.Organization.Should().Be("КБ Механика");
    }

    [Fact]
    public void MaterialsDatabase_ShouldSupportLegacyDatAndSearch()
    {
        const string legacyDat = """
            # Комментарий
            Металлы|Стали|Сталь 40Х ГОСТ 4543-2016
            Металлы|Цветные|Латунь ЛС59-1 ГОСТ 15527-2004
            [Неметаллы]
              Пластмассы
                Капролон В ТУ 2224-001-78534599-2006
            """;

        var db = MaterialsDatabase.LoadFromLegacyDat(legacyDat);

        db.Contains("Сталь 40Х ГОСТ 4543-2016").Should().BeTrue();
        db.Contains("Капролон В ТУ 2224-001-78534599-2006").Should().BeTrue();

        var found = db.Search("Латунь");
        found.Should().HaveCount(1);
        found[0].Category.Should().Be("Металлы");
        found[0].Subcategory.Should().Be("Цветные");
    }

    [Fact]
    public void SwSpecFileSerializer_ShouldRoundTripDocumentAndEmitPdfEngineCompatibleSchema()
    {
        var doc = new SpecificationDocument
        {
            Language = "ru-RU",
            FormType = SpecificationFormType.Single,
            Stamp = new StampData
            {
                Designation   = "АБВГ.301182.001",
                Name          = "Шарнир",
                DevelopedBy   = "Инженер",
                CheckedBy     = "Контролер",
                Organization  = "КБ"
            }
        };

        var docs = doc.GetOrCreateSection(SectionType.Documentation);
        docs.Rows.Add(SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001СБ", name: "Сборочный чертеж"));

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, format: "А4", position: "1", designation: "АБВГ.713141.001", name: "Вилка", quantity: "2"));

        new PaginationEngine().Paginate(doc);

        var serializer = new SwSpecFileSerializer();
        var json = serializer.Serialize(doc);

        json.Should().Contain("\"format\": \"swspec\"");
        json.Should().Contain("\"schema_version\": \"2.0\"");
        json.Should().Contain("\"designation\": \"АБВГ.301182.001\"");
        json.Should().Contain("\"type\": \"section\"");

        var restored = serializer.Deserialize(json);

        restored.Format.Should().Be("swspec");
        restored.Stamp.Designation.Should().Be("АБВГ.301182.001");
        restored.Stamp.DevelopedBy.Should().Be("Инженер");
        restored.Pages.Should().HaveCount(1);
        restored.GetOrderedNonEmptySections().Should().HaveCount(2);
        restored.Sections.Single(s => s.SectionType == SectionType.Parts).Rows[0].PositionNumber.Should().Be(1);
    }

    [Fact]
    public async Task UpdateCheckerService_ShouldDetectNewerReleaseAndSelectExeAsset_Offline()
    {
        SemanticVersion.TryParse("v1.0.0-alpha", out var vAlpha).Should().BeTrue();
        SemanticVersion.TryParse("1.0.0", out var vStable).Should().BeTrue();
        SemanticVersion.TryParse("v1.2.0", out var vNext).Should().BeTrue();

        vStable.CompareTo(vAlpha).Should().BeGreaterThan(0);
        vNext.CompareTo(vStable).Should().BeGreaterThan(0);

        const string fakeGitHubJson = """
            {
              "tag_name": "v1.2.0",
              "name": "SW-Specification v1.2.0",
              "body": "Поддержка групповых бланков Б, В, Г",
              "html_url": "https://github.com/DJEscHGL/sw-spec/releases/tag/v1.2.0",
              "draft": false,
              "prerelease": false,
              "assets": [
                { "name": "SWSpec_v1.2.0_portable.zip", "browser_download_url": "https://example.invalid/SWSpec.zip" },
                { "name": "SWSpec_Setup_v1.2.0.exe", "browser_download_url": "https://example.invalid/SWSpec_Setup.exe" }
              ]
            }
            """;

        using var handler = new StubHttpMessageHandler(HttpStatusCode.OK, fakeGitHubJson);
        using var client = new HttpClient(handler);
        var checker = new UpdateCheckerService(client);

        var settings = new UpdateSettings
        {
            RepositoryOwner = "DJEscHGL",
            RepositoryName  = "sw-spec",
            UpdateChannel   = "stable"
        };

        var result = await checker.CheckForUpdatesAsync("1.0.0", settings);

        result.IsSuccess.Should().BeTrue();
        result.IsUpdateAvailable.Should().BeTrue();
        result.LatestVersion.Should().Be("1.2.0");
        result.DownloadUrl.Should().Be("https://example.invalid/SWSpec_Setup.exe");
        result.UpdatePackageUrl.Should().Be("https://example.invalid/SWSpec.zip");
        result.ReleaseNotes.Should().Contain("групповых бланков");
    }

    [Fact]
    public async Task UpdateCheckerService_ShouldSelectUpdateZipForPackageUrl_AndIncludePrereleasesWhenConfigured()
    {
        const string fakeReleasesJson = """
            [
              {
                "tag_name": "v1.0.1-alpha",
                "name": "SW-Specification v1.0.1-alpha",
                "body": "Исправление автообновления",
                "html_url": "https://github.com/DJEscHGL/sw-spec/releases/tag/v1.0.1-alpha",
                "draft": false,
                "prerelease": true,
                "assets": [
                  { "name": "SWSpec_Setup.exe", "url": "https://api.github.com/repos/DJEscHGL/sw-spec/releases/assets/101", "browser_download_url": "https://example.invalid/SWSpec_Setup.exe" },
                  { "name": "SWSpec_Update.zip", "url": "https://api.github.com/repos/DJEscHGL/sw-spec/releases/assets/102", "browser_download_url": "https://example.invalid/SWSpec_Update.zip" }
                ]
              }
            ]
            """;

        using var handler = new StubHttpMessageHandler(HttpStatusCode.OK, fakeReleasesJson);
        using var client = new HttpClient(handler);
        var checker = new UpdateCheckerService(client);

        var settings = new UpdateSettings
        {
            RepositoryOwner = "DJEscHGL",
            RepositoryName  = "sw-spec",
            UpdateChannel   = "prerelease",
            GitHubToken     = "ghp_test_token_123"
        };

        var result = await checker.CheckForUpdatesAsync("1.0.0-alpha", settings);

        result.IsSuccess.Should().BeTrue();
        result.IsUpdateAvailable.Should().BeTrue();
        result.LatestVersion.Should().Be("1.0.1-alpha");
        result.DownloadUrl.Should().Be("https://example.invalid/SWSpec_Setup.exe");
        result.DownloadApiUrl.Should().Be("https://api.github.com/repos/DJEscHGL/sw-spec/releases/assets/101");
        result.UpdatePackageUrl.Should().Be("https://example.invalid/SWSpec_Update.zip");
        result.UpdatePackageApiUrl.Should().Be("https://api.github.com/repos/DJEscHGL/sw-spec/releases/assets/102");
        handler.LastAuthorizationHeader.Should().Be("Bearer ghp_test_token_123");
    }

    [Fact]
    public async Task UpdateCheckerService_WhenNotFoundWithoutToken_ShouldExplainPrivateOrMissingRelease()
    {
        using var handler = new StubHttpMessageHandler(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        using var client = new HttpClient(handler);
        var checker = new UpdateCheckerService(client);

        var settings = new UpdateSettings
        {
            RepositoryOwner = "DJEscHGL",
            RepositoryName  = "sw-spec",
            UpdateChannel   = "prerelease"
        };

        var result = await checker.CheckForUpdatesAsync("1.0.0-alpha", settings);

        result.IsSuccess.Should().BeFalse();
        result.ErrorMessage.Should().Contain("404").And.Contain("приватный");
    }

    [Fact]
    public void ConfigManager_DualDirectory_ShouldIsolateUserWritesFromBundledDefaults()
    {
        var root = Path.Combine(Path.GetTempPath(), $"swspec_cfg_test_{Guid.NewGuid():N}");
        var bundledDir = Path.Combine(root, "bundled_config");
        var userDir = Path.Combine(root, "user_config");
        try
        {
            Directory.CreateDirectory(Path.Combine(bundledDir, "profiles"));
            var bundledManager = new ConfigManager(bundledDir, Path.Combine(root, "templates"), bundledDir);
            bundledManager.SaveProfile(new StampProfile
            {
                ProfileName = "default",
                Description = "White-Label",
                Stamp = new StampProfileData()
            });
            bundledManager.SaveSettings(new AppSettings
            {
                General = new GeneralSettings { Theme = "One Dark Pro", ActiveProfileName = "default" }
            });

            var dualManager = new ConfigManager(bundledDir, Path.Combine(root, "templates"), userDir);

            // Настройки по умолчанию читаются из bundled, но сохраняются в userDir
            dualManager.LoadSettings().General.Theme.Should().Be("One Dark Pro");
            dualManager.SaveProfile(new StampProfile
            {
                ProfileName = "Основной",
                Stamp = new StampProfileData { DevelopedBy = "Инженер", Organization = "КБ" }
            });

            var updatedSettings = dualManager.LoadSettings();
            updatedSettings.General.Theme = "Dracula";
            updatedSettings.General.ActiveProfileName = "Основной";
            dualManager.SaveSettings(updatedSettings);

            File.Exists(Path.Combine(userDir, "profiles", "Основной.json")).Should().BeTrue();
            File.Exists(Path.Combine(bundledDir, "profiles", "Основной.json")).Should().BeFalse();

            dualManager.ListProfileNames().Should().ContainInOrder("default", "Основной");
            dualManager.LoadProfile("default").IsBlankWhiteLabel().Should().BeTrue();
            dualManager.LoadProfile("Основной").Stamp.DevelopedBy.Should().Be("Инженер");
            dualManager.LoadSettings().General.Theme.Should().Be("Dracula");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void DiagnosticLog_WriteEntry_ShouldPersistStructuredErrorAndExceptionStackTrace()
    {
        var logDir = Path.Combine(Path.GetTempPath(), $"swspec_log_test_{Guid.NewGuid():N}");
        try
        {
            var ex = new InvalidOperationException("Тестовый сбой COM");
            DiagnosticLog.WriteEntry(logDir, "app.log", "ERROR", "TestSuite", "Сбой чтения сборки", ex);

            var logPath = Path.Combine(logDir, "app.log");
            File.Exists(logPath).Should().BeTrue();
            var content = File.ReadAllText(logPath, Encoding.UTF8);
            content.Should().Contain("[ERROR]");
            content.Should().Contain("[TestSuite]");
            content.Should().Contain("Сбой чтения сборки");
            content.Should().Contain("InvalidOperationException: Тестовый сбой COM");
        }
        finally
        {
            if (Directory.Exists(logDir))
            {
                Directory.Delete(logDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ConfigManager_SplitViewSettingAndSectionTitles_ShouldRoundtripAndLocalize()
    {
        var root = Path.Combine(Path.GetTempPath(), $"swspec_split_test_{Guid.NewGuid():N}");
        var configDir = Path.Combine(root, "config");
        var userDir = Path.Combine(root, "user");
        try
        {
            Directory.CreateDirectory(configDir);
            var cfgManager = new ConfigManager(configDir, Path.Combine(root, "templates"), userDir);
            var settings = cfgManager.LoadSettings();
            settings.General.SplitViewTableAndPreview.Should().BeFalse();

            settings.General.SplitViewTableAndPreview = true;
            settings.General.Language = "en-US";
            cfgManager.SaveSettings(settings);

            var reloaded = cfgManager.LoadSettings();
            reloaded.General.SplitViewTableAndPreview.Should().BeTrue();
            reloaded.General.Language.Should().Be("en-US");

            SectionType.Documentation.GetTitle("en-US").Should().Be("Documentation");
            SectionType.AssemblyUnits.GetTitle("en-US").Should().Be("Sub-assemblies");
            SectionType.StandardProducts.GetTitle("en-US").Should().Be("Standard components");
            SectionType.Parts.GetTitle("ru-RU").Should().Be("Детали");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string _body;

        public string? LastAuthorizationHeader { get; private set; }

        public StubHttpMessageHandler(HttpStatusCode statusCode, string body)
        {
            _statusCode = statusCode;
            _body       = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAuthorizationHeader = request.Headers.Authorization?.ToString();
            var response = new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }
}
