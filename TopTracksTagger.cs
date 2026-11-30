using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;

namespace Jellyfin.Plugin.CreedMusic;

/// <summary>Optional: tags tracks with TopTracks:N while they are scanned (Config.TagOnScan).</summary>
public class TopTracksTagger : ICustomMetadataProvider<Audio>
{
    private readonly TopTracksService _top;

    public TopTracksTagger(TopTracksService top)
    {
        _top = top;
    }

    public string Name => "Apple Music top tracks";

    public async Task<ItemUpdateType> FetchAsync(Audio item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        if (!Plugin.Config.TagOnScan)
        {
            return ItemUpdateType.None;
        }

        var artist = item.AlbumArtists.FirstOrDefault() ?? item.Artists.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(artist))
        {
            return ItemUpdateType.None;
        }

        var names = await _top.GetTopTrackNamesAsync(artist, cancellationToken).ConfigureAwait(false);
        if (names.Count == 0)
        {
            return ItemUpdateType.None;
        }

        return TopTracksService.SetRankTag(item, TopTracksService.RankOf(names, item.Name))
            ? ItemUpdateType.MetadataEdit
            : ItemUpdateType.None;
    }
}
