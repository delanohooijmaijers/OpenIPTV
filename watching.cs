using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

partial class OpenIPTV
{
    class Bookmark
    {
        public Channel Item;
        public long Position, Length, Updated;
        public bool Listed;
    }

    static readonly Dictionary<Channel, Bookmark> marks = new Dictionary<Channel, Bookmark>();
    static bool autoplay = true, dirty, readProgress, played;
    static long pendingSeek;
    static DateTime lastWrite, seekSent;
    static Channel queued;
    static DateTime deadline;
    static string ProgressFile
    {
        get
        {
            return path + ".watch";
        }
    }

    static void LoadProgress()
    {
        if (readProgress)
            return;
        readProgress = true;
        if (!File.Exists(ProgressFile))
            return;
        try
        {
            var data = ProtectedData.Unprotect(File.ReadAllBytes(ProgressFile), null, DataProtectionScope.CurrentUser);
            var records = new Dictionary<string, Bookmark>();
            using (var r = new BinaryReader(new MemoryStream(data)))
            {
                if (r.ReadInt32() != 1)
                    return;
                autoplay = r.ReadBoolean();
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string url = r.ReadString();
                    records[url] = new Bookmark
                    {
                        Position = r.ReadInt64(),
                        Length = r.ReadInt64(),
                        Updated = r.ReadInt64(),
                        Listed = r.ReadBoolean()
                    };
                }
            }

            foreach (var item in all)
            {
                Bookmark record;
                if (item.Kind != 0 && records.TryGetValue(item.Url, out record))
                {
                    record.Item = item;
                    marks[item] = record;
                }
            }
        }
        catch (Exception)
        {
            T("status").Text = "Could not read watch history.";
        }
    }

    static void FlushProgress()
    {
        if (!dirty)
            return;
        lastWrite = DateTime.UtcNow;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProgressFile));
            using (var buffer = new MemoryStream())
            {
                using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, true))
                {
                    writer.Write(1);
                    writer.Write(autoplay);
                    writer.Write(marks.Count);
                    foreach (var mark in marks.Values)
                    {
                        writer.Write(mark.Item.Url);
                        writer.Write(mark.Position);
                        writer.Write(mark.Length);
                        writer.Write(mark.Updated);
                        writer.Write(mark.Listed);
                    }
                }

                var bytes = ProtectedData.Protect(buffer.ToArray(), null, DataProtectionScope.CurrentUser);
                File.WriteAllBytes(ProgressFile + ".tmp", bytes);
                if (File.Exists(ProgressFile))
                    File.Replace(ProgressFile + ".tmp", ProgressFile, null);
                else
                    File.Move(ProgressFile + ".tmp", ProgressFile);
            }

            dirty = false;
        }
        catch (Exception)
        {
            T("status").Text = "Could not save watch history.";
        }
    }

    static List<Channel> ContinueItems()
    {
        return marks.Values.Where(m => m.Listed && m.Item.Kind == section).OrderByDescending(m => m.Updated).Select(m => m.Item).ToList();
    }

    static Bookmark FindMark(Channel c)
    {
        Bookmark mark;
        if (c == null)
            return null;
        if (!c.Playable)
            return marks.Values.FirstOrDefault(b => b.Listed && b.Item.Show == c);
        return marks.TryGetValue(c, out mark) ? mark : null;
    }

    static void Remember(Channel c, long position, long duration)
    {
        Bookmark mark = FindMark(c);
        if (mark == null)
        {
            mark = new Bookmark
            {
                Item = c
            };
            marks[c] = mark;
        }

        if (!mark.Listed && c.Show != null)
            foreach (var other in marks.Values)
                if (other.Item.Show == c.Show)
                    other.Listed = false;
        mark.Position = position;
        mark.Length = duration;
        mark.Updated = DateTime.UtcNow.Ticks;
        mark.Listed = true;
        dirty = true;
    }

    static void Capture()
    {
        if (current == null || current.Kind == 0 || !played || pendingSeek != 0 || screen.Visibility != Visibility.Visible)
            return;
        int actual = libvlc_media_player_get_state(p);
        if (actual != 3 && actual != 4)
            return;
        long ms = libvlc_media_player_get_time(p), length = libvlc_media_player_get_length(p);
        if (ms < 500 || length <= ms || libvlc_media_player_is_seekable(p) == 0)
            return;
        var old = FindMark(current);
        if (old == null || old.Position != ms)
            Remember(current, ms, length);
    }

    static void Checkpoint()
    {
        Capture();
        FlushProgress();
    }

    static void StartTracking(Channel c)
    {
        Checkpoint();
        StopCountdown();
        played = false;
        seekSent = DateTime.MinValue;
        var mark = FindMark(c);
        pendingSeek = mark == null ? 0 : mark.Position;
    }

    static void Track(int s)
    {
        if (current.Kind == 0)
            return;
        if (s == 3 || s == 4)
        {
            played = true;
            if (pendingSeek > 0)
            {
                long len = libvlc_media_player_get_length(p);
                long actual = libvlc_media_player_get_time(p);
                if (len <= 0 || libvlc_media_player_is_seekable(p) == 0)
                    return;
                if (pendingSeek >= len || seekSent != DateTime.MinValue && Math.Abs(actual - pendingSeek) < 1500)
                    pendingSeek = 0;
                else if (seekSent == DateTime.MinValue)
                {
                    libvlc_media_player_set_time(p, pendingSeek);
                    seekSent = DateTime.UtcNow;
                    return;
                }
                else if ((DateTime.UtcNow - seekSent).TotalSeconds > 5)
                {
                    T("status").Text = "Resume unavailable for this stream";
                    return;
                }
                else
                    return;
            }

            if (s == 4 && state != 4 || DateTime.UtcNow - lastWrite > TimeSpan.FromSeconds(5))
                Checkpoint();
        }
    }

    // Use the full season-sorted show, independent of gallery filters or the active page.
    static Channel Following(Channel item)
    {
        if (item.Show == null)
            return null;
        var episodes = item.Show.Children;
        int i = episodes.IndexOf(item);
        if (i < 0)
            return null;
        for (i++; i < episodes.Count; i++)
        {
            var candidate = episodes[i];
            if (candidate.Number == 0 || item.Number == 0 || candidate.Season != item.Season || candidate.Number != item.Number)
                return candidate;
        }

        return null;
    }

    static void Completed()
    {
        played = false;
        marks.Remove(current);
        dirty = true;
        if (current.Show != null)
            foreach (var oldMark in marks.Values)
                if (oldMark.Item.Show == current.Show)
                    oldMark.Listed = false;
        var next = Following(current);
        if (next != null)
        {
            var old = FindMark(next);
            Remember(next, old == null ? 0 : old.Position, old == null ? 0 : old.Length);
        }

        FlushProgress();
        screen.Visibility = Visibility.Collapsed;
        B("resumeVideo").Visibility = Visibility.Collapsed;
        if (homeActive) OpenHome();
        if (browsing && tab == 3)
            Filter();
        if (next == null || !autoplay)
        {
            Idle(next == null ? "Finished" : "Episode finished", next == null ? "Choose another title to watch." : "Up next · " + next.Display);
            B("start").Content = next == null ? "Play again" : "Play next episode";
            return;
        }

        queued = next;
        deadline = DateTime.UtcNow.AddSeconds(5);
        T("welcome").Text = "Up next";
        T("desc").Text = ShortTitle(next.Show.Title);
        B("start").Content = "Play now";
        Get<Border>("upNext").Visibility = Visibility.Visible;
        Countdown();
    }

    static void StopCountdown()
    {
        queued = null;
        Get<Border>("upNext").Visibility = Visibility.Collapsed;
    }

    static void CancelCountdown()
    {
        StopCountdown();
        Idle("Autoplay canceled", "The next episode is in Continue Watching.");
        B("start").Content = "Play next episode";
    }

    static void Countdown()
    {
        if (queued == null)
            return;
        int seconds = (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalSeconds);
        if (seconds <= 0)
        {
            if (folder != null && queued.Show == folder && !shown.Contains(queued))
            {
                var seasons = Get<ComboBox>("season");
                if (seasons.Items.Contains("Season " + queued.Season))
                    seasons.SelectedItem = "Season " + queued.Season;
            }

            Play(queued);
            return;
        }

        T("upText").Text = "Next in " + seconds + "s   ·   " + queued.Display;
    }

    static string MarkText(Channel c)
    {
        var m = FindMark(c);
        if (m == null)
            return "";
        string prefix = m.Item.Show == null ? "" : "S" + m.Item.Season.ToString("00") + " E" + m.Item.Number.ToString("00") + "   ·   ";
        return prefix + (m.Position == 0 ? "Up next" : Clock(m.Position) + " / " + Clock(m.Length));
    }

    static void AddProgress(Grid canvas, Channel c)
    {
        var m = FindMark(c);
        if (m == null || m.Length <= 0)
            return;
        var bar = new Grid
        {
            Height = 5,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(190, 40, 44, 55))
        };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(m.Position, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, m.Length - m.Position), GridUnitType.Star) });
        bar.Children.Add(new Border { Background = accentBrush });
        canvas.Children.Add(bar);
    }

    static void InitProgress()
    {
        B("continueTab").Click += delegate
        {
            Checkpoint();
            SelectTab(3);
        };
        B("playNow").Click += delegate
        {
            Play(queued);
        };
        B("cancelNext").Click += delegate
        {
            CancelCountdown();
        };
        B("restart").Click += delegate
        {
            if (pick == null || !pick.Playable)
                return;
            var chosen = pick;
            Play(chosen);
            pendingSeek = 0;
            marks.Remove(chosen);
            dirty = true;
            FlushProgress();
            B("restart").Visibility = Visibility.Collapsed;
        };
        w.Closing += delegate
        {
            Checkpoint();
        };
    }
}
