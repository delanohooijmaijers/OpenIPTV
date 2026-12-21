using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

partial class OpenIPTV
{
    // libVLC 3 media tracks expose ISO 639 codes separately from translated menu labels.
    [StructLayout(LayoutKind.Sequential)]
    struct MediaTrack
    {
        public uint Codec, OriginalCodec;
        public int Id, Type, Profile, Level;
        public IntPtr Format;
        public uint Bitrate;
        public IntPtr Language, Description;
    }

    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern IntPtr libvlc_media_player_get_media(IntPtr player);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern uint libvlc_media_tracks_get(IntPtr media, out IntPtr tracks);
    [DllImport("libvlc", CallingConvention = CallingConvention.Cdecl)]
    static extern void libvlc_media_tracks_release(IntPtr tracks, uint count);
    static readonly Dictionary<string, string> codes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static string LanguageFile
    {
        get
        {
            return Path.Combine(Path.GetDirectoryName(path), "languages.txt");
        }
    }

    static string audioLanguage = "", subtitleLanguage = "";
    static bool manualAudio, manualSubs;
    static int checks;
    static DateTime checkAt;
    static void InitLanguages()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures).OrderBy(x => x.Name.Length))
        {
            string code = culture.TwoLetterISOLanguageName;
            if (code == "iv" || code == "")
                continue;
            if (!names.ContainsKey(code))
                names[code] = culture.EnglishName;
            foreach (string alias in new[]
            {
                code,
                culture.ThreeLetterISOLanguageName,
                culture.EnglishName,
                culture.NativeName,
                culture.DisplayName,
                culture.Name
            }

            )
                if (alias.Length > 0)
                    codes[alias] = code;
        }

        foreach (string pair in "alb:sq arm:hy baq:eu bur:my chi:zh cze:cs dut:nl fre:fr geo:ka ger:de gre:el ice:is mac:mk mao:mi may:ms per:fa rum:ro slo:sk tib:bo wel:cy".Split(' '))
        {
            var parts = pair.Split(':');
            codes[parts[0]] = parts[1];
        }

        try
        {
            if (!File.Exists(LanguageFile))
                return;
            var saved = File.ReadAllLines(LanguageFile);
            if (saved.Length >= 2)
            {
                onlineSubtitles = saved.Length < 3 || saved[2] != "disabled";
                audioLanguage = Code(saved[0]);
                subtitleLanguage = saved[1] == "off" ? "off" : Code(saved[1]);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    static string Code(string value)
    {
        string code;
        value = value.Trim();
        if (codes.TryGetValue(value, out code))
            return code;
        var prefix = Regex.Match(value, @"^([a-zA-Z]{2,3})[-_]");
        return prefix.Success && codes.TryGetValue(prefix.Groups[1].Value, out code) ? code : "";
    }

    static string LanguageName(string code)
    {
        return code == "" ? "Stream default" : code == "off" ? "Off" : names.ContainsKey(code) ? names[code] : code;
    }

    static bool SaveLanguages()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LanguageFile));
            File.WriteAllLines(LanguageFile, new[] { audioLanguage, subtitleLanguage, onlineSubtitles ? "enabled" : "disabled" });
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    static Dictionary<int, string> Languages(bool subs)
    {
        var result = new Dictionary<int, string>();
        var media = libvlc_media_player_get_media(p);
        if (media == IntPtr.Zero)
            return result;
        IntPtr tracks = IntPtr.Zero;
        uint count = 0;
        try
        {
            count = libvlc_media_tracks_get(media, out tracks);
            for (int i = 0; i < count; i++)
            {
                var ptr = Marshal.ReadIntPtr(tracks, i * IntPtr.Size);
                if (ptr == IntPtr.Zero)
                    continue;
                var item = (MediaTrack)Marshal.PtrToStructure(ptr, typeof(MediaTrack));
                if (item.Type != (subs ? 2 : 0))
                    continue;
                string code = Code(TrackName(item.Language));
                if (code != "")
                    result[item.Id] = code;
            }
        }
        finally
        {
            if (tracks != IntPtr.Zero)
                libvlc_media_tracks_release(tracks, count);
            libvlc_media_release(media);
        }

        return result;
    }

    static string ResolveLanguage(Dictionary<int, string> map, int id, string label)
    {
        if (id == -1)
            return "off";
        string code;
        if (map.TryGetValue(id, out code))
            return code;
        foreach (Match token in Regex.Matches(label, @"[\[(]([^\])]+)[\])]"))
        {
            code = Code(token.Groups[1].Value);
            if (code != "")
                return code;
        }

        foreach (string part in label.Split(new[] { " - ", " / ", " · " }, StringSplitOptions.RemoveEmptyEntries))
        {
            code = Code(part);
            if (code != "")
                return code;
        }

        return "";
    }

    static string RememberLanguage(bool subs, int id, string label)
    {
        if (current == null || current.Kind == 0)
            return "";
        if (subs)
        {
            StopSearch();
            manualSubs = true;
        }
        else
            manualAudio = true;
        string code = subs && externalTracks.ContainsKey(id) ? externalTracks[id] : ResolveLanguage(Languages(subs), id, label);
        if (code == "")
            return " · This video only";
        if (subs)
            subtitleLanguage = code;
        else
            audioLanguage = code;
        return SaveLanguages() ? " · Saved" : " · Unable to save";
    }

    static void ResetLanguages()
    {
        StopSearch();
        attempted = false;
        manualAudio = manualSubs = false;
        checks = 0;
        checkAt = DateTime.MinValue;
    }

    static void ApplyLanguage(bool subs, string desired)
    {
        if (subs && attaching)
            return;
        var options = Options(subs);
        if (options.Count == 0)
            return;
        int active = subs ? libvlc_video_get_spu(p) : libvlc_audio_get_track(p);
        int target = -1;
        if (desired != "off")
        {
            var map = Languages(subs);
            foreach (var pair in options)
            {
                if (subs && externalTracks.ContainsKey(pair.Key))
                    continue;
                if (ResolveLanguage(map, pair.Key, pair.Value) != desired)
                    continue;
                if (pair.Key == active)
                    return;
                if (target == -1)
                    target = pair.Key;
            }
        }

        if (subs && target < 0 && desired != "off")
        {
            foreach (var pair in options)
                if (externalTracks.ContainsKey(pair.Key) && externalTracks[pair.Key] == desired)
                {
                    target = pair.Key;
                    break;
                }
        }

        if (active == target)
            return;
        if (subs)
            libvlc_video_set_spu(p, target);
        else if (target >= 0)
            libvlc_audio_set_track(p, target);
    }

    static void ApplyLanguages(int playbackState)
    {
        if (current == null || current.Kind == 0 || (playbackState != 3 && playbackState != 4) || DateTime.UtcNow < checkAt)
            return;
        // Streams may announce more tracks after video starts. Manual selections always win.
        checks++;
        checkAt = DateTime.UtcNow.AddMilliseconds(checks < 5 ? 400 : checks < 10 ? 1800 : 10000);
        if (!manualAudio && audioLanguage != "")
            ApplyLanguage(false, audioLanguage);
        if (!manualSubs && subtitleLanguage != "")
            ApplyLanguage(true, subtitleLanguage);
        if (checks >= 4)
            SearchSubtitles();
    }

    static ComboBox LanguageList(bool subs, string selected)
    {
        var values = new List<string>
        {
            ""
        };
        if (subs)
            values.Add("off");
        values.AddRange(names.Keys.OrderBy(code => names[code]));
        return new ComboBox
        {
            ItemsSource = values.Select(code => new KeyValuePair<string, string>(code, LanguageName(code))).ToList(),
            DisplayMemberPath = "Value",
            SelectedValuePath = "Key",
            SelectedValue = selected,
            MaxDropDownHeight = 280,
            Padding = new Thickness(9, 7, 9, 7),
            Margin = new Thickness(0, 6, 0, 14)
        };
    }

    static void LanguageSettings()
    {
        var dialog = new Window
        {
            Owner = w,
            Title = "Playback languages",
            Width = 430,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = w.Background,
            Foreground = w.Foreground,
            FontSize = 14
        };
        var stack = new StackPanel
        {
            Margin = new Thickness(24)
        };
        dialog.Content = stack;
        var audio = LanguageList(false, audioLanguage);
        var subtitles = LanguageList(true, subtitleLanguage);
        stack.Children.Add(new TextBlock { Text = "Movies and series", FontSize = 22, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock { Text = "Choosing a language while watching also updates these preferences.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 18), Foreground = grey });
        stack.Children.Add(new TextBlock { Text = "Preferred audio" });
        stack.Children.Add(audio);
        stack.Children.Add(new TextBlock { Text = "Preferred subtitles" });
        stack.Children.Add(subtitles);
        var online = new CheckBox
        {
            Content = "Download missing subtitles automatically",
            IsChecked = onlineSubtitles,
            Foreground = w.Foreground,
            Margin = new Thickness(0, 4, 0, 8)
        };
        stack.Children.Add(online);
        stack.Children.Add(new TextBlock { Text = "If your chosen language is missing, Cinemeta looks up the title. OpenSubtitles via Stremio receives the title ID and episode numbers. Off and Stream default skip online searches.", TextWrapping = TextWrapping.Wrap, Foreground = grey });
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 20, 0, 0)
        };
        var cancel = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            Style = (Style)w.FindResource(typeof(Button)),
            Margin = new Thickness(0, 0, 10, 0)
        };
        var save = new Button
        {
            Content = "Save",
            IsDefault = true,
            Style = (Style)w.FindResource("accent")
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        stack.Children.Add(actions);
        save.Click += delegate
        {
            onlineSubtitles = online.IsChecked == true;
            audioLanguage = (string)audio.SelectedValue ?? "";
            subtitleLanguage = (string)subtitles.SelectedValue ?? "";
            if (!SaveLanguages())
                MessageBox.Show(dialog, "Could not save your preferences. They will apply for this session.");
            ResetLanguages();
            ApplyLanguages(state);
            dialog.Close();
        };
        dialog.ShowDialog();
    }
}
