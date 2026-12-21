using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

partial class OpenIPTV
{
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_media_player_add_slave(IntPtr player, int type, byte[] uri, [MarshalAs(UnmanagedType.I1)] bool select);
    static bool onlineSubtitles = true, attempted, attaching;
    static string subtitleNotice = "";
    static CancellationTokenSource lookup;
    static readonly Dictionary<int, string> externalTracks = new Dictionary<int, string>();
    class SubtitleQuery
    {
        public string Title, Year, Language, Type, Episode;
    }

    static SubtitleQuery QueryFor(Channel item, string language)
    {
        if (item == null || item.Kind == 0 || language == "" || language == "off")
            return null;
        bool series = item.Kind == 2;
        if (series && (item.Show == null || item.Number <= 0))
            return null;
        string title = ShortTitle(series ? item.Show.Title : item.Title).Trim();
        if (title.Length > 220 || Regex.IsMatch(title, @"(?i)://|[/\\]|[?&=]|\b(password|username|token)\b|[\r\n]|^\S+\.\w{2,8}$"))
            return null;
        var year = Regex.Match(title, @"(?<!\d)[(\[]((?:19|20)\d\d)[)\]]");
        if (year.Success)
            title = title.Substring(0, year.Index);
        title = Regex.Replace(title, @"(?i)\s+(?:\[\+\]|\[?(?:FHD|HD|UHD|4K|1080p|2160p)\]?)\s*$", "").Trim();
        if (title.Length == 0 || title.Length > 150)
            return null;
        return new SubtitleQuery
        {
            Title = title,
            Year = year.Groups[1].Value,
            Language = language,
            Type = series ? "series" : "movie",
            Episode = series ? ":" + item.Season + ":" + item.Number : ""
        };
    }

    static string NormalTitle(string title)
    {
        return Regex.Replace(title.Normalize(NormalizationForm.FormD).ToLowerInvariant(), @"[^\p{L}\p{Nd}]", "");
    }

    static byte[] SubtitleGet(string url, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var uri = new Uri(url);
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo != "" || !Regex.IsMatch(uri.Host, @"^(v3-cinemeta|opensubtitles-v3|subs\d*)\.strem\.io$"))
            throw new InvalidDataException();
        var req = (HttpWebRequest)WebRequest.Create(uri);
        req.AllowAutoRedirect = false;
        req.UserAgent = "OpenIPTV/1.6";
        req.Timeout = req.ReadWriteTimeout = 15000;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (cancel.Register(req.Abort))
        using (var response = (HttpWebResponse)req.GetResponse())
        using (var stream = response.GetResponseStream())
        using (var data = new MemoryStream())
        {
            if (response.StatusCode != HttpStatusCode.OK)
                throw new InvalidDataException();
            byte[] buf = new byte[16384];
            int n;
            while ((n = stream.Read(buf, 0, buf.Length)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                if (data.Length + n > 3000000)
                    throw new InvalidDataException();
                data.Write(buf, 0, n);
            }

            return data.ToArray();
        }
    }

    static IEnumerable<Dictionary<string, object>> Rows(string url, string key, CancellationToken cancel)
    {
        var json = Encoding.UTF8.GetString(SubtitleGet(url, cancel));
        var decoder = new JavaScriptSerializer
        {
            MaxJsonLength = 3200000
        };
        var obj = decoder.Deserialize<Dictionary<string, object>>(json);
        object rows;
        if (obj == null || !obj.TryGetValue(key, out rows) || !(rows is System.Collections.IEnumerable))
            return new Dictionary<string, object>[0];
        return ((System.Collections.IEnumerable)rows).OfType<Dictionary<string, object>>();
    }

    static string MatchTitle(SubtitleQuery query, CancellationToken cancel)
    {
        string name = NormalTitle(query.Title);
        if (name.Length == 0)
            return null;
        string url = "https://v3-cinemeta.strem.io/catalog/" + query.Type + "/top/search=" + Uri.EscapeDataString(query.Title) + ".json";
        var matches = Rows(url, "metas", cancel).Where(row => NormalTitle(Value(row, "name")) == name && (query.Year == "" || Value(row, "releaseInfo").StartsWith(query.Year, StringComparison.Ordinal))).Select(row => Value(row, "id")).Where(id => Regex.IsMatch(id, @"^tt\d{5,12}$")).Distinct().ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    static string CleanSrt(byte[] data)
    {
        string text = new UTF8Encoding(false, true).GetString(data).TrimStart('\ufeff').Replace("\r", "").Trim();
        if (text.IndexOf('\0') >= 0 || !Regex.IsMatch(text, @"^\d+\s+\d{1,2}:\d\d:\d\d[,.]\d{3}\s*-->"))
            return null;
        var output = new StringBuilder();
        int cues = 0;
        foreach (var block in Regex.Split(text, @"\n[ \t]*\n+"))
        {
            var lines = block.Trim().Split('\n');
            if (lines.Length < 3 || !Regex.IsMatch(lines[1], @"^\s*\d{1,2}:\d\d:\d\d[,.]\d{3}\s*-->\s*\d{1,2}:\d\d:\d\d[,.]\d{3}\s*$"))
                continue;
            output.AppendLine((++cues).ToString()).AppendLine(lines[1].Trim().Replace('.', ','));
            foreach (var line in lines.Skip(2).Take(12))
            {
                if (line.Length > 2000)
                    continue;
                output.AppendLine(Regex.Replace(line, @"<[^>]{0,200}>|\{[^}]{0,200}\}", ""));
            }

            output.AppendLine();
        }

        return cues > 0 ? output.ToString() : null;
    }

    static string FindSubtitle(SubtitleQuery q, CancellationToken cancel)
    {
        string id = MatchTitle(q, cancel);
        if (id == null)
            return null;
        string key = id + q.Episode.Replace(':', '-') + "." + q.Language + ".srt";
        string folderPath = Path.Combine(Path.GetDirectoryName(path), "Subtitles");
        string file = Path.Combine(folderPath, key);
        if (File.Exists(file) && new FileInfo(file).Length > 0)
            return file;
        string url = "https://opensubtitles-v3.strem.io/subtitles/" + q.Type + "/" + id + q.Episode + ".json";
        var choices = Rows(url, "subtitles", cancel).Where(r => Code(Value(r, "lang")) == q.Language).Select(r => Value(r, "url")).Where(link => link.StartsWith("https://", StringComparison.Ordinal)).Distinct().Take(3);
        foreach (var link in choices)
        {
            cancel.ThrowIfCancellationRequested();
            string srt;
            try
            {
                srt = CleanSrt(SubtitleGet(link, cancel));
            }
            catch (WebException)
            {
                continue;
            }
            catch (InvalidDataException)
            {
                continue;
            }
            catch (DecoderFallbackException)
            {
                continue;
            }

            if (srt == null)
                continue;
            cancel.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folderPath);
            File.WriteAllText(file, srt, new UTF8Encoding(true));
            return file;
        }

        return null;
    }

    static void StopSearch()
    {
        if (lookup != null)
        {
            lookup.Cancel();
            lookup.Dispose();
            lookup = null;
        }

        attaching = false;
        subtitleNotice = "";
    }

    static void SubtitleStatus(string text)
    {
        subtitleNotice = text;
        T("status").Text = text;
        T("wideStatus").Text = text;
    }

    static bool Embedded(string desired)
    {
        var map = Languages(true);
        return Options(true).Any(t => t.Key >= 0 && !externalTracks.ContainsKey(t.Key) && ResolveLanguage(map, t.Key, t.Value) == desired);
    }

    static async void SearchSubtitles()
    {
        if (attempted || !onlineSubtitles || manualSubs || current == null || current.Kind == 0 || subtitleLanguage == "" || subtitleLanguage == "off")
            return;
        if (Embedded(subtitleLanguage) || externalTracks.ContainsValue(subtitleLanguage))
            return;
        attempted = true;
        var q = QueryFor(current, subtitleLanguage);
        if (q == null)
        {
            subtitleNotice = "No reliable title or episode number";
            return;
        }

        StopSearch();
        lookup = new CancellationTokenSource();
        var cancel = lookup.Token;
        string language = LanguageName(q.Language);
        SubtitleStatus("Searching for " + language + " subtitles…");
        try
        {
            string file = await Task.Run(() => FindSubtitle(q, cancel), cancel);
            if (cancel.IsCancellationRequested || manualSubs || screen.Visibility != Visibility.Visible)
                return;
            if (Embedded(q.Language))
            {
                SubtitleStatus("Using embedded " + language + " subtitles");
                return;
            }

            if (file == null)
            {
                SubtitleStatus("No matching " + language + " subtitles");
                return;
            }

            var before = new HashSet<int>(Options(true).Select(t => t.Key));
            attaching = true;
            if (libvlc_media_player_add_slave(p, 0, Encoding.UTF8.GetBytes(new Uri(file).AbsoluteUri + "\0"), true) != 0)
                throw new IOException();
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(150, cancel);
                if (cancel.IsCancellationRequested || manualSubs || screen.Visibility != Visibility.Visible)
                    return;
                var ids = Options(true).Where(t => t.Key >= 0 && !before.Contains(t.Key)).Select(t => t.Key).ToList();
                if (ids.Count == 0)
                    continue;
                int active = libvlc_video_get_spu(p);
                int id = ids.Contains(active) ? active : ids[0];
                externalTracks[id] = q.Language;
                if (active != id && libvlc_video_set_spu(p, id) != 0)
                    throw new IOException();
                SubtitleStatus(language + " subtitles · OpenSubtitles");
                return;
            }

            SubtitleStatus("Subtitle track unavailable");
        }
        catch (Exception)
        {
            if (!cancel.IsCancellationRequested)
                SubtitleStatus("Online subtitles unavailable");
        }
        finally
        {
            if (!cancel.IsCancellationRequested)
                attaching = false;
        }
    }
}
