using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Forms.Integration;
using System.Xml.Serialization;

public class Channel
{
    public string Title { get; set; }
    public string Url { get; set; }
    public string Group { get; set; }
    public bool Star { get; set; }

    public string StarColor
    {
        get
        {
            return Star ? "#ffbc74" : "#94a4bf";
        }
    }

    public string Mark
    {
        get
        {
            return Star ? "\ue735" : "\ue734";
        }
    }
}

class OpenIPTV
{
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern bool SetDllDirectory(string path);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_new(int n, IntPtr args);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_media_player_new(IntPtr i);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_media_new_location(IntPtr i, byte[] url);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_set_hwnd(IntPtr p, IntPtr h);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_set_media(IntPtr p, IntPtr m);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_release(IntPtr m);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_stop(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_pause(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_media_player_play(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_media_player_get_state(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_audio_toggle_mute(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_audio_get_mute(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_audio_set_volume(IntPtr p, int v);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_release(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_release(IntPtr i);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern uint libvlc_media_player_has_vout(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern long libvlc_media_player_get_time(IntPtr p);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_video_set_mouse_input(IntPtr p, uint v);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_video_set_key_input(IntPtr p, uint v);
    static Window w;
    static T Get<T>(string name)
        where T : class
    {
        return w.FindName(name) as T;
    }

    static Button B(string n)
    {
        return Get<Button>(n);
    }

    static TextBlock T(string n)
    {
        return Get<TextBlock>(n);
    }

    static List<Channel> all = new List<Channel>(), shown;
    static Channel current;
    static ListBox list;
    static ListBox groups;
    static System.Windows.Controls.Primitives.Popup picker;
    static TextBox groupQuery;
    static string selectedGroup;
    static string[] groupNames;
    static int tab;
    static List<Channel> history = new List<Channel>();
    static void GroupOptions()
    {
        var query = groupQuery.Text.Trim();
        T("groupHint").Visibility = query == "" ? Visibility.Visible : Visibility.Collapsed;
        groups.ItemsSource = new[]
        {
            "All groups"
        }.Concat(groupNames.Where(g => g.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)).ToArray();
    }

    static void SelectTab(int index)
    {
        tab = index;
        selectedGroup = null;
        filtering = true;
        search.Clear();
        filtering = false;
        Filter();
        if (shown.Count > 0)
            list.ScrollIntoView(shown[0]);
    }

    static void FindChannel()
    {
        if (wide)
            Full();
        search.Focus();
        search.SelectAll();
    }

    static void Star(Channel station)
    {
        if (station == null)
            return;
        station.Star = !station.Star;
        Save();
        Filter();
    }

    static TextBox search;
    static Grid screen;
    static bool filtering, wide;
    static WindowState before;
    static IntPtr vlc, p;
    static int state = -1;
    static string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenIPTV", "channels.dat");
    static XmlSerializer xml = new XmlSerializer(typeof(List<Channel>));
    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var s = new MemoryStream())
            {
                using (var gz = new GZipStream(s, CompressionLevel.Fastest, true))
                    xml.Serialize(gz, all);
                File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(s.ToArray(), null, DataProtectionScope.CurrentUser));
                if (File.Exists(path))
                    File.Replace(path + ".tmp", path, null);
                else
                    File.Move(path + ".tmp", path);
            }
        }
        catch (Exception e)
        {
            MessageBox.Show("Could not save channels. " + e.Message);
        }
    }

    static List<Channel> Load()
    {
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        using (Stream stream = new MemoryStream(data))
        {
            if (data.Length > 2 && data[0] == 31 && data[1] == 139)
                using (var gz = new GZipStream(stream, CompressionMode.Decompress))
                    return (List<Channel>)xml.Deserialize(gz);
            return (List<Channel>)xml.Deserialize(stream);
        }
    }

    static bool Web(string s)
    {
        Uri u;
        return Uri.TryCreate(s, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https");
    }

    static List<Channel> Parse(Stream stream, string source, bool live, IProgress<string> progress, CancellationToken cancel)
    {
        var result = new List<Channel>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var attr = new Regex("group-title=\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var cache = new Dictionary<string, string>();
        string name = "", group = "", raw;
        long bytes = 0;
        using (var reader = new StreamReader(stream, Encoding.UTF8, true, 65536))
            while ((raw = reader.ReadLine()) != null)
            {
                cancel.ThrowIfCancellationRequested();
                bytes += Encoding.UTF8.GetByteCount(raw) + 1;
                if (watch.ElapsedMilliseconds > 450)
                {
                    progress.Report(string.Format("{0:N1} MB  ·  {1:N0} channels", bytes / 1000000.0, result.Count));
                    watch.Restart();
                }

                string line = raw.Trim();
                if (line.Length == 0)
                    continue;
                if (result.Count == 0 && line.StartsWith("<"))
                    throw new Exception("The provider returned a web page. Check your link.");
                if (line.StartsWith("#EXT-X-"))
                {
                    if (!Web(source))
                        throw new Exception("Use the online URL for HLS.");
                    return new List<Channel>
                    {
                        new Channel
                        {
                            Title = new Uri(source).Host,
                            Url = source,
                            Group = "Streams"
                        }
                    };
                }

                if (live && (line.Contains("/movie/") || line.Contains("/series/")) && !line.StartsWith("#"))
                {
                    name = group = "";
                    continue;
                }

                if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    var m = attr.Match(line);
                    group = m.Groups[1].Value;
                    if (!cache.ContainsKey(group))
                        cache[group] = group;
                    else
                        group = cache[group];
                    int comma = 0;
                    bool quote = false;
                    for (; comma < line.Length; comma++)
                    {
                        if (line[comma] == '"')
                            quote = !quote;
                        if (!quote && line[comma] == ',')
                            break;
                    }

                    name = comma < line.Length ? line.Substring(comma + 1).Trim() : "";
                    continue;
                }

                if (line.StartsWith("#EXTGRP:"))
                    group = line.Substring(8).Trim();
                if (line == "" || line.StartsWith("#"))
                    continue;
                Uri u;
                if (!Web(line) && Web(source) && line.IndexOf(':') < 0 && Uri.TryCreate(new Uri(source), line, out u) && !line.Any(char.IsWhiteSpace))
                    line = u.AbsoluteUri;
                if (Web(line))
                    result.Add(new Channel { Url = line, Title = name.Length > 0 ? name : new Uri(line).Host, Group = group.Length > 0 ? group : "Other" });
                name = group = "";
            }

        return result;
    }

    static void Reset()
    {
        groupNames = all.Select(c => c.Group).Distinct().OrderBy(x => x).ToArray();
        SelectTab(0);
    }

    static void Filter()
    {
        if (filtering)
            return;
        filtering = true;
        string q = search.Text.Trim();
        var source = tab == 2 ? history : all;
        shown = source.Where(c => (tab != 1 || c.Star) && (selectedGroup == null || c.Group == selectedGroup) && (q.Length == 0 || c.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || c.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        list.ItemsSource = shown;
        list.SelectedItem = current;
        T("hint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        T("groupLabel").Text = selectedGroup ?? "All groups";
        B("erase").Visibility = search.Text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        B("reset").Visibility = selectedGroup != null || q != "" ? Visibility.Visible : Visibility.Hidden;
        T("count").Text = shown.Count.ToString("N0") + (shown.Count == 1 ? " channel" : " channels");
        T("library").Text = groupNames.Length.ToString("N0") + " groups in library";
        B("find").Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        T("empty").Text = shown.Count > 0 ? "" : all.Count == 0 ? "Add a playlist or a stream to get started." : q != "" || selectedGroup != null ? "No matching channels. Reset your filters to see more." : tab == 1 ? "Click the star next to a channel to save it here." : "Channels played during this session appear here.";
        var tabs = new[]
        {
            B("allTab"),
            B("stars"),
            B("recent")
        };
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Background = i == tab ? B("add").Background : System.Windows.Media.Brushes.Transparent;
            tabs[i].Foreground = i == tab ? w.Background : w.Foreground;
        }

        if (current == null && all.Count > 0)
        {
            B("start").Content = shown.Count == 0 ? "Show all channels" : "Play first channel";
        }

        B("fav").Content = current != null && current.Star ? "\ue735" : "\ue734";
        B("fav").IsEnabled = current != null;
        B("clear").Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        B("prev").IsEnabled = B("next").IsEnabled = shown.Count > 0;
        filtering = false;
    }

    static void Idle(string label, string message)
    {
        if (wide)
            Full();
        screen.Visibility = Visibility.Collapsed;
        T("welcome").Text = label;
        T("desc").Text = message;
        B("start").Content = current != null ? "Try again" : all.Count > 0 ? "Play first channel" : "Add channels";
        B("play").Content = "\ue768";
    }

    static void Play(Channel c)
    {
        if (c == null)
            return;
        current = c;
        filtering = true;
        list.SelectedItem = c;
        if (list.SelectedItem != null)
            list.ScrollIntoView(c);
        filtering = false;
        B("fav").IsEnabled = true;
        B("fav").Content = c.Star ? "\ue735" : "\ue734";
        T("title").Text = c.Title;
        T("status").Text = "Connecting…";
        screen.Visibility = Visibility.Visible;
        libvlc_media_player_stop(p);
        var m = libvlc_media_new_location(vlc, Encoding.UTF8.GetBytes(c.Url + "\0"));
        if (m == IntPtr.Zero)
        {
            Idle("Invalid stream", "Check the stream address.");
            return;
        }

        libvlc_media_player_set_media(p, m);
        libvlc_media_release(m);
        state = -1;
        if (libvlc_media_player_play(p) < 0)
            Idle("Can't play channel", "Check the address and your connection.");
    }

    static void Step(int n)
    {
        if (shown.Count == 0)
            return;
        int i = shown.IndexOf(current);
        Play(shown[i < 0 ? 0 : (i + n + shown.Count) % shown.Count]);
    }

    static void Toggle()
    {
        if (current == null)
        {
            if (all.Count == 0)
                Add();
            else
                Step(1);
            return;
        }

        if (state == 3 || state == 4)
            libvlc_media_player_pause(p);
        else
            Play(current);
    }

    static void Full()
    {
        if (!wide && screen.Visibility != Visibility.Visible)
            return;
        wide = !wide;
        if (wide)
            before = w.WindowState;
        w.WindowState = WindowState.Normal;
        w.WindowStyle = wide ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        Get<Border>("rail").Visibility = Get<Border>("bar").Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        w.WindowState = wide ? WindowState.Maximized : before;
    }

    static void Tick()
    {
        if (current == null || screen.Visibility != Visibility.Visible)
            return;
        int s = libvlc_media_player_get_state(p);
        if (s == state)
            return;
        state = s;
        T("status").Text = new[]
        {
            "Ready",
            "Connecting…",
            "Buffering…",
            "Playing",
            "Paused",
            "Stopped",
            "Stream ended",
            "Unavailable"
        }[s];
        B("play").Content = s == 3 ? "\ue769" : "\ue768";
        if (s == 3 && !history.Contains(current))
        {
            history.Insert(0, current);
            if (history.Count > 50)
                history.RemoveAt(50);
            if (tab == 2)
                Filter();
        }

        if (s == 3)
            libvlc_audio_set_volume(p, (int)Get<Slider>("volume").Value);
        if (s >= 5)
            Idle(s == 6 ? "Stream ended" : "Channel unavailable", "Try reconnecting or select another channel.");
    }

    static List<Channel> Import(string src, bool file, bool live, IProgress<string> progress, CancellationToken cancel)
    {
        if (file)
            using (var f = File.OpenRead(src))
                return Parse(f, src, live, progress, cancel);
        var req = (HttpWebRequest)WebRequest.Create(src);
        req.UserAgent = "OpenIPTV/1.0";
        req.Timeout = 180000;
        req.ReadWriteTimeout = 120000;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (cancel.Register(req.Abort))
        using (var response = req.GetResponse())
        using (var stream = response.GetResponseStream())
            return Parse(stream, src, live, progress, cancel);
    }

    static void Add()
    {
        var d = new Window
        {
            Title = "Add channels",
            Owner = w,
            Width = 480,
            Height = 425,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = w.Background,
            Foreground = w.Foreground,
            FontSize = 14
        };
        var box = new StackPanel
        {
            Margin = new Thickness(25)
        };
        d.Resources = w.Resources;
        d.Content = box;
        var type = new ComboBox
        {
            ItemsSource = new[]
            {
                "Playlist URL",
                "Single stream URL",
                "Local M3U or M3U8 file"
            },
            SelectedIndex = 0,
            Padding = new Thickness(7)
        };
        var input = new TextBox
        {
            Margin = new Thickness(0, 12, 0, 10),
            ToolTip = "Playlist or stream URL"
        };
        var browse = new Button
        {
            Content = "Choose file",
            Visibility = Visibility.Collapsed
        };
        var label = new TextBox
        {
            Visibility = Visibility.Collapsed
        };
        var note = new TextBlock
        {
            Text = "Enter an HTTP or HTTPS playlist address.",
            Margin = new Thickness(0, 10, 0, 12),
            TextWrapping = TextWrapping.Wrap
        };
        var liveOnly = new CheckBox
        {
            Content = "Skip movie and series folders",
            Foreground = w.Foreground,
            IsChecked = true,
            Margin = new Thickness(0, 6, 0, 4)
        };
        var stop = new CancellationTokenSource();
        d.Closed += delegate
        {
            stop.Cancel();
        };
        var go = new Button
        {
            Content = "Add channels",
            IsDefault = true,
            Style = (Style)w.Resources["accent"]
        };
        box.Children.Add(new TextBlock { Text = "Add channels", FontSize = 22, Margin = new Thickness(0, 0, 0, 15) });
        foreach (var control in new FrameworkElement[]
        {
            type,
            input,
            browse,
            label,
            liveOnly,
            note,
            go
        }

        )
            box.Children.Add(control);
        type.SelectionChanged += delegate
        {
            liveOnly.Visibility = type.SelectedIndex == 1 ? Visibility.Collapsed : Visibility.Visible;
            browse.Visibility = type.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            label.Visibility = type.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            note.Text = new[]
            {
                "Enter an HTTP or HTTPS playlist address.",
                "Enter the stream URL above and an optional channel name below it.",
                "Choose a playlist containing HTTP or HTTPS streams."
            }[type.SelectedIndex];
            input.Clear();
        };
        browse.Click += delegate
        {
            var f = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Playlists|*.m3u;*.m3u8|All files|*.*"
            };
            if (f.ShowDialog(d) == true)
                input.Text = f.FileName;
        };
        go.Click += async delegate
        {
            try
            {
                int mode = type.SelectedIndex;
                string src = input.Text.Trim();
                if (mode != 2)
                    src = src.Replace(@"\&", "&");
                if (mode != 2 && !Web(src))
                    throw new Exception("Enter a valid HTTP or HTTPS URL.");
                liveOnly.IsEnabled = go.IsEnabled = type.IsEnabled = input.IsEnabled = browse.IsEnabled = false;
                note.Text = "Waiting for playlist…";
                bool live = liveOnly.IsChecked == true;
                bool reading = true;
                var progress = new Progress<string>(v =>
                {
                    if (reading)
                        note.Text = v;
                });
                var entries = mode == 1 ? new List<Channel>
                {
                    new Channel
                    {
                        Title = label.Text.Trim() == "" ? new Uri(src).Host : label.Text.Trim(),
                        Url = src,
                        Group = "Streams"
                    }
                }

                : await Task.Run(() => Import(src, mode == 2, live, progress, stop.Token));
                reading = false;
                if (!d.IsVisible)
                    return;
                if (entries.Count == 0)
                    throw new Exception("No supported channels found. Check the playlist or use Single stream URL.");
                var urls = new HashSet<string>(all.Select(c => c.Url));
                var fresh = entries.Where(c => urls.Add(c.Url)).ToList();
                if (fresh.Count == 0)
                    throw new Exception("These channels are already in your library.");
                all.AddRange(fresh);
                note.Text = "Saving channels…";
                d.Closing += (o, e) =>
                {
                    if (!go.IsEnabled)
                        e.Cancel = true;
                };
                await Task.Run(() => Save());
                Reset();
                go.IsEnabled = true;
                d.Close();
                if (current == null || mode == 1)
                    Play(fresh[0]);
            }
            catch (Exception ex)
            {
                var web = ex as WebException;
                var resp = web == null ? null : web.Response as HttpWebResponse;
                note.Text = web == null ? ex.Message : resp != null ? "Provider returned HTTP " + (int)resp.StatusCode + ". Check the link or subscription." : web.Status == WebExceptionStatus.Timeout ? "The provider timed out. Try again later." : "Connection failed. Check your network and playlist link.";
                liveOnly.IsEnabled = go.IsEnabled = type.IsEnabled = input.IsEnabled = browse.IsEnabled = true;
            }
        };
        d.ShowDialog();
    }

    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            SetDllDirectory(@"C:\Program Files\VideoLAN\VLC");
            vlc = libvlc_new(0, IntPtr.Zero);
            if (vlc == IntPtr.Zero)
                throw new Exception("Install 64-bit VLC 3 in Program Files.");
            p = libvlc_media_player_new(vlc);
            var app = new Application();
            w = (Window)XamlReader.Load(typeof(OpenIPTV).Assembly.GetManifestResourceStream("main.xaml"));
            list = Get<ListBox>("list");
            groups = Get<ListBox>("groups");
            picker = Get<System.Windows.Controls.Primitives.Popup>("picker");
            groupQuery = Get<TextBox>("groupQuery");
            search = Get<TextBox>("search");
            screen = Get<Grid>("screen");
            var host = new WindowsFormsHost();
            var panel = new System.Windows.Forms.Panel
            {
                BackColor = System.Drawing.Color.Black
            };
            host.Child = panel;
            screen.Children.Add(host);
            panel.HandleCreated += delegate
            {
                libvlc_media_player_set_hwnd(p, panel.Handle);
            };
            libvlc_media_player_set_hwnd(p, panel.Handle);
            libvlc_video_set_mouse_input(p, 0);
            libvlc_video_set_key_input(p, 0);
            panel.DoubleClick += delegate
            {
                Full();
            };
            var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HarborIPTV", "channels.dat");
            if (File.Exists(path) || File.Exists(legacy))
                try
                {
                    if (!File.Exists(path))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        File.Copy(legacy, path);
                    }

                    all = Load();
                }
                catch
                {
                    MessageBox.Show("Could not read the saved playlist. Import it again.");
                }

            Reset();
            if (all.Count > 0)
                Idle("Ready to watch", "Choose a channel from your library.");
            search.TextChanged += delegate
            {
                Filter();
            };
            B("groupButton").Click += delegate
            {
                groupQuery.Clear();
                GroupOptions();
                picker.IsOpen = true;
                groupQuery.Focus();
            };
            groupQuery.TextChanged += delegate
            {
                GroupOptions();
            };
            groupQuery.PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    picker.IsOpen = false;
                    e.Handled = true;
                }
                else if (e.Key == Key.Enter && groups.Items.Count > 1)
                {
                    groups.SelectedIndex = 1;
                    e.Handled = true;
                }
            };
            groups.SelectionChanged += delegate
            {
                if (groups.SelectedIndex < 0)
                    return;
                selectedGroup = groups.SelectedIndex == 0 ? null : (string)groups.SelectedItem;
                picker.IsOpen = false;
                Filter();
            };
            B("erase").Click += delegate
            {
                search.Clear();
                search.Focus();
            };
            B("reset").Click += delegate
            {
                SelectTab(tab);
            };
            B("find").Click += delegate
            {
                FindChannel();
            };
            B("allTab").Click += delegate
            {
                SelectTab(0);
            };
            B("recent").Click += delegate
            {
                SelectTab(2);
            };
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, e) =>
            {
                var btn = e.OriginalSource as Button;
                if (btn != null && (string)btn.Tag == "star")
                {
                    Star(btn.DataContext as Channel);
                    e.Handled = true;
                }
            }));
            list.SelectionChanged += delegate
            {
                if (!filtering)
                    Play(list.SelectedItem as Channel);
            };
            B("stars").Click += delegate
            {
                SelectTab(1);
            };
            B("fav").Click += delegate
            {
                Star(current);
            };
            B("prev").Click += delegate
            {
                Step(-1);
            };
            B("next").Click += delegate
            {
                Step(1);
            };
            B("play").Click += delegate
            {
                Toggle();
            };
            B("start").Click += delegate
            {
                if (current != null)
                    Play(current);
                else if (all.Count > 0 && shown.Count == 0)
                    SelectTab(0);
                else
                    Toggle();
            };
            B("add").Click += delegate
            {
                Add();
            };
            B("clear").Click += delegate
            {
                var menu = new ContextMenu();
                var clear = new MenuItem
                {
                    Header = "Clear library…"
                };
                menu.Items.Add(clear);
                menu.PlacementTarget = B("clear");
                menu.IsOpen = true;
                clear.Click += delegate
                {
                    if (MessageBox.Show(w, "Remove all saved channels and favorites?", "Clear library", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                    {
                        libvlc_media_player_stop(p);
                        current = null;
                        all.Clear();
                        history.Clear();
                        Save();
                        Reset();
                        Idle("Watch live TV", "Open an M3U playlist or enter a stream URL.");
                        T("title").Text = "No channel selected";
                        T("status").Text = "";
                    }
                };
            };
            B("full").Click += delegate
            {
                Full();
            };
            B("mute").Click += delegate
            {
                libvlc_audio_toggle_mute(p);
            };
            Get<Slider>("volume").ValueChanged += delegate
            {
                libvlc_audio_set_volume(p, (int)Get<Slider>("volume").Value);
            };
            w.PreviewKeyDown += (o, e) =>
            {
                if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                    FindChannel();
                else if (e.Key == Key.Escape && search.IsKeyboardFocused)
                    search.Clear();
                else if (e.Key == Key.Enter && search.IsKeyboardFocused && shown.Count > 0)
                {
                    Play(shown[0]);
                    list.Focus();
                }
                else if (e.Key == Key.F11 || wide && e.Key == Key.Escape)
                    Full();
                else if (wide && e.Key == Key.Space)
                    Toggle();
                else if (wide && (e.Key == Key.Up || e.Key == Key.Down))
                    Step(e.Key == Key.Up ? 1 : -1);
                else
                    return;
                e.Handled = true;
            };
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(300)
            };
            timer.Tick += delegate
            {
                Tick();
                B("mute").Content = libvlc_audio_get_mute(p) == 1 ? "\ue74f" : "\ue767";
            };
            w.Loaded += delegate
            {
                timer.Start();
            };
            app.Run(w);
            timer.Stop();
            libvlc_media_player_stop(p);
            libvlc_media_player_release(p);
            libvlc_release(vlc);
        }
        catch (Exception e)
        {
            MessageBox.Show(e.Message, "OpenIPTV");
        }
    }
}
