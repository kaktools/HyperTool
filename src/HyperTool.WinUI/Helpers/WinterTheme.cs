using HyperTool.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace HyperTool.WinUI.Helpers;

// One clock per UI process, also when the main window stays in the tray overnight.
internal static class WinterTheme
{
    private static DispatcherTimer? _calendar;
    private static event Action? Changed;
    private static bool _active = WorkspaceSeason.IsChristmas(DateTime.Now);
    internal static bool Active => _active;

    internal static void Observe(FrameworkElement element, Action update)
    {
        element.Loaded += (_, _) =>
        {
            if (_calendar is null)
            {
                _calendar = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
                _calendar.Tick += (_, _) =>
                {
                    var current = WorkspaceSeason.IsChristmas(DateTime.Now);
                    if (current == _active) return;
                    _active = current;
                    Changed?.Invoke();
                };
                _calendar.Start();
            }
            Changed -= update;
            Changed += update;
            update();
        };
        element.Unloaded += (_, _) => Changed -= update;
    }

    private static Color Rgb(uint value) =>
        Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);

    internal static Color ColorFor(string key, bool dark) => Rgb((key, dark) switch
    {
        ("PageBackgroundBrush", true) => 0x091C24, ("PageBackgroundBrush", false) => 0xEAF4F2,
        ("PanelBackgroundBrush", true) => 0x122D35, ("PanelBackgroundBrush", false) => 0xFCFEFC,
        ("PanelBorderBrush", true) => 0x35565B, ("PanelBorderBrush", false) => 0xC0D9D3,
        ("SurfaceTopBrush", true) => 0x193C40, ("SurfaceTopBrush", false) => 0xF5FCF8,
        ("SurfaceBottomBrush", true) => 0x102831, ("SurfaceBottomBrush", false) => 0xF3F9F7,
        ("SurfaceSoftBrush", true) => 0x1B3A42, ("SurfaceSoftBrush", false) => 0xEAF4F0,
        ("TextPrimaryBrush", true) => 0xF2FBF8, ("TextPrimaryBrush", false) => 0x123531,
        ("TextMutedBrush", true) => 0xAFCDCB, ("TextMutedBrush", false) => 0x40655F,
        ("AccentTextBrush", true) => 0x08291F, ("AccentTextBrush", false) => 0xFFFFFF,
        ("AccentSoftBrush", true) => 0x1B5047, ("AccentSoftBrush", false) => 0xD5F1E6,
        ("AccentStrongBrush", true) => 0xFFDC94, ("AccentStrongBrush", false) => 0x9D3041,
        ("AccentBrush", true) => 0x76E6BC, ("AccentBrush", false) => 0x006845,
        _ => throw new ArgumentOutOfRangeException(nameof(key))
    });

    internal static void ApplyPalette(ResourceDictionary resources, bool dark)
    {
        if (!Active) return;
        foreach (var key in new[] { "PageBackgroundBrush", "PanelBackgroundBrush", "PanelBorderBrush",
            "SurfaceTopBrush", "SurfaceBottomBrush", "SurfaceSoftBrush", "TextPrimaryBrush", "TextMutedBrush",
            "AccentBrush", "AccentStrongBrush", "AccentSoftBrush", "AccentTextBrush" })
        {
            if (resources.TryGetValue(key, out var item) && item is SolidColorBrush brush)
                brush.Color = ColorFor(key, dark);
        }
    }

    internal static void TitleBar(Microsoft.UI.Windowing.AppWindowTitleBar bar, bool dark)
    {
        if (!Active) return;
        bar.BackgroundColor = bar.ButtonBackgroundColor = ColorFor("SurfaceTopBrush", dark);
        bar.InactiveBackgroundColor = bar.ButtonInactiveBackgroundColor = ColorFor("PageBackgroundBrush", dark);
        bar.ButtonHoverBackgroundColor = ColorFor("AccentSoftBrush", dark);
        bar.ButtonPressedBackgroundColor = ColorFor("PanelBorderBrush", dark);
    }

    private static Image Art(string name, double width = double.NaN, double height = double.NaN)
    {
        var image = new Image
        {
            Source = new SvgImageSource(new Uri($"ms-appx:///Assets/Winter{name}.svg")),
            Width = width, Height = height, Stretch = Stretch.Uniform, IsHitTestVisible = false
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(image,
            Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return image;
    }

    // Tiles fill the width exactly. Reuse existing lamps when the window is resized.
    internal static void Lights(Grid root, double height)
    {
        var strip = new Canvas { VerticalAlignment = VerticalAlignment.Top, Height = height, IsHitTestVisible = false };
        root.Children.Add(strip);
        void Draw()
        {
            if (!Active || strip.ActualWidth <= 0)
            {
                strip.Children.Clear();
                strip.Height = 0;
                return;
            }
            strip.Height = height;
            var count = Math.Clamp((int)Math.Ceiling(strip.ActualWidth / (height * 5.8)), 1, 64);
            while (strip.Children.Count > count) strip.Children.RemoveAt(strip.Children.Count - 1);
            while (strip.Children.Count < count)
            {
                var image = Art("Lights");
                image.Height = height;
                image.Stretch = Stretch.Fill;
                strip.Children.Add(image);
            }
            var step = strip.ActualWidth / count;
            for (int i = 0; i < count; i++)
            {
                var left = Math.Round(step * i);
                Canvas.SetLeft(strip.Children[i], left);
                var lamp = (Image)strip.Children[i];
                lamp.Width = Math.Max(1, Math.Round(step * (i + 1)) - left + .5);
                lamp.Height = lamp.Width * 36 / 208;
            }
        }
        strip.SizeChanged += (_, _) => Draw();
        Observe(strip, Draw);
    }

    internal static LinearGradientBrush CardBackground()
    {
        var gradient = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
        foreach (var key in new[] { "SurfaceTopBrush", "SurfaceBottomBrush" })
        {
            var stop = new GradientStop { Offset = gradient.GradientStops.Count };
            var source = (SolidColorBrush)Application.Current.Resources[key];
            stop.Color = source.Color;
            Microsoft.UI.Xaml.Data.BindingOperations.SetBinding(stop, GradientStop.ColorProperty,
                new Microsoft.UI.Xaml.Data.Binding { Source = source, Path = new PropertyPath("Color") });
            gradient.GradientStops.Add(stop);
        }
        return gradient;
    }

    internal static void Workspace(Grid root, Border header, Border activity, FrameworkElement expandedLog)
    {
        var top = header.Margin;
        var bottom = activity.Margin;
        Lights(root, 28);
        var landscape = new Grid { IsHitTestVisible = false, Height = 0 };
        Grid.SetRow(landscape, root.RowDefinitions.Count);
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.Children.Add(landscape);

        void Resize()
        {
            header.Margin = Active ? new Thickness(top.Left, 30, top.Right, top.Bottom) : top;
            activity.Margin = Active ? new Thickness(bottom.Left, bottom.Top, bottom.Right, 0) : bottom;
            if (!Active)
            {
                landscape.Height = 0;
                landscape.Children.Clear();
                return;
            }

            // Give the log and VM controls priority on short displays.
            var expanded = expandedLog.Visibility == Visibility.Visible;
            var height = Math.Clamp((root.ActualHeight - (expanded ? 720 : 485)) * .25, 30, 106);
            if (landscape.Children.Count == 0)
            {
                var panorama = Art("Panorama");
                panorama.Stretch = Stretch.Fill;
                landscape.Children.Add(panorama);
                foreach (var motif in new[] { "Pine", "Snowman", "Sleigh" })
                    landscape.Children.Add(Art(motif));
            }
            landscape.Height = height;
            var width = Math.Max(0, root.ActualWidth);
            var background = (Image)landscape.Children[0];
            background.Width = width;
            background.Height = height;
            // WinUI preserves an SVG's intrinsic aspect even with Stretch.Fill.
            // Stretch just the distant hills; the foreground figures stay proportional.
            if (width > 0)
            {
                var ratio = width * 112 / (height * 1600);
                background.RenderTransformOrigin = new(.5, .5);
                background.RenderTransform = new ScaleTransform { ScaleX = Math.Max(1, ratio), ScaleY = Math.Max(1, 1 / ratio) };
            }
            for (int i = 1; i < 4; i++)
            {
                var sprite = (Image)landscape.Children[i];
                sprite.Height = height * (i == 3 ? .49 : .97);
                sprite.VerticalAlignment = i == 3 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                sprite.HorizontalAlignment = i switch
                {
                    1 => HorizontalAlignment.Left, 2 => HorizontalAlignment.Right, _ => HorizontalAlignment.Center
                };
                sprite.Margin = new Thickness(i == 1 ? width * .06 : 0, 0, i == 2 ? width * .06 : 0, 0);
            }
        }
        root.SizeChanged += (_, _) => Resize();
        expandedLog.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Resize());
        Observe(root, Resize);
    }

    // Hide decoration before it can squeeze the real controls or the machine name.
    internal static void Header(Grid row, string motif, double width, double reserved, int column = 0)
    {
        var slot = new Grid { IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        var layer = new Canvas { IsHitTestVisible = false };
        slot.Children.Add(layer);
        Grid.SetColumn(slot, column);
        row.Children.Add(slot);
        Image? image = null;
        void Draw()
        {
            if (!Active || slot.ActualWidth < reserved + width || slot.ActualHeight < 23)
            {
                layer.Children.Clear();
                image = null;
                return;
            }
            if (image is null)
            {
                image = Art(motif);
                layer.Children.Add(image);
            }
            image.Width = width;
            image.Height = Math.Min(58, slot.ActualHeight);
            Canvas.SetLeft(image, slot.ActualWidth - width - 8);
            Canvas.SetTop(image, (slot.ActualHeight - image.Height) / 2);
        }
        slot.SizeChanged += (_, _) => Draw();
        Observe(slot, Draw);
    }

    internal static void Greeting(StackPanel row)
    {
        var label = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.Resources["AccentStrongBrush"] };
        row.Children.Add(label);
        Observe(label, () =>
        {
            label.Text = Active ? "❄  Frohe Festtage!" : "";
            label.Visibility = Active ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    internal static void Mark(StackPanel row)
    {
        var holder = new Grid { IsHitTestVisible = false };
        row.Children.Add(holder);
        Observe(holder, () =>
        {
            holder.Children.Clear();
            holder.Visibility = Active ? Visibility.Visible : Visibility.Collapsed;
            if (Active) holder.Children.Add(Art("Friends", 36, 28));
        });
    }

    internal static void Lifecycle(Grid root, StackPanel panel, Image icon, TextBlock status, bool guest)
    {
        var baseSky = root.Background;
        var baseText = status.Foreground;
        var words = panel.Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>().ToArray();
        var original = words.Select(t => t.Foreground).ToArray();
        var scene = new Grid { IsHitTestVisible = false };
        root.Children.Insert(0, scene);
        var hatSlot = new Grid { IsHitTestVisible = false };
        root.Children.Add(hatSlot);
        Lights(root, 43);

        void Paint()
        {
            var dark = root.ActualTheme == ElementTheme.Dark;
            if (!Active)
            {
                root.Background = baseSky;
                status.Foreground = baseText;
                for (int i = 0; i < words.Length; i++) words[i].Foreground = original[i];
                return;
            }
            var sky = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0.7, 1) };
            sky.GradientStops.Add(new GradientStop { Color = Rgb(dark ? 0x081A2Du : 0xD3EAEFu) });
            sky.GradientStops.Add(new GradientStop { Offset = .57, Color = Rgb(dark
                ? guest ? 0x18354Cu : 0x10363Du : guest ? 0xEFF8FFu : 0xF0FBF6u) });
            sky.GradientStops.Add(new GradientStop { Offset = 1, Color = Rgb(dark ? 0x285A60u : 0xBBDDDCu) });
            root.Background = sky;
            words[0].Foreground = new SolidColorBrush(ColorFor("TextPrimaryBrush", dark));
            words[1].Foreground = new SolidColorBrush(ColorFor("AccentStrongBrush", dark));
            status.Foreground = words[2].Foreground = new SolidColorBrush(ColorFor("TextMutedBrush", dark));
        }

        void Draw()
        {
            var wide = root.ActualWidth;
            var high = root.ActualHeight;
            if (wide < 1 || high < 1) return;
            if (!Active)
            {
                scene.Children.Clear();
                hatSlot.Children.Clear();
                return;
            }
            if (scene.Children.Count == 0)
            {
                var snow = Art("Snow");
                snow.Stretch = Stretch.UniformToFill;
                snow.Opacity = .7;
                scene.Children.Add(snow);
                var village = Art("Village");
                village.VerticalAlignment = VerticalAlignment.Bottom;
                village.Stretch = Stretch.Fill;
                scene.Children.Add(village);
                var sleigh = Art("Sleigh");
                sleigh.VerticalAlignment = VerticalAlignment.Top;
                sleigh.HorizontalAlignment = HorizontalAlignment.Right;
                scene.Children.Add(sleigh);
                var hat = Art("Hat", 65, 40);
                hat.HorizontalAlignment = HorizontalAlignment.Left;
                hat.VerticalAlignment = VerticalAlignment.Top;
                hatSlot.Children.Add(hat);
            }
            var hills = (Image)scene.Children[1];
            hills.Height = wide * 244 / 1200;
            hills.Width = wide;
            hills.RenderTransformOrigin = new(0.5, 1);
            hills.RenderTransform = new ScaleTransform { ScaleY = Math.Clamp((high - 216) * .56 / hills.Height, .01, 1) };
            var team = (Image)scene.Children[2];
            team.Width = Math.Min(292, wide * .235);
            team.Margin = new Thickness(0, Math.Max(49, high * .088), wide * .055, 0);
            team.Visibility = wide < 530 ? Visibility.Collapsed : Visibility.Visible;
            var origin = icon.TransformToVisual(root).TransformPoint(new(0, 0));
            ((Image)hatSlot.Children[0]).Margin = new Thickness(origin.X - 5, origin.Y - 19, 0, 0);
        }
        root.SizeChanged += (_, _) => Draw();
        root.ActualThemeChanged += (_, _) => Paint();
        Observe(root, () => { Paint(); Draw(); });
    }
}
