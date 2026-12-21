using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.Serialization.Json;
using System.Xml;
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

    static HttpWebRequest ProviderRequest(string url, int timeout)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = "OpenIPTV/1.9";
        req.Timeout = req.ReadWriteTimeout = timeout;
        req.AllowAutoRedirect = false;
        req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        return req;
    }

    static void CheckProviderResponse(HttpWebResponse response)
    {
        if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300)
            throw new InvalidDataException("The provider redirected the request. Use the final provider URL.");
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
    static Dictionary<string, Info> ReadProvider(string api, Stream stream, bool series, CancellationToken cancel)
    {
        var result = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        var quotas = new XmlDictionaryReaderQuotas
        {
            MaxDepth = 24, MaxStringContentLength = 16384, MaxArrayLength = 16384,
            MaxBytesPerRead = 4096, MaxNameTableCharCount = 32768
        };
        var wanted = new HashSet<string> { series ? "name" : "stream_id", series ? "cover" : "stream_icon", "plot", "rating", "genre" };
        using (var json = JsonReaderWriterFactory.CreateJsonReader(new LimitedInput(stream, MaxCatalogBytes), quotas))
        {
            json.MoveToContent();
            if (json.GetAttribute("type") != "array") throw new InvalidDataException("Expected a provider catalog array.");
            json.ReadStartElement();
            int rows = 0;
            while (json.MoveToContent() == XmlNodeType.Element)
            {
                cancel.ThrowIfCancellationRequested();
                if (++rows > MaxCatalogItems) throw new InvalidDataException("Provider catalog exceeds the item limit.");
                if (json.GetAttribute("type") != "object")
                {
                    json.Skip();
                    continue;
                }
                var row = new Dictionary<string, object>();
                json.ReadStartElement();
                while (json.MoveToContent() == XmlNodeType.Element)
                {
                    string key = json.LocalName;
                    string kind = json.GetAttribute("type");
                    if (wanted.Contains(key) && (kind == "string" || kind == "number"))
                        row[key] = json.ReadElementContentAsString();
                    else
                        json.Skip();
                }
                json.ReadEndElement();
                string id = Value(row, series ? "name" : "stream_id");
                if (id.Length == 0 || id.Length > 512 || (!series && !Regex.IsMatch(id, @"^\d{1,20}$"))) continue;
                string prefix = new Uri(api).Authority + (series ? "/series/" : "/movie/");
                result[prefix + id] = new Info
                {
                    Cover = Value(row, series ? "cover" : "stream_icon"),
                    Plot = Clean(Value(row, "plot")),
                    Rating = Value(row, "rating"),
                    Genre = Value(row, "genre"),
                    Lookup = series ? "" : api + "&action=get_vod_info&vod_id=" + id
                };
            }
            json.ReadEndElement();
        }
        return result;
    }

    static async Task FetchProvider(string src, TextBlock note, CancellationToken cancel)
    {
        var api = Provider(src);
        if (api == "") return;
        foreach (bool series in new[] { true, false })
        {
            note.Text = series ? "Loading series details…" : "Loading movie posters…";
            try
            {
                var entries = await Task.Run(() =>
                {
                    using (var time = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                    {
                        time.CancelAfter(TimeSpan.FromSeconds(75));
                        var req = ProviderRequest(api + "&action=" + (series ? "get_series" : "get_vod_streams"), 60000);
                        using (time.Token.Register(req.Abort))
                        using (var response = (HttpWebResponse)req.GetResponse())
                        using (var input = response.GetResponseStream())
                        {
                            CheckProviderResponse(response);
                            return ReadProvider(api, input, series, time.Token);
                        }
                    }
                }, cancel);
                foreach (var item in entries) metadata[item.Key] = item.Value;
            }
            catch (IOException) { Trace.TraceWarning("Optional provider catalog could not be read."); }
            catch (InvalidDataException) { Trace.TraceWarning("Optional provider catalog exceeded its limits or redirected."); }
            catch (XmlException) { Trace.TraceWarning("Optional provider catalog exceeded parsing limits or was malformed."); }
            catch (WebException) { Trace.TraceWarning("Optional provider catalog download failed."); }
            catch (OperationCanceledException) { Trace.TraceInformation("Optional provider catalog download stopped."); }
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
        Dictionary<string, object> response;
        var req = ProviderRequest(info.Lookup, 9000);
        using (var timeout = new CancellationTokenSource(12000))
        using (timeout.Token.Register(req.Abort))
        using (var reply = (HttpWebResponse)req.GetResponse())
        using (var stream = reply.GetResponseStream())
        {
            CheckProviderResponse(reply);
            response = decoder.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(ReadBytes(stream, 2000000, timeout.Token)));
        }
        if (response == null) return;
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

    static readonly SemaphoreSlim slots = new SemaphoreSlim(4);
    static readonly Dictionary<string, BitmapImage> pictures = new Dictionary<string, BitmapImage>();

    static async Task Poster(Image target, string url, CancellationToken cancel)
    {
        var uri = ArtworkUri(url);
        if (uri == null) return;
        if ((uri.Host == "image.tmdb.org" || uri.Host == "www.themoviedb.org") && uri.AbsolutePath.StartsWith("/t/p/"))
            uri = new Uri("https://image.tmdb.org/t/p/w342/" + uri.Segments.Last());

        string key = uri.AbsoluteUri;
        BitmapImage picture;
        if (pictures.TryGetValue(key, out picture))
        {
            if (!cancel.IsCancellationRequested) target.Source = picture;
            return;
        }
        try
        {
            await slots.WaitAsync(cancel);
            try
            {
                if (!pictures.TryGetValue(key, out picture))
                {
                    picture = await Task.Run(() =>
                    {
                        var bytes = DownloadArtwork(uri, cancel);
                        int width = ArtworkDecodeWidth(bytes);
                        var image = new BitmapImage();
                        using (var stream = new MemoryStream(bytes))
                        {
                            image.BeginInit();
                            image.CacheOption = BitmapCacheOption.OnLoad;
                            image.DecodePixelWidth = width;
                            image.StreamSource = stream;
                            image.EndInit();
                            image.Freeze();
                        }
                        return image;
                    }, cancel);
                    if (pictures.Count >= 100) pictures.Remove(pictures.Keys.First());
                    pictures[key] = picture;
                }
                if (!cancel.IsCancellationRequested) target.Source = picture;
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Trace.TraceInformation("Artwork unavailable ({0}).", error.GetType().Name);
        }
    }

    // Artwork is optional. Poster handles expected failures and cancellation.
    static void QueuePoster(Image target, string url, CancellationToken cancel)
    {
        Poster(target, url, cancel).ConfigureAwait(false);
    }
}
