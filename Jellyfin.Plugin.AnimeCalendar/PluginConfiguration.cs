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
}
