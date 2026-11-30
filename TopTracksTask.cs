using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CreedMusic;

/// <summary>
/// Dashboard > Scheduled Tasks > "Tag Apple Music top tracks". Re-ranks every artist's top tracks,
/// replacing old TopTracks:* tags. Artists Apple can't match are left untouched.
/// </summary>
public class TopTracksTask : IScheduledTask
{
    private readonly ILibraryManager _library;
    private readonly TopTracksService _top;
    private readonly ILogger<TopTracksTask> _log;

    public TopTracksTask(ILibraryManager library, TopTracksService top, ILogger<TopTracksTask> log)
    {
        _library = library;
        _top = top;
        _log = log;
    }

    public string Name => "Tag Apple Music top tracks";

    public string Key => "CreedMusicTopTracks";

    public string Description => "Adds TopTracks:1, TopTracks:2 ... tags to each artist's most popular songs, based on Apple's ranking.";

    public string Category => "Creed Music";

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => Array.Empty<TaskTriggerInfo>();

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var tracks = _library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Audio },
            Recursive = true,
        }).OfType<Audio>().ToList();

        var byArtist = tracks
            .GroupBy(t => (t.AlbumArtists.FirstOrDefault() ?? t.Artists.FirstOrDefault() ?? string.Empty).Trim())
            .Where(g => g.Key.Length > 0 && !g.Key.Equals("Various Artists", StringComparison.OrdinalIgnoreCase))
            .ToList();

        _log.LogInformation("AppleMusicMeta: top-tracks task started: {Tracks} tracks, {Artists} artists", tracks.Count, byArtist.Count);

        var tagged = 0;
        var artistsWithMatches = 0;
        for (var i = 0; i < byArtist.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var group = byArtist[i];

            var names = await _top.GetTopTrackNamesAsync(group.Key, cancellationToken).ConfigureAwait(false);
            if (names.Count > 0)
            {
                var matched = 0;
                foreach (var track in group)
                {
                    var rank = TopTracksService.RankOf(names, track.Name);
                    if (rank is not null)
                    {
                        matched++;
                    }

                    if (TopTracksService.SetRankTag(track, rank))
                    {
                        await track.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken)
                            .ConfigureAwait(false);
                        tagged++;
                    }
                }

                if (matched > 0)
                {
                    artistsWithMatches++;
                }
                else
                {
                    _log.LogInformation(
                        "AppleMusicMeta: no library track names matched Apple's top songs for \"{Artist}\". Apple: {Apple}. Library: {Library}",
                        group.Key,
                        string.Join(" | ", names.Take(3)),
                        string.Join(" | ", group.Take(3).Select(t => TextUtil.Normalize(t.Name))));
                }
            }

            progress.Report((i + 1) * 100.0 / byArtist.Count);
        }

        _log.LogInformation(
            "AppleMusicMeta: top-tracks task finished: {Tagged} tracks updated, {Matched} of {Artists} artists had matches",
            tagged,
            artistsWithMatches,
            byArtist.Count);
    }
}
