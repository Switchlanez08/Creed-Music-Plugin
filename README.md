# Creed Music (Jellyfin plugin)

One plugin that combines three earlier ones:

| Feature | Came from |
| --- | --- |
| Apple Music metadata: artist bios, album descriptions + release dates, music-video metadata, `TopTracks:N` tags, `From:` / `Born:` / `Formed:` artist tags (MusicBrainz fallback) | Apple Music Metadata |
| iTunes advisory (M4A `rtng` atom / MP3 `ITUNESADVISORY` frame) copied into Parental Rating, with album roll-up | iTunes Advisory |
| Last.fm play counts used to tag each album's most-played tracks as `Popular` | Last.fm Popular Tracks |
| API endpoints `GET /TtmlLyrics/{itemId}` (serves the `.ttml` file next to the track) and `GET/HEAD /MotionCover/{itemId}` (serves `cover.mp4` / `folder.mp4`) | Creed Music TTML plugin |

Targets Jellyfin 12.x (net10.0, ABI 12.0.0.0).

## Build

    dotnet publish -c Release -o out

## Install

1. **Remove the four old plugins** (Apple Music Metadata, iTunes Advisory, Last.fm Popular Tracks, TTML Lyrics): stop Jellyfin and
   delete their folders from `<config>/plugins/`. Running them alongside Creed Music registers duplicate providers, and the old
   TTML plugin would clash with the same `/TtmlLyrics` and `/MotionCover` routes.
2. Create `<config>/plugins/CreedMusic_1.0.0.0/` (Docker: `/config/plugins/`).
3. Copy into it: `out/Jellyfin.Plugin.CreedMusic.dll`, `out/TagLibSharp.dll` and `meta.json`.
4. Start Jellyfin. Dashboard > Plugins should show "Creed Music" as Active.

## Settings

Dashboard > Plugins > Creed Music. All settings for the three feature groups are on that one page.

## Turn on the metadata provider

Dashboard > Libraries > your music library > Manage library > Metadata downloaders: tick "Apple Music" for Artists and
Albums (and for a Music Videos library). The provider keeps the name "Apple Music" and the `AppleMusic` provider ID, so
items already identified by the old plugin stay matched.

## Scheduled tasks (Dashboard > Scheduled Tasks > "Creed Music")

- Tag Apple Music top tracks: adds `TopTracks:1`, `TopTracks:2` ... Only touches tags starting with `TopTracks:`.
- Tag Apple Music artist facts: adds `From:`, `Born:` / `Formed:` tags. Only touches those prefixes.
- Apply explicit rating to albums: also runs automatically after every library scan.
- Tag popular tracks from Last.fm: needs a Last.fm API key; runs weekly (Sunday 03:00) by default.

## TTML lyrics and motion covers

- `/TtmlLyrics/{itemId}` returns `<track name>.ttml` from the same folder as the audio file.
- `/MotionCover/{itemId}`: for an artist, `folder.mp4` in the artist's folder or in `<library root>/<Artist Name>/`; for an album or
  track, `cover.mp4` in the album folder.
- Both endpoints are anonymous (no login or API key needed), exactly as in the original plugin, so anyone who can reach your
  server and knows an item ID can fetch these files.

## Notes

- iTunes advisory: lock the Parental Rating field on an item to stop the plugin changing it. For parental-control limits to
  work, set the explicit rating to one Jellyfin ranks (e.g. `R`, `TV-MA`) rather than the free-text "Explicit".
- Artist From/Born tags: an artist that already has them is skipped on normal refreshes; use Refresh Metadata > "Replace all
  metadata" to re-read.
- If the plugin shows NotSupported, the Jellyfin.Controller/Model version in the csproj is newer than your server; pin it to
  your server's version.
- Apple descriptions come from Apple's web pages, which can change. If matches get no description, enable "Save fetched Apple
  Music pages" in settings, refresh one item and look in `<data>/apple-music-debug/`.
- Missing artist/album descriptions: open Dashboard > Logs and search for "AppleMusicMeta" or "Creed Music". Each miss logs why
  (no match and what Apple returned, rate limited, page downloaded but no text found). Also make sure "Apple Music" is ticked
  and ordered above other downloaders (e.g. TheAudioDB) under the library's Metadata downloaders: a downloader that fills the
  description first wins unless you use Refresh Metadata > "Replace all metadata".
