# MapParty14

<img align="right" src="images/icon.png" width="96" alt="MapParty14 treasure map and chest">

A treasure map tracker for FFXIV parties: every map dug up, whose it most likely was, its portal and dungeon run
stage by stage, with rates, loot, history and your Treasure Hunt achievements. A rewrite of Map Party Assist.

`/mparty14` · Dalamud API 15 · .NET 10

## Install

In `/xlsettings` → **Experimental → Custom Plugin Repositories**, add
`https://raw.githubusercontent.com/priestkos/PlogonYes/main/pluginmaster.json`, enable it and save.
Install **MapParty14** in `/xlplugins`, then open `/mparty14`.

## Screenshots

These are labelled mock-ups with example data, not in-game captures.

| Settings · Choose which links to keep | Tracker · Check whose maps produced portals |
| --- | --- |
| ![Tracking settings](docs/screenshots/01-settings.png) | ![Party and inferred map owners](docs/screenshots/02-tracker.png) |
| **Run · Compare rates and sample sizes** | **History · Copy a recap or export the night** |
| ![Run card](docs/screenshots/03-run.png) | ![History and recap menu](docs/screenshots/04-history.png) |

## Mock-up video

[Watch the 15-second walkthrough](https://github.com/priestkos/MapParty14/raw/refs/heads/main/docs/videos/mockup-walkthrough.mp4) · H.264, 1280×720 · [GIF preview](docs/videos/mockup-walkthrough.gif)

The gold **Mock-up** label stays on throughout. Follow one map night from tracking settings to the party recap.

![MapParty14 walkthrough](docs/videos/mockup-walkthrough.gif)

## What it does

- **Records each map as its coffer is found** — the game's "You discover a treasure coffer!" line starts a map
  night on its own, and every coffer after it is one map. A portal that appears is tied to that map along with the
  dungeon it leads to, and the run that follows is tied to both.
- **Works out whose map it was** — from where you stand when the coffer appears, matched against the map links your
  party posted (the nearest within 25 y). These owners are marked with `*` as inferred. Your own map is recognised
  from the game's own record of your deciphered map, or from its "crumbles into dust" line.
- **Names the map's grade** — from the dig spot. When two grades share a spot (Ophiotauroskin and Conceivably
  Special share all 8 of theirs in Elpis), it shows both instead of guessing; you can set the grade by hand.
- **Follows the dungeon** — doors, roulette and slots: the gate opened, each summon and its tier, saves, abominations,
  fever dreams, the stage reached, whether the run was cleared or ended early, and the gil you got.
- **Tonight's party** — each member's maps and portals, players who left still listed, and an "owner unknown" row.
  Each member's posted link opens the game map with the flag on a click. Links in your zone show yellow and the
  closest one orange. There is a "Map links by zone" table, docked or in its own window.
- **Route** — the posted links in the best order, **fastest** or **least gil**. Each leg is the better of flying on
  from where you are or teleporting to any attuned aetheryte in that zone, including a closer one in your own zone.
  A leg's cost is its fare from the zone you leave, the 5 s cast, your loading screen, and the flight from the
  aetheryte at your speed. With up to 12 links every order is compared. Fares come from your Teleport window for
  this zone, and from the game's fee formula (ported from KosHome's Aetherpath) for every later leg, exact once it
  has matched every price in that window. Your speed and loading screen are measured from your own play.
- **MappingTheRealm previews** (Tracker → Route, off by default). With MappingTheRealm 2.0.0.0, MapParty14 can
  query the estimated time, gil and travel modes from your position to each candidate first stop. Mesh distances
  refine direct legs on the current map. Other legs use standalone estimates. A Teleport button appears for
  identified destinations and only acts on click. MapParty14 never asks MappingTheRealm to move you.
- **Run card** — maps opened, portals, portal rate, final rooms, final-room and clear rates with their sample
  (`48 % (99/205)`). Timeworn Thief's Maps get their own card. Shown for tonight and for all time.
- **Stats** — Map Party Assist's four views: duty progress (per stage, from all runs or from the stage before, runs
  since the last clear, clear sequence, wipes, summons), loot (on the loot list vs obtained, yours, NQ/HQ, optional
  market value), maps and runs (paged, editable). A data-quality list catches unknown owners, unsure grades and runs
  with no map. Filters cover time, duty, zone, owner, party member, solo, full clears, loot, deleted and this
  character only.
- **History and export** — every night kept. CSV of sessions, maps, runs, checkpoints, loot and members, or one JSON
  file. Each night's recap can be copied as text or as a Markdown table, along with a loot-value split.
- **Achievements** — the 99 Treasure Hunt achievements, done or not from the game's own list. MapParty14's own count
  starts the day it was installed.
- **Inside a dungeon** — a small strip: the stage you are on, the last summon, and how often your earlier runs got
  past this stage.

### What it is not meant to do

- **It does not play for you.** It never moves you, digs, opens coffers, picks doors, rolls on loot or teleports on
  its own; the Teleport button is the only travel, and only on a click.
- **It does not post to chat unless you turn it on.** The two party-chat buttons (announce a member's link, post
  your map) are off by default. When on, a line goes out only when you press one of them: party chat only, one line
  at a time, 2 s apart.
- **It does not guess past the evidence.** An inferred owner or grade is marked as such, and a spot shared by two
  grades shows both.
- **It does not predict doors or summons.** The dungeon strip shows your own history only.
- **It does not share your data.** Everything stays in a local database. The only network call is the optional
  market-price lookup, which is off by default.

## How it works

Map and dungeon events use LogMessage IDs and parameters rather than translated chat text. Item quantities still
depend on the client's loot messages.

| Event | LogMessage | Parameter used |
| --- | --- | --- |
| coffer / portal found | 3759 | 0 coffer, 1 portal |
| portal appeared | 3770 | the dungeon (InstanceContent) |
| gate opened | 6998, 9365 | the chamber |
| stage beaten | 3777, 3800, 9360, 9366, 11270 | beaten or retreated |
| summon | 9352, 9353, 11269 | tier and monster |
| run over | 9354, 9355, 1534 | — |
| gil, currency, loot list | 1258, 2164, 1254 | amount, item |

The templates come from the installed client's LogMessage sheet. The doors and slots ids are the ones Map Party
Assist's source names. Item loot lines come from chat: the item from its link, the count from the number beside it.
Your own map comes from the game's EventItemManager, a direct read with no hook. There are no hooks and no
signatures of MapParty14's own. Flag, chat, teleport and the teleport list use maintained FFXIVClientStructs
functions. The history lives in SQLite (`history.db` in the plugin's config folder). An older file is copied to
`history.v1.bak.db` before its schema is upgraded.

## Commands

| Command | Effect |
| --- | --- |
| `/mparty14` | open or close the window |
| `/mparty14 probe on` · `off` · `probe` | start, stop or toggle the event probe (a local JSONL file) |

## Settings

- **Tracking** — automatic recording on or off. How long a map night may sit idle before it ends (default 2 h).
  Links only from party members, keep a player's first link, clear a link once its map is recorded, highlights, a
  second click to end the night, where the zone table sits, and which chat channels count for links.
- **Party chat, notices, prices** — the two chat buttons and their messages (placeholders `<name>`, `<firstname>`,
  `<fullname>`; `<flag>` is the game's). A toast or Echo line when a party member posts a link in your zone. The
  dungeon strip. What a coffer near you holds. Market prices from Universalis.
- **Window and probe** — frosted window, start the probe when the plugin loads.

## Build

Requires the .NET 10 SDK and the Dalamud dev distribution
(`%APPDATA%\XIVLauncher\addon\Hooks\dev`, or `DALAMUD_HOME`). Clone with `--recurse-submodules` (KosLib).

```
dotnet build -c Debug      # load bin/Debug/MapParty14.dll as a dev plugin
dotnet build -c Release    # zip in bin/Release/MapParty14/latest.zip
```

## Install (dev plugin)

1. `/xlsettings` → Experimental → Dev Plugin Locations → add `bin\Release\MapParty14.dll` (the SQLite libraries
   and `runtimes\` must stay beside it).
2. `/xlplugins` → Dev Tools → enable **MapParty14**.
3. `/mparty14` opens the window.

## Tests

The pure core (`Core/`) runs with no game and no Dalamud. The tests replay one real map night, anonymised to ids,
parameters, zones and link positions: 3 maps, 2 portals to the Shifting Gymnasion Agonon, run 1 devoured at stage 4,
run 2 cleared, and 148,960 gil. They also cover the stage rules of all three dungeon shapes, owner and grade
inference on the real link positions, schema migration and its backup, stats, filters, loot, exports, the chat guard
and the outbox. The teleport fee formula is checked against the 24 destinations (34 aetherytes) the official forum
priced from Costa del Sol. The route is checked against every possible order on 150 random map nights, for both
goals.

```
dotnet test MapParty14.Tests -c Release    # 194 tests
```

## Security

The history database, exports and probe files stay in the plugin's config folder. Probe files hold the names of the
players in the lines they record. Market prices, when switched on, send item ids and your data centre's name to
universalis.app and nothing else. MapParty14 stores no key or token.

## Limits

- Not verified in game beyond one English map night in Elpis and the Shifting Gymnasion Agonon (2026-12-21). Doors,
  slots, "crumbles into dust", fever dreams and the non-English loot counts come from the client's sheets and Map
  Party Assist's source, not from a live run.
- The owner is inferred unless the map was yours. Someone who digs without posting a link gets "owner unknown" until
  you give the map to them.
- What the game reports for "your map" while you hold none is unverified. MapParty14 reads grade 0 as "no map".
- Gil is only ever your own: the game gives each player their share, and other players' gil is not shown. The split
  covers item value only.
- Gil the duty awards for a challenge-log entry completed inside a run counts toward that run.
- Standalone legs use straight lines and omit mounting, aethernet, walking through zone exits and Return.
  Previews require a unique dig-spot height within 5 yalms and cover up to 12 posted links. Missing results,
  timeouts and incompatible providers fall back to standalone estimates. A failed preview is not proof that a
  stop is unreachable. Simulation and mesh queries have not been verified in game.
- Until you have ridden for about half a minute, the route assumes running speed (6 y/s). Until your first loading
  screen, it counts loading screens as 0 s. Both are then measured from your play and kept between sessions.
- The fee formula is checked against your Teleport window each time it is read. When it doesn't match (or nothing
  in the window is at full price), fares from other zones are marked `~` as estimates. The live fare read, the
  speed and loading-screen measurements and the Teleport button are not verified in game yet.
- Universalis fields `averagePriceNQ` / `averagePriceHQ` are used as the unit price. What they average is
  Universalis's definition.

## Layout

```
Plugin.cs                plugin entry, lookups, chat/flag/teleport actions, prices
Configuration.cs         settings
MainWindow*.cs           Tracker, Run, Stats, History, Achievements, Probe, Settings tabs
ZoneWindow.cs            undocked "Map links by zone"
DutyStripWindow.cs       the strip inside a treasure dungeon
Game/TrackerHost.cs      game events → tracker (listen-only)
Game/GameActions.cs      flag, party chat, teleport (button presses only)
Game/TravelReads.cs      the teleport list, free destination, fee discounts, fee sheets (read-only)
Game/PriceService.cs     Universalis (off by default)
Game/GameReads.cs        read-only game state; Game/ProbeRecorder.cs the probe
Core/                    pure logic: LogSignals, Tracker, MapLinks, HistoryStore, RunStats, Route, TeleportFee,
                         TravelMeter, ChatOut, Stats/
MapParty14.Tests/        xUnit tests and the anonymised night fixture
THIRD-PARTY-NOTICES.md   Map Party Assist (MIT) and KosLib (AGPL-3.0)
```
