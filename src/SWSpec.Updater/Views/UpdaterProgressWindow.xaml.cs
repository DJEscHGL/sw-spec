using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SWSpec.Core.Services;
using SWSpec.UI.Services;
using SWSpec.Updater.Services;

namespace SWSpec.Updater.Views;

/// <summary>
/// Окно отображения хода установки обновления SW-Specification.
/// Поддерживает светлую и темную темы (CAD Dark/Light Theme), адаптивный индикатор прогресса
/// и безопасную отмену операции.
/// </summary>
public partial class UpdaterProgressWindow : Window
{
    private readonly CommandLineOptions _options;
    private readonly UpdateInstaller _installer;
    private readonly CancellationTokenSource _cts = new();

    private bool _isCompleted;
    private bool _isCancelling;

    /// <summary>
    /// Итоговый результат выполнения установки обновления.
    /// </summary>
    public UpdateResult? Result { get; private set; }

    public UpdaterProgressWindow(CommandLineOptions options, UpdateInstaller? installer = null)
    {
        InitializeComponent();

        _options = options ?? throw new ArgumentNullException(nameof(options));
        _installer = installer ?? new UpdateInstaller();

        // Настройка отображения информации о версиях
        if (!string.IsNullOrWhiteSpace(_options.CurrentVersion) && !string.IsNullOrWhiteSpace(_options.NewVersion))
        {
            TxtVersionInfo.Text = $"Версия: v{_options.CurrentVersion.Trim().TrimStart('v', 'V')} → v{_options.NewVersion.Trim().TrimStart('v', 'V')}";
        }
        else if (!string.IsNullOrWhiteSpace(_options.NewVersion))
        {
            TxtVersionInfo.Text = $"Установка версии v{_options.NewVersion.Trim().TrimStart('v', 'V')}";
        }
        else
        {
            TxtVersionInfo.Text = "Установка пакета обновления...";
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // Применяем нативную тему строки заголовка Windows
        ApplyTitleBar();
        ThemeManager.Instance.ThemeChanged += OnThemeChanged;

        var progress = new Progress<UpdateProgressReport>(OnProgressReport);

        try
        {
            Result = await Task.Run(() => _installer.InstallAsync(_options, progress, _cts.Token));
        }
        catch (OperationCanceledException)
        {
            DiagnosticLog.Warn("Updater", "Установка обновления отменена пользователем в окне прогресса.", ex: null, logFileName: DiagnosticLog.UpdaterLogFileName);
            Result = UpdateResult.Fail("Установка отменена пользователем.", null, rolledBack: true);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("Updater", "Исключение при выполнении установки обновления в UpdaterProgressWindow.", ex, DiagnosticLog.UpdaterLogFileName);
            Result = UpdateResult.Fail($"Ошибка установки: {ex.Message}", ex);
        }

        HandleCompletion(Result);
    }

    private void OnProgressReport(UpdateProgressReport report)
    {
        if (report == null)
        {
            return;
        }

        TxtStatus.Text = report.StatusMessage;
        TxtDetail.Text = report.DetailMessage;

        if (report.IsIndeterminate)
        {
            ProgressBar.IsIndeterminate = true;
            TxtPercent.Text = string.Empty;
        }
        else
        {
            ProgressBar.IsIndeterminate = false;
            var pct = Math.Clamp(report.ProgressPercentage ?? 0, 0, 100);
            ProgressBar.Value = pct;
            TxtPercent.Text = $"{(int)pct}%";
        }

        switch (report.Step)
        {
            case UpdateStep.RollingBack:
                TxtBadge.Text = "ОТКАТ";
                SetBrush(TxtBadge, "Brush.Accent.Danger");
                break;

            case UpdateStep.RolledBack:
                TxtBadge.Text = "ОТКАТАНО";
                SetBrush(TxtBadge, "Brush.Accent.Danger");
                break;

            case UpdateStep.Failed:
                TxtBadge.Text = "ОШИБКА";
                SetBrush(TxtBadge, "Brush.Accent.Danger");
                SetBrush(TxtStatus, "Brush.Accent.Danger");
                break;
        }
    }

    private void HandleCompletion(UpdateResult result)
    {
        _isCompleted = true;
        BtnAction.IsEnabled = true;
        BtnAction.Content = "Закрыть";

        if (result.Success)
        {
            TxtBadge.Text = "ГОТОВО";
            SetBrush(TxtBadge, "Brush.Accent.Success");
            SetBrush(TxtStatus, "Brush.Accent.Success");
            TxtStatus.Text = result.Message;
            TxtDetail.Text = $"Файлов обновлено: {result.FilesExtracted}, сохранено профилей: {result.FilesSkippedWhiteLabel}.";
            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 100;
            TxtPercent.Text = "100%";
            TxtFooterNote.Text = _options.AutoRestart
                ? "Приложение SWSpec.App перезапускается..."
                : "Обновление готово к работе.";

            if (_options.AutoRestart)
            {
                // При авто-перезапуске закрываем окно через небольшую задержку
                var timer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1.5)
                };
                timer.Tick += (s, e) =>
                {
                    timer.Stop();
                    Close();
                };
                timer.Start();
            }
        }
        else
        {
            TxtBadge.Text = "ОШИБКА";
            SetBrush(TxtBadge, "Brush.Accent.Danger");
            SetBrush(TxtStatus, "Brush.Accent.Danger");
            TxtStatus.Text = result.RolledBack
                ? "Обновление прервано. Изменения успешно откатаны."
                : "Произошла ошибка при установке обновления.";
            TxtDetail.Text = result.Message;
            ProgressBar.IsIndeterminate = false;
            ProgressBar.Value = 0;
            TxtPercent.Text = string.Empty;
            TxtFooterNote.Text = "Вы можете повторить установку или обратиться к логу.";
        }
    }

    private void BtnAction_Click(object sender, RoutedEventArgs e)
    {
        if (_isCompleted)
        {
            Close();
            return;
        }

        if (!_isCancelling)
        {
            _isCancelling = true;
            BtnAction.IsEnabled = false;
            BtnAction.Content = "Отмена...";
            TxtStatus.Text = "Отмена установки. Пожалуйста, подождите...";
            _cts.Cancel();
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isCompleted && !_isCancelling)
        {
            var msg = MessageBox.Show(
                this,
                "Прервать установку обновления и выполнить откат?",
                "Подтверждение отмены",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (msg == MessageBoxResult.Yes)
            {
                _isCancelling = true;
                _cts.Cancel();
                // Не закрываем сразу, ждем завершения отката в фоновой задаче
                e.Cancel = true;
                BtnAction.IsEnabled = false;
                BtnAction.Content = "Отмена...";
            }
            else
            {
                e.Cancel = true;
            }
            return;
        }

        ThemeManager.Instance.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, AppTheme theme)
    {
        ApplyTitleBar();
    }

    private void ApplyTitleBar()
    {
        try
        {
            var isDark = ThemeManager.Instance.CurrentTheme != AppTheme.Light;
            ThemeManager.ApplyTitleBarTheme(this, isDark);
        }
        catch
        {
            // Игнорируем на версиях Windows без поддержки DwmSetWindowAttribute
        }
    }

    private void SetBrush(FrameworkElement element, string brushKey)
    {
        if (TryFindResource(brushKey) is Brush brush)
        {
            if (element is TextBlock tb)
            {
                tb.Foreground = brush;
            }
        }
    }
}
