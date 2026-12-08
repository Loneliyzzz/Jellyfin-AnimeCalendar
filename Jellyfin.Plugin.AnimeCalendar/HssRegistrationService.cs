using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>
/// Registers the "Upcoming Anime" row with Home Screen Sections once the server has started.
/// </summary>
public sealed class HssRegistrationService : IHostedService
{
    /// <summary>
    /// The section id. It must start with "Upcoming": HSS's frontend draws any section whose id
    /// starts with that using its own upcoming-card layout (poster, UPCOMING badge, episode line,
    /// countdown), the same as its Sonarr-fed "Upcoming Shows" row.
    /// </summary>
    public const string SectionId = "UpcomingAnime";

    private readonly ILogger<HssRegistrationService> _log;
    private CancellationTokenSource? _cts;

    public HssRegistrationService(ILogger<HssRegistrationService> log)
    {
        _log = log;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        AniListSchedule.Logger ??= _log;
        UpcomingAnimeSection.Logger = _log;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RegisterLoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _cts?.Cancel();
        return Task.CompletedTask;
    }

    // HSS may load after this plugin, so retry for a minute before giving up.
    private async Task RegisterLoopAsync(CancellationToken ct)
    {
        for (int i = 0; i < 12 && !ct.IsCancellationRequested; i++)
        {
            try
            {
                if (TryRegister())
                {
                    _log.LogInformation("Anime Calendar: 'Upcoming Anime' section registered with Home Screen Sections.");
                    return;
                }
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Anime Calendar: registration with Home Screen Sections failed.");
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        _log.LogInformation("Anime Calendar: Home Screen Sections not found, so the home screen row is not available.");
    }

    private bool TryRegister()
    {
        Assembly? hss = AssemblyLoadContext.All
            .SelectMany(c => c.Assemblies)
            .FirstOrDefault(a => a.FullName?.Contains(".HomeScreenSections") ?? false);

        MethodInfo? register = hss?
            .GetType("Jellyfin.Plugin.HomeScreenSections.PluginInterface")?
            .GetMethod("RegisterSection");

        if (register == null)
        {
            return false;
        }

        Type resultsType = typeof(UpcomingAnimeSection);
        string json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["id"] = SectionId,
            ["displayText"] = Plugin.Instance.Configuration.UpcomingSectionTitle,
            ["limit"] = 1,
            // "route" is left out: an empty route makes the HSS frontend throw and abort the home page.
            ["additionalData"] = string.Empty,
            ["resultsAssembly"] = resultsType.Assembly.FullName,
            ["resultsClass"] = resultsType.FullName,
            ["resultsMethod"] = nameof(UpcomingAnimeSection.GetResults)
        });

        // RegisterSection takes HSS's own Newtonsoft JObject; build it through that exact type so we
        // never depend on a copy of Newtonsoft from another load context.
        Type payloadType = register.GetParameters()[0].ParameterType;
        object? payload = payloadType.GetMethod("Parse", new[] { typeof(string) })?.Invoke(null, new object[] { json });
        if (payload == null)
        {
            _log.LogError("Anime Calendar: could not construct the Home Screen Sections payload.");
            return true; // don't retry forever
        }

        register.Invoke(null, new[] { payload });
        return true;
    }
}
