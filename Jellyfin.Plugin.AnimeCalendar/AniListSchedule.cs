using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>
/// Fetches a week of AniList airing schedules. Runs server-side and caches, because
/// AniList's API is currently degraded to 30 requests a minute, shared by every viewer.
/// </summary>
public static class AniListSchedule
{
    private const string Endpoint = "https://graphql.anilist.co";
    private const int PerPage = 50;     // AniList's maximum
    private const int MaxPages = 10;    // a busy week is ~300 entries

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, (DateTime When, string Json)> Cache = new();

    public static ILogger? Logger { get; set; }

    private const string Query = @"
query ($start: Int, $end: Int, $page: Int, $perPage: Int) {
  Page(page: $page, perPage: $perPage) {
    pageInfo { currentPage hasNextPage }
    airingSchedules(airingAt_greater: $start, airingAt_lesser: $end, sort: TIME) {
      id
      episode
      airingAt
      media {
        id
        siteUrl
        isAdult
        format
        episodes
        status
        averageScore
        popularity
        genres
        description(asHtml: false)
        title { romaji english native }
        coverImage { large extraLarge color }
        trailer { id site thumbnail }
      }
    }
  }
}";

    /// <summary>Returns a JSON array of flattened entries for the window, newest cache first.</summary>
    public static async Task<string> GetWeekAsync(long start, long end, PluginConfiguration cfg, CancellationToken ct)
    {
        string key = $"{start}:{end}:{cfg.HideAdult}:{cfg.MinScore}:{cfg.MinPopularity}";

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TimeSpan ttl = TimeSpan.FromMinutes(Math.Max(5, cfg.CacheMinutes));
            if (Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.When < ttl)
            {
                return hit.Json;
            }

            List<JsonElement> entries = new();
            using MemoryStream buffer = new();

            for (int page = 1; page <= MaxPages; page++)
            {
                ct.ThrowIfCancellationRequested();

                string body = JsonSerializer.Serialize(new
                {
                    query = Query,
                    variables = new { start, end, page, perPage = PerPage }
                });

                using HttpRequestMessage req = new(HttpMethod.Post, Endpoint)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };

                using HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

                if (!resp.IsSuccessStatusCode)
                {
                    Logger?.LogWarning("Anime Calendar: AniList returned HTTP {Code} on page {Page}.", (int)resp.StatusCode, page);
                    break;
                }

                using JsonDocument doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("data", out JsonElement data) ||
                    !data.TryGetProperty("Page", out JsonElement pageEl))
                {
                    Logger?.LogWarning("Anime Calendar: unexpected AniList response shape.");
                    break;
                }

                if (pageEl.TryGetProperty("airingSchedules", out JsonElement list) &&
                    list.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement entry in list.EnumerateArray())
                    {
                        if (cfg.HideAdult && IsAdult(entry)) { continue; }
                        if (!Passes(entry, cfg)) { continue; }
                        entries.Add(entry.Clone());
                    }
                }

                bool more = pageEl.TryGetProperty("pageInfo", out JsonElement info) &&
                            info.TryGetProperty("hasNextPage", out JsonElement next) &&
                            next.ValueKind == JsonValueKind.True;
                if (!more) { break; }
            }

            string result = Serialize(entries);

            if (Cache.Count > 40)
            {
                foreach (string old in Cache.OrderBy(k => k.Value.When).Take(20).Select(k => k.Key).ToList())
                {
                    Cache.Remove(old);
                }
            }

            Cache[key] = (DateTime.UtcNow, result);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Logger?.LogWarning(ex, "Anime Calendar: AniList request failed.");
            return Cache.TryGetValue(key, out var stale) ? stale.Json : "[]";
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool IsAdult(JsonElement entry) =>
        entry.TryGetProperty("media", out JsonElement media) &&
        media.TryGetProperty("isAdult", out JsonElement adult) &&
        adult.ValueKind == JsonValueKind.True;

    /// <summary>
    /// The admin's score/popularity floor. A show with no score yet (most premieres) passes the
    /// score check, so new shows aren't hidden for being new; it still needs the popularity.
    /// </summary>
    private static bool Passes(JsonElement entry, PluginConfiguration cfg)
    {
        if (cfg.MinScore <= 0 && cfg.MinPopularity <= 0)
        {
            return true;
        }

        if (!entry.TryGetProperty("media", out JsonElement media) || media.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (cfg.MinPopularity > 0)
        {
            int popularity = media.TryGetProperty("popularity", out JsonElement p) && p.ValueKind == JsonValueKind.Number
                ? p.GetInt32()
                : 0;
            if (popularity < cfg.MinPopularity)
            {
                return false;
            }
        }

        if (cfg.MinScore > 0 &&
            media.TryGetProperty("averageScore", out JsonElement s) && s.ValueKind == JsonValueKind.Number &&
            s.GetInt32() < cfg.MinScore)
        {
            return false;
        }

        return true;
    }

    private static string Serialize(List<JsonElement> entries)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartArray();
            foreach (JsonElement entry in entries)
            {
                entry.WriteTo(writer);
            }
            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
