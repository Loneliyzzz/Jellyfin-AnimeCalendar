using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Data.Enums;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>HSS deserialises its section payload into whatever type the results method declares.</summary>
public class UpcomingSectionPayload
{
    public Guid UserId { get; set; }

    public string? AdditionalData { get; set; }
}

/// <summary>
/// Results for the "Upcoming Anime" home row. Called by Home Screen Sections via reflection, so it
/// needs a public parameterless constructor. Uses the calendar's AniList fetch, so the row shares its
/// cache and its filters (adult titles, minimum score, minimum popularity).
///
/// The items imitate HSS's own Sonarr upcoming items (Type Episode plus the EpisodeInfo, FormattedDate
/// and SonarrPoster provider ids), which is what its upcoming-card renderer reads.
/// </summary>
public class UpcomingAnimeSection
{
    public static ILogger? Logger { get; set; }

    public QueryResult<BaseItemDto> GetResults(UpcomingSectionPayload payload)
    {
        List<BaseItemDto> items = new();

        try
        {
            PluginConfiguration cfg = Plugin.Instance.Configuration;
            int days = Math.Clamp(cfg.UpcomingDays, 1, 14);
            int max = Math.Clamp(cfg.UpcomingMaxItems, 1, 50);

            // Window starts at the top of the hour so the cache key holds for the hour, instead of
            // changing (and refetching from AniList) on every home page load.
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long start = now - (now % 3600);
            long end = start + (days * 86400L);

            string json = AniListSchedule.GetWeekAsync(start, end, cfg, CancellationToken.None).GetAwaiter().GetResult();
            using JsonDocument doc = JsonDocument.Parse(json);

            (string format, string delimiter) = HssDateFormat();

            // One card per show: its next episode. The fetch is sorted by airing time, so the first
            // occurrence of a show is its next one.
            HashSet<int> seen = new();
            foreach (JsonElement entry in doc.RootElement.EnumerateArray())
            {
                if (items.Count >= max)
                {
                    break;
                }

                long airingAt = Long(entry, "airingAt");
                if (airingAt <= now || !entry.TryGetProperty("media", out JsonElement media) || media.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                int mediaId = Int(media, "id") ?? 0;
                if (mediaId == 0 || !seen.Add(mediaId))
                {
                    continue;
                }

                items.Add(ToDto(entry, media, mediaId, airingAt, format, delimiter));
            }
        }
        catch (Exception ex)
        {
            Logger?.LogError(ex, "Anime Calendar: failed to build the Upcoming Anime section.");
        }

        return new QueryResult<BaseItemDto>
        {
            Items = items,
            StartIndex = 0,
            TotalRecordCount = items.Count
        };
    }

    private static BaseItemDto ToDto(JsonElement entry, JsonElement media, int mediaId, long airingAt, string format, string delimiter)
    {
        string title = Title(media);
        int episode = Int(entry, "episode") ?? 0;
        int? total = Int(media, "episodes");
        DateTime airUtc = DateTimeOffset.FromUnixTimeSeconds(airingAt).UtcDateTime;

        // AniList has no season numbers or episode titles, so: "Episode 7 of 12", or a premiere/finale.
        string episodeInfo = episode == 1
            ? "Episode 1 - Premiere"
            : total is int t && t > 0 && episode == t
                ? $"Episode {episode} - Finale"
                : total is int n && n > 0 ? $"Episode {episode} of {n}" : $"Episode {episode}";

        string poster = string.Empty;
        if (media.TryGetProperty("coverImage", out JsonElement cover) && cover.ValueKind == JsonValueKind.Object)
        {
            poster = Str(cover, "extraLarge") ?? Str(cover, "large") ?? string.Empty;
        }

        Dictionary<string, string> providerIds = new()
        {
            ["AniList"] = mediaId.ToString(CultureInfo.InvariantCulture),
            ["EpisodeInfo"] = episodeInfo,
            ["FormattedDate"] = Countdown(airUtc, format, delimiter)
        };

        if (poster.Length > 0)
        {
            // The fragment tells Anime Upcoming's home script which show a card is, so a click can open
            // its detail panel (HSS's upcoming cards render no item data). Browsers ignore it when
            // loading the image.
            providerIds["SonarrPoster"] = poster + "#au&id=" + mediaId.ToString(CultureInfo.InvariantCulture);
        }

        return new BaseItemDto
        {
            // Stable per airing, so the home screen doesn't see "new" items on every load.
            Id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes($"anime-calendar-upcoming-{mediaId}-{episode}"))),
            Name = title,
            SeriesName = title,
            Type = BaseItemKind.Episode,
            IndexNumber = episode,
            PremiereDate = airUtc,
            ProviderIds = providerIds
        };
    }

    /// <summary>The same countdown text as HSS's own upcoming rows ("Today!", "3 Days", "1 Week, 2 Days").</summary>
    private static string Countdown(DateTime airUtc, string format, string delimiter)
    {
        DateTime local = airUtc.ToLocalTime();
        int totalDays = (local.Date - DateTime.Now.Date).Days;

        string text = totalDays switch
        {
            <= 0 => "Today!",
            < 7 => $"{totalDays} {(totalDays == 1 ? "Day" : "Days")}",
            < 30 => Units(totalDays / 7, totalDays % 7, "Week", "Day"),
            < 365 => Units(totalDays / 30, (totalDays % 30) / 7, "Month", "Week"),
            _ => Units(totalDays / 365, (totalDays % 365) / 30, "Year", "Month")
        };

        return $"{text} - {FormatDate(local, format, delimiter)}";
    }

    private static string Units(int a, int b, string unitA, string unitB)
    {
        string first = $"{a} {(a == 1 ? unitA : unitA + "s")}";
        return b > 0 ? $"{first}, {b} {(b == 1 ? unitB : unitB + "s")}" : first;
    }

    private static string FormatDate(DateTime date, string format, string d) => format.ToUpperInvariant() switch
    {
        "DD/MM/YYYY" => date.ToString($"dd'{d}'MM'{d}'yyyy", CultureInfo.InvariantCulture),
        "MM/DD/YYYY" => date.ToString($"MM'{d}'dd'{d}'yyyy", CultureInfo.InvariantCulture),
        "DD/MM" => date.ToString($"dd'{d}'MM", CultureInfo.InvariantCulture),
        "MM/DD" => date.ToString($"MM'{d}'dd", CultureInfo.InvariantCulture),
        _ => date.ToString($"yyyy'{d}'MM'{d}'dd", CultureInfo.InvariantCulture)
    };

    /// <summary>Use the date format the admin picked in HSS, so this row matches the others.</summary>
    private static (string Format, string Delimiter) HssDateFormat()
    {
        try
        {
            Type? pluginType = AssemblyLoadContext.All
                .SelectMany(c => c.Assemblies)
                .FirstOrDefault(a => a.FullName?.Contains(".HomeScreenSections") ?? false)?
                .GetType("Jellyfin.Plugin.HomeScreenSections.HomeScreenSectionsPlugin");

            object? instance = pluginType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            object? config = instance?.GetType().GetProperty("Configuration")?.GetValue(instance);
            string? format = config?.GetType().GetProperty("DateFormat")?.GetValue(config) as string;
            string? delimiter = config?.GetType().GetProperty("DateDelimiter")?.GetValue(config) as string;

            return (string.IsNullOrEmpty(format) ? "YYYY/MM/DD" : format, delimiter ?? "/");
        }
        catch (Exception)
        {
            return ("YYYY/MM/DD", "/");
        }
    }

    private static string Title(JsonElement media)
    {
        if (media.TryGetProperty("title", out JsonElement t) && t.ValueKind == JsonValueKind.Object)
        {
            return Str(t, "english") ?? Str(t, "romaji") ?? Str(t, "native") ?? "Untitled";
        }

        return "Untitled";
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
}
