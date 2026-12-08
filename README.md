# Anime Calendar (Jellyfin plugin)

A weekly anime airing schedule page, styled as a timeline, fed by AniList.
Times are rendered in each viewer's own timezone.

## Install from repository (recommended)
1. Dashboard -> Plugins -> Repositories (Catalog -> gear icon on 10.11+) -> add:
   - Name: `Anime Calendar`
   - URL: `https://raw.githubusercontent.com/Loneliyzzz/Jellyfin-AnimeCalendar/main/manifest.json`
2. Catalog -> Anime Calendar -> Install, then restart Jellyfin.

Requires Jellyfin 12.x.

## Releasing a new version
GitHub -> Actions -> Release -> Run workflow, enter a version like `1.0.1.0`.
The workflow builds the DLL, publishes a GitHub release with the zip, and adds the
version (with its MD5 checksum) to `manifest.json`. Run `git pull` afterwards, since
the workflow commits that manifest change to `main`.

## Build manually
    dotnet publish Jellyfin.Plugin.AnimeCalendar -c Release -o out

Copy `out/Jellyfin.Plugin.AnimeCalendar.dll` into a new folder under your Jellyfin
`plugins/` directory (e.g. `plugins/AnimeCalendar_1.0.0.0/`), make sure the folder is
owned by the jellyfin user, then restart Jellyfin.

## Use
1. Check the page loads: `http://<your-server>:8096/AnimeCalendar/Calendar`
2. Dashboard -> Plugins -> Anime Calendar to set the heading, accent colour and cache.
3. Add a Custom Tab whose content is:

       <style>
         #customTab_1 iframe { width: 100%; height: calc(100vh - 7em); border: 0; }
       </style>
       <div>
         <iframe src="/AnimeCalendar/Calendar"></iframe>
       </div>

   Change `customTab_1` to match the tab's index (the first tab is 0).

### Clicking a show
With Anime Upcoming installed and its home script loaded (see its README), clicking a show
on the calendar - or on the Upcoming Anime row - opens its Jellyfin page if it's in your
library, and otherwise the Discover detail panel (trailer, cast, request). On touch screens a
tap shows the trailer first; its **Watch** / **Details** button does the same. Without Anime
Upcoming, cards link to AniList.

## Home screen row (Home Screen Sections)
With [Home Screen Sections](https://github.com/IAmParadox27/jellyfin-plugin-home-sections)
installed, the plugin registers an **Upcoming Anime** row: the next episode of each show airing
in the coming days, straight from AniList, using the same filters as the calendar (adult titles,
minimum score, minimum popularity). It is drawn with HSS's own upcoming cards.

1. Restart Jellyfin after installing (the row registers at startup).
2. Home menu -> Modular Home -> tick "Upcoming Anime". To replace HSS's Sonarr-fed row,
   untick "Upcoming Shows".
3. Row title, days ahead and maximum cards are in the plugin settings.

## Notes
- The whole week is fetched in one go and filtered client-side, so switching days
  costs nothing. Changing week triggers one fetch.
- AniList is currently rate limited to 30 requests/minute across all viewers, which is
  why the week is cached server-side (default 60 minutes).
- Endpoints are anonymous because a Custom Tab iframe carries no Jellyfin token. They
  relay public AniList data only and never touch the library.
