using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SWSpec.UI.Services;

namespace SWSpec.UI.Views;

public enum ThemedMessageKind
{
    Info,
    Question,
    Warning,
    Error
}

public enum ThemedMessageButtons
{
    Ok,
    YesNo,
    YesNoCancel,
    SaveDontSaveCancel
}

/// <summary>
/// Единое модальное окно сообщений SW-Specification в стиле Fluent (светлая / тёмная тема).
/// </summary>
public partial class ThemedMessageDialog : Window
{
    private MessageBoxResult _result = MessageBoxResult.Cancel;

    public ThemedMessageDialog()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
    }

    public static MessageBoxResult Show(
        string message,
        string title = "SW-Specification",
        ThemedMessageButtons buttons = ThemedMessageButtons.Ok,
        ThemedMessageKind kind = ThemedMessageKind.Info,
        bool showOverExternal = false)
    {
        var dlg = new ThemedMessageDialog();
        dlg.Configure(message, title, buttons, kind, showOverExternal);
        dlg.ShowDialog();
        return dlg._result;
    }

    private void Configure(
        string message,
        string title,
        ThemedMessageButtons buttons,
        ThemedMessageKind kind,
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
            if (mainWin != null && mainWin != this && mainWin.IsLoaded && mainWin.IsVisible)
            {
                Owner = mainWin;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }

        Title = string.IsNullOrWhiteSpace(title) ? "SW-Specification" : title;
        TxtDialogTitle.Text = Title;
        TxtDialogMessage.Text = message ?? string.Empty;

        string badgeBg;
        string iconFg;
        string iconPath;
        switch (kind)
        {
            case ThemedMessageKind.Question:
                badgeBg = isDark ? "#1E3A5F" : "#DBEAFE";
                iconFg = isDark ? "#60A5FA" : "#2563EB";
                iconPath = "M12,2 A10,10 0 1,1 11.99,2 Z M9.5,9.2 A2.6,2.6 0 0,1 14.4,10.2 C14.4,12 12,12.2 12,14 M12,17 H12.01";
                break;
            case ThemedMessageKind.Warning:
                badgeBg = isDark ? "#3B2F13" : "#FEF3C7";
                iconFg = isDark ? "#FBBF24" : "#D97706";
                iconPath = "M12,3 L21.5,19.5 H2.5 Z M12,9.5 V13.5 M12,16.5 H12.01";
                break;
            case ThemedMessageKind.Error:
                badgeBg = isDark ? "#3F1D24" : "#FEE2E2";
                iconFg = isDark ? "#F87171" : "#DC2626";
                iconPath = "M12,2 A10,10 0 1,1 11.99,2 Z M9,9 L15,15 M15,9 L9,15";
                break;
            default:
                badgeBg = isDark ? "#1E3A5F" : "#DBEAFE";
                iconFg = isDark ? "#60A5FA" : "#2563EB";
                iconPath = "M12,2 A10,10 0 1,1 11.99,2 Z M12,11 V16 M12,8 H12.01";
                break;
        }

        var bc = new BrushConverter();
        IconBadge.Background = (Brush)bc.ConvertFromString(badgeBg)!;
        IconGlyph.Stroke = (Brush)bc.ConvertFromString(iconFg)!;
        IconGlyph.Data = Geometry.Parse(iconPath);

        var strOk = loc.GetString("Dialogs.OkBtn", "OK");
        var strCancel = loc.GetString("Dialogs.CancelBtn", isRu ? "Отмена" : "Cancel");
        var strYes = loc.GetString("Dialogs.YesBtn", isRu ? "Да" : "Yes");
        var strNo = loc.GetString("Dialogs.NoBtn", isRu ? "Нет" : "No");
        var strSave = loc.GetString("Dialogs.SaveBtn", isRu ? "Сохранить" : "Save");
        var strDontSave = loc.GetString("Dialogs.DontSaveBtn", isRu ? "Не сохранять" : "Don't Save");

        ButtonsPanel.Children.Clear();

        void AddButton(string text, MessageBoxResult resVal, bool isPrimary, bool isDefault, bool isCancel, bool isLast)
        {
            var b = new Button
            {
                Content = text,
                MinWidth = isPrimary ? 108 : 96,
                Height = 32,
                Margin = isLast ? new Thickness(0) : new Thickness(0, 0, 8, 0),
                IsDefault = isDefault,
                IsCancel = isCancel,
                Style = TryFindResource(isPrimary ? "Style.AccentButton" : "Style.SecondaryButton") as Style
            };
            b.Click += (_, _) =>
            {
                _result = resVal;
                Close();
            };
            ButtonsPanel.Children.Add(b);
        }

        switch (buttons)
        {
            case ThemedMessageButtons.SaveDontSaveCancel:
                _result = MessageBoxResult.Cancel;
                AddButton(strDontSave, MessageBoxResult.No, false, false, false, false);
                AddButton(strCancel, MessageBoxResult.Cancel, false, false, true, false);
                AddButton(strSave, MessageBoxResult.Yes, true, true, false, true);
                break;

            case ThemedMessageButtons.YesNoCancel:
                _result = MessageBoxResult.Cancel;
                AddButton(strNo, MessageBoxResult.No, false, false, false, false);
                AddButton(strCancel, MessageBoxResult.Cancel, false, false, true, false);
                AddButton(strYes, MessageBoxResult.Yes, true, true, false, true);
                break;

            case ThemedMessageButtons.YesNo:
                _result = MessageBoxResult.No;
                AddButton(strNo, MessageBoxResult.No, false, false, true, false);
                AddButton(strYes, MessageBoxResult.Yes, true, true, false, true);
                break;

            default:
                _result = MessageBoxResult.OK;
                AddButton(strOk, MessageBoxResult.OK, true, true, true, true);
                break;
        }
    }
}
