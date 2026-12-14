using System;
using System.Windows;
using SWSpec.Core.Services;
using SWSpec.UI.Services;

namespace SWSpec.UI.Views;

/// <summary>
/// Диалог ввода параметров шапки и подписей перед формированием ведомости покупных изделий (BuyTable).
/// </summary>
public partial class BuyTableDialog : Window
{
    public BuyTableMetadata? ResultMetadata { get; private set; }

    public BuyTableDialog(BuyTableMetadata initial, string? windowTitle = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);

        var loc = LocalizationManager.Instance;
        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            Title = windowTitle;
            TxtHeaderTitle.Text = loc.Format(
                "BuyTable.ParamsFmt",
                loc.IsRussian ? "Параметры: {0}" : "Parameters: {0}",
                windowTitle);
        }

        TxtProjectName.Text = initial.ProjectName;
        TxtNote.Text = string.IsNullOrWhiteSpace(initial.Note)
            ? loc.GetString("BuyTable.NoteDefault", loc.IsRussian ? "Заявка №" : "Req. No.")
            : initial.Note;
        TxtDate.Text = string.IsNullOrWhiteSpace(initial.DateText)
            ? DateTime.Today.ToString("dd.MM.yyyy")
            : initial.DateText;
        TxtDevelopedBy.Text = initial.DevelopedBy;
        TxtCheckedBy.Text = initial.CheckedBy;
        TxtProjectManager.Text = initial.ProjectManager;
        TxtManager.Text = initial.Manager;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        ResultMetadata = new BuyTableMetadata(
            ProjectName: TxtProjectName.Text.Trim(),
            Note: TxtNote.Text.Trim(),
            DateText: TxtDate.Text.Trim(),
            DevelopedBy: TxtDevelopedBy.Text.Trim(),
            CheckedBy: TxtCheckedBy.Text.Trim(),
            ProjectManager: TxtProjectManager.Text.Trim(),
            Manager: TxtManager.Text.Trim());

        DialogResult = true;
    }
}
