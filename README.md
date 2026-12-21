# OpenIPTV

A native Windows player for HTTP and HTTPS streams, M3U playlists and HLS. Search channels and groups while you watch, star a station directly in the list, or switch back to a recently played channel.

## Responsible use

OpenIPTV is only a media player. It does not provide channels, streams, playlists, or subscriptions. Use it only to access content you have permission to watch. The OpenIPTV project does not condone copyright infringement or other abuse.

OpenIPTV shows this statement the first time you launch it. Select **OK** to acknowledge it for your Windows account. You can read it again under **Settings → About OpenIPTV**.

![OpenIPTV Home with the featured banner and Continue Watching](preview.png)

## Screenshots

The screenshots use fictional titles and sample artwork.

**Home and genre recommendations**

![Recently Added Series and Recommendations by Genre on Home](docs/screenshots/home-discovery.png)

**Movies**

![The Movies gallery with posters, filters, and details for the selected title](docs/screenshots/movies.png)

**Series**

![The Series gallery with show artwork, progress, and a Browse episodes button](docs/screenshots/series.png)

## Get started

1. Install [64-bit VLC 3](https://www.videolan.org/vlc/download-windows.html) in the default Program Files folder.
2. Download **OpenIPTV.exe** from [Releases](https://github.com/delanohooijmaijers/OpenIPTV/releases/latest) and run it on 64-bit Windows with .NET Framework 4.8. Releases built by GitHub Actions include a SHA-256 checksum and build provenance. See [release verification](SECURITY.md#release-verification).
3. Choose **+ Add**. Open a local M3U or M3U8 playlist, paste a playlist URL, or choose **Single stream URL** for a direct channel.
4. Choose **Live TV**, **Movies** or **Series** above the search box. No streams or subscriptions are included. Use sources you trust and have permission to access.

Upgrading from 1.0? If your library only contains live channels, add the same playlist again. Leave **Live TV only** unchecked. Existing URLs are skipped. Back up your original library before upgrading, since 1.0 cannot read the new storage format.

OpenIPTV recognizes /movie/ and /series/ paths and common video file extensions. Series with season markers such as S01E02 are grouped by title and provider group. Choose a show, then select a season and episode. Press Esc to return to the series list. Unrecognized episode names may appear as standalone entries. The progress slider appears for on-demand video when VLC reports a duration and supports seeking.

## Appearance

Click the palette icon beside the gear in the lower left. Choose Aurora for violet and blue, Lagoon for teal and blue, or Sunset for peach and magenta. The theme changes immediately without restarting playback. Your selection is saved in %LOCALAPPDATA%\OpenIPTV\theme.txt.

## Live TV guide

Open **Live TV → TV guide** and load an XMLTV URL or a local XML or gzip-compressed file. Matched channels show **Now** and **Next** in the channel list. The next programme's start time uses your Windows time zone. The rows update automatically as programmes change.

OpenIPTV matches the playlist's `tvg-id` to an XMLTV channel ID first. It then tries an unambiguous exact display name. If an older library has no matching guide IDs, add the same playlist again to pick up `tvg-id` and `tvg-name`. Existing channel entries and favorites are preserved when the stream URLs match.

The schedule is cached locally across restarts. To refresh it, load the latest feed again. **Remove guide** clears the cached schedule. Guide source URLs are entered manually and are not saved with the schedule. The guide accepts XMLTV times with numeric UTC offsets or no time zone. With no time zone, UTC is used.

## Home

Home opens with a featured title from your library. Use the row arrows to browse Continue Watching, recently added movies and series, and recommendations by genre. Choose a poster to play a movie, resume an episode, or open a show's episode list. Recommendations use library genres and prioritize genres from your watch history.

New additions are ordered by import date. Existing items without a recorded date follow their playlist order. Libraries saved by this release use an updated format. Keep a backup of your library before switching back to an older release.

## Poster galleries

Select **Movies** or **Series** to browse the poster grid. Select a cover to see the synopsis, genre, duration and rating when available. Choose **Play** or **Browse episodes**, or select the highlighted cover again. Use Page Up and Page Down to move between pages. Use **Now playing** to return to a video while browsing.

If upgrading from 1.1, add your original playlist again to populate artwork. Existing streams are deduplicated. For M3U playlists the player reads tvg-logo and description attributes. Compatible get.php playlists also use the provider’s player_api.php catalog and on-demand movie details. Missing artwork falls back to a title card.

OpenIPTV downloads posters from the artwork hosts supplied by the playlist or provider. The catalog cache (channels.dat.art) includes provider lookup URLs and is protected with Windows DPAPI. Clearing the library removes the cache. Use trusted providers and HTTPS whenever possible.

## Continue Watching

Open **Movies** or **Series** and select **Continue Watching**. The most recently watched titles appear first. Each show has one card with the current episode or the next episode in order. Select **Resume** to continue or **Start over** to replay a title. Opening a partially watched title from another view also resumes playback.

For seekable on-demand titles, the player saves progress about every five seconds and when you pause, switch titles or close the window. Live TV is excluded. The player matches entries by stream URL, so changing providers or rotating stream links can break saved positions. Progress and the autoplay setting stay on this PC in the Windows account’s encrypted channels.dat.watch file. Clearing the library clears progress.

At the end of a grouped episode, the next episode starts automatically after five seconds, including across seasons. Select **Play now** to skip the countdown or **Cancel** to keep the next episode for later. Esc also cancels. To disable autoplay, open the gear menu and uncheck **Autoplay next episode**. The player stops after the last episode.

## Audio and subtitles

While a video is playing, select **Audio** or **Subtitles** on the playback bar. A check mark identifies the current track. Choose **Off** in the subtitle menu to hide captions. Language names and available tracks depend on the stream. For movies and numbered episodes, OpenIPTV checks for an embedded track in your preferred language first. If none is available, it can search online and load a matching SRT automatically. Choose a specific subtitle language under **Gear → Playback languages**. Automatic downloads are enabled by default and can be disabled there. **Off**, **Stream default** and live TV skip online searches.

Cinemeta receives the cleaned title. The player checks the release year when present and skips ambiguous matches. The Stremio OpenSubtitles v3 service receives the matched IMDb ID and, for series, the season and episode numbers. The player filters language locally and downloads from Stremio subtitle hosts. IPTV account details and stream URLs are not used in the search. These third-party services can see your IP address and may be unavailable.

Files are saved as plain text in %LOCALAPPDATA%\OpenIPTV\Subtitles and reused after title identification. They remain on disk when the library is cleared. Delete the SRT files with the player closed to remove cached downloads. If a lookup fails, use **Subtitles → Search online** to retry. Availability and timing depend on the title and release.

In fullscreen, move the mouse to reveal the floating playback controls. They hide after three seconds of inactivity. You can also press **A** or **S** to open the corresponding menu while watching. For movies and episodes, choosing a labeled language saves it as your preference on this PC. Subtitle **Off** is remembered too. The player matches languages on each new title, including autoplay, even when the tracks change order. Live TV and unrecognized tracks do not change these preferences.

Use the gear menu → **Playback languages** to select audio and subtitles independently. Choose **Stream default** to reset either preference for future playback. If a preferred track is missing, the player leaves default audio in place or uses the online subtitle fallback if enabled. It keeps both preferences for later titles. Language codes are stored in %LOCALAPPDATA%\OpenIPTV\languages.txt.

## Navigation

| Action | Control |
| --- | --- |
| Search titles and groups | Ctrl+F, then Enter to play the first match |
| Narrow the list | Open **All groups**, type a name and select a group |
| Clear filters | **Reset** or select a tab |
| Save a favorite | Click a star in the list or next to the volume control |
| Revisit channels | **Recent** shows up to 50 distinct channels from this session |
| Audio or subtitle menu | A for audio, S for subtitles |
| Enter or exit full screen | F11 or double-click the video |
| Full-screen controls | Space to pause or resume, Up and Down to change channels, Esc to exit |
| Remove all channels | Gear menu → **Clear library** |

## Local data

OpenIPTV stores channels and favorites in %LOCALAPPDATA%\OpenIPTV\channels.dat and a separate channels.dat.stars favorites file, encrypted with Windows DPAPI for the current user. On first launch it copies an existing HarborIPTV library if one is present. The original stays in its own folder. Recent history is held in memory.

Playlist and stream URLs can contain account credentials. Keep them out of issue reports and screenshots. Prefer HTTPS when your provider offers it.

See the [security policy](SECURITY.md) for private vulnerability reporting, import limits, and details on artwork requests and local storage.

## Build from source

On 64-bit Windows with .NET Framework 4.8, close the player and run the following in PowerShell in the repository directory.

    .\build.ps1

The script uses the framework C# compiler, embeds the WPF interface from main.xaml and writes OpenIPTV.exe next to app.cs. VLC is needed at runtime and is distributed separately.

Run `./tests/security.ps1` in PowerShell 7 to check the security limits without opening the player or contacting an IPTV provider.

## License

[MIT](LICENSE). Contributions are welcome.

## Code signing policy

See the [code signing policy](docs/code-signing.md) for enrollment status, release verification, and the signing process.
