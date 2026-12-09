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

        var cleanVer = targetVersion.Trim().TrimStart('v', 'V');
        TxtTitle.Text = $"Загрузка обновления v{cleanVer}";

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

        if (attempt > 1 && bytesReceived == 0)
        {
            TxtSubtitle.Text = $"Повторная попытка подключения ({attempt}/3)...";
        }
        else
        {
            TxtSubtitle.Text = "Загрузка пакета обновления с GitHub...";
        }

        var speedText = FormatSpeed(bytesPerSecond);
        TxtSpeed.Text = speedText;

        if (totalBytes.HasValue && totalBytes.Value > 0)
        {
            var pct = Math.Clamp((int)((bytesReceived * 100L) / totalBytes.Value), 0, 100);
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = pct;
            TxtPercent.Text = $"{pct}%";
            TxtTransferred.Text = $"Скачано: {FormatSize(bytesReceived)} из {FormatSize(totalBytes.Value)}";
        }
        else
        {
            DownloadProgressBar.IsIndeterminate = true;
            TxtPercent.Text = string.Empty;
            TxtTransferred.Text = $"Скачано: {FormatSize(bytesReceived)}";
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
        BtnCancel.IsEnabled = false;
        TxtSubtitle.Text = "Отмена загрузки...";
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
        if (bytes < 1024) return $"{bytes} Б";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} КБ";
        return $"{bytes / (1024.0 * 1024.0):F2} МБ";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return string.Empty;
        if (bytesPerSecond < 1024) return $"{bytesPerSecond:F0} Б/с";
        if (bytesPerSecond < 1024 * 1024) return $"{bytesPerSecond / 1024.0:F0} КБ/с";
        return $"{bytesPerSecond / (1024.0 * 1024.0):F2} МБ/с";
    }
}
