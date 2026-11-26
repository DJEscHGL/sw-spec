using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using SWSpec.UI.Services;

namespace SWSpec.UI.Views;

/// <summary>
/// Модальное окно отчёта о позициях спецификации, для которых отсутствуют выноски на чертеже SolidWorks.
/// </summary>
public partial class MissingPositionsDialog : Window
{
    private sealed record MissingRowDisplay(string PosLabel, string FullName, string Designation);

    public MissingPositionsDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
    }

    public static void ShowReport(
        IReadOnlyList<CadBalloonMissingItem> missingItems,
        string drawingPath,
        int inspected,
        int updated,
        int unchanged,
        bool showOverExternal = true)
    {
        var dlg = new MissingPositionsDialog();
        dlg.Configure(missingItems, drawingPath, inspected, updated, unchanged, showOverExternal);
        dlg.ShowDialog();
    }

    private void Configure(
        IReadOnlyList<CadBalloonMissingItem> missingItems,
        string drawingPath,
        int inspected,
        int updated,
        int unchanged,
        bool showOverExternal)
    {
        var isDark = ThemeManager.Instance.CurrentTheme != AppTheme.Light;
        var loc = LocalizationManager.Instance;
        var isRu = !string.Equals(loc.CurrentLanguage, "en-US", StringComparison.OrdinalIgnoreCase);

        if (showOverExternal)
        {
            Owner = null;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = true;
        }
        else
        {
            var mainWin = Application.Current?.MainWindow;
            if (mainWin != null && mainWin.IsLoaded && mainWin.IsVisible)
            {
                Owner = mainWin;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
        }

        var bc = new BrushConverter();
        IconBadge.Background = (Brush)bc.ConvertFromString(isDark ? "#3B2F13" : "#FEF3C7")!;
        IconGlyph.Stroke = (Brush)bc.ConvertFromString(isDark ? "#FBBF24" : "#D97706")!;

        var drawingLeaf = string.IsNullOrWhiteSpace(drawingPath) ? "drawing.slddrw" : Path.GetFileName(drawingPath);
        Title = loc.GetString("Dialogs.MissingPosTitle", isRu ? "Непроставленные позиции на чертеже" : "Unplaced Drawing Positions");
        TxtHeader.Text = loc.GetString("Dialogs.MissingPosHeader", isRu ? "Не все позиции проставлены на чертеже" : "Not all positions are placed on the drawing");

        var subFmt = loc.GetString(
            "Dialogs.MissingPosSubtitleFmt",
            isRu ? "Чертёж: {0} — отсутствуют выноски для позиций ({1}):" : "Drawing: {0} - missing balloons for positions ({1}):");
        TxtSubtitle.Text = string.Format(subFmt, drawingLeaf, missingItems.Count);

        var posPrefix = loc.GetString("Dialogs.MissingPosPrefix", isRu ? "Поз." : "Pos.");
        var unnamed = loc.GetString("Dialogs.MissingPosUnnamed", isRu ? "(Без наименования)" : "(Unnamed part)");
        var rows = new List<MissingRowDisplay>(missingItems.Count);
        foreach (var item in missingItems)
        {
            var fullName = !string.IsNullOrWhiteSpace(item.Name)
                ? item.Name
                : (!string.IsNullOrWhiteSpace(item.Designation) ? item.Designation : unnamed);
            rows.Add(new MissingRowDisplay($"{posPrefix} {item.Pos}", fullName, item.Designation));
        }
        ListMissingItems.ItemsSource = rows;

        var sumFmt = loc.GetString(
            "Dialogs.MissingPosSummaryFmt",
            isRu
                ? "Выносок проверено: {0} | Обновлено: {1} | Без изменений: {2} | Не проставлено поз.: {3}"
                : "Balloons inspected: {0} | Updated: {1} | Unchanged: {2} | Missing positions: {3}");
        TxtSummary.Text = string.Format(sumFmt, inspected, updated, unchanged, missingItems.Count);
        BtnClose.Content = loc.GetString("Dialogs.CloseBtn", isRu ? "Закрыть" : "Close");
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
