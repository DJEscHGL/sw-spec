using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using SWSpec.UI.Services;

namespace SWSpec.UI.Views;

/// <summary>
/// Модальное окно прогресса загрузки пакета обновления:
/// отображает размер (скачано / всего), проценты и текущую скорость загрузки.
/// </summary>
public partial class UpdateDownloadDialog : Window
{
    private readonly CancellationTokenSource _cts;
    private bool _allowClose;

    public UpdateDownloadDialog(string targetVersion, CancellationTokenSource cts)
    {
        InitializeComponent();
        _cts = cts ?? throw new ArgumentNullException(nameof(cts));

        var loc = LocalizationManager.Instance;
        var cleanVer = targetVersion.Trim().TrimStart('v', 'V');
        TxtTitle.Text = loc.Format("Update.HeaderVersionFmt", loc.IsRussian ? "Загрузка обновления v{0}" : "Downloading update v{0}", cleanVer);

        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
    }

    public void UpdateProgress(long bytesReceived, long? totalBytes, double bytesPerSecond, int attempt = 1)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => UpdateProgress(bytesReceived, totalBytes, bytesPerSecond, attempt));
            return;
        }

        var loc = LocalizationManager.Instance;
        if (attempt > 1 && bytesReceived == 0)
        {
            TxtSubtitle.Text = loc.Format("Update.RetryFmt", loc.IsRussian ? "Повторная попытка подключения ({0}/3)..." : "Retrying connection ({0}/3)...", attempt);
        }
        else
        {
            TxtSubtitle.Text = loc.GetString("Update.DownloadingFromGitHub", loc.IsRussian ? "Загрузка пакета обновления с GitHub..." : "Downloading update package from GitHub...");
        }

        var speedText = FormatSpeed(bytesPerSecond);
        TxtSpeed.Text = speedText;

        if (totalBytes.HasValue && totalBytes.Value > 0)
        {
            var pct = Math.Clamp((int)((bytesReceived * 100L) / totalBytes.Value), 0, 100);
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = pct;
            TxtPercent.Text = $"{pct}%";
            TxtTransferred.Text = loc.Format(
                "Update.TransferredOfFmt",
                loc.IsRussian ? "Скачано: {0} из {1}" : "Downloaded: {0} of {1}",
                FormatSize(bytesReceived),
                FormatSize(totalBytes.Value));
        }
        else
        {
            DownloadProgressBar.IsIndeterminate = true;
            TxtPercent.Text = string.Empty;
            TxtTransferred.Text = loc.Format(
                "Update.TransferredFmt",
                loc.IsRussian ? "Скачано: {0}" : "Downloaded: {0}",
                FormatSize(bytesReceived));
        }
    }

    public void CompleteAndClose()
    {
        _allowClose = true;
        if (IsVisible)
        {
            Close();
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationManager.Instance;
        BtnCancel.IsEnabled = false;
        TxtSubtitle.Text = loc.GetString("Update.Cancelling", loc.IsRussian ? "Отмена загрузки..." : "Cancelling download...");
        _cts.Cancel();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }
    }

    private static string FormatSize(long bytes)
    {
        var loc = LocalizationManager.Instance;
        var bUnit = loc.GetString("Update.SizeUnitB", loc.IsRussian ? "Б" : "B");
        var kbUnit = loc.GetString("Update.SizeUnitKB", loc.IsRussian ? "КБ" : "KB");
        var mbUnit = loc.GetString("Update.SizeUnitMB", loc.IsRussian ? "МБ" : "MB");
        if (bytes < 1024) return $"{bytes} {bUnit}";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} {kbUnit}";
        return $"{bytes / (1024.0 * 1024.0):F2} {mbUnit}";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return string.Empty;
        var loc = LocalizationManager.Instance;
        var sfx = loc.GetString("Update.SpeedSuffix", loc.IsRussian ? "/с" : "/s");
        var bUnit = loc.GetString("Update.SizeUnitB", loc.IsRussian ? "Б" : "B");
        var kbUnit = loc.GetString("Update.SizeUnitKB", loc.IsRussian ? "КБ" : "KB");
        var mbUnit = loc.GetString("Update.SizeUnitMB", loc.IsRussian ? "МБ" : "MB");
        if (bytesPerSecond < 1024) return $"{bytesPerSecond:F0} {bUnit}{sfx}";
        if (bytesPerSecond < 1024 * 1024) return $"{bytesPerSecond / 1024.0:F0} {kbUnit}{sfx}";
        return $"{bytesPerSecond / (1024.0 * 1024.0):F2} {mbUnit}{sfx}";
    }
}
