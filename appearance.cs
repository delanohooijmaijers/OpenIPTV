using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class OpenIPTV
{
    static readonly string[][] palettes =
    {
        new[]
        {
            "Aurora",
            "#D1B6FF",
            "#7140CF",
            "#187CA2",
            "#DB519D",
            "#100F23"
        },
        new[]
        {
            "Lagoon",
            "#73F0DD",
            "#1461B4",
            "#009E91",
            "#488BFF",
            "#061923"
        },
        new[]
        {
            "Sunset",
            "#FFB984",
            "#A63874",
            "#8539A6",
            "#F57042",
            "#200F20"
        }
    };
    static int palette;
    static string ThemeFile
    {
        get
        {
            return Path.Combine(Path.GetDirectoryName(path), "theme.txt");
        }
    }

    static Color Paint(string hex)
    {
        return (Color)ColorConverter.ConvertFromString(hex);
    }

    static void SetPalette(int index, bool save)
    {
        palette = index;
        var colors = palettes[index];
        var accent = Paint(colors[1]);
        var brush = new SolidColorBrush(accent);
        w.Resources["Accent"] = brush;
        w.Resources["Glow"] = Paint(colors[2]);
        w.Resources["SeaBrush"] = new SolidColorBrush(Paint(colors[3]));
        w.Resources["Ocean"] = Paint(colors[3]);
        w.Resources["Flare"] = Paint(colors[4]);
        w.Resources["Ink"] = Paint(colors[5]);
        var selected = brush.Clone();
        selected.Opacity = .21;
        w.Resources["Selected"] = selected;
        accentBrush.Color = accent;
        var primary = new[]
        {
            "live",
            "movies",
            "series"
        };
        var filters = new[]
        {
            "allTab",
            "stars",
            "recent"
        };
        for (int i = 0; i < 3; i++)
        {
            if (!homeActive && section == i)
                B(primary[i]).Background = brush;
            if (tab == i)
            {
                B(filters[i]).Foreground = brush;
                B(filters[i]).Background = selected;
            }
        }

        if (homeActive) B("homeButton").Background = accentBrush;
        B("continueTab").Foreground = tab == 3 ? w.Background : brush;
        if (tab == 3)
            B("continueTab").Background = brush;
        if (!save)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ThemeFile));
            File.WriteAllText(ThemeFile, colors[0]);
        }
        catch (IOException)
        {
            T("status").Text = "Theme could not be saved.";
        }
        catch (UnauthorizedAccessException)
        {
            T("status").Text = "Theme could not be saved.";
        }
    }

    static void InitAppearance()
    {
        var scene = Get<Border>("landscape");
        var pane = Get<Border>("frost");
        var glass = new VisualBrush(scene)
        {
            ViewboxUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.Fill
        };
        Get<System.Windows.Shapes.Rectangle>("refraction").Fill = glass;
        SizeChangedEventHandler align = delegate
        {
            if (pane.ActualWidth <= 0 || pane.ActualHeight <= 0)
                return;
            pane.Clip = new RectangleGeometry(new Rect(0, 0, pane.ActualWidth, pane.ActualHeight), 26, 26);
            glass.Viewbox = new Rect((scene.ActualWidth - pane.ActualWidth) / 2, (scene.ActualHeight - pane.ActualHeight) / 2 - 20, pane.ActualWidth, pane.ActualHeight);
        };
        scene.SizeChanged += align;
        pane.SizeChanged += align;
        Get<Border>("landscape").SizeChanged += (sender, e) =>
        {
            var element = (Border)sender;
            element.Clip = new RectangleGeometry(new Rect(0, 0, element.ActualWidth, element.ActualHeight), 22, 22);
        };
        string saved = "";
        try
        {
            if (File.Exists(ThemeFile))
                saved = File.ReadAllText(ThemeFile).Trim();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        SetPalette(Math.Max(0, Array.FindIndex(palettes, row => row[0] == saved)), false);
        B("appearance").Click += delegate
        {
            var menu = new ContextMenu
            {
                PlacementTarget = B("appearance"),
                Placement = System.Windows.Controls.Primitives.PlacementMode.Top
            };
            menu.Items.Add(new MenuItem { Header = "Color theme", IsEnabled = false, FontWeight = FontWeights.SemiBold });
            for (int i = 0; i < palettes.Length; i++)
            {
                int choice = i;
                var row = palettes[i];
                var icon = new System.Windows.Shapes.Ellipse
                {
                    Width = 15,
                    Height = 15,
                    Fill = new LinearGradientBrush(Paint(row[1]), Paint(row[2]), 45)
                };
                var item = new MenuItem
                {
                    Icon = icon,
                    Header = row[0] + (palette == i ? "   ✓" : ""),
                    Padding = new Thickness(10, 6, 18, 6)
                };
                item.Click += delegate
                {
                    SetPalette(choice, true);
                };
                menu.Items.Add(item);
            }

            menu.IsOpen = true;
        };
    }
}
