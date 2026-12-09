using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace SWSpec.UI.Services;

/// <summary>
/// Лёгкий рендерер Markdown в WPF <see cref="FlowDocument"/> для диалога «Что нового».
/// Поддерживает заголовки (# / ## / ###), списки (- / * / 1.), **жирный**, `код`, --- и [ссылки](url).
/// </summary>
public static class MarkdownFlowDocumentRenderer
{
    private static readonly Regex InlineTokenRegex = new(
        @"\[(?<text>[^\]]+)\]\((?<url>https?://[^)\s]+)\)|\*\*(?<bold>[^*]+)\*\*|`(?<code>[^`]+)`",
        RegexOptions.Compiled);

    public static FlowDocument Render(string? markdown)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(4, 2, 4, 2),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12.5,
            LineHeight = 19
        };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Brush.Text.Primary");

        var text = (markdown ?? string.Empty).Replace("\r\n", "\n");
        var lines = text.Split('\n');

        List? currentList = null;

        void FlushList()
        {
            if (currentList != null)
            {
                doc.Blocks.Add(currentList);
                currentList = null;
            }
        }

        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();

            if (string.IsNullOrEmpty(trimmed))
            {
                FlushList();
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                FlushList();
                var sep = new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 6, 0, 6),
                    Opacity = 0.7
                };
                sep.SetResourceReference(Border.BackgroundProperty, "Brush.Surface.Border");
                doc.Blocks.Add(new BlockUIContainer(sep));
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal) ||
                trimmed.StartsWith("## ", StringComparison.Ordinal) ||
                trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                FlushList();
                var level = trimmed.StartsWith("### ", StringComparison.Ordinal) ? 3
                          : trimmed.StartsWith("## ", StringComparison.Ordinal) ? 2 : 1;
                var headingText = trimmed[(level + 1)..].Trim();

                var p = new Paragraph
                {
                    Margin = new Thickness(0, level == 1 ? 4 : 8, 0, 4),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = level switch { 1 => 15, 2 => 14, _ => 13 }
                };
                p.SetResourceReference(TextElement.ForegroundProperty, "Brush.Text.Primary");
                AppendInlineRuns(p.Inlines, headingText);
                doc.Blocks.Add(p);
                continue;
            }

            var bulletMatch = Regex.Match(trimmed, @"^([-*•]|\d+\.)\s+(?<content>.+)$");
            if (bulletMatch.Success)
            {
                if (currentList == null)
                {
                    currentList = new List
                    {
                        MarkerStyle = trimmed.StartsWith("-", StringComparison.Ordinal) || trimmed.StartsWith("*", StringComparison.Ordinal)
                            ? TextMarkerStyle.Disc
                            : TextMarkerStyle.Decimal,
                        Margin = new Thickness(0, 2, 0, 6),
                        Padding = new Thickness(18, 0, 0, 0)
                    };
                }

                var liParagraph = new Paragraph { Margin = new Thickness(0, 2, 0, 3) };
                AppendInlineRuns(liParagraph.Inlines, bulletMatch.Groups["content"].Value);
                currentList.ListItems.Add(new ListItem(liParagraph));
                continue;
            }

            FlushList();
            var para = new Paragraph { Margin = new Thickness(0, 2, 0, 6) };
            AppendInlineRuns(para.Inlines, trimmed);
            doc.Blocks.Add(para);
        }

        FlushList();
        return doc;
    }

    private static void AppendInlineRuns(InlineCollection inlines, string text)
    {
        int lastIndex = 0;
        foreach (Match m in InlineTokenRegex.Matches(text))
        {
            if (m.Index > lastIndex)
            {
                inlines.Add(new Run(text[lastIndex..m.Index]));
            }

            if (m.Groups["url"].Success)
            {
                var url = m.Groups["url"].Value;
                var link = new Hyperlink(new Run(m.Groups["text"].Value))
                {
                    NavigateUri = new Uri(url, UriKind.Absolute)
                };
                link.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
                link.RequestNavigate += (_, e) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                    }
                    catch { }
                    e.Handled = true;
                };
                inlines.Add(link);
            }
            else if (m.Groups["bold"].Success)
            {
                inlines.Add(new Bold(new Run(m.Groups["bold"].Value)));
            }
            else if (m.Groups["code"].Success)
            {
                var codeRun = new Run($" {m.Groups["code"].Value} ")
                {
                    FontFamily = new FontFamily("Consolas, Segoe UI")
                };
                codeRun.SetResourceReference(TextElement.ForegroundProperty, "Brush.Accent");
                inlines.Add(codeRun);
            }

            lastIndex = m.Index + m.Length;
        }

        if (lastIndex < text.Length)
        {
            inlines.Add(new Run(text[lastIndex..]));
        }
    }
}
