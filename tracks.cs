using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

partial class OpenIPTV
{
    // libVLC 3 uses stream IDs, which need not match the order of the menu items.
    [StructLayout(LayoutKind.Sequential)]
    struct NativeTrack
    {
        public int Id;
        public IntPtr Name;
        public IntPtr Next;
    }

    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_audio_get_track_description(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_video_get_spu_description(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_track_description_list_release(IntPtr first);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_audio_get_track(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_video_get_spu(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_audio_set_track(IntPtr player, int id);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern int libvlc_video_set_spu(IntPtr player, int id);
    static Popup transport;
    static ContextMenu trackMenu;
    static DateTime hideAfter;
    static System.Drawing.Point cursor;
    static bool VideoActive
    {
        get
        {
            return current != null && screen.Visibility == Visibility.Visible && !browsing;
        }
    }

    static string TrackName(IntPtr address)
    {
        if (address == IntPtr.Zero)
            return "";
        int n = 0;
        while (n < 4096 && Marshal.ReadByte(address, n) != 0)
            n++;
        var bytes = new byte[n];
        Marshal.Copy(address, bytes, 0, n);
        return Encoding.UTF8.GetString(bytes).Trim();
    }

    static List<KeyValuePair<int, string>> Options(bool subs)
    {
        var result = new List<KeyValuePair<int, string>>();
        var first = subs ? libvlc_video_get_spu_description(p) : libvlc_audio_get_track_description(p);
        try
        {
            for (var node = first; node != IntPtr.Zero;)
            {
                var item = (NativeTrack)Marshal.PtrToStructure(node, typeof(NativeTrack));
                node = item.Next;
                if (item.Id < 0)
                    continue;
                string label = subs && externalTracks.ContainsKey(item.Id) ? LanguageName(externalTracks[item.Id]) + " · OpenSubtitles" : TrackName(item.Name);
                if (label.Length == 0)
                    label = (subs ? "Subtitle" : "Audio") + " track " + (result.Count + 1);
                result.Add(new KeyValuePair<int, string>(item.Id, label));
            }
        }
        finally
        {
            if (first != IntPtr.Zero)
                libvlc_track_description_list_release(first);
        }

        if (subs && result.Count != 0)
            result.Insert(0, new KeyValuePair<int, string>(-1, "Off"));
        return result;
    }

    static void CloseTracks()
    {
        if (trackMenu != null)
            trackMenu.IsOpen = false;
        if (transport != null)
            transport.IsOpen = false;
    }

    static void OpenTracks(bool subs)
    {
        if (!VideoActive || wide && !w.IsActive)
            return;
        if (trackMenu != null)
            trackMenu.IsOpen = false;
        if (wide)
            RevealTransport();
        Button anchor = B((wide ? "wide" : "normal") + (subs ? "Subs" : "Audio"));
        var menu = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Top,
            MinWidth = 215,
            MaxHeight = Math.Min(420, w.ActualHeight * .65),
            VerticalOffset = -6,
            FontSize = 14
        };
        trackMenu = menu;
        var source = current;
        int selected = subs ? libvlc_video_get_spu(p) : libvlc_audio_get_track(p);
        var options = Options(subs);
        menu.Items.Add(new MenuItem { Header = subs ? "Subtitles" : "Audio tracks", IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());
        if (options.Count == 0)
        {
            string unavailable = subs ? "No subtitles in this stream" : "No audio tracks available";
            menu.Items.Add(new MenuItem { IsEnabled = false, Header = state < 3 ? "Loading tracks… Try again shortly." : unavailable });
        }

        foreach (var option in options)
        {
            int id = option.Key;
            string label = option.Value;
            var entry = new MenuItem
            {
                Header = new TextBlock
                {
                    Text = label,
                    MaxWidth = 340,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                IsChecked = id == selected,
                IsCheckable = true,
                Tag = id,
                ToolTip = label,
                Padding = new Thickness(10, 6, 12, 6)
            };
            entry.Click += delegate
            {
                if (current != source || !VideoActive)
                    return;
                int error = subs ? libvlc_video_set_spu(p, id) : libvlc_audio_set_track(p, id);
                string message = error == 0 ? (subs ? "Subtitles · " : "Audio · ") + label : "Could not switch tracks";
                if (error == 0)
                    message += RememberLanguage(subs, id, label);
                T("status").Text = message;
                T("wideStatus").Text = message;
                if (wide)
                    RevealTransport();
            };
            menu.Items.Add(entry);
        }

        if (source.Kind != 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { IsEnabled = false, Header = "Preferred · " + LanguageName(subs ? subtitleLanguage : audioLanguage) });
        }

        if (subs && source.Kind != 0 && onlineSubtitles && subtitleLanguage != "" && subtitleLanguage != "off")
        {
            if (subtitleNotice != "")
                menu.Items.Add(new MenuItem { Header = subtitleNotice, IsEnabled = false });
            if (!attaching && !Embedded(subtitleLanguage) && !externalTracks.ContainsValue(subtitleLanguage))
            {
                var retry = new MenuItem
                {
                    Header = "Search online for " + LanguageName(subtitleLanguage)
                };
                retry.Click += delegate
                {
                    if (current != source)
                        return;
                    StopSearch();
                    attempted = false;
                    manualSubs = false;
                    SearchSubtitles();
                };
                menu.Items.Add(retry);
            }
        }

        menu.Closed += delegate
        {
            if (trackMenu == menu)
                trackMenu = null;
            hideAfter = DateTime.UtcNow.AddSeconds(3);
        };
        menu.IsOpen = true;
    }

    // The video lives in a native child window. A separate popup stays above it
    // without shrinking the picture or moving the subtitles when controls appear.
    static void RevealTransport()
    {
        if (!wide || !VideoActive || !w.IsActive)
            return;
        hideAfter = DateTime.UtcNow.AddSeconds(3);
        transport.VerticalOffset = Math.Max(0, w.ActualHeight / 2 - 70);
        transport.IsOpen = true;
    }

    static void RefreshTransport()
    {
        var visibility = VideoActive ? Visibility.Visible : Visibility.Collapsed;
        B("normalAudio").Visibility = B("normalSubs").Visibility = visibility;
        if (!wide || !VideoActive || !w.IsActive)
        {
            if (transport.IsOpen)
                CloseTracks();
            return;
        }

        B("widePlay").Content = B("play").Content;
        B("wideMute").Content = B("mute").Content;
        var pos = System.Windows.Forms.Cursor.Position;
        if (pos != cursor)
        {
            cursor = pos;
            var local = w.PointFromScreen(new Point(pos.X, pos.Y));
            if (local.X >= 0 && local.X < w.ActualWidth && local.Y >= 0 && local.Y < w.ActualHeight)
                RevealTransport();
        }

        if (transport.IsOpen && trackMenu == null && !transport.Child.IsMouseOver && DateTime.UtcNow >= hideAfter)
            transport.IsOpen = false;
    }

    static void InitTracks()
    {
        transport = Get<Popup>("transport");
        foreach (var prefix in new[]
        {
            "normal",
            "wide"
        }

        )
        {
            B(prefix + "Audio").Click += delegate
            {
                OpenTracks(false);
            };
            B(prefix + "Subs").Click += delegate
            {
                OpenTracks(true);
            };
        }

        B("widePlay").Click += delegate
        {
            Toggle();
        };
        B("wideMute").Click += delegate
        {
            libvlc_audio_toggle_mute(p);
        };
        B("wideExit").Click += delegate
        {
            Full();
        };
        w.Deactivated += delegate
        {
            CloseTracks();
        };
        w.Closing += delegate
        {
            CloseTracks();
        };
        w.SizeChanged += delegate
        {
            if (wide && transport.IsOpen)
                RevealTransport();
        };
        var poll = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(140)
        };
        poll.Tick += delegate
        {
            RefreshTransport();
        };
        w.Loaded += delegate
        {
            poll.Start();
        };
        w.Closed += delegate
        {
            poll.Stop();
        };
    }
}
