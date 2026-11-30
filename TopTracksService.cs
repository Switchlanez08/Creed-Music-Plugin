using System.Collections.Concurrent;
using MediaBrowser.Controller.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CreedMusic;

/// <summary>Finds an artist's most popular songs and applies TopTracks:N tags.</summary>
public class TopTracksService
{
    public const string TagPrefix = "TopTracks:";

    private readonly AppleApiClient _api;
    private readonly ILogger<TopTracksService> _log;
    private readonly ConcurrentDictionary<string, (DateTime At, long? Id)> _ids = new();
    private readonly ConcurrentDictionary<long, (DateTime At, List<string> Names)> _tops = new();

    public TopTracksService(AppleApiClient api, ILogger<TopTracksService> log)
    {
        _api = api;
        _log = log;
    }

    /// <summary>Normalised song names, most popular first. Empty if the artist can't be matched.</summary>
    public async Task<IReadOnlyList<string>> GetTopTrackNamesAsync(string artistName, CancellationToken ct)
    {
        var id = await ResolveArtistIdAsync(artistName, ct).ConfigureAwait(false);
        if (id is null)
        {
            return Array.Empty<string>();
        }

        var ttl = TimeSpan.FromHours(Plugin.Config.CacheHours);
        if (_tops.TryGetValue(id.Value, out var cached) && DateTime.UtcNow - cached.At < ttl)
        {
            return cached.Names;
        }

        var items = await _api.LookupAsync(id.Value, "song", 50, ct, popular: true).ConfigureAwait(false);
        var names = new List<string>();
        var seen = new HashSet<string>();
        foreach (var item in items.Where(i => i.WrapperType == "track" && !string.IsNullOrEmpty(i.TrackName)))
        {
            var n = TextUtil.Normalize(item.TrackName);
            if (n.Length > 0 && seen.Add(n))
            {
                names.Add(n);
            }

            if (names.Count >= Math.Max(1, Plugin.Config.TopTracksCount))
            {
                break;
            }
        }

        _log.LogInformation(
            "AppleMusicMeta: \"{Artist}\" (Apple ID {Id}): lookup returned {Raw} items, {Count} unique songs kept. First: {First}",
            artistName,
            id.Value,
            items.Count,
            names.Count,
            string.Join(" | ", names.Take(3)));

        if (names.Count > 0)
        {
            _tops[id.Value] = (DateTime.UtcNow, names);
        }

        return names;
    }

    public static int? RankOf(IReadOnlyList<string> topNames, string? trackName)
    {
        var n = TextUtil.Normalize(trackName);
        for (var i = 0; i < topNames.Count; i++)
        {
            if (topNames[i] == n)
            {
                return i + 1;
            }
        }

        return null;
    }

    /// <summary>Replaces any TopTracks:* tag on the item. Returns true if the tags changed.</summary>
    public static bool SetRankTag(BaseItem item, int? rank)
    {
        var existing = item.Tags ?? Array.Empty<string>();
        var kept = existing.Where(t => !t.StartsWith(TagPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
        if (rank is not null)
        {
            kept.Add(TagPrefix + rank.Value);
        }

        if (new HashSet<string>(kept).SetEquals(existing))
        {
            return false;
        }

        item.Tags = kept.ToArray();
        return true;
    }

    private async Task<long?> ResolveArtistIdAsync(string artistName, CancellationToken ct)
    {
        var key = TextUtil.Normalize(artistName);
        if (key.Length == 0)
        {
            return null;
        }

        var ttl = TimeSpan.FromHours(Plugin.Config.CacheHours);
        if (_ids.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < ttl)
        {
            return cached.Id;
        }

        var hits = await _api.SearchAsync(artistName, "musicArtist", ct).ConfigureAwait(false);
        var match = hits.FirstOrDefault(h => h.ArtistId.HasValue && TextUtil.Normalize(h.ArtistName) == key);
        if (match is null)
        {
            _log.LogInformation(
                "AppleMusicMeta: no exact artist match for \"{Artist}\" (search returned: {Names})",
                artistName,
                string.Join(" | ", hits.Take(4).Select(h => h.ArtistName)));
        }

        _ids[key] = (DateTime.UtcNow, match?.ArtistId);
        return match?.ArtistId;
    }
}
