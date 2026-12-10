using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using SWSpec.Core.Configuration;

namespace SWSpec.Core.Services;

/// <summary>
/// Результат проверки обновлений SW-Specification через GitHub Releases API.
/// </summary>
public sealed class UpdateCheckResult
{
    public bool IsSuccess { get; init; }
    public bool IsUpdateAvailable { get; init; }
    public string CurrentVersion { get; init; } = string.Empty;
    public string LatestVersion { get; init; } = string.Empty;
    public string ReleaseTitle { get; init; } = string.Empty;
    public string ReleaseNotes { get; init; } = string.Empty;
    public string ReleasePageUrl { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public string DownloadApiUrl { get; init; } = string.Empty;
    public string UpdatePackageUrl { get; init; } = string.Empty;
    public string UpdatePackageApiUrl { get; init; } = string.Empty;
    public long? DownloadSizeBytes { get; init; }
    public DateTimeOffset? PublishedAt { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;

    public static UpdateCheckResult Failed(string currentVersion, string errorMessage) => new()
    {
        IsSuccess      = false,
        CurrentVersion = currentVersion,
        ErrorMessage   = errorMessage
    };
}

/// <summary>
/// Представление семантической версии (SemVer 2.0: Major.Minor.Patch[-Prerelease]).
/// </summary>
public readonly record struct SemanticVersion(int Major, int Minor, int Patch, string Prerelease = "")
    : IComparable<SemanticVersion>
{
    public bool IsPrerelease => !string.IsNullOrWhiteSpace(Prerelease);

    public static bool TryParse(string? raw, out SemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim();
        if (cleaned.StartsWith('v') || cleaned.StartsWith('V'))
        {
            cleaned = cleaned[1..];
        }

        // Отбрасываем build metadata (+...)
        var plusIdx = cleaned.IndexOf('+');
        if (plusIdx >= 0)
        {
            cleaned = cleaned[..plusIdx];
        }

        var prerelease = string.Empty;
        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            prerelease = cleaned[(dashIdx + 1)..].Trim();
            cleaned = cleaned[..dashIdx];
        }

        var parts = cleaned.Split('.');
        if (parts.Length < 2 || parts.Length > 4)
        {
            return false;
        }

        if (!int.TryParse(parts[0], out var major) || major < 0 ||
            !int.TryParse(parts[1], out var minor) || minor < 0)
        {
            return false;
        }

        var patch = 0;
        if (parts.Length >= 3 && (!int.TryParse(parts[2], out patch) || patch < 0))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, prerelease);
        return true;
    }

    public int CompareTo(SemanticVersion other)
    {
        var cmp = Major.CompareTo(other.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Minor.CompareTo(other.Minor);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = Patch.CompareTo(other.Patch);
        if (cmp != 0)
        {
            return cmp;
        }

        // Стабильный релиз (без prerelease) всегда старше предрелиза той же версии
        if (!IsPrerelease && !other.IsPrerelease)
        {
            return 0;
        }

        if (!IsPrerelease)
        {
            return 1;
        }

        if (!other.IsPrerelease)
        {
            return -1;
        }

        return string.Compare(Prerelease, other.Prerelease, StringComparison.OrdinalIgnoreCase);
    }

    public override string ToString() =>
        IsPrerelease ? $"{Major}.{Minor}.{Patch}-{Prerelease}" : $"{Major}.{Minor}.{Patch}";
}

/// <summary>
/// Асинхронный сервис проверки обновлений через GitHub Releases API с поддержкой
/// каналов (<c>stable</c> / <c>beta</c>), частоты проверок и внедряемого <see cref="HttpClient"/>.
/// </summary>
public sealed class UpdateCheckerService
{
    private readonly HttpClient _httpClient;

    public UpdateCheckerService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? CreateDefaultHttpClient();
    }

    /// <summary>
    /// Определяет, пора ли выполнять автоматическую фоновую проверку обновлений согласно <see cref="UpdateSettings"/>.
    /// </summary>
    public static bool ShouldAutoCheckNow(UpdateSettings settings, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.AutoCheckOnStartup)
        {
            return false;
        }

        if (settings.LastCheckDate == null)
        {
            return true;
        }

        var frequencyDays = Math.Max(0, settings.CheckFrequencyDays);
        var elapsed = utcNow - settings.LastCheckDate.Value.ToUniversalTime();
        return elapsed.TotalDays >= frequencyDays;
    }

    /// <summary>
    /// Выполняет асинхронный запрос к GitHub Releases API и сравнивает версию с <paramref name="currentVersion"/>.
    /// </summary>
    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        UpdateSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!SemanticVersion.TryParse(currentVersion, out var currentSemVer))
        {
            return UpdateCheckResult.Failed(currentVersion, $"Некорректный формат текущей версии: '{currentVersion}'.");
        }

        var owner = settings.RepositoryOwner?.Trim();
        var repo = settings.RepositoryName?.Trim();
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            return UpdateCheckResult.Failed(currentVersion, "Не заданы RepositoryOwner или RepositoryName в настройках обновлений.");
        }

        var includePrereleases = !string.Equals(settings.UpdateChannel, "stable", StringComparison.OrdinalIgnoreCase);
        var endpoint = includePrereleases
            ? $"https://api.github.com/repos/{owner}/{repo}/releases?per_page=10"
            : $"https://api.github.com/repos/{owner}/{repo}/releases/latest";

        var token = ResolveGitHubToken(settings);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            if (request.Headers.UserAgent.Count == 0)
            {
                request.Headers.UserAgent.ParseAdd("SW-Specification-Updater/1.0");
            }
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var statusCode = (int)response.StatusCode;
                var hint = statusCode switch
                {
                    404 when string.IsNullOrWhiteSpace(token) =>
                        $"Релизы не найдены или репозиторий {owner}/{repo} приватный (HTTP 404). Опубликуйте релиз или сделайте репозиторий публичным / задайте GitHubToken.",
                    404 =>
                        $"Релизы в {owner}/{repo} не найдены (HTTP 404).",
                    401 or 403 =>
                        $"Доступ к {owner}/{repo} отклонён (HTTP {statusCode}). Проверьте GitHubToken или лимит запросов GitHub API.",
                    _ =>
                        $"GitHub API вернул код {statusCode} ({response.ReasonPhrase})."
                };

                return UpdateCheckResult.Failed(currentSemVer.ToString(), hint);
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            GitHubReleaseDto? selectedRelease;

            if (includePrereleases)
            {
                var releases = JsonSerializer.Deserialize<List<GitHubReleaseDto>>(json) ?? new List<GitHubReleaseDto>();
                selectedRelease = releases
                    .Where(r => !r.Draft && SemanticVersion.TryParse(r.TagName, out _))
                    .OrderByDescending(r => SemanticVersion.TryParse(r.TagName, out var v) ? v : default)
                    .FirstOrDefault();
            }
            else
            {
                selectedRelease = JsonSerializer.Deserialize<GitHubReleaseDto>(json);
            }

            if (selectedRelease == null || !SemanticVersion.TryParse(selectedRelease.TagName, out var latestSemVer))
            {
                return new UpdateCheckResult
                {
                    IsSuccess         = true,
                    IsUpdateAvailable = false,
                    CurrentVersion    = currentSemVer.ToString(),
                    LatestVersion     = currentSemVer.ToString()
                };
            }

            var isNewer = latestSemVer.CompareTo(currentSemVer) > 0;
            var bestAsset = SelectBestAsset(selectedRelease.Assets);
            var updateAsset = SelectUpdatePackageAsset(selectedRelease.Assets);
            var downloadUrl = bestAsset?.BrowserDownloadUrl ?? selectedRelease.HtmlUrl ?? string.Empty;
            var downloadApiUrl = bestAsset?.ApiUrl ?? string.Empty;
            var updatePackageUrl = updateAsset?.BrowserDownloadUrl ?? string.Empty;
            var updatePackageApiUrl = updateAsset?.ApiUrl ?? string.Empty;
            long? downloadSizeBytes = updateAsset?.Size > 0
                ? updateAsset.Size
                : (bestAsset?.Size > 0 ? bestAsset.Size : null);

            return new UpdateCheckResult
            {
                IsSuccess           = true,
                IsUpdateAvailable   = isNewer,
                CurrentVersion      = currentSemVer.ToString(),
                LatestVersion       = latestSemVer.ToString(),
                ReleaseTitle        = selectedRelease.Name ?? selectedRelease.TagName ?? string.Empty,
                ReleaseNotes        = selectedRelease.Body ?? string.Empty,
                ReleasePageUrl      = selectedRelease.HtmlUrl ?? string.Empty,
                DownloadUrl         = downloadUrl,
                DownloadApiUrl      = downloadApiUrl,
                UpdatePackageUrl    = updatePackageUrl,
                UpdatePackageApiUrl = updatePackageApiUrl,
                DownloadSizeBytes   = downloadSizeBytes,
                PublishedAt         = selectedRelease.PublishedAt
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return UpdateCheckResult.Failed(currentSemVer.ToString(), ex.Message);
        }
    }

    public static string ResolveGitHubToken(UpdateSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.GitHubToken))
        {
            return settings.GitHubToken.Trim();
        }

        return Environment.GetEnvironmentVariable("SWSPEC_GITHUB_TOKEN")?.Trim() ?? string.Empty;
    }

    private static GitHubAssetDto? SelectBestAsset(List<GitHubAssetDto>? assets)
    {
        if (assets == null || assets.Count == 0)
        {
            return null;
        }

        // Предпочитаем установщик .exe или архив .zip
        var exe = assets.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));
        if (exe != null)
        {
            return exe;
        }

        var zip = assets.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));
        if (zip != null)
        {
            return zip;
        }

        return assets.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));
    }

    private static GitHubAssetDto? SelectUpdatePackageAsset(List<GitHubAssetDto>? assets)
    {
        if (assets == null || assets.Count == 0)
        {
            return null;
        }

        // Предпочитаем архив обновлений SWSpec_Update*.zip, затем любой .zip
        var namedUpdateZip = assets.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            a.Name.Contains("update", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));
        if (namedUpdateZip != null)
        {
            return namedUpdateZip;
        }

        return assets.FirstOrDefault(a =>
            !string.IsNullOrWhiteSpace(a.Name) &&
            a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(a.BrowserDownloadUrl));
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SW-Specification-Updater/1.0");
        return client;
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("url")]
        public string? ApiUrl { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }
    }
}
