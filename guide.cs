using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;

partial class OpenIPTV
{
    const int MaxGuideBytes = 128 * 1024 * 1024;
    const int MaxGuideChannels = 50000;
    const int MaxGuideProgrammes = 750000;
    static readonly Regex guideWhitespace = new Regex(@"\s+", RegexOptions.Compiled);
    static readonly string[] guideDateFormats = { "yyyyMMddHHmmss", "yyyyMMddHHmm" };

    sealed class Programme
    {
        public DateTime Start, End;
        public string Title;
    }

    sealed class GuideChannel
    {
        public readonly List<string> Names = new List<string>();
        public readonly List<Programme> Schedule = new List<Programme>();
    }

    sealed class TvGuide
    {
        public readonly Dictionary<string, GuideChannel> Channels = new Dictionary<string, GuideChannel>(StringComparer.Ordinal);
    }

    static TvGuide guide;
    static readonly Dictionary<Channel, GuideChannel> guideMatches = new Dictionary<Channel, GuideChannel>();
    static string GuideCache { get { return Path.Combine(Path.GetDirectoryName(path), "guide.xml.gz"); } }
    static int guideRevision;

    static bool GuideTime(string input, out DateTime utc)
    {
        utc = default(DateTime);
        if (input == null || input.Length > 40) return false;
        var fields = guideWhitespace.Split(input.Trim());
        DateTime date;
        if (fields.Length > 2 || !DateTime.TryParseExact(fields[0], guideDateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out date)) return false;
        if (fields.Length == 1 || fields[1] == "UTC" || fields[1] == "GMT" || fields[1] == "Z")
        {
            utc = DateTime.SpecifyKind(date, DateTimeKind.Utc);
            return true;
        }
        string zone = fields[1].Replace(":", "");
        int hours, minutes;
        if (zone.Length != 5 || (zone[0] != '+' && zone[0] != '-') ||
            !int.TryParse(zone.Substring(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out hours) ||
            !int.TryParse(zone.Substring(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) ||
            minutes >= 60 || hours * 60 + minutes > 14 * 60) return false;
        try
        {
            var offset = TimeSpan.FromMinutes((hours * 60 + minutes) * (zone[0] == '-' ? -1 : 1));
            utc = new DateTimeOffset(date, offset).UtcDateTime;
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    static GuideChannel ReadGuideChannel(TvGuide guideData, string id)
    {
        GuideChannel channel;
        if (!guideData.Channels.TryGetValue(id, out channel))
        {
            if (guideData.Channels.Count >= MaxGuideChannels) throw new InvalidDataException("The XMLTV guide has too many channels.");
            channel = new GuideChannel();
            guideData.Channels.Add(id, channel);
        }
        return channel;
    }

    static List<string> GuideLabels(XmlReader element, string tag, int limit, CancellationToken cancel)
    {
        var labels = new List<string>();
        using (var children = element.ReadSubtree())
        {
            children.Read();
            while (children.Read())
            {
                cancel.ThrowIfCancellationRequested();
                if (children.Depth != 1 || children.NodeType != XmlNodeType.Element || children.LocalName != tag || labels.Count >= limit)
                    continue;
                if (children.IsEmptyElement || !children.Read() || !children.HasValue) continue;
                char[] buffer = new char[513];
                int count = children.ReadValueChunk(buffer, 0, buffer.Length);
                string text = guideWhitespace.Replace(new string(buffer, 0, Math.Min(count, 512)), " ").Trim();
                if (text.Length != 0) labels.Add(text);
            }
        }
        return labels;
    }

    static TvGuide ParseGuide(Stream stream, DateTime now, CancellationToken cancel)
    {
        var result = new TvGuide();
        int programmes = 0;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = MaxGuideBytes,
            IgnoreComments = true,
            IgnoreWhitespace = true
        };
        using (var xml = XmlReader.Create(new LimitedInput(stream, MaxGuideBytes), settings))
        {
            if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "tv")
                throw new InvalidDataException("Choose an XMLTV document with a <tv> root.");
            while (xml.Read())
            {
                cancel.ThrowIfCancellationRequested();
                if (xml.Depth != 1 || xml.NodeType != XmlNodeType.Element) continue;
                if (xml.LocalName == "channel")
                {
                    string id = xml.GetAttribute("id");
                    if (string.IsNullOrWhiteSpace(id) || id.Length > 512) continue;
                    var names = ReadGuideChannel(result, id).Names;
                    if (names.Count < 8) names.AddRange(GuideLabels(xml, "display-name", 8 - names.Count, cancel));
                }
                else if (xml.LocalName == "programme")
                {
                    if (++programmes > MaxGuideProgrammes) throw new InvalidDataException("The XMLTV guide exceeds 750,000 programme entries.");
                    string id = xml.GetAttribute("channel");
                    DateTime start, end;
                    if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || !GuideTime(xml.GetAttribute("start"), out start) ||
                        start < now.AddDays(-2) || start > now.AddDays(14)) continue;
                    if (!GuideTime(xml.GetAttribute("stop"), out end) || end <= start) end = DateTime.MinValue;
                    string title = GuideLabels(xml, "title", 1, cancel).FirstOrDefault();
                    if (title != null)
                        ReadGuideChannel(result, id).Schedule.Add(new Programme { Start = start, End = end, Title = title });
                }
            }
        }

        foreach (var channel in result.Channels.Values)
        {
            channel.Schedule.Sort((left, right) => left.Start.CompareTo(right.Start));
            int next = channel.Schedule.Count;
            for (int i = channel.Schedule.Count - 1; i >= 0; i--)
            {
                var programme = channel.Schedule[i];
                if (next > i + 1 && channel.Schedule[i + 1].Start > programme.Start) next = i + 1;
                if (programme.End == DateTime.MinValue && next < channel.Schedule.Count &&
                    channel.Schedule[next].Start - programme.Start <= TimeSpan.FromHours(12))
                    programme.End = channel.Schedule[next].Start;
            }
        }
        return result;
    }

    static TvGuide ReadGuideFile(Stream file, CancellationToken cancel)
    {
        file.Position = 0;
        bool gzip = file.ReadByte() == 0x1f && file.ReadByte() == 0x8b;
        file.Position = 0;
        if (gzip)
            using (var uncompressed = new GZipStream(new LimitedInput(file, MaxGuideBytes), CompressionMode.Decompress))
                return ParseGuide(uncompressed, DateTime.UtcNow, cancel);
        return ParseGuide(file, DateTime.UtcNow, cancel);
    }

    static TvGuide ImportGuide(string source, CancellationToken cancel)
    {
        if (!Web(source))
            using (var file = File.OpenRead(source))
                return ReadGuideFile(file, cancel);

        string temp = Path.Combine(Path.GetTempPath(), "OpenIPTV-guide-" + Guid.NewGuid().ToString("N"));
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose))
        {
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            var request = ProviderRequest(source, 30000);
            using (timeout.Token.Register(request.Abort))
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var body = response.GetResponseStream())
            {
                CheckProviderResponse(response);
                new LimitedInput(body, MaxGuideBytes).CopyTo(file);
            }
            file.Position = 0;
            return ReadGuideFile(file, timeout.Token);
        }
    }

    static void SaveGuide(TvGuide data, CancellationToken cancel)
    {
        string file = GuideCache;
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.OpenWrite(temp))
            using (var gzip = new GZipStream(stream, CompressionLevel.Fastest))
            using (var xml = XmlWriter.Create(gzip))
            {
                xml.WriteStartElement("tv");
                foreach (var pair in data.Channels)
                {
                    cancel.ThrowIfCancellationRequested();
                    xml.WriteStartElement("channel");
                    xml.WriteAttributeString("id", pair.Key);
                    foreach (var name in pair.Value.Names) xml.WriteElementString("display-name", name);
                    xml.WriteEndElement();
                }
                foreach (var pair in data.Channels)
                {
                    cancel.ThrowIfCancellationRequested();
                    foreach (var item in pair.Value.Schedule)
                    {
                        xml.WriteStartElement("programme");
                        xml.WriteAttributeString("channel", pair.Key);
                        xml.WriteAttributeString("start", item.Start.ToString(guideDateFormats[0], CultureInfo.InvariantCulture));
                        if (item.End != DateTime.MinValue)
                            xml.WriteAttributeString("stop", item.End.ToString(guideDateFormats[0], CultureInfo.InvariantCulture));
                        xml.WriteElementString("title", item.Title);
                        xml.WriteEndElement();
                    }
                }
                xml.WriteEndElement();
            }
            cancel.ThrowIfCancellationRequested();
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    static void FindProgrammes(List<Programme> schedule, DateTime now, out Programme current, out Programme next)
    {
        int first = 0, last = schedule.Count;
        while (first < last)
        {
            int middle = first + (last - first) / 2;
            if (schedule[middle].Start <= now) first = middle + 1;
            else last = middle;
        }
        next = first < schedule.Count ? schedule[first] : null;
        current = null;
        for (int i = first - 1; i >= 0; i--)
            if (schedule[i].End > now)
            {
                current = schedule[i];
                break;
            }
    }

    static string GuideNameKey(string name)
    {
        return guideWhitespace.Replace(ShortTitle(name ?? ""), " ").Trim();
    }

    static void MatchGuide()
    {
        foreach (var item in guideMatches.Keys) item.UpdateGuide(null, null);
        guideMatches.Clear();
        if (guide == null || shelves == null) return;
        var names = new Dictionary<string, GuideChannel>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in guide.Channels.Values)
            foreach (string alias in channel.Names)
            {
                string key = GuideNameKey(alias);
                if (key.Length == 0) continue;
                GuideChannel old;
                if (!names.TryGetValue(key, out old)) names.Add(key, channel);
                else if (old != channel) names[key] = null;
            }
        foreach (var station in shelves[0])
        {
            GuideChannel channel;
            if (!guide.Channels.TryGetValue(station.GuideId, out channel) &&
                !names.TryGetValue(GuideNameKey(station.GuideName), out channel))
                names.TryGetValue(GuideNameKey(station.Title), out channel);
            if (channel != null && channel.Schedule.Count > 0) guideMatches[station] = channel;
        }
        RefreshGuideRows();
    }

    static void RefreshGuideRows()
    {
        if (section != 0 || homeActive) return;
        DateTime now = DateTime.UtcNow;
        foreach (var pair in guideMatches)
        {
            Programme onNow, next;
            FindProgrammes(pair.Value.Schedule, now, out onNow, out next);
            pair.Key.UpdateGuide(onNow == null ? null : "Now  " + onNow.Title,
                next == null ? null : "Next  " + next.Start.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) + "  " + next.Title);
        }
    }

    static bool UpdateGuideIds(List<Channel> entries)
    {
        var hints = new Dictionary<string, Channel>(StringComparer.Ordinal);
        foreach (var item in entries)
            if (item.GuideId.Length > 0 || item.GuideName.Length > 0) hints[item.Url] = item;
        if (hints.Count == 0) return false;
        bool changed = false;
        foreach (var station in all)
        {
            Channel match;
            if (!hints.TryGetValue(station.Url, out match)) continue;
            if (match.GuideId != "" && match.GuideId != station.GuideId) { station.GuideId = match.GuideId; changed = true; }
            if (match.GuideName != "" && match.GuideName != station.GuideName) { station.GuideName = match.GuideName; changed = true; }
        }
        return changed;
    }

    static void InitGuide()
    {
        B("tvGuide").Click += delegate { ShowGuide(); };
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        clock.Tick += delegate { RefreshGuideRows(); };
        w.Closed += delegate { clock.Stop(); };
        w.Loaded += async delegate
        {
            clock.Start();
            if (!File.Exists(GuideCache)) return;
            int revision = guideRevision;
            try
            {
                var saved = await Task.Run(() =>
                {
                    using (var file = File.OpenRead(GuideCache)) return ReadGuideFile(file, CancellationToken.None);
                });
                if (revision == guideRevision) { guide = saved; MatchGuide(); }
            }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Guide cache unavailable ({0}).", error.GetType().Name); }
        };
    }

    static void ShowGuide()
    {
        var dialog = new Window
        {
            Owner = w, Title = "TV guide", Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = w.Background, Foreground = w.Foreground, FontSize = 14
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        dialog.Content = panel;
        panel.Children.Add(new TextBlock { Text = "TV guide", FontSize = 24, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock
        {
            Text = "Enter an XMLTV URL or choose a local .xml or .gz file. Loading a new guide replaces the current schedule.",
            Foreground = grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12)
        });
        var source = new TextBox { Padding = new Thickness(8), Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(source, "XMLTV URL or file");
        panel.Children.Add(source);
        var status = new TextBlock { Text = GuideStatus(), Foreground = grey, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 12) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var browse = HomeButton("Choose file", false, delegate
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Filter = "XMLTV guides|*.xml;*.xmltv;*.gz|All files|*.*" };
            if (picker.ShowDialog(dialog) == true) source.Text = picker.FileName;
        });
        var load = HomeButton("Load guide", true, delegate { });
        load.IsDefault = true;
        load.Margin = new Thickness(8, 0, 0, 0);
        var clear = HomeButton("Remove guide", false, delegate
        {
            try
            {
                File.Delete(GuideCache);
                guideRevision++;
                guide = null;
                MatchGuide();
                status.Text = GuideStatus();
            }
            catch (IOException) { status.Text = "The saved guide could not be removed."; }
            catch (UnauthorizedAccessException) { status.Text = "The saved guide could not be removed."; }
        });
        clear.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(browse);
        buttons.Children.Add(load);
        buttons.Children.Add(clear);
        panel.Children.Add(buttons);
        panel.Children.Add(status);

        using (var cancel = new CancellationTokenSource())
        {
            dialog.Closed += delegate { cancel.Cancel(); };
            var token = cancel.Token;
            load.Click += async delegate
            {
                string input = source.Text.Trim();
                if (input.Length == 0) { status.Text = "Enter a guide URL or choose a file."; return; }
                if (Web(input) && !ConfirmCredentialTransport(dialog, new Uri(input))) return;
                source.IsEnabled = browse.IsEnabled = load.IsEnabled = clear.IsEnabled = false;
                status.Text = "Loading XMLTV guide…";
                try
                {
                    var result = await Task.Run(() =>
                    {
                        var data = ImportGuide(input, token);
                        if (!data.Channels.Values.Any(channel => channel.Schedule.Count != 0))
                            throw new InvalidDataException("No programme listings were found in this guide.");
                        SaveGuide(data, token);
                        return data;
                    }, token);
                    if (token.IsCancellationRequested) return;
                    guideRevision++;
                    guide = result;
                    MatchGuide();
                    status.Text = GuideStatus();
                }
                catch (InvalidDataException error) { status.Text = error.Message; }
                catch (Exception error)
                {
                    if (!token.IsCancellationRequested) status.Text = "Could not load the guide. Check the URL or choose a valid XMLTV file.";
                    System.Diagnostics.Trace.TraceInformation("Guide import failed ({0}).", error.GetType().Name);
                }
                finally { source.IsEnabled = browse.IsEnabled = load.IsEnabled = clear.IsEnabled = true; }
            };
            dialog.ShowDialog();
        }
    }

    static string GuideStatus()
    {
        if (guide == null) return "No guide loaded.";
        return guideMatches.Count == 0 ? "Guide loaded. No Live TV channels matched. Check the guide source or re-import the playlist for its channel IDs."
            : string.Format("Guide loaded for {0:N0} Live TV {1}.", guideMatches.Count, guideMatches.Count == 1 ? "channel" : "channels");
    }
}
