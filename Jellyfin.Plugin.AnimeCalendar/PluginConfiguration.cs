using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.AnimeCalendar;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>How long a fetched week is kept before AniList is asked again.</summary>
    public int CacheMinutes { get; set; } = 60;

    /// <summary>Heading shown at the top of the page.</summary>
    public string PageTitle { get; set; } = "Weekly Schedule";

    /// <summary>Line under the heading. Empty hides it.</summary>
    public string PageSubtitle { get; set; } = "Keep track of your favorite anime airing times";

    /// <summary>Accent colour used for the selected day and highlights.</summary>
    public string Accent { get; set; } = "#3db4f2";

    /// <summary>Leave on unless you want adult titles listed.</summary>
    public bool HideAdult { get; set; } = true;

    /// <summary>Minimum AniList average score (0-100). 0 = no limit. Unscored shows pass.</summary>
    public int MinScore { get; set; }

    /// <summary>Minimum AniList popularity (members with it on their list). 0 = no limit.</summary>
    public int MinPopularity { get; set; }

    /// <summary>Title of the Home Screen Sections row. Applies after a restart.</summary>
    public string UpcomingSectionTitle { get; set; } = "Upcoming Anime";

    /// <summary>How many days ahead the home row looks (1-14).</summary>
    public int UpcomingDays { get; set; } = 7;

    /// <summary>Most cards in the home row (one per show).</summary>
    public int UpcomingMaxItems { get; set; } = 16;
}
