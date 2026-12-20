using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Linq;

partial class OpenIPTV
{
    internal class Info
    {
        public string Cover = "", Plot = "", Genre = "", Rating = "", Duration = "", Lookup = "";
        public bool Requested;
    }

    static readonly Dictionary<string, Info> metadata = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
    static string DetailsFile
    {
        get
        {
            return path + ".art";
        }
    }

    static void SaveInfo()
    {
        using (var buffer = new MemoryStream())
        {
            using (var zip = new GZipStream(buffer, CompressionLevel.Fastest, true))
            using (var writer = new BinaryWriter(zip))
            {
                writer.Write(metadata.Count);
                foreach (var pair in metadata)
                {
                    var data = pair.Value;
                    writer.Write(pair.Key);
                    writer.Write(data.Cover);
                    writer.Write(data.Plot);
                    writer.Write(data.Genre);
                    writer.Write(data.Rating);
                    writer.Write(data.Duration);
                    writer.Write(data.Lookup);
                }
            }

            File.WriteAllBytes(DetailsFile + ".tmp", ProtectedData.Protect(buffer.ToArray(), null, DataProtectionScope.CurrentUser));
            if (File.Exists(DetailsFile))
                File.Replace(DetailsFile + ".tmp", DetailsFile, null);
            else
                File.Move(DetailsFile + ".tmp", DetailsFile);
        }
    }

    static void LoadInfo()
    {
        if (!File.Exists(DetailsFile))
            return;
        try
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(DetailsFile), null, DataProtectionScope.CurrentUser);
            using (var zip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
            using (var reader = new BinaryReader(zip))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string key = reader.ReadString();
                    metadata[key] = new Info
                    {
                        Cover = reader.ReadString(),
                        Plot = reader.ReadString(),
                        Genre = reader.ReadString(),
                        Rating = reader.ReadString(),
                        Duration = reader.ReadString(),
                        Lookup = reader.ReadString()
                    };
                }
            }
        }
        catch (Exception)
        {
            metadata.Clear();
        }
    }

    static string Value(Dictionary<string, object> row, string key)
    {
        object value;
        return row != null && row.TryGetValue(key, out value) && value != null ? value.ToString().Trim() : "";
    }

    static string Clean(string text)
    {
        return WebUtility.HtmlDecode(Regex.Replace(text ?? "", "<[^>]+>", " ")).Trim();
    }

    static byte[] Download(string url, int limit, int timeout)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "OpenIPTV/1.2";
        req.Timeout = req.ReadWriteTimeout = timeout;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        using (var response = req.GetResponse())
        using (var input = response.GetResponseStream())
        using (var output = new MemoryStream())
        {
            byte[] chunk = new byte[32768];
            int n;
            while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (output.Length + n > limit)
                    throw new IOException();
                output.Write(chunk, 0, n);
            }

            return output.ToArray();
        }
    }

    static string Provider(string source)
    {
        if (!Web(source))
            return "";
        var uri = new Uri(source);
        if (!uri.AbsolutePath.EndsWith("/get.php", StringComparison.OrdinalIgnoreCase))
            return "";
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        if (string.IsNullOrEmpty(query["username"]) || string.IsNullOrEmpty(query["password"]))
            return "";
        return new Uri(uri, "player_api.php").AbsoluteUri + "?username=" + Uri.EscapeDataString(query["username"]) + "&password=" + Uri.EscapeDataString(query["password"]);
    }

    // Only the playlist's own API receives account parameters. Artwork requests are independent.
    static Dictionary<string, Info> ReadProvider(string api, string json, bool series)
    {
        var results = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        var decoder = new JavaScriptSerializer
        {
            MaxJsonLength = 120000000
        };
        var host = new Uri(api).Authority;
        foreach (var row in decoder.Deserialize<Dictionary<string, object>[]>(json))
        {
            var id = Value(row, series ? "name" : "stream_id");
            if (id.Length == 0)
                continue;
            string key = host + (series ? "/series/" : "/movie/") + id;
            results[key] = new Info
            {
                Cover = Value(row, series ? "cover" : "stream_icon"),
                Plot = Clean(Value(row, "plot")),
                Rating = Value(row, "rating"),
                Genre = Value(row, "genre"),
                Lookup = series ? "" : api + "&action=get_vod_info&vod_id=" + Uri.EscapeDataString(id)
            };
        }

        return results;
    }

    static async Task FetchProvider(string src, TextBlock note)
    {
        var api = Provider(src);
        if (api == "")
            return;
        foreach (bool series in new[]
        {
            true,
            false
        }

        )
        {
            note.Text = series ? "Loading series details…" : "Loading movie posters…";
            try
            {
                var entries = await Task.Run(() => ReadProvider(api, Encoding.UTF8.GetString(Download(api + "&action=" + (series ? "get_series" : "get_vod_streams"), 110000000, 60000)), series));
                foreach (var item in entries)
                    metadata[item.Key] = item.Value;
            }
            catch (Exception)
            { /* Keep M3U artwork when the optional catalog API is unavailable. */
            }
        }
    }

    static Info Details(Channel c)
    {
        if (c == null)
            return new Info();
        var item = c.Playable ? c : c.Children[0];
        var uri = new Uri(item.Url);
        string name = c.Title;
        if (c.Playable && c.Kind == 2)
        {
            var match = seasonPattern.Match(name);
            if (match.Success)
                name = name.Substring(0, match.Index).TrimEnd(' ', '-', '|', '.');
        }

        var key = uri.Authority + (c.Kind == 2 ? "/series/" + name : "/movie/" + Path.GetFileNameWithoutExtension(uri.AbsolutePath));
        Info result;
        if (metadata.TryGetValue(key, out result) || metadata.TryGetValue(item.Url, out result))
            return result;
        return new Info();
    }

    static void ReadPlot(Info info)
    {
        var decoder = new JavaScriptSerializer();
        var response = decoder.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(Download(info.Lookup, 2000000, 9000)));
        object raw;
        if (!response.TryGetValue("info", out raw))
            return;
        var row = raw as Dictionary<string, object>;
        info.Plot = Clean(Value(row, "plot"));
        if (info.Plot == "")
            info.Plot = Clean(Value(row, "description"));
        info.Genre = Value(row, "genre");
        info.Duration = Value(row, "duration");
        if (info.Cover == "")
            info.Cover = Value(row, "movie_image");
    }

    static SemaphoreSlim slots = new SemaphoreSlim(6);
    static Dictionary<string, BitmapImage> pictures = new Dictionary<string, BitmapImage>();
    static async void Poster(Image target, string url, CancellationToken cancel)
    {
        if (!Web(url))
            return;
        var uri = new Uri(url);
        if (uri.Host == "image.tmdb.org" || uri.Host == "www.themoviedb.org")
        {
            if (uri.AbsolutePath.StartsWith("/t/p/"))
                url = "https://image.tmdb.org/t/p/w342/" + uri.Segments.Last();
        }

        BitmapImage picture;
        if (pictures.TryGetValue(url, out picture))
        {
            target.Source = picture;
            return;
        }

        try
        {
            await slots.WaitAsync(cancel);
            try
            {
                cancel.ThrowIfCancellationRequested();
                picture = await Task.Run(() =>
                {
                    var bytes = Download(url, 8000000, 8500);
                    var img = new BitmapImage();
                    using (var stream = new MemoryStream(bytes))
                    {
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.DecodePixelWidth = 342;
                        img.StreamSource = stream;
                        img.EndInit();
                        img.Freeze();
                    }

                    return img;
                });
                if (pictures.Count >= 160)
                    pictures.Remove(pictures.Keys.First());
                pictures[url] = picture;
                if (!cancel.IsCancellationRequested)
                    target.Source = picture;
            }
            finally
            {
                slots.Release();
            }
        }
        catch (Exception)
        { /* The typographic cover stays visible if artwork cannot load. */
        }
    }
}
