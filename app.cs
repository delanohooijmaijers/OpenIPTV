using System;
using System.IO;
using System.ComponentModel;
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

public class Channel : INotifyPropertyChanged
{
    internal OpenIPTV.Info Art;
    internal Channel Show;
    public string Title { get; set; }
    public string Url { get; set; }
    public string Group { get; set; }
    public bool Star { get; set; }
    [XmlIgnore] public long ImportedAt;
    [XmlIgnore] public string GuideId = "", GuideName = "";
    public event PropertyChangedEventHandler PropertyChanged;
    [XmlIgnore] public string NowPlaying { get; private set; }
    [XmlIgnore] public string NextPlaying { get; private set; }

    internal void UpdateGuide(string now, string next)
    {
        var changed = PropertyChanged;
        if (now != NowPlaying)
        {
            NowPlaying = now;
            if (changed != null) changed(this, new PropertyChangedEventArgs("NowPlaying"));
        }
        if (next != NextPlaying)
        {
            NextPlaying = next;
            if (changed != null) changed(this, new PropertyChangedEventArgs("NextPlaying"));
        }
    }

    [XmlIgnore]
    public int Kind;
    [XmlIgnore]
    public int Season;
    [XmlIgnore]
    public int Number;
    [XmlIgnore]
    public List<Channel> Children;
    public bool Playable
    {
        get
        {
            return Children == null;
        }
    }

    public string Display
    {
        get
        {
            if (Kind != 2 || !Playable || Season == 0)
                return Title;
            var suffix = Regex.Replace(Title, @"^.*?\bS\d+\s*[-.]?\s*E\d+\s*[-.: ]*", "", RegexOptions.IgnoreCase);
            if (Number == 0)
                suffix = Regex.Replace(Title, @"^.*?\bS\d+\b\s*[-.: ]*", "", RegexOptions.IgnoreCase);
            return "S" + Season.ToString("00") + (Number > 0 ? "E" + Number.ToString("00") : "") + "   " + suffix;
        }
    }

    public string Subtitle
    {
        get
        {
            return Children == null ? Group : Children.Count + " episodes · " + Group;
        }
    }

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
            if (!Playable)
                return "\ue76c";
            return Star ? "\ue735" : "\ue734";
        }
    }
}

partial class OpenIPTV
{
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
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern long libvlc_media_player_get_length(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_player_set_time(IntPtr player, long ms);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_media_player_is_seekable(IntPtr player);
    static Window w;
    static int section;
    static List<Channel>[] shelves;
    static Channel folder;
    static bool syncing;
    static Regex seasonPattern = new Regex(@"\bS(\d{1,4})\b|\bS(\d{1,4})E\d+|\b(\d{1,3})x\d+\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static Regex episodePattern = new Regex(@"\bS\d+\s*[-.]?\s*E(\d+)|\b\d+x(\d+)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static Regex moviePattern = new Regex(@"\.(mp4|mkv|avi|mov|m4v|webm)(?:[?#]|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static int IndexNumber(Match m)
    {
        int n;
        for (int i = 1; i < m.Groups.Count; i++)
            if (int.TryParse(m.Groups[i].Value, out n))
                return n;
        return 0;
    }

    static void BuildShelves()
    {
        shelves = new[]
        {
            new List<Channel>(),
            new List<Channel>(),
            new List<Channel>()
        };
        var shows = new Dictionary<string, Channel>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in all)
        {
            var match = seasonPattern.Match(c.Title);
            bool isMovie = c.Url.IndexOf("/movie/", StringComparison.OrdinalIgnoreCase) >= 0;
            bool show = c.Url.IndexOf("/series/", StringComparison.OrdinalIgnoreCase) >= 0 || (!isMovie && match.Success && episodePattern.IsMatch(c.Title) && moviePattern.IsMatch(c.Url));
            c.Kind = show ? 2 : isMovie || moviePattern.IsMatch(c.Url) ? 1 : 0;
            if (!show || !match.Success || match.Index == 0)
            {
                shelves[c.Kind].Add(c);
                continue;
            }

            string prefix = c.Title.Substring(0, match.Index).TrimEnd(' ', '-', '|', '.');
            string key = c.Group + "\n" + prefix;
            Channel parent;
            if (!shows.TryGetValue(key, out parent))
            {
                parent = new Channel
                {
                    Title = prefix,
                    Group = c.Group,
                    Kind = 2,
                    Children = new List<Channel>()
                };
                shows.Add(key, parent);
                shelves[2].Add(parent);
            }

            c.Season = IndexNumber(match);
            c.Number = IndexNumber(episodePattern.Match(c.Title));
            c.Show = parent;
            parent.ImportedAt = Math.Max(parent.ImportedAt, c.ImportedAt);
            parent.Children.Add(c);
        }

        foreach (var show in shows.Values)
            show.Children = show.Children.OrderBy(c => c.Season).ThenBy(c => c.Number).ToList();
    }

    static void Switch(int index)
    {
        LeaveHome();
        section = index;
        B("tvGuide").Visibility = section == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshGuideRows();
        folder = null;
        groupNames = shelves[index].Select(c => c.Group).Distinct().OrderBy(x => x).ToArray();
        var buttons = new[]
        {
            B("live"),
            B("movies"),
            B("series")
        };
        for (int i = 0; i < 3; i++)
        {
            buttons[i].Background = i == index ? accentBrush : System.Windows.Media.Brushes.Transparent;
            buttons[i].Foreground = i == index ? w.Background : w.Foreground;
        }

        SelectTab(0);
    }

    static void OpenFolder(Channel c)
    {
        if (c == null)
            returning = folder;
        folder = c;
        var season = Get<ComboBox>("season");
        filtering = true;
        season.ItemsSource = c == null ? null : new[]
        {
            "All seasons"
        }.Concat(c.Children.Select(item => item.Season).Distinct().Select(n => "Season " + n)).ToArray();
        season.SelectedIndex = c == null ? -1 : 0;
        filtering = false;
        Filter();
        if (section == 0 && shown.Count > 0)
            list.ScrollIntoView(shown[0]);
    }

    static string Clock(long ms)
    {
        var time = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    }

    static void UpdateSeek()
    {
        bool visible = !browsing && !wide && current != null && current.Kind != 0 && screen.Visibility == Visibility.Visible && libvlc_media_player_is_seekable(p) != 0 && libvlc_media_player_get_length(p) > 0;
        Get<DockPanel>("timeline").Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
            return;
        var seek = Get<Slider>("seek");
        long length = libvlc_media_player_get_length(p);
        if (length <= 0)
            return;
        syncing = true;
        seek.Maximum = length;
        if (!seek.IsMouseCaptureWithin)
            seek.Value = libvlc_media_player_get_time(p);
        syncing = false;
        T("elapsed").Text = Clock((long)seek.Value);
        T("duration").Text = Clock(length);
    }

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
        folder = null;
        selectedGroup = null;
        filtering = true;
        search.Clear();
        filtering = false;
        Filter();
        if (section == 0 && shown.Count > 0)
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
        if (!station.Playable)
            return;
        station.Star = !station.Star;
        SaveStars();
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
    static void SaveStars()
    {
        try
        {
            var data = Encoding.UTF8.GetBytes(string.Join("\n", all.Where(c => c.Star).Select(c => c.Url)));
            File.WriteAllBytes(path + ".stars", ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
        }
        catch (IOException)
        {
            MessageBox.Show("Could not save favorites.");
        }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var s = new MemoryStream())
            {
                using (var gz = new GZipStream(s, CompressionLevel.Fastest, true))
                using (var writer = new BinaryWriter(gz))
                {
                    writer.Write((byte)4);
                    writer.Write(all.Count);
                    foreach (var item in all)
                    {
                        writer.Write(item.Title);
                        writer.Write(item.Group);
                        writer.Write(item.Url);
                        writer.Write(item.Star);
                        writer.Write(item.ImportedAt);
                        writer.Write(item.GuideId);
                        writer.Write(item.GuideName);
                    }
                }

                File.WriteAllBytes(path + ".tmp", ProtectedData.Protect(s.ToArray(), null, DataProtectionScope.CurrentUser));
                if (File.Exists(path))
                    File.Replace(path + ".tmp", path, null);
                else
                    File.Move(path + ".tmp", path);
                SaveStars();
            }
        }
        catch (Exception e)
        {
            MessageBox.Show("Could not save channels. " + e.Message);
        }
    }

    static List<Channel> Load()
    {
        var items = ReadLibrary();
        if (File.Exists(path + ".stars"))
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(path + ".stars"), null, DataProtectionScope.CurrentUser);
            var favorites = new HashSet<string>(Encoding.UTF8.GetString(data).Split('\n'));
            foreach (var item in items)
                item.Star = favorites.Contains(item.Url);
        }

        return items;
    }

    static List<Channel> ReadLibrary()
    {
        var data = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        using (Stream stream = new MemoryStream(data))
        {
            if (data.Length > 2 && data[0] == 31 && data[1] == 139)
                using (var gz = new GZipStream(stream, CompressionMode.Decompress))
                {
                    int version = gz.ReadByte();
                    if (version != 2 && version != 3 && version != 4)
                    {
                        using (var original = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
                            return (List<Channel>)xml.Deserialize(original);
                    }

                    using (var reader = new BinaryReader(gz))
                    {
                        int count = reader.ReadInt32();
                        var items = new List<Channel>(count);
                        var names = new Dictionary<string, string>();
                        for (int i = 0; i < count; i++)
                        {
                            var title = reader.ReadString();
                            var group = reader.ReadString();
                            if (!names.ContainsKey(group))
                                names.Add(group, group);
                            var item = new Channel { Title = title, Group = names[group], Url = reader.ReadString(), Star = reader.ReadBoolean() };
                            if (version >= 3) item.ImportedAt = reader.ReadInt64();
                            if (version >= 4)
                            {
                                item.GuideId = reader.ReadString();
                                item.GuideName = reader.ReadString();
                            }
                            items.Add(item);
                        }

                        return items;
                    }
                }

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
        string name = "", group = "", guideId = "", guideName = "", raw;
        Info art = null;
        var extra = new Regex(@"(tvg-logo|tvg-description|description|tvg-id|tvg-name)=""([^""]*)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        long bytes = 0;
        var lineBuffer = new StringBuilder();
        int itemCount = 0;
        using (var reader = new StreamReader(new LimitedInput(stream, MaxPlaylistBytes), Encoding.UTF8, true, 65536))
            while ((raw = ReadPlaylistLine(reader, lineBuffer)) != null)
            {
                cancel.ThrowIfCancellationRequested();
                bytes += Encoding.UTF8.GetByteCount(raw) + 1;
                if (watch.ElapsedMilliseconds > 450)
                {
                    progress.Report(string.Format("{0:N1} MB  ·  {1:N0} items", bytes / 1000000.0, result.Count));
                    watch.Restart();
                }

                string line = raw.Trim();
                if (line.Length == 0)
                    continue;
                if (!line.StartsWith("#", StringComparison.Ordinal) && ++itemCount > MaxPlaylistItems)
                    throw new InvalidDataException("Playlist exceeds the 800,000-item limit.");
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

                if (live && (line.IndexOf("/movie/", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("/series/", StringComparison.OrdinalIgnoreCase) >= 0 || moviePattern.IsMatch(line)) && !line.StartsWith("#"))
                {
                    name = group = "";
                    guideId = guideName = "";
                    art = null;
                    continue;
                }

                if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
                {
                    art = null;
                    guideId = guideName = "";
                    foreach (Match value in extra.Matches(line))
                    {
                        string field = value.Groups[1].Value.ToLowerInvariant();
                        if (field == "tvg-id" || field == "tvg-name")
                        {
                            string hint = WebUtility.HtmlDecode(value.Groups[2].Value).Trim();
                            if (hint.Length <= 512)
                            {
                                if (field == "tvg-id") guideId = hint;
                                else guideName = hint;
                            }
                            continue;
                        }
                        if (art == null)
                            art = new Info();
                        if (field == "tvg-logo")
                            art.Cover = value.Groups[2].Value;
                        else
                            art.Plot = Clean(value.Groups[2].Value);
                    }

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
                    result.Add(new Channel { Art = art, Url = line, Title = name.Length > 0 ? name : new Uri(line).Host, Group = group.Length > 0 ? group : "Other", GuideId = guideId, GuideName = guideName });
                name = group = "";
                guideId = guideName = "";
                art = null;
            }

        return result;
    }

    static void Reset()
    {
        BuildShelves();
        MatchGuide();
        LoadProgress();
        Switch(section);
    }

    static void Filter()
    {
        if (filtering)
            return;
        filtering = true;
        string q = search.Text.Trim();
        var source = tab == 3 ? ContinueItems() : tab == 2 ? history : tab == 1 ? all : shelves[section];
        shown = folder != null ? folder.Children : source.Where(c => c.Kind == section && (tab != 1 || c.Star) && (selectedGroup == null || c.Group == selectedGroup) && (q.Length == 0 || c.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || c.Group.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        var seasons = Get<ComboBox>("season");
        seasons.Visibility = folder == null || seasons.Items.Count < 3 ? Visibility.Collapsed : Visibility.Visible;
        if (folder != null && seasons.SelectedIndex > 0)
        {
            int choice = int.Parse(((string)seasons.SelectedItem).Substring(7));
            shown = shown.Where(item => item.Season == choice).ToList();
        }

        B("continueTab").Visibility = section == 0 ? Visibility.Collapsed : Visibility.Visible;
        B("continueTab").Background = tab == 3 ? accentBrush : B("groupButton").Background;
        B("continueTab").Foreground = tab == 3 ? w.Background : accentBrush;
        B("back").Visibility = folder == null ? Visibility.Collapsed : Visibility.Visible;
        B("back").Content = "←  Back to series";
        B("groupButton").Visibility = folder == null ? Visibility.Visible : Visibility.Collapsed;
        T("hint").Text = new[]
        {
            "Search channels or groups",
            "Search movies or groups",
            "Search series or groups"
        }[section];
        list.ItemsSource = section == 0 ? shown : null;
        list.SelectedItem = current;
        T("hint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        T("groupLabel").Text = selectedGroup ?? "All groups";
        B("erase").Visibility = search.Text.Length == 0 ? Visibility.Hidden : Visibility.Visible;
        B("reset").Visibility = selectedGroup != null || q != "" ? Visibility.Visible : Visibility.Hidden;
        string term = section == 0 ? "channel" : section == 1 ? "movie" : folder == null && tab == 0 ? "series" : "episode";
        string plural = term == "series" ? term : term + "s";
        T("count").Text = shown.Count.ToString("N0") + " " + (shown.Count == 1 ? term : plural);
        T("library").Text = groupNames.Length.ToString("N0") + (groupNames.Length == 1 ? " group" : " groups");
        B("find").Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        B("find").Content = "Search " + (folder != null ? "series" : plural) + "   Ctrl+F";
        T("empty").Text = shown.Count > 0 ? "" : shelves[section].Count == 0 ? "Choose + Add and import a playlist that includes " + plural + "." : q != "" || selectedGroup != null ? "No matches. Reset your filters to see more." : tab == 1 ? "Select a star to save a favorite." : tab == 3 ? "Watch part of a movie or episode to pick up where you left off." : "Items played this session appear here.";
        var tabs = new[]
        {
            B("allTab"),
            B("stars"),
            B("recent")
        };
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].Background = i == tab ? accentBrush.Clone() : System.Windows.Media.Brushes.Transparent;
            if (i == tab)
                tabs[i].Background.Opacity = .14;
            tabs[i].Foreground = i == tab ? accentBrush : w.Foreground;
        }

        if (current == null && all.Count > 0)
        {
            T("desc").Text = folder == null ? "Choose " + (section == 2 ? "a series" : section == 1 ? "a movie" : "a channel") + " from your library." : folder.Title;
            B("start").Content = shelves[section].Count == 0 ? "Add playlist" : shown.Count == 0 ? "Reset filters" : !shown[0].Playable ? "Browse first series" : "Play first " + term;
        }

        B("fav").Content = current != null && current.Star ? "\ue735" : "\ue734";
        B("fav").IsEnabled = current != null;
        B("clear").Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        B("prev").IsEnabled = B("next").IsEnabled = shown.Count > 0;
        filtering = false;
        Browse();
    }

    static void Idle(string label, string message)
    {
        if (wide)
            Full();
        screen.Visibility = Visibility.Collapsed;
        T("welcome").Text = label;
        T("desc").Text = message;
        B("start").Content = current != null ? "Try again" : all.Count > 0 ? "Play first channel" : "Add media";
        B("play").Content = "\ue768";
        B("resumeVideo").Visibility = Visibility.Collapsed;
    }

    static void Play(Channel c)
    {
        if (c == null)
            return;
        if (!c.Playable)
        {
            OpenFolder(c);
            return;
        }

        bool advancing = queued != null;
        if (advancing) StopCountdown();
        if (!ConfirmCredentialTransport(w, new Uri(c.Url)))
        {
            if (advancing) Idle("Autoplay canceled", "The next episode is in Continue Watching.");
            return;
        }
        if (homeActive) Switch(c.Kind);
        CloseTracks();
        T("wideStatus").Text = "";
        StartTracking(c);
        externalTracks.Clear();
        ResetLanguages();
        if (section == 2 && c.Show != null && c != pick)
        {
            pick = c;
            T("pickName").Text = ShortTitle(c.Display);
            Present(c, Details(c));
            B("savePick").Content = c.Mark;
            B("savePick").Visibility = Visibility.Visible;
            B("restart").Visibility = Visibility.Collapsed;
        }

        current = c;
        ShowGrid(false);
        filtering = true;
        list.SelectedItem = c;
        if (list.SelectedItem != null)
            list.ScrollIntoView(c);
        filtering = false;
        B("fav").IsEnabled = true;
        B("fav").Content = c.Star ? "\ue735" : "\ue734";
        T("title").Text = c.Show == null ? c.Display : ShortTitle(c.Show.Title) + " · " + c.Display;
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
        if (current != null && current.Show != null)
        {
            var sequence = current.Show.Children;
            int dest = sequence.IndexOf(current) + n;
            if (dest >= 0 && dest < sequence.Count)
                Play(sequence[dest]);
            return;
        }

        if (shown.Count == 0)
            return;
        int i = shown.IndexOf(current);
        Play(shown[i < 0 ? 0 : (i + n + shown.Count) % shown.Count]);
    }

    static void Toggle()
    {
        if (current == null)
        {
            if (shelves[section].Count == 0)
                Add();
            else
                Step(1);
            return;
        }

        if (queued != null)
        {
            Play(queued);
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
        if (homeActive) Switch(current.Kind);
        ShowGrid(false);
        CloseTracks();
        wide = !wide;
        if (wide)
            before = w.WindowState;
        w.WindowState = WindowState.Normal;
        w.WindowStyle = wide ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        Get<Border>("rail").Visibility = Get<Border>("bar").Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
        Get<DockPanel>("shell").Margin = wide ? new Thickness(0) : new Thickness(14);
        w.WindowState = wide ? WindowState.Maximized : before;
        if (wide)
        {
            cursor = System.Windows.Forms.Cursor.Position;
            w.Dispatcher.InvokeAsync(RevealTransport, DispatcherPriority.Loaded);
        }
    }

    static void Tick()
    {
        if (current == null || screen.Visibility != Visibility.Visible)
            return;
        int s = libvlc_media_player_get_state(p);
        if (s >= 5 && lookup != null)
            StopSearch();
        Track(s);
        ApplyLanguages(s);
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
        if (s == 3 && (history.Count == 0 || history[0] != current))
        {
            history.Remove(current);
            history.Insert(0, current);
            if (history.Count > 50)
                history.RemoveAt(50);
            if (tab == 2 && section == 0)
                Filter();
        }

        if (s == 3)
            libvlc_audio_set_volume(p, (int)Get<Slider>("volume").Value);
        if (s == 6 && played && current.Kind != 0)
        {
            Completed();
            return;
        }

        if (s >= 5)
            Idle(s == 6 ? "Stream ended" : "Stream unavailable", "Try reconnecting or select another item.");
    }

    static List<Channel> Import(string src, bool file, bool live, IProgress<string> progress, CancellationToken cancel)
    {
        if (file)
            using (var f = File.OpenRead(src))
                return Parse(f, src, live, progress, cancel);
        var uri = new Uri(src);
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        {
            timeout.CancelAfter(TimeSpan.FromMinutes(6));
            for (int redirect = 0; redirect <= 4; redirect++)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var req = ProviderRequest(uri.AbsoluteUri, 90000);
                using (timeout.Token.Register(req.Abort))
                using (var response = (HttpWebResponse)req.GetResponse())
                {
                    if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                    {
                        Uri next;
                        if (!Uri.TryCreate(uri, response.Headers[HttpResponseHeader.Location] ?? "", out next) ||
                            !Web(next.AbsoluteUri) || uri.Scheme == "https" && next.Scheme == "http" ||
                            (HasCredentials(uri) || HasCredentials(next)) &&
                            (!uri.Authority.Equals(next.Authority, StringComparison.OrdinalIgnoreCase) || next.Scheme != "https"))
                            throw new InvalidDataException("Unsafe playlist redirect. Enter the final provider URL.");
                        uri = next;
                        continue;
                    }
                    CheckProviderResponse(response);
                    using (var stream = response.GetResponseStream())
                        return Parse(stream, uri.AbsoluteUri, live, progress, timeout.Token);
                }
            }
        }
        throw new InvalidDataException("Too many playlist redirects.");
    }

    static void Add()
    {
        var d = new Window
        {
            Title = "Add media",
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
            Content = "Live TV only",
            Foreground = w.Foreground,
            IsChecked = false,
            Margin = new Thickness(0, 6, 0, 4)
        };
        var stop = new CancellationTokenSource();
        d.Closed += delegate
        {
            stop.Cancel();
        };
        var go = new Button
        {
            Content = "Add media",
            IsDefault = true,
            Style = (Style)w.Resources["accent"]
        };
        box.Children.Add(new TextBlock { Text = "Add media", FontSize = 22, Margin = new Thickness(0, 0, 0, 15) });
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
                if (mode != 2 && !ConfirmCredentialTransport(d, new Uri(src)))
                    return;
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
                    throw new Exception("No supported items found. Check the playlist or use Single stream URL.");
                var urls = new HashSet<string>(all.Select(c => c.Url));
                var fresh = entries.Where(c => urls.Add(c.Url)).ToList();
                if (all.Count + fresh.Count > MaxPlaylistItems)
                    throw new InvalidDataException("The library can contain up to 800,000 items.");
                bool guideIdsChanged = UpdateGuideIds(entries);
                if (fresh.Count == 0 && live && !guideIdsChanged)
                    throw new Exception("These items are already in your library.");
                long importedAt = DateTime.UtcNow.Ticks;
                foreach (var item in fresh) item.ImportedAt = importedAt;
                all.AddRange(fresh);
                note.Text = "Saving library…";
                d.Closing += (o, e) =>
                {
                    if (!go.IsEnabled)
                        e.Cancel = true;
                };
                await EnsureInfo();
                if (!live && mode == 0)
                    await FetchProvider(src, note, stop.Token);
                bool hasProvider = Provider(src) != "";
                foreach (var entry in entries)
                {
                    if (entry.Art == null || entry.Art.Cover == "" && entry.Art.Plot == "")
                        continue;
                    if (entry.Url.IndexOf("/series/", StringComparison.OrdinalIgnoreCase) < 0 || !hasProvider)
                        metadata[entry.Url] = entry.Art;
                    entry.Art = null;
                }

                note.Text = "Saving library…";
                await Task.Run(() =>
                {
                    Save();
                    SaveInfo();
                });
                Reset();
                if (fresh.Count > 0)
                    Switch(fresh[0].Kind);
                go.IsEnabled = true;
                d.Close();
                if (fresh.Count == 0)
                    return;
                if (current == null && fresh[0].Kind != 0)
                {
                    Idle("Ready to watch", "Choose a title.");
                    Filter();
                }

                if ((current == null && fresh[0].Kind == 0) || mode == 1)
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
            LoadVlc();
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
            ServicePointManager.DefaultConnectionLimit = 10;
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)0; // SystemDefault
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
            InitAppearance();
            InitHome();
            InitGuide();
            InitTracks();
            InitLanguages();
            w.Closing += delegate
            {
                StopSearch();
            };
            InitGallery();
            InitProgress();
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
            w.Loaded += delegate
            {
                if (current == null)
                    OpenHome();
                w.Dispatcher.InvokeAsync(ShowFirstRunNotice, DispatcherPriority.ApplicationIdle);
            };
            if (all.Count > 0)
            {
                Idle("Ready to watch", "Choose a channel from your library.");
                if (shelves[0].Count == 0)
                    Switch(shelves[1].Count > 0 ? 1 : 2);
            }

            Get<ComboBox>("season").SelectionChanged += delegate
            {
                if (!filtering && folder != null)
                    Filter();
            };
            B("live").Click += delegate
            {
                Switch(0);
            };
            B("movies").Click += delegate
            {
                Switch(1);
            };
            B("series").Click += delegate
            {
                Switch(2);
            };
            B("back").Click += delegate
            {
                OpenFolder(null);
            };
            Get<Slider>("seek").ValueChanged += (o, e) =>
            {
                if (!syncing && current != null && current.Kind != 0)
                {
                    pendingSeek = 0;
                    libvlc_media_player_set_time(p, (long)e.NewValue);
                }
            };
            search.TextChanged += delegate
            {
                folder = null;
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
                if (queued != null)
                {
                    Play(queued);
                    return;
                }

                if (state == 6 && current != null && Following(current) != null)
                {
                    Play(Following(current));
                    return;
                }

                if (current != null)
                    Play(current);
                else if (shelves[section].Count == 0)
                    Add();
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
                var auto = new MenuItem
                {
                    Header = "Autoplay next episode",
                    IsCheckable = true,
                    IsChecked = autoplay
                };
                auto.Click += delegate
                {
                    autoplay = auto.IsChecked;
                    if (!autoplay && queued != null)
                        CancelCountdown();
                    dirty = true;
                    FlushProgress();
                };
                var preferences = new MenuItem
                {
                    Header = "Playback languages…"
                };
                preferences.Click += delegate
                {
                    LanguageSettings();
                };
                menu.Items.Add(preferences);
                menu.Items.Add(auto);
                var clear = new MenuItem
                {
                    Header = "Clear library…"
                };
                menu.Items.Add(clear);
                menu.Items.Add(new Separator());
                var about = new MenuItem { Header = "About OpenIPTV…" };
                about.Click += delegate { ShowResponsibleUse(false); };
                menu.Items.Add(about);
                menu.PlacementTarget = B("clear");
                B("clear").ContextMenu = menu;
                menu.IsOpen = true;
                clear.Click += delegate
                {
                    if (MessageBox.Show(w, "Remove all saved media, favorites and watch history?", "Clear library", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                    {
                        libvlc_media_player_stop(p);
                        current = null;
                        StopSearch();
                        all.Clear();
                        metadata.Clear();
                        pictures.Clear();
                        if (File.Exists(DetailsFile))
                            File.Delete(DetailsFile);
                        history.Clear();
                        StopCountdown();
                        marks.Clear();
                        dirty = true;
                        FlushProgress();
                        Save();
                        Reset();
                        Idle("Watch live TV", "Open an M3U playlist or enter a stream URL.");
                        T("title").Text = "Nothing playing";
                        T("status").Text = "";
                        OpenHome();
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
                if (VideoActive && Keyboard.Modifiers == ModifierKeys.None && (wide || !(Keyboard.FocusedElement is TextBox)) && (e.Key == Key.A || e.Key == Key.S))
                    OpenTracks(e.Key == Key.S);
                else if (e.Key == Key.Escape && queued != null)
                    CancelCountdown();
                else if (e.Key == Key.Escape && !wide && section != 0 && !browsing)
                    ReturnToGallery();
                else if (e.Key == Key.Escape && !wide && folder != null)
                    OpenFolder(null);
                else if (browsing && e.Key == Key.PageDown)
                    ChangePage(1);
                else if (browsing && e.Key == Key.PageUp)
                    ChangePage(-1);
                else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
                    { if (homeActive) Switch(0); FindChannel(); }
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
                Countdown();
                Tick();
                UpdateSeek();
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
