using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.CreedMusic;

/// <summary>
/// Pulls the editorial text (album description / artist bio) out of a music.apple.com page.
/// The page embeds its data as JSON in a script tag; this walks that JSON for editorial text.
/// If Apple changes the layout this returns null instead of guessing.
/// </summary>
public sealed record ArtistFacts(string? From, string? DateLabel, string? Date);

public static class PageParser
{
    /// <summary>
    /// Reads the "From" and "Born"/"Formed" labels from an artist page's visible text.
    /// Each label is expected on its own line followed by its value, as in Apple's About section.
    /// </summary>
    public static ArtistFacts? ExtractArtistFacts(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        var text = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", "\n");
        var lines = text.Split('\n')
            .Select(l => WebUtility.HtmlDecode(l).Trim())
            .Where(l => l.Length > 0)
            .ToList();

        string? from = null, label = null, date = null;
        for (var i = 0; i + 1 < lines.Count; i++)
        {
            var key = lines[i].ToUpperInvariant();
            var value = lines[i + 1];
            if (value.Length > 80)
            {
                continue;
            }

            if (from is null && (key == "FROM" || key == "HOMETOWN"))
            {
                from = value;
            }
            else if (date is null && (key == "BORN" || key == "FORMED"))
            {
                label = key == "BORN" ? "Born" : "Formed";
                date = NormalizeDate(value);
            }
        }

        if (from is null || date is null)
        {
            PageFacts.FillFromJson(html, ref from, ref label, ref date);
        }

        return from is null && date is null ? null : new ArtistFacts(from, label, date);
    }

    /// <summary>Formats dates as "24 June 1992". Anything that isn't a full date is kept as written.</summary>
    public static string NormalizeDate(string raw)
    {
        return DateTime.TryParse(
            raw,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out var d)
            ? d.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)
            : raw.Trim();
    }

    public static string? ExtractDescription(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        var m = Regex.Match(
            html,
            "<script[^>]*id=\"serialized-server-data\"[^>]*>(.*?)</script>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!m.Success)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(m.Groups[1].Value);
            var raw = Walk(doc.RootElement);
            return raw is null ? null : Clean(raw);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Artist bio: looks for fields that are specifically the bio first (artistBio, then the "About" modal text),
    /// so a release blurb elsewhere on the artist page is not mistaken for it.
    /// </summary>
    public static string? ExtractArtistBio(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        using var doc = PageFacts.ParseServerData(html);
        if (doc is null)
        {
            return null;
        }

        var raw = FindString(doc.RootElement, n => n is "artistBio" or "bio" or "biography", 40)
                  ?? FindString(doc.RootElement, n => n == "paragraphText", 60);
        return raw is null ? null : Clean(raw);
    }

    private static string? FindString(JsonElement e, Func<string, bool> nameMatches, int minLength)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String && nameMatches(p.Name))
                    {
                        var s = p.Value.GetString();
                        if (s is not null && s.Length >= minLength)
                        {
                            return s;
                        }
                    }
                    else
                    {
                        var inner = FindString(p.Value, nameMatches, minLength);
                        if (inner is not null)
                        {
                            return inner;
                        }
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    var inner = FindString(item, nameMatches, minLength);
                    if (inner is not null)
                    {
                        return inner;
                    }
                }

                break;
        }

        return null;
    }

    /// <summary>
    /// Last-resort extraction that doesn't depend on Apple's field names: takes the first long, sentence-like
    /// passage in the page data that mentions the album (or, failing that, the artist) by name.
    /// </summary>
    public static string? ExtractProseDescription(string? html, string? albumName, string? artistName)
    {
        if (string.IsNullOrEmpty(html))
        {
            return null;
        }

        using var doc = PageFacts.ParseServerData(html);
        if (doc is null)
        {
            return null;
        }

        var strings = new List<(string Key, string Text)>();
        CollectStrings(doc.RootElement, null, strings, 200);
        var prose = strings.Where(s => IsProse(s.Text)).Select(s => s.Text).ToList();
        if (prose.Count == 0)
        {
            return null;
        }

        var album = TextUtil.CleanSearchTerm(albumName);
        var artist = artistName?.Trim() ?? string.Empty;

        string? pick = null;
        if (album.Length > 0)
        {
            pick = prose.FirstOrDefault(t => t.Contains(album, StringComparison.OrdinalIgnoreCase));
        }

        if (pick is null && artist.Length > 0)
        {
            pick = prose.FirstOrDefault(t => t.Contains(artist, StringComparison.OrdinalIgnoreCase));
        }

        return pick is null ? null : Clean(pick);
    }

    /// <summary>Lists the long text fields on a page (field name, length, start), for the log when nothing was found.</summary>
    public static string DescribeLongStrings(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return "no page";
        }

        using var doc = PageFacts.ParseServerData(html);
        if (doc is null)
        {
            return "no page data";
        }

        var strings = new List<(string Key, string Text)>();
        CollectStrings(doc.RootElement, null, strings, 120);
        if (strings.Count == 0)
        {
            return "no long text fields";
        }

        return string.Join(
            " | ",
            strings.Take(6).Select(s =>
            {
                var preview = s.Text.Length > 40 ? s.Text[..40] : s.Text;
                return $"{s.Key ?? "?"}[{s.Text.Length}] \"{preview.Replace('\n', ' ')}\"";
            }));
    }

    private static bool IsProse(string s)
    {
        var t = s.TrimStart();
        return s.Length >= 200
               && s.Count(c => c == ' ') >= 25
               && !t.StartsWith("http", StringComparison.OrdinalIgnoreCase)
               && !t.StartsWith('{')
               && !t.StartsWith('[');
    }

    private static void CollectStrings(JsonElement e, string? key, List<(string Key, string Text)> list, int minLength)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.String:
                var s = e.GetString();
                if (s is not null && s.Length >= minLength)
                {
                    list.Add((key ?? "?", s));
                }

                break;
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    CollectStrings(p.Value, p.Name, list, minLength);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    CollectStrings(item, key, list, minLength);
                }

                break;
        }
    }

    private static string? Walk(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name is "editorialNotes" or "description" && p.Value.ValueKind == JsonValueKind.Object)
                    {
                        var s = Pick(p.Value, "standard") ?? Pick(p.Value, "short");
                        if (s is { Length: > 40 })
                        {
                            return s;
                        }
                    }
                    else if (p.Name is "artistBio" or "bio" && p.Value.ValueKind == JsonValueKind.String)
                    {
                        var s = p.Value.GetString();
                        if (s is { Length: > 40 })
                        {
                            return s;
                        }
                    }
                    else if (p.Name == "paragraphText" && p.Value.ValueKind == JsonValueKind.String)
                    {
                        var s = p.Value.GetString();
                        if (s is { Length: > 80 })
                        {
                            return s;
                        }
                    }

                    var inner = Walk(p.Value);
                    if (inner is not null)
                    {
                        return inner;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    var inner = Walk(item);
                    if (inner is not null)
                    {
                        return inner;
                    }
                }

                break;
        }

        return null;
    }

    private static string? Pick(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Clean(string s)
    {
        s = Regex.Replace(s, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</p\s*>", "\n\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, "<[^>]+>", string.Empty);
        return WebUtility.HtmlDecode(s).Trim();
    }
}
