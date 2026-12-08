using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>
/// Serves the calendar page and proxies AniList.
///
/// Anonymous on purpose: the page is loaded in a Custom Tab iframe, which carries no
/// Jellyfin token. Nothing here reads the library or the user - it relays public AniList data.
/// </summary>
[ApiController]
[Route("AnimeCalendar")]
[AllowAnonymous]
public class CalendarController : ControllerBase
{
    public CalendarController(ILogger<CalendarController> logger)
    {
        AniListSchedule.Logger ??= logger;
    }

    [HttpGet("Calendar")]
    [Produces(MediaTypeNames.Text.Html)]
    public ActionResult GetPage()
    {
        Assembly assembly = typeof(CalendarController).Assembly;
        string resource = $"{typeof(Plugin).Namespace}.Configuration.calendarPage.html";

        using Stream? stream = assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            return NotFound();
        }

        using StreamReader reader = new(stream);
        string html = reader.ReadToEnd();

        // Hand the admin's settings to the page without a second round trip.
        PluginConfiguration cfg = Plugin.Instance.Configuration;
        string settings = JsonSerializer.Serialize(new
        {
            title = cfg.PageTitle,
            subtitle = cfg.PageSubtitle,
            accent = cfg.Accent
        });

        html = html.Replace("/*{{SETTINGS}}*/null", settings);
        return Content(html, MediaTypeNames.Text.Html);
    }

    /// <summary>
    /// One week of airings. The page sends the window as unix seconds, worked out from the
    /// viewer's own clock, so the days line up with their timezone rather than the server's.
    /// </summary>
    [HttpGet("CalendarData")]
    [Produces(MediaTypeNames.Application.Json)]
    public async Task<ActionResult> GetData(
        [FromQuery] long start,
        [FromQuery] long end,
        CancellationToken cancellationToken)
    {
        if (start <= 0 || end <= start || end - start > 60 * 60 * 24 * 14)
        {
            return BadRequest("Invalid window.");
        }

        string json = await AniListSchedule
            .GetWeekAsync(start, end, Plugin.Instance.Configuration, cancellationToken)
            .ConfigureAwait(false);

        return Content(json, MediaTypeNames.Application.Json);
    }
}
