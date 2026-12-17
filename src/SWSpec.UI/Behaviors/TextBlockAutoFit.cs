using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SWSpec.UI.Behaviors;

/// <summary>
/// Автоматически уменьшает размер шрифта <see cref="TextBlock"/> в ячейке таблицы,
/// если текст (с учетом наклонного вылета шрифта ГОСТ) превышает ширину ячейки.
/// </summary>
public static class TextBlockAutoFit
{
    private const double ItalicOverhangRatio = 0.20;
    private const double HorizontalSafetyMargin = 4.0;

    public static readonly DependencyProperty FitToCellWidthProperty =
        DependencyProperty.RegisterAttached(
            "FitToCellWidth",
            typeof(bool),
            typeof(TextBlockAutoFit),
            new PropertyMetadata(false, OnFitToCellWidthChanged));

    public static readonly DependencyProperty BaseFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "BaseFontSize",
            typeof(double),
            typeof(TextBlockAutoFit),
            new PropertyMetadata(18.0, OnPropertyTriggerUpdate));

    public static readonly DependencyProperty MinFontSizeProperty =
        DependencyProperty.RegisterAttached(
            "MinFontSize",
            typeof(double),
            typeof(TextBlockAutoFit),
            new PropertyMetadata(9.5, OnPropertyTriggerUpdate));

    private static readonly DependencyProperty HookStateProperty =
        DependencyProperty.RegisterAttached(
            "HookState",
            typeof(HookState),
            typeof(TextBlockAutoFit),
            new PropertyMetadata(null));

    private sealed class HookState
    {
        public DataGridCell? Cell;
        public DependencyPropertyDescriptor? TextDesc;
        public DependencyPropertyDescriptor? WeightDesc;
        public DependencyPropertyDescriptor? StyleDesc;
        public EventHandler? TextChangedHandler;
        public EventHandler? WeightChangedHandler;
        public EventHandler? StyleChangedHandler;
    }

    public static bool GetFitToCellWidth(DependencyObject obj) => (bool)obj.GetValue(FitToCellWidthProperty);
    public static void SetFitToCellWidth(DependencyObject obj, bool value) => obj.SetValue(FitToCellWidthProperty, value);

    public static double GetBaseFontSize(DependencyObject obj) => (double)obj.GetValue(BaseFontSizeProperty);
    public static void SetBaseFontSize(DependencyObject obj, double value) => obj.SetValue(BaseFontSizeProperty, value);

    public static double GetMinFontSize(DependencyObject obj) => (double)obj.GetValue(MinFontSizeProperty);
    public static void SetMinFontSize(DependencyObject obj, double value) => obj.SetValue(MinFontSizeProperty, value);

    private static void OnFitToCellWidthChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            tb.Loaded += OnTextBlockLoaded;
            tb.Unloaded += OnTextBlockUnloaded;
            tb.DataContextChanged += OnTextBlockDataContextChanged;
            if (tb.IsLoaded)
            {
                AttachCellAndDescriptors(tb);
                UpdateFontSize(tb);
            }
        }
        else
        {
            tb.Loaded -= OnTextBlockLoaded;
            tb.Unloaded -= OnTextBlockUnloaded;
            tb.DataContextChanged -= OnTextBlockDataContextChanged;
            DetachCellAndDescriptors(tb);
            tb.ClearValue(TextBlock.FontSizeProperty);
        }
    }

    private static void OnPropertyTriggerUpdate(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock tb && GetFitToCellWidth(tb))
        {
            UpdateFontSize(tb);
        }
    }

    private static void OnTextBlockLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb)
        {
            AttachCellAndDescriptors(tb);
            UpdateFontSize(tb);
        }
    }

    private static void OnTextBlockUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb)
        {
            DetachCellAndDescriptors(tb);
        }
    }

    private static void OnTextBlockDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBlock tb && tb.IsLoaded)
        {
            UpdateFontSize(tb);
        }
    }

    private static void OnCellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is DataGridCell cell)
        {
            var tb = FindDescendantTextBlock(cell);
            if (tb != null && GetFitToCellWidth(tb))
            {
                UpdateFontSize(tb);
            }
        }
    }

    private static void AttachCellAndDescriptors(TextBlock tb)
    {
        DetachCellAndDescriptors(tb);

        var state = new HookState();
        var cell = FindAncestor<DataGridCell>(tb);
        if (cell != null)
        {
            state.Cell = cell;
            cell.SizeChanged += OnCellSizeChanged;
        }

        state.TextDesc = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        state.WeightDesc = DependencyPropertyDescriptor.FromProperty(TextBlock.FontWeightProperty, typeof(TextBlock));
        state.StyleDesc = DependencyPropertyDescriptor.FromProperty(TextBlock.FontStyleProperty, typeof(TextBlock));

        state.TextChangedHandler = (_, _) => UpdateFontSize(tb);
        state.WeightChangedHandler = (_, _) => UpdateFontSize(tb);
        state.StyleChangedHandler = (_, _) => UpdateFontSize(tb);

        state.TextDesc?.AddValueChanged(tb, state.TextChangedHandler);
        state.WeightDesc?.AddValueChanged(tb, state.WeightChangedHandler);
        state.StyleDesc?.AddValueChanged(tb, state.StyleChangedHandler);

        tb.SetValue(HookStateProperty, state);
    }

    private static void DetachCellAndDescriptors(TextBlock tb)
    {
        if (tb.GetValue(HookStateProperty) is not HookState state)
        {
            return;
        }

        if (state.Cell != null)
        {
            state.Cell.SizeChanged -= OnCellSizeChanged;
        }

        if (state.TextChangedHandler != null)
        {
            state.TextDesc?.RemoveValueChanged(tb, state.TextChangedHandler);
        }
        if (state.WeightChangedHandler != null)
        {
            state.WeightDesc?.RemoveValueChanged(tb, state.WeightChangedHandler);
        }
        if (state.StyleChangedHandler != null)
        {
            state.StyleDesc?.RemoveValueChanged(tb, state.StyleChangedHandler);
        }

        tb.ClearValue(HookStateProperty);
    }

    public static void UpdateFontSize(TextBlock tb)
    {
        double baseSize = Math.Max(1.0, GetBaseFontSize(tb));
        double minSize = Math.Clamp(GetMinFontSize(tb), 6.0, baseSize);

        var text = tb.Text;
        if (string.IsNullOrEmpty(text))
        {
            ApplyFontSizeIfChanged(tb, baseSize);
            return;
        }

        var cell = (tb.GetValue(HookStateProperty) as HookState)?.Cell ?? FindAncestor<DataGridCell>(tb);
        double cellWidth = cell != null && cell.ActualWidth > 1.0
            ? cell.ActualWidth - cell.BorderThickness.Left - cell.BorderThickness.Right - cell.Padding.Left - cell.Padding.Right
            : (double.IsNaN(tb.Width) ? 0.0 : tb.Width);

        if (cellWidth <= 4.0)
        {
            return;
        }

        double availableWidth = Math.Max(8.0, cellWidth - tb.Padding.Left - tb.Padding.Right - HorizontalSafetyMargin);
        var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
        double pixelsPerDip = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
        var formattingMode = TextOptions.GetTextFormattingMode(tb);

        double measured = MeasureVisualWidth(text, typeface, baseSize, tb.FontStyle == FontStyles.Italic, formattingMode, pixelsPerDip);
        double targetSize = baseSize;

        if (measured > availableWidth && measured > 0.001)
        {
            double scaled = baseSize * (availableWidth / measured);
            targetSize = Math.Max(minSize, Math.Floor(scaled * 4.0) / 4.0);

            // Второй уточняющий проход, чтобы исключить нелинейный хинтинг при Display-режиме шрифта
            for (int pass = 0; pass < 3 && targetSize > minSize; pass++)
            {
                double remeasured = MeasureVisualWidth(text, typeface, targetSize, tb.FontStyle == FontStyles.Italic, formattingMode, pixelsPerDip);
                if (remeasured <= availableWidth)
                {
                    break;
                }

                double adjusted = targetSize * (availableWidth / remeasured);
                double next = Math.Max(minSize, Math.Floor(adjusted * 4.0) / 4.0);
                targetSize = next < targetSize ? next : Math.Max(minSize, targetSize - 0.25);
            }
        }

        ApplyFontSizeIfChanged(tb, targetSize);
    }

    private static double MeasureVisualWidth(
        string text,
        Typeface typeface,
        double fontSize,
        bool isItalic,
        TextFormattingMode formattingMode,
        double pixelsPerDip)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.Black,
            null,
            formattingMode,
            pixelsPerDip);

        double overhang = isItalic ? fontSize * ItalicOverhangRatio : 0.0;
        return ft.WidthIncludingTrailingWhitespace + overhang;
    }

    private static void ApplyFontSizeIfChanged(TextBlock tb, double targetSize)
    {
        if (Math.Abs(tb.FontSize - targetSize) > 0.15)
        {
            tb.FontSize = targetSize;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T matched)
            {
                return matched;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private static TextBlock? FindDescendantTextBlock(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb)
            {
                return tb;
            }

            var nested = FindDescendantTextBlock(child);
            if (nested != null)
            {
                return nested;
            }
        }

        return null;
    }
}
