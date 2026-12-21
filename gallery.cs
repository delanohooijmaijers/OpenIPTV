using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class OpenIPTV
{
    const int Capacity = 30;
    static int page, generation;
    static Channel returning;
    static bool browsing;
    static Channel pick;
    static CancellationTokenSource covers;
    static Task loading;
    static Task EnsureInfo()
    {
        if (loading == null)
            loading = Task.Run(() => LoadInfo());
        return loading;
    }

    static string ShortTitle(string name)
    {
        return Regex.Replace(name, @"^\[[^\]]{1,12}\]\s*", "").Trim();
    }

    static readonly SolidColorBrush accentBrush = new SolidColorBrush(Color.FromRgb(114, 235, 209));
    static readonly Brush grey = new SolidColorBrush(Color.FromRgb(205, 203, 229));
    static void InitGallery()
    {
        B("previousPage").Click += delegate
        {
            ChangePage(-1);
        };
        B("nextPage").Click += delegate
        {
            ChangePage(1);
        };
        B("watch").Click += delegate
        {
            ActivatePick();
        };
        B("returnGrid").Click += delegate
        {
            ReturnToGallery();
        };
        B("resumeVideo").Click += delegate
        {
            ShowGrid(false);
        };
        B("savePick").Click += delegate
        {
            if (pick == null || !pick.Playable)
                return;
            pick.Star = !pick.Star;
            SaveStars();
            if (tab == 1)
            {
                Filter();
                return;
            }

            if (current == pick)
                B("fav").Content = pick.Mark;
            B("savePick").Content = pick.Mark;
        };
        Get<ScrollViewer>("scroller").SizeChanged += delegate
        {
            if (browsing)
                SizeTiles();
        };
        w.Loaded += async delegate
        {
            await EnsureInfo();
            B("clear").IsEnabled = true;
        };
        B("clear").IsEnabled = false;
    }

    static void ReturnToGallery()
    {
        Checkpoint();
        if (tab == 3)
        {
            Filter();
            return;
        }

        ShowGrid(true);
        if (current != null && current.Kind == section && shown.Contains(current))
        {
            if (folder != null && current.Show == folder && current.Season != 0)
            {
                int index = shown.IndexOf(current);
                if (index / Capacity != page)
                {
                    page = index / Capacity;
                    RenderPage();
                }
            }

            foreach (Button item in Get<WrapPanel>("tiles").Children)
            {
                if (item.Tag != current)
                    continue;
                Choose(item);
                item.BringIntoView();
                break;
            }
        }
    }

    static void ChangePage(int step)
    {
        if (page + step < 0 || (page + step) * Capacity >= shown.Count)
            return;
        page += step;
        RenderPage();
    }

    static void ShowGrid(bool show)
    {
        browsing = show && section != 0 && !wide;
        Get<Grid>("player").Visibility = browsing ? Visibility.Collapsed : Visibility.Visible;
        Get<DockPanel>("gallery").Visibility = browsing ? Visibility.Visible : Visibility.Collapsed;
        B("resumeVideo").Visibility = screen.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        B("returnGrid").Visibility = !browsing && section != 0 ? Visibility.Visible : Visibility.Collapsed;
        Get<Border>("bar").Visibility = wide || browsing && current == null ? Visibility.Collapsed : Visibility.Visible;
        if (!browsing && section != 0)
            B("returnGrid").Content = section == 1 ? "Browse movies" : "Browse series";
        if (section != 0 && pick != null)
            B("watch").Visibility = !browsing && current == pick ? Visibility.Collapsed : Visibility.Visible;
    }

    static async void Browse()
    {
        if (homeActive) return;
        int ticket = ++generation;
        if (covers != null)
            covers.Cancel();
        list.Visibility = section == 0 ? Visibility.Visible : Visibility.Collapsed;
        T("empty").Visibility = section == 0 ? Visibility.Visible : Visibility.Collapsed;
        Get<DockPanel>("details").Visibility = section != 0 && shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowGrid(section != 0);
        if (section == 0)
            return;
        pick = null;
        page = 0;
        Get<WrapPanel>("tiles").Children.Clear();
        T("galleryEmpty").Text = "Loading library…";
        await EnsureInfo();
        if (ticket != generation)
            return;
        var backTo = returning;
        returning = null;
        if (backTo != null)
            page = Math.Max(0, shown.IndexOf(backTo) / Capacity);
        RenderPage();
        if (backTo != null)
        {
            foreach (Button item in Get<WrapPanel>("tiles").Children)
            {
                if (item.Tag != backTo)
                    continue;
                Choose(item);
                await item.Dispatcher.InvokeAsync(() => item.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
                break;
            }
        }
    }

    static void RenderPage()
    {
        if (covers != null)
            covers.Cancel();
        covers = new CancellationTokenSource();
        var tiles = Get<WrapPanel>("tiles");
        tiles.Children.Clear();
        T("galleryEmpty").Text = shown.Count == 0 ? T("empty").Text : "";
        T("heading").Text = tab == 3 ? "Continue Watching" : folder != null ? ShortTitle(folder.Title) : selectedGroup ?? (section == 1 ? "Movies" : "Series");
        int pages = (shown.Count + Capacity - 1) / Capacity;
        page = Math.Max(0, Math.Min(page, pages - 1));
        T("pageText").Text = pages == 0 ? "" : string.Format("{0:N0} / {1:N0}", page + 1, pages);
        B("previousPage").IsEnabled = page > 0;
        B("nextPage").IsEnabled = page + 1 < pages;
        foreach (var c in shown.Skip(page * Capacity).Take(Capacity))
            tiles.Children.Add(Card(c));
        SizeTiles();
        Get<ScrollViewer>("scroller").ScrollToTop();
        if (tiles.Children.Count > 0)
        {
            var first = tiles.Children.Cast<Button>().Take(folder != null || tab == 3 ? 1 : 4).FirstOrDefault(btn =>
            {
                var data = Details((Channel)btn.Tag);
                return data.Cover != "" && (section == 1 ? data.Rating != "" && data.Rating != "0" : data.Plot != "");
            });
            Choose(first ?? (Button)tiles.Children[0]);
        }
    }

    static void SizeTiles()
    {
        var view = Get<ScrollViewer>("scroller");
        double width = Math.Max(300, view.ActualWidth - 23);
        var tiles = Get<WrapPanel>("tiles");
        double cell = Math.Floor(width / Math.Max(2, Math.Floor(width / 160)));
        tiles.ItemWidth = cell;
        foreach (Button tile in tiles.Children)
        {
            var box = (StackPanel)tile.Content;
            box.Width = cell - 14;
            ((Border)box.Children[0]).Height = (cell - 14) * (folder == null ? 1.47 : .8);
        }
    }

    static Button Card(Channel c)
    {
        string title = ShortTitle(tab == 3 && c.Show != null ? c.Show.Title : c.Display);
        var art = Details(c);
        var box = new StackPanel();
        var border = new Border
        {
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(2)
        };
        var canvas = new Grid
        {
            ClipToBounds = true
        };
        canvas.SizeChanged += delegate
        {
            canvas.Clip = new RectangleGeometry(new Rect(0, 0, canvas.ActualWidth, canvas.ActualHeight), 9, 9);
        };
        int tone = (c.Title.GetHashCode() & 255) % 4;
        var colors = new[]
        {
            "#42678A",
            "#884F63",
            "#476F68",
            "#615790"
        };
        canvas.Background = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(colors[tone]), Color.FromRgb(22, 28, 47), 65);
        canvas.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(12), VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center });
        var cover = new Image
        {
            Stretch = Stretch.UniformToFill
        };
        canvas.Children.Add(cover);
        if (folder != null)
        {
            canvas.Children.Add(new Border { Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(230, 0, 0, 0), 90) });
            canvas.Children.Add(new TextBlock { Text = "S" + c.Season.ToString("00") + "  ·  E" + c.Number.ToString("00"), Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Bottom, FontWeight = FontWeights.Bold });
        }

        AddProgress(canvas, c);
        border.Child = canvas;
        box.Children.Add(border);
        box.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 6, 3, 2) });
        box.Children.Add(new TextBlock { Text = FindMark(c) != null ? MarkText(c) : c.Playable ? c.Group : c.Children.Count + (c.Children.Count == 1 ? " episode" : " episodes"), Foreground = grey, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 3, 0) });
        var button = new Button
        {
            Content = box,
            Tag = c,
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 0, 16),
            ToolTip = c.Title
        };
        button.Click += delegate
        {
            if (pick == c)
                ActivatePick();
            else
                Choose(button);
        };
        QueuePoster(cover, art.Cover, covers.Token);
        return button;
    }

    static void ActivatePick()
    {
        if (pick == null)
            return;
        if (current == pick && screen.Visibility == Visibility.Visible)
        {
            ShowGrid(false);
            if (state == 4)
                Toggle();
            return;
        }

        Play(pick);
    }

    static async void Choose(Button tile)
    {
        var c = (Channel)tile.Tag;
        pick = c;
        foreach (Button item in Get<WrapPanel>("tiles").Children)
            ((Border)((StackPanel)item.Content).Children[0]).BorderBrush = item == tile ? accentBrush : Brushes.Transparent;
        var data = Details(c);
        T("pickName").Text = ShortTitle(tab == 3 && c.Show != null ? c.Show.Title : c.Display);
        B("watch").Visibility = Visibility.Visible;
        B("watch").Content = c.Playable ? (c == current && screen.Visibility == Visibility.Visible ? "Now playing" : "▶   Play") : "Browse episodes   →";
        var mark = FindMark(c);
        if (c.Playable && mark != null && mark.Position > 0 && !(current == c && screen.Visibility == Visibility.Visible))
            B("watch").Content = "▶   Resume at " + Clock(mark.Position);
        B("restart").Visibility = c.Playable && mark != null && mark.Position > 0 ? Visibility.Visible : Visibility.Collapsed;
        B("savePick").Visibility = c.Playable ? Visibility.Visible : Visibility.Collapsed;
        B("savePick").Content = c.Mark;
        Present(c, data);
        if (data.Lookup == "" || data.Requested || data.Plot != "")
            return;
        T("plot").Text = "Loading description…";
        await Task.Delay(320);
        if (c != pick || data.Requested)
            return;
        data.Requested = true;
        try
        {
            await Task.Run(() => ReadPlot(data));
        }
        catch (Exception)
        {
            data.Requested = false;
        }

        if (c == pick)
        {
            Present(c, data);
            var image = (Image)((Grid)((Border)((StackPanel)tile.Content).Children[0]).Child).Children[1];
            if (image.Source == null && data.Cover != "")
                QueuePoster(image, data.Cover, covers.Token);
        }
    }

    static void Present(Channel c, Info data)
    {
        var facts = new List<string>();
        if (FindMark(c) != null)
            facts.Add(MarkText(c));
        if (!c.Playable)
        {
            int seasons = c.Children.Select(e => e.Season).Distinct().Count();
            facts.Add(seasons + (seasons == 1 ? " season" : " seasons"));
            facts.Add(c.Children.Count + (c.Children.Count == 1 ? " episode" : " episodes"));
        }

        if (data.Duration != "" && data.Duration != "00:00:00")
            facts.Add(data.Duration);
        if (data.Rating != "" && data.Rating != "0" && data.Rating != "0.0")
            facts.Add("★ " + data.Rating);
        T("pickFacts").Text = string.Join("    ·    ", facts);
        T("pickGenre").Text = data.Genre == "" ? c.Group : data.Genre;
        T("plot").Text = data.Plot != "" ? data.Plot : "No synopsis supplied for this title.";
        ((ScrollViewer)((StackPanel)T("plot").Parent).Parent).ScrollToTop();
    }
}
