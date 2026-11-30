using System.Globalization;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CreedMusic;

public class AppleAlbumProvider : IRemoteMetadataProvider<MusicAlbum, AlbumInfo>, IHasOrder
{
    public const string ProviderKey = "AppleMusic";

    private readonly AppleApiClient _api;
    private readonly ILogger<AppleAlbumProvider> _log;

    public AppleAlbumProvider(AppleApiClient api, ILogger<AppleAlbumProvider> log)
    {
        _api = api;
        _log = log;
    }

    public string Name => "Apple Music";

    public int Order => 10;

    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(AlbumInfo searchInfo, CancellationToken cancellationToken)
    {
        var items = await FindAsync(searchInfo, cancellationToken).ConfigureAwait(false);
        return items.Select(i =>
        {
            var r = new RemoteSearchResult
            {
                Name = i.CollectionName,
                ProductionYear = TextUtil.YearFrom(i.ReleaseDate),
                ImageUrl = i.ArtworkUrl,
                SearchProviderName = Name,
                AlbumArtist = new RemoteSearchResult { Name = i.ArtistName },
            };
            r.ProviderIds[ProviderKey] = i.CollectionId!.Value.ToString();
            return r;
        });
    }

    public async Task<MetadataResult<MusicAlbum>> GetMetadata(AlbumInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<MusicAlbum>();
        var artist = info.AlbumArtists.FirstOrDefault() ?? string.Empty;

        var candidates = await FindAsync(info, cancellationToken).ConfigureAwait(false);
        if (candidates.Count == 0)
        {
            _log.LogInformation("AppleMusicMeta: no album results for \"{Album}\" by \"{Artist}\"", info.Name, artist);
            return result;
        }

        var hasId = info.ProviderIds.ContainsKey(ProviderKey);
        var best = hasId ? candidates.FirstOrDefault() : PickBest(candidates, info.Name, artist);

        if (best?.CollectionId is null && !hasId)
        {
            // The "artist + album" search may not surface the right release; try the album name on its own.
            var cleanAlbum = TextUtil.CleanSearchTerm(info.Name);
            if (!string.IsNullOrWhiteSpace(cleanAlbum))
            {
                var broader = await _api.SearchAsync(cleanAlbum, "album", cancellationToken).ConfigureAwait(false);
                best = PickBest(broader, info.Name, artist);
                if (best is not null)
                {
                    candidates = broader.Where(i => i.CollectionId.HasValue).ToList();
                }
            }
        }

        if (best?.CollectionId is null)
        {
            _log.LogInformation(
                "AppleMusicMeta: no close album match for \"{Album}\" by \"{Artist}\". Apple returned: {Names}",
                info.Name,
                artist,
                string.Join(" | ", candidates.Take(4).Select(c => $"{c.CollectionName} ({c.ArtistName})")));
            return result;
        }

        // Parse release date from iTunes API result
        DateTime? releaseDate = null;
        if (!string.IsNullOrWhiteSpace(best.ReleaseDate) &&
            DateTime.TryParse(best.ReleaseDate, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedDate))
        {
            releaseDate = parsedDate;
        }

        // Fetch editorial description from Apple Music web page
        string? overview = null;
        var html = await _api.GetPageHtmlAsync(best.ViewUrl, cancellationToken).ConfigureAwait(false);
        if (html is not null)
        {
            overview = PageParser.ExtractDescription(html)
                       ?? PageFacts.DescriptionFromText(html)
                       ?? PageParser.ExtractProseDescription(html, info.Name, artist);
            if (overview is null)
            {
                _log.LogInformation(
                    "AppleMusicMeta: no description found for \"{Album}\" at {Url} (page length {Length}, has page data: {HasData}). Long text on page: {Long}",
                    best.CollectionName,
                    best.ViewUrl,
                    html.Length,
                    html.Contains("serialized-server-data", StringComparison.OrdinalIgnoreCase),
                    PageParser.DescribeLongStrings(html));
            }
        }
        else
        {
            _log.LogInformation("AppleMusicMeta: could not download the Apple Music page for \"{Album}\" ({Url})", best.CollectionName, best.ViewUrl);
        }

        // Only return metadata if we found a description or a release date
        if (overview is null && releaseDate is null)
        {
            _log.LogInformation(
                "AppleMusicMeta: matched \"{Album}\" but found no description or release date on {Url}",
                best.CollectionName,
                best.ViewUrl);
            return result;
        }

        var album = new MusicAlbum
        {
            Name = info.Name,
            AlbumArtists = info.AlbumArtists,
            Overview = overview,
            PremiereDate = releaseDate,
            ProductionYear = releaseDate?.Year ?? TextUtil.YearFrom(best.ReleaseDate),
        };

        album.SetProviderId(ProviderKey, best.CollectionId.Value.ToString());
        result.Item = album;
        result.HasMetadata = true;

        _log.LogInformation(
            "AppleMusicMeta: updated \"{Album}\" (Description: {HasDesc}, ReleaseDate: {Date})",
            info.Name,
            overview is not null ? "yes" : "no",
            releaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "none");

        return result;
    }

    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
        => _api.GetImageResponseAsync(url, cancellationToken);

    private static ItunesItem? PickBest(IEnumerable<ItunesItem> candidates, string? albumName, string artist)
        => candidates
            .Where(c => c.CollectionId.HasValue && !IsKaraokeOrTribute(c))
            .Select(c => new
            {
                Item = c,
                AlbumScore = TextUtil.Score(c.CollectionName, albumName),
                ArtistScore = string.IsNullOrWhiteSpace(artist) ? 1.0 : TextUtil.Score(c.ArtistName, artist),
            })
            .Where(x => x.AlbumScore >= 0.75 && x.ArtistScore >= 0.75)
            .OrderByDescending(x => x.AlbumScore + x.ArtistScore)
            .Select(x => x.Item)
            .FirstOrDefault();

    private static bool IsKaraokeOrTribute(ItunesItem item)
    {
        var name = item.CollectionName ?? string.Empty;
        var genre = item.Genre ?? string.Empty;
        return genre.Equals("Karaoke", StringComparison.OrdinalIgnoreCase)
               || name.Contains("Originally Performed by", StringComparison.OrdinalIgnoreCase)
               || name.Contains("[Instrumental]", StringComparison.OrdinalIgnoreCase)
               || name.Contains("(Instrumental)", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<List<ItunesItem>> FindAsync(AlbumInfo info, CancellationToken ct)
    {
        if (info.ProviderIds.TryGetValue(ProviderKey, out var id) && long.TryParse(id, out var cid))
        {
            var looked = await _api.LookupAsync(cid, null, 1, ct).ConfigureAwait(false);
            var byId = looked.Where(i => i.CollectionId.HasValue).ToList();
            if (byId.Count > 0)
            {
                return byId;
            }

            _log.LogInformation("AppleMusicMeta: saved album ID {Id} not found in storefront \"{Country}\", searching by name", cid, Plugin.Config.Storefront);
        }

        var artist = info.AlbumArtists.FirstOrDefault() ?? string.Empty;
        var cleanAlbum = TextUtil.CleanSearchTerm(info.Name);

        var found = await _api.SearchAsync($"{artist} {cleanAlbum}".Trim(), "album", ct).ConfigureAwait(false);
        var valid = found.Where(i => i.CollectionId.HasValue).ToList();

        if (valid.Count == 0 && !string.IsNullOrWhiteSpace(cleanAlbum))
        {
            found = await _api.SearchAsync(cleanAlbum, "album", ct).ConfigureAwait(false);
            valid = found.Where(i => i.CollectionId.HasValue).ToList();
        }

        return valid;
    }
}
