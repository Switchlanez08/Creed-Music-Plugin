using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CreedMusic;

/// <summary>
/// Settings for all three feature groups. Edit them on Dashboard > Plugins > Creed Music.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    // ---------------------------------------------------------------- Apple Music

    /// <summary>Two-letter storefront / country code used for lookups and popularity ranking.</summary>
    public string Storefront { get; set; } = "us";

    /// <summary>How many top tracks per artist get a TopTracks:N tag.</summary>
    public int TopTracksCount { get; set; } = 10;

    /// <summary>Hours to cache an artist's top-track list.</summary>
    public int CacheHours { get; set; } = 24;

    /// <summary>Minimum delay between requests to Apple, in milliseconds. Apple rate-limits the search API.</summary>
    public int MinRequestIntervalMs { get; set; } = 3100;

    /// <summary>Also tag tracks as they are scanned. Off by default: it slows library scans.</summary>
    public bool TagOnScan { get; set; } = false;

    /// <summary>Add "From: ..." and "Born: ..." (or "Formed: ...") tags to artists.</summary>
    public bool TagArtistFacts { get; set; } = true;

    /// <summary>Save each fetched Apple Music page to the data folder (apple-music-debug) for troubleshooting.</summary>
    public bool DebugDumpPages { get; set; } = false;

    // ---------------------------------------------------------------- iTunes advisory

    /// <summary>Value written to Parental Rating for explicit tracks.</summary>
    public string ExplicitRating { get; set; } = "Explicit";

    /// <summary>Value written to Parental Rating for clean (edited) tracks.</summary>
    public string CleanRating { get; set; } = "Clean";

    /// <summary>Rating given to an album that contains at least one explicit track.</summary>
    public string AlbumExplicitRating { get; set; } = "R";

    /// <summary>When true, albums containing any explicit track are marked explicit.</summary>
    public bool RollUpToAlbums { get; set; } = true;

    // ---------------------------------------------------------------- Last.fm popular tracks

    /// <summary>Last.fm API key (https://www.last.fm/api/account/create).</summary>
    public string LastFmApiKey { get; set; } = string.Empty;

    /// <summary>The tag applied to the top tracks.</summary>
    public string LastFmTagName { get; set; } = "Popular";

    /// <summary>How many tracks per album get the tag.</summary>
    public int LastFmTopCount { get; set; } = 3;

    /// <summary>Albums with fewer tracks than this are skipped (otherwise every track would be "Popular").</summary>
    public int LastFmMinTracksInAlbum { get; set; } = 4;

    /// <summary>Ignore tracks with fewer plays than this on Last.fm.</summary>
    public long LastFmMinPlayCount { get; set; } = 1;

    /// <summary>Delay between Last.fm requests, in milliseconds (Last.fm asks for max ~5/sec).</summary>
    public int LastFmRequestDelayMs { get; set; } = 250;

    /// <summary>Remove the tag from tracks that are no longer in the top N.</summary>
    public bool LastFmRemoveStaleTags { get; set; } = true;
}
