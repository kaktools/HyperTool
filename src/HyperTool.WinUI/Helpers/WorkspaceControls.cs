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

    internal static StackPanel Wordmark(bool guest, bool splash = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = splash ? 10 : 6,
            HorizontalAlignment = HorizontalAlignment.Center };
        var version = Views.LifecycleVisuals.ResolveDisplayVersion();
        var accent = new SolidColorBrush(guest ? Windows.UI.Color.FromArgb(255, 139, 192, 255)
                                               : Windows.UI.Color.FromArgb(255, 88, 229, 207));
        var product = new TextBlock { Text = "HyperTool", FontSize = splash ? 32 : 21,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        if (splash) product.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        row.Children.Add(product);
        row.Children.Add(new TextBlock { Text = guest ? "Guest" : "Host", FontSize = product.FontSize,
            Foreground = splash ? accent : Brush("AccentStrongBrush") });
        row.Children.Add(new TextBlock { Text = version, FontSize = splash ? 13 : 11,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, splash ? 9 : 5, 0, 0),
            Foreground = splash ? new SolidColorBrush(Views.LifecycleVisuals.TextSecondary) : Brush("TextMutedBrush") });
        if (!splash) WinterTheme.Mark(row);
        return row;
    }

    internal static Grid Lifecycle(bool guest, TextBlock status)
    {
        var accent = guest ? Windows.UI.Color.FromArgb(255, 139, 192, 255) : Windows.UI.Color.FromArgb(255, 88, 229, 207);
        var backdrop = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
        backdrop.GradientStops.Add(new GradientStop { Offset = 0, Color = guest
            ? Windows.UI.Color.FromArgb(255, 28, 54, 91) : Windows.UI.Color.FromArgb(255, 14, 58, 65) });
        backdrop.GradientStops.Add(new GradientStop { Offset = 0.62, Color = Windows.UI.Color.FromArgb(255, 13, 23, 39) });
        backdrop.GradientStops.Add(new GradientStop { Offset = 1, Color = Windows.UI.Color.FromArgb(255, 19, 34, 54) });
        var root = new Grid { Background = backdrop };
        var panel = new StackPanel { Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Width = 340 };
        var icon = guest ? "HyperTool.Guest.Icon.Transparent.png" : "HyperTool.Icon.Transparent.png";
        var logo = new Image { Width = 92, Height = 92,
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/" + icon)) };
        panel.Children.Add(logo);
        panel.Children.Add(Wordmark(guest, splash: true));
        panel.Children.Add(new ProgressBar { Height = 4, Width = 268, IsIndeterminate = true,
            Foreground = new SolidColorBrush(accent), Background = new SolidColorBrush(Windows.UI.Color.FromArgb(36, 255, 255, 255)) });
        status.TextAlignment = TextAlignment.Center;
        status.TextWrapping = TextWrapping.Wrap;
        status.Foreground = new SolidColorBrush(Views.LifecycleVisuals.TextSecondary);
        panel.Children.Add(status);
        root.Children.Add(panel);
        WinterTheme.Lifecycle(root, panel, logo, status, guest);
        return root;
    }

    internal static AutoSuggestBox Search(Grid header, Func<IEnumerable<SearchTarget>> source, Action<string> notify)
    {
        var box = new AutoSuggestBox
        {
            PlaceholderText = "Schnellsuche    Strg + K",
            QueryIcon = new FontIcon { Glyph = "\uE721" },
            Width = 204, FontSize = 12, MaxSuggestionListHeight = 240,
            VerticalAlignment = VerticalAlignment.Center,
            UpdateTextOnSelect = false
        };
        AutomationProperties.SetName(box, "Schnellsuche");
        ToolTipService.SetToolTip(box, "Bereiche und Geräte suchen · Strg + K");
        var matches = new Dictionary<string, SearchTarget>();
        void Populate()
        {
            matches.Clear();
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                box.ItemsSource = null;
                box.IsSuggestionListOpen = false;
                return;
            }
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
        box.QuerySubmitted += async (_, e) =>
        {
            var match = e.ChosenSuggestion is string chosen
                ? matches.GetValueOrDefault(chosen)
                : matches.Values.FirstOrDefault();
            if (match is null) return;
            box.Text = "";
            matches.Clear();
            box.ItemsSource = null;
            box.IsSuggestionListOpen = false;
            try { await match.Open(); }
            catch (Exception ex) { notify($"Suche fehlgeschlagen. {ex.Message}"); }
        };

        var shortcut = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = VirtualKey.K };
        shortcut.Invoked += (_, e) =>
        {
            if (!header.IsHitTestVisible || header.Opacity == 0) return;
            box.Focus(FocusState.Keyboard);
            Populate();
            e.Handled = true;
        };
        header.KeyboardAccelerators.Add(shortcut);
        header.SizeChanged += (_, e) => box.Width = Math.Clamp(e.NewSize.Width - 510, 142, 212);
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

// Keep the app header out of both sides of the transition. A popup from the
// AutoSuggestBox would otherwise be drawn above the splash, even with zero opacity.
internal sealed class SplashChrome
{
    private Grid? _header;
    private Microsoft.UI.Windowing.OverlappedPresenter? _presenter;
    private bool _hidden;
    internal void Attach(Grid header)
    {
        _header = header;
        if (_hidden) SetHeader(false);
    }

    private void SetHeader(bool visible)
    {
        if (_header is null) return;
        _header.IsHitTestVisible = visible;
        _header.Opacity = visible ? 1 : 0;
        foreach (var box in _header.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<AutoSuggestBox>()))
        {
            if (!visible) box.IsSuggestionListOpen = false;
            box.IsEnabled = visible;
        }
    }

    internal void Hide(Window window)
    {
        if (_hidden) return;
        _hidden = true;
        SetHeader(false);
        try
        {
            if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { HasTitleBar: true } presenter)
            {
                presenter.SetBorderAndTitleBar(presenter.HasBorder, false);
                _presenter = presenter;
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
    }

    internal void Restore()
    {
        if (!_hidden) return;
        _hidden = false;
        SetHeader(true);
        try { _presenter?.SetBorderAndTitleBar(true, true); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        finally { _presenter = null; }
    }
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
