using HyperTool.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace HyperTool.WinUI.Helpers;

internal static class WorkspaceControls
{
    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    internal static AutoSuggestBox Search(Grid header, Func<IEnumerable<SearchTarget>> source, Action<string> notify)
    {
        var box = new AutoSuggestBox
        {
            PlaceholderText = "Schnellsuche    Strg + K",
            QueryIcon = new FontIcon { Glyph = "\uE721" },
            Width = 292, MaxSuggestionListHeight = 340,
            VerticalAlignment = VerticalAlignment.Center,
            UpdateTextOnSelect = false
        };
        AutomationProperties.SetName(box, "Schnellsuche");
        ToolTipService.SetToolTip(box, "Bereiche und Geräte suchen · Strg + K");
        var matches = new Dictionary<string, SearchTarget>();
        void Populate()
        {
            matches.Clear();
            foreach (var target in SearchTarget.Find(source(), box.Text).Take(40))
            {
                var title = target.Title;
                for (var i = 2; !matches.TryAdd(title, target); i++)
                    title = $"{target.Title} ({i})";
            }
            box.ItemsSource = matches.Count == 0 ? new[] { "Keine Treffer" } : matches.Keys.ToArray();
            box.IsSuggestionListOpen = true;
        }

        box.TextChanged += (_, e) =>
        {
            if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput) Populate();
        };
        box.GotFocus += (_, _) => Populate();
        box.QuerySubmitted += async (_, e) =>
        {
            var match = e.ChosenSuggestion is string chosen
                ? matches.GetValueOrDefault(chosen)
                : matches.Values.FirstOrDefault();
            if (match is null) return;
            box.Text = "";
            box.IsSuggestionListOpen = false;
            try { await match.Open(); }
            catch (Exception ex) { notify($"Suche fehlgeschlagen. {ex.Message}"); }
        };

        var shortcut = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.K };
        shortcut.Invoked += (_, e) =>
        {
            box.Focus(FocusState.Keyboard);
            Populate();
            e.Handled = true;
        };
        header.KeyboardAccelerators.Add(shortcut);
        header.SizeChanged += (_, e) => box.Width = Math.Clamp(e.NewSize.Width - 510, 156, 360);
        return box;
    }

    internal static Button Navigation(string glyph, string title)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new FontIcon { Glyph = glyph, FontSize = 17, Width = 20 });
        row.Children.Add(new TextBlock { Text = title, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row, CornerRadius = new CornerRadius(8), MinHeight = 42,
            Padding = new Thickness(10, 6, 6, 6),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(button, title);
        ToolTipService.SetToolTip(button, title);
        return button;
    }

    internal static void LayoutNavigation(Grid grid, List<Button> buttons, double breakpoint)
    {
        grid.SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < breakpoint;
            grid.ColumnDefinitions[0].Width = new GridLength(compact ? 64 : 166);
            foreach (var button in buttons)
            {
                ((StackPanel)button.Content).Children[1].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                button.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                button.Padding = compact ? new Thickness(4) : new Thickness(10, 6, 6, 6);
            }
        };
    }

    internal static void SelectNavigation(Button button, bool selected)
    {
        button.Background = Brush(selected ? "AccentSoftBrush" : "PanelBackgroundBrush");
        button.Foreground = Brush(selected ? "AccentStrongBrush" : "TextMutedBrush");
        button.BorderBrush = button.Background;
        AutomationProperties.SetItemStatus(button, selected ? "Aktiv" : "");
    }

    internal static void StyleAction(Button button, string label)
    {
        AutomationProperties.SetName(button, label);
        button.CornerRadius = new CornerRadius(7);
        if (label is "Starten" or "Verbinden" or "Freigeben" or "Speichern")
        {
            button.Background = Brush("AccentSoftBrush");
            button.BorderBrush = Brush("AccentBrush");
        }
    }

    internal static FontIcon Icon(string symbol) => new()
    {
        FontSize = 15,
        Glyph = symbol switch
        {
            "↔" => "\uE8AB", "↻" or "⟳" => "\uE72C", "⌫" => "\uE750",
            "⏏" => "\uE7F1", "⏻" => "\uE7E8", "■" => "\uE71A", "▶" => "\uE768",
            "⚙" => "\uE713", "⛔" => "\uE711", "✅" => "\uE73E", "✎" => "\uE70F",
            "✚" or "➕" => "\uE710", "⧉" or "🧬" => "\uE8C8", "⬇" or "📥" => "\uE896",
            "🌐" or "🛰" => "\uE774", "💾" => "\uE74E", "💿" => "\uE958",
            "📁" or "📂" => "\uE8B7", "📄" => "\uE8A5", "📸" => "\uE722",
            "🔎" => "\uE721", "🔒" => "\uE72E", "🔓" => "\uE785", "🔗" => "\uE71B",
            "🖥" => "\uE7F4", "🗑" or "🧹" => "\uE74D", "🧪" => "\uE9D9",
            "🛠" => "\uE90F", _ => "\uE946"
        }
    };
}

// Wrap independent actions instead of hiding infrequent commands beyond the viewport.
internal sealed class ActionPanel : Panel
{
    private const double Gap = 8;

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(new Windows.Foundation.Size(availableSize.Width, double.PositiveInfinity));
        return Layout(availableSize.Width, false);
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private Windows.Foundation.Size Layout(double width, bool arrange)
    {
        double x = 0, y = 0, height = 0, used = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width)
            {
                y += height + Gap;
                x = height = 0;
            }

            if (arrange)
                child.Arrange(new Windows.Foundation.Rect(x, y, size.Width, size.Height));
            used = Math.Max(used, x + size.Width);
            x += size.Width + Gap;
            height = Math.Max(height, size.Height);
        }
        return new Windows.Foundation.Size(used, y + height);
    }
}
