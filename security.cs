using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32 | DllImportSearchPath.UserDirectories)]

partial class OpenIPTV
{
    const int MaxPlaylistBytes = 300 * 1024 * 1024;
    const int MaxPlaylistItems = 800000;
    const int MaxCatalogBytes = 64 * 1024 * 1024;
    const int MaxCatalogItems = 160000;
    const int MaxArtworkBytes = 4 * 1024 * 1024;

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr AddDllDirectory(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    static void LoadVlc()
    {
        const uint system32 = 0x800;
        const uint userDirectories = 0x400;
        const uint dllLoadDirectory = 0x100;
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC");
        if (!SetDefaultDllDirectories(system32 | userDirectories))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not restrict the DLL search path.");
        if (AddDllDirectory(directory) == IntPtr.Zero ||
            LoadLibraryEx(Path.Combine(directory, "libvlc.dll"), IntPtr.Zero, system32 | dllLoadDirectory) == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Install 64-bit VLC 3 in the default Program Files folder.");
    }

    static readonly HashSet<string> confirmedHttpProviders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    static bool HasCredentials(Uri uri)
    {
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        return uri.UserInfo.Length != 0 ||
            query.AllKeys.Any(key => key != null && Regex.IsMatch(key, @"^(username|user|password|pass|token|key|api[_-]?key|auth|access_token)$", RegexOptions.IgnoreCase)) ||
            Regex.IsMatch(uri.AbsolutePath, @"(?:^|/)(?:live|movie|series)/[^/]+/[^/]+/[^/]+$|^/[^/]+/[^/]+/\d+(?:\.[a-z0-9]+)?$", RegexOptions.IgnoreCase);
    }

    static bool ConfirmCredentialTransport(System.Windows.Window owner, Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttp || !HasCredentials(uri) || confirmedHttpProviders.Contains(uri.Authority))
            return true;
        if (System.Windows.MessageBox.Show(owner,
            "This HTTP link can send account credentials in cleartext. Use an HTTPS link if your provider offers one. Continue with HTTP?",
            "Unencrypted connection", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            return false;
        confirmedHttpProviders.Add(uri.Authority);
        return true;
    }

    // Restrict artwork to public unicast. Check mapped IPv4 addresses using the IPv4 rules.
    static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            int a = bytes[0], b = bytes[1], c = bytes[2];
            return !(a == 0 || a == 10 || a == 127 || a >= 224 ||
                a == 100 && b >= 64 && b < 128 || a == 169 && b == 254 ||
                a == 172 && b >= 16 && b < 32 || a == 192 && b == 168 ||
                a == 192 && b == 0 && (c == 0 || c == 2) ||
                a == 192 && b == 88 && c == 99 ||
                a == 198 && (b == 18 || b == 19 || b == 51 && c == 100) ||
                a == 203 && b == 0 && c == 113);
        }
        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId == 0 &&
            (bytes[0] & 0xe0) == 0x20 &&
            !(bytes[0] == 0x20 && bytes[1] == 0x01 && (bytes[2] < 2 || bytes[2] == 0x0d && bytes[3] == 0xb8)) &&
            !(bytes[0] == 0x20 && bytes[1] == 0x02) &&
            !(bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0);
    }

    static Uri ArtworkUri(string value)
    {
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            uri.UserInfo != "" || !uri.IsDefaultPort || uri.AbsoluteUri.Length > 2048 ||
            uri.AbsoluteUri.Any(c => c == '"' || c == '\\' || char.IsControl(c)))
            return null;
        // Upgrade typical HTTP artwork links without sending a cleartext request.
        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1, Fragment = "" }.Uri;
    }

    static byte[] DownloadArtwork(Uri uri, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        string host = uri.IdnHost.Trim('[', ']');
        IPAddress literal;
        string resolve = "";
        if (IPAddress.TryParse(host, out literal))
        {
            if (!PublicAddress(literal)) throw new InvalidDataException("Artwork host is blocked.");
        }
        else
        {
            if (!Regex.IsMatch(host, @"^[a-zA-Z0-9.-]+$") || host.IndexOf('.') < 0 ||
                host.TrimEnd('.').EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
                host.TrimEnd('.').EndsWith(".local", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Artwork host is blocked.");
            var addresses = Dns.GetHostAddresses(host);
            if (addresses.Length == 0 || addresses.Any(ip => !PublicAddress(ip)))
                throw new InvalidDataException("Artwork host is blocked.");
            var address = addresses.FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
            string destination = address.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + address + "]" : address.ToString();
            resolve = " --resolve " + host + ":443:" + destination;
        }
        cancel.ThrowIfCancellationRequested();
        // Pin the vetted address while keeping the original HTTPS name for certificate validation.
        // Ignore .curlrc and proxies. Redirects are intentionally disabled.
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "curl.exe"),
            Arguments = "--disable --silent --fail --globoff --noproxy \"*\" --proto =https --connect-timeout 4 --max-time 9 --max-filesize " +
                MaxArtworkBytes + resolve + " --url \"" + uri.AbsoluteUri + "\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory
        };
        using (var process = Process.Start(start))
        using (cancel.Register(() => StopDownload(process)))
        {
            try
            {
                var bytes = ReadBytes(process.StandardOutput.BaseStream, MaxArtworkBytes, cancel);
                process.WaitForExit();
                if (process.ExitCode != 0) throw new IOException("Artwork download failed.");
                return bytes;
            }
            finally { StopDownload(process); }
        }
    }

    static void StopDownload(Process process)
    {
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        catch (Win32Exception error) { Trace.TraceWarning("Artwork process could not be stopped ({0}).", error.NativeErrorCode); }
    }

    static byte[] ReadBytes(Stream source, int limit, CancellationToken cancel)
    {
        using (var buffer = new MemoryStream())
        {
            byte[] chunk = new byte[16384];
            int count;
            while ((count = source.Read(chunk, 0, chunk.Length)) > 0)
            {
                cancel.ThrowIfCancellationRequested();
                if (buffer.Length + count > limit) throw new InvalidDataException("Download exceeds the size limit.");
                buffer.Write(chunk, 0, count);
            }
            return buffer.ToArray();
        }
    }

    static long BigEndian(byte[] data, int index, int count)
    {
        long value = 0;
        while (count-- > 0) value = (value << 8) | data[index++];
        return value;
    }

    static int ArtworkDecodeWidth(byte[] data)
    {
        long width = 0, height = 0;
        if (data.Length >= 33 && BigEndian(data, 0, 4) == 0x89504e47 && BigEndian(data, 4, 4) == 0x0d0a1a0a &&
            BigEndian(data, 8, 4) == 13 && BigEndian(data, 12, 4) == 0x49484452)
        {
            width = BigEndian(data, 16, 4);
            height = BigEndian(data, 20, 4);
        }
        else if (data.Length >= 4 && data[0] == 255 && data[1] == 216)
        {
            for (int i = 2; i < data.Length && data[i++] == 255;)
            {
                while (i < data.Length && data[i] == 255) i++;
                if (i + 2 >= data.Length) break;
                int marker = data[i++];
                int length = (int)BigEndian(data, i, 2);
                if (length < 2 || i + length > data.Length || marker == 0xda) break;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc && length >= 8)
                {
                    height = BigEndian(data, i + 3, 2);
                    width = BigEndian(data, i + 5, 2);
                    break;
                }
                i += length;
            }
        }
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || width * height > 12000000)
            throw new InvalidDataException("Unsupported artwork or image dimensions.");
        return (int)Math.Max(1, Math.Min(Math.Min(width, 420), width * 640 / height));
    }

    static string ReadPlaylistLine(StreamReader reader, StringBuilder line)
    {
        line.Clear();
        int c;
        while ((c = reader.Read()) != -1)
        {
            if (c == '\n') break;
            if (c == '\r')
            {
                if (reader.Peek() == '\n') reader.Read();
                break;
            }
            if (line.Length >= 16384) throw new InvalidDataException("Playlist line exceeds 16,384 characters.");
            line.Append((char)c);
        }
        return c == -1 && line.Length == 0 ? null : line.ToString();
    }

    sealed class LimitedInput : Stream
    {
        readonly Stream input;
        long remaining;
        public LimitedInput(Stream input, long limit)
        {
            this.input = input;
            remaining = limit;
        }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = input.Read(buffer, offset, (int)Math.Min(count, remaining + 1));
            remaining -= read;
            if (remaining < 0) throw new InvalidDataException("Input exceeds the size limit.");
            return read;
        }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { throw new NotSupportedException(); }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
