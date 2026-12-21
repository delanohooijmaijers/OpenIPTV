using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class OpenIPTV
{
    static bool homeActive;
    static CancellationTokenSource homeArt;

    static void ShowFirstRunNotice()
    {
        string acknowledgment = Path.Combine(Path.GetDirectoryName(path), "responsible-use-acknowledged");
        if (File.Exists(acknowledgment) || !ShowResponsibleUse(true))
            return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(acknowledgment));
            File.WriteAllText(acknowledgment, "Acknowledged");
        }
        catch (IOException)
        {
            MessageBox.Show(w, "The acknowledgment could not be saved. You may see this notice again.", "OpenIPTV");
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show(w, "The acknowledgment could not be saved. You may see this notice again.", "OpenIPTV");
        }
    }

    static bool ShowResponsibleUse(bool firstRun)
    {
        string title = firstRun ? "Welcome to OpenIPTV" : "About OpenIPTV";
        var dialog = new Window
        {
            Owner = w,
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = w.Background,
            Foreground = w.Foreground,
            FontFamily = w.FontFamily,
            FontSize = w.FontSize,
            Icon = w.Icon,
            ShowInTaskbar = false
        };
        var content = new StackPanel { Margin = new Thickness(26) };
        dialog.Content = content;
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 25,
            FontWeight = FontWeights.SemiBold
        });
        content.Children.Add(new TextBlock
        {
            Text = "Responsible use",
            FontWeight = FontWeights.SemiBold,
            Foreground = accentBrush,
            Margin = new Thickness(0, 20, 0, 7)
        });
        content.Children.Add(new TextBlock
        {
            Text = "OpenIPTV is only a media player. It does not provide channels, streams, playlists, or subscriptions. Use it only to access content you have permission to watch. The OpenIPTV project does not condone copyright infringement or other abuse.",
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21
        });
        var close = HomeButton(firstRun ? "OK" : "Close", true, delegate { dialog.DialogResult = true; });
        close.IsDefault = true;
        close.IsCancel = !firstRun;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 20, 0, 0);
        content.Children.Add(close);
        return dialog.ShowDialog() == true;
    }

    static void InitHome()
    {
        using (var stream = typeof(OpenIPTV).Assembly.GetManifestResourceStream("logo.png"))
        {
            var logo = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var wordmark = new CroppedBitmap(logo, new Int32Rect(115, 107, 1950, 533));
            Get<Image>("brandLogo").Source = wordmark;
            w.Icon = new CroppedBitmap(logo, new Int32Rect(115, 107, 533, 533));
        }
        B("brand").Click += delegate { OpenHome(); };
        B("homeButton").Click += delegate { OpenHome(); };
    }

    static void LeaveHome()
    {
        if (!homeActive) return;
        homeActive = false;
        if (homeArt != null) homeArt.Cancel();
        Get<ScrollViewer>("homeView").Visibility = Visibility.Collapsed;
        Get<StackPanel>("railFilters").Visibility = Visibility.Visible;
        Get<Grid>("railItems").Visibility = Visibility.Visible;
        Get<Border>("rail").Width = 342;
        B("homeButton").Foreground = w.Foreground;
        B("homeButton").Background = Brushes.Transparent;
    }

    static async void OpenHome()
    {
        if (wide) Full();
        CloseTracks();
        Checkpoint();
        homeActive = true;
        browsing = true;
        ++generation;
        if (covers != null) covers.Cancel();
        if (homeArt != null) homeArt.Cancel();
        homeArt = new CancellationTokenSource();
        var cancel = homeArt.Token;
        Get<Grid>("player").Visibility = Visibility.Collapsed;
        Get<DockPanel>("gallery").Visibility = Visibility.Collapsed;
        Get<Border>("bar").Visibility = Visibility.Collapsed;
        Get<StackPanel>("railFilters").Visibility = Visibility.Collapsed;
        Get<Grid>("railItems").Visibility = Visibility.Collapsed;
        Get<Border>("rail").Width = 300;
        foreach (var name in new[] { "live", "movies", "series" })
        {
            B(name).Background = Brushes.Transparent;
            B(name).Foreground = w.Foreground;
        }
        B("homeButton").Background = accentBrush;
        B("homeButton").Foreground = w.Background;
        var view = Get<ScrollViewer>("homeView");
        view.Visibility = Visibility.Visible;
        var content = Get<StackPanel>("homeContent");
        content.Children.Clear();
        view.ScrollToTop();

        var header = new DockPanel { Margin = new Thickness(4, 2, 0, 13) };
        if (current != null && screen.Visibility == Visibility.Visible)
        {
            var resume = HomeButton("Now playing", false, delegate
            {
                Switch(current.Kind);
                ShowGrid(false);
            });
            DockPanel.SetDock(resume, Dock.Right);
            header.Children.Add(resume);
        }
        header.Children.Add(new TextBlock { Text = "Home", FontSize = 25, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(header);
        var loadingText = new TextBlock { Text = "Loading your library…", Foreground = grey, Margin = new Thickness(4, 15, 0, 0) };
        content.Children.Add(loadingText);
        await EnsureInfo();
        if (cancel.IsCancellationRequested) return;
        content.Children.Remove(loadingText);

        var movies = shelves[1].OrderByDescending(c => c.ImportedAt).Take(1200).ToArray();
        var series = shelves[2].OrderByDescending(c => c.ImportedAt).Take(1200).ToArray();
        var watching = marks.Values.Where(m => m.Listed && m.Item.Kind != 0)
            .OrderByDescending(m => m.Updated).Select(m => m.Item).Take(16).ToArray();
        var catalog = movies.Take(40).Concat(series.Take(40));
        var featured = catalog.FirstOrDefault(c => Details(c).Cover != "" && Details(c).Plot != "")
            ?? catalog.FirstOrDefault(c => Details(c).Cover != "") ?? catalog.FirstOrDefault();
        content.Children.Add(Feature(featured, cancel));
        HomeRow(content, "Continue Watching", watching, cancel, "Movies and episodes you start watching will appear here.");
        HomeRow(content, "Recently Added Movies", movies.Take(16), cancel, "Add a playlist with movies to fill this row.");
        HomeRow(content, "Recently Added Series", series.Take(16), cancel, "Add a playlist with series to fill this row.");
        AddGenreRows(content, movies, series, watching, cancel);
    }

    static Button HomeButton(string caption, bool accent, Action click)
    {
        var button = new Button { Content = caption, Padding = new Thickness(14, 8, 14, 8) };
        if (accent) button.Style = (Style)w.Resources["accent"];
        button.Click += delegate { click(); };
        return button;
    }

    static void OpenHomeItem(Channel item)
    {
        Switch(item.Kind);
        if (!item.Playable) OpenFolder(item);
        else if (item == current && screen.Visibility == Visibility.Visible) ShowGrid(false);
        else Play(item);
    }

    static FrameworkElement Feature(Channel item, CancellationToken cancel)
    {
        var box = new Border
        {
            Height = 335, CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1),
            BorderBrush = (Brush)w.Resources["Rim"], Margin = new Thickness(0, 0, 0, 23)
        };
        var hero = new Grid { ClipToBounds = true };
        box.Child = hero;
        hero.SizeChanged += delegate
        {
            hero.Clip = new RectangleGeometry(new Rect(0, 0, hero.ActualWidth, hero.ActualHeight), 21, 21);
        };
        hero.Background = new LinearGradientBrush(Paint("#141329"), Paint("#563D79"), 20);
        var info = Details(item);
        var art = new Image { Stretch = Stretch.UniformToFill, Width = 365, HorizontalAlignment = HorizontalAlignment.Right };
        var fade = new LinearGradientBrush
        {
            StartPoint = new Point(0, .5), EndPoint = new Point(1, .5)
        };
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        fade.GradientStops.Add(new GradientStop(Colors.White, .46));
        art.OpacityMask = fade;
        hero.Children.Add(art);
        QueuePoster(art, info.Cover, cancel);
        var shade = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
        shade.GradientStops.Add(new GradientStop(Paint("#F3101123"), 0));
        shade.GradientStops.Add(new GradientStop(Paint("#F3101123"), .38));
        shade.GradientStops.Add(new GradientStop(Paint("#21101123"), 1));
        hero.Children.Add(new Border { Background = shade });

        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(27, 16, 20, 25), MaxWidth = 380 };
        hero.Children.Add(caption);
        if (item != null)
            caption.Children.Add(new TextBlock { Text = item.Kind == 1 ? "Featured movie" : "Featured series", Foreground = accentBrush, FontWeight = FontWeights.SemiBold });
        caption.Children.Add(new TextBlock
        {
            Text = item == null ? "Your library starts here" : ShortTitle(item.Title),
            FontSize = 32, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, MaxHeight = 121, Margin = new Thickness(0, 6, 0, 9)
        });
        var summary = item == null ? "Add an IPTV playlist to browse live channels, movies, and series." : info.Plot == "" ? item.Group : info.Plot;
        caption.Children.Add(new TextBlock
        {
            Text = summary, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = 20, MaxHeight = 60, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 15)
        });
        var action = HomeButton(item == null ? "Add playlist" : !item.Playable ? "Browse episodes" : FindMark(item) != null ? "Resume" : "Play movie",
            true, delegate { if (item == null) Add(); else OpenHomeItem(item); });
        action.HorizontalAlignment = HorizontalAlignment.Left;
        caption.Children.Add(action);
        return box;
    }

    static void HomeRow(StackPanel parent, string title, IEnumerable<Channel> items, CancellationToken cancel, string empty = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items) row.Children.Add(HomeCard(item, cancel));
        if (row.Children.Count == 0 && empty == null) return;
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 9) };
        parent.Children.Add(header);
        var scroll = new ScrollViewer
        {
            Content = row, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, Margin = new Thickness(0, 0, 0, 23),
        };
        if (row.Children.Count > 1)
        {
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(controls, Dock.Right);
            header.Children.Add(controls);
            foreach (int direction in new[] { -1, 1 })
            {
                var move = HomeButton(direction < 0 ? "‹" : "›", false,
                    delegate { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset + direction * 448); });
                move.ToolTip = direction < 0 ? "Previous titles" : "More titles";
                System.Windows.Automation.AutomationProperties.SetName(move, (string)move.ToolTip + " in " + title);
                move.Margin = new Thickness(4, 0, 0, 0);
                move.FontSize = 18;
                move.Padding = new Thickness(12, 1, 12, 1);
                controls.Children.Add(move);
            }
        }
        header.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
        if (row.Children.Count == 0)
            parent.Children.Add(new TextBlock { Text = empty, Foreground = grey, Margin = new Thickness(4, 0, 0, 22), TextWrapping = TextWrapping.Wrap });
        else
            parent.Children.Add(scroll);
    }

    static Button HomeCard(Channel item, CancellationToken cancel)
    {
        string title = ShortTitle((item.Show ?? item).Title);
        string label = MarkText(item);
        var card = new StackPanel { Width = 134 };
        var imageBox = new Grid
        {
            Height = 172, Background = new LinearGradientBrush(Paint("#483864"), Paint("#211F38"), 60),
            Clip = new RectangleGeometry(new Rect(0, 0, 134, 172), 11, 11)
        };
        imageBox.Children.Add(new TextBlock
        {
            Text = title, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(10),
            FontWeight = FontWeights.SemiBold
        });
        var poster = new Image { Stretch = Stretch.UniformToFill };
        imageBox.Children.Add(poster);
        QueuePoster(poster, Details(item.Show ?? item).Cover, cancel);
        AddProgress(imageBox, item);
        card.Children.Add(imageBox);
        card.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 7, 0, 2) });
        card.Children.Add(new TextBlock { Text = label == "" ? item.Group : label, Foreground = grey, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 0, 0) });
        var button = HomeButton(title, false, delegate { OpenHomeItem(item); });
        button.Content = card;
        button.ToolTip = title;
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        button.Padding = new Thickness(4);
        button.Margin = new Thickness(0, 0, 7, 0);
        button.Background = Brushes.Transparent;
        return button;
    }

    static readonly string[] genres = { "Drama", "Comedy", "Action", "Thriller", "Documentary", "Animation", "Adventure", "Crime", "Horror", "Romance", "Science Fiction", "Fantasy", "Family", "Mystery" };

    static bool MatchesGenre(Channel item, string genre)
    {
        string text = Details(item.Show ?? item).Genre + " " + item.Group;
        return Regex.IsMatch(text, @"\b" + Regex.Escape(genre) + @"\b", RegexOptions.IgnoreCase)
            || genre == "Science Fiction" && text.IndexOf("sci-fi", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static void AddGenreRows(StackPanel parent, Channel[] movies, Channel[] series, Channel[] history, CancellationToken cancel)
    {
        var catalog = movies.Take(250).Concat(series.Take(250)).ToArray();
        var used = new HashSet<Channel>(history.Select(item => item.Show ?? item));
        parent.Children.Add(new TextBlock { Text = "Recommendations by Genre", FontWeight = FontWeights.Bold, FontSize = 23, Margin = new Thickness(4, 2, 0, 14) });
        int rows = 0;
        foreach (var genre in genres.OrderByDescending(g => history.Count(item => MatchesGenre(item, g))))
        {
            var picks = catalog.Where(item => !used.Contains(item) && MatchesGenre(item, genre)).Take(12).ToArray();
            if (picks.Length == 0) continue;
            HomeRow(parent, genre, picks, cancel);
            used.UnionWith(picks);
            if (++rows == 4) break;
        }
        if (rows == 0)
            parent.Children.Add(new TextBlock { Text = "Genre rows appear when your library includes category or genre information.", TextWrapping = TextWrapping.Wrap, Foreground = grey, Margin = new Thickness(4, 0, 0, 20) });
    }
}
