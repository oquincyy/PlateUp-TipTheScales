# Tip The Scales

A host-only [PlateUp!](https://store.steampowered.com/app/1599600/PlateUp/) mod that pays tips for fast service and charges a fine for late food. It settles once per table, when the customers leave. It reads PlateUp's own hidden patience timer and uses the shared balance, money popups and end-of-day earnings screen. It does not change patience, customer counts or any game system. Guests do not need the mod. It works alongside KitchenLib, Patience Percent, Cleaning Bonus and other mods, and does not depend on any of them.

**Status: public test (0.4.x).** Bug reports and balance feedback are welcome. See [Reporting a problem](#reporting-a-problem).

## Install

- **Steam Workshop:** coming soon. The link will be added here once it's live.
- **From GitHub:** download `TipTheScales.dll` from the [releases page](https://github.com/oquincyy/PlateUp-TipTheScales/releases), put it in `PlateUp/Mods/TipTheScales/` (next to `PlateUp.exe`) and start the game. To uninstall, close the game and delete that folder.

Only the host needs it. Optionally install [PreferenceSystem](https://steamcommunity.com/sharedfiles/filedetails/?id=2949018507) to change the settings in-game. Without it, the defaults below apply.

Uninstalling is safe: the tip jar and streak live in memory only, and coins already paid or charged are part of your normal saved balance. The mod uses no reflection, file, network or process APIs. It only talks to the game's ECS and PreferenceSystem's public menu API.

## How a table is scored

| Service check | Qualifies when | Default tip |
| --- | --- | --- |
| Seating | The group is seated before the queue's patience bar starts shaking (50% or more left). If nobody had to wait at the door, it always qualifies. | 5% |
| Food | Every plate arrives before the bar starts shaking (50% or more left) | 10% |

"Shaking" is PlateUp's own warning: the bar shakes and flashes red once patience drops below 50%. The percentages are the same numbers the Patience Percent mod shows.

Only these two moments count. How long the group waits to order, or how long it eats, is not scored. A fast table with good seating earns 15% by default.

- **Streak.** A *fast table* is one where every plate arrives before the bar shakes. The streak bonus starts on the 3rd fast table in a row. That table adds the bonus once (default +2%), the 4th adds it twice, and so on, up to the max streak (default 6 tables, so at most +8%). A slower table or a new day resets the streak. The food tip must be on for streaks to count.
- **Cap.** A table's tips add up to at most 30% of its actual bill. The bill includes the party size and PlateUp's price changes.
- **Late food.** If any plate arrives below the late threshold (default 10% patience), the table pays a fine instead of a tip (default 5% of the bill).
- **Slowest plate counts.** When a course comes in several plates, the slowest one is scored. A fast later plate cannot hide an earlier late one.
- Walkouts are not scored, since the game already punishes them. Nothing is scored in practice mode or on a guest's machine.

## The tip jar

Most PlateUp courses are worth 1–10 coins (see [recipe values](docs/RECIPE-VALUES.md)), so a 15% tip on a 3-coin bill is less than one coin. The mod keeps the exact amount, in hundredths of a coin, in a tip jar that lasts for the day:

- Each table adds its exact tip or fine to the jar, then pays out (or charges) the whole coins in it. The leftover carries over to the next table.
- Small tips add up. Several 0.3-coin tips become coins over a few tables instead of rounding down to nothing.
- Small fines are fair. A 5% fine on a 2-coin bill is 0.1 coins, which the next good tables cover, rather than a full coin.
- Fines never take the wallet below zero. Debt the wallet couldn't cover is forgiven, and the jar empties at the start of each day.

Tips show the usual coin popup above the table. Fines come out of the balance quietly, because PlateUp's popup would show a double minus sign. Every settlement is also written to `Player.log`, for example:

```
[Tip The Scales] Day 3, party of 2: bill 12, seating 81%, food 74%, streak 3, rate +17% = +2.04, paid +2, jar +0.04, balance 140.
```

## End-of-day earnings

The **Tip The Scales** row shows the day's tips minus its fines. PlateUp counts it once in its normal earnings total. Guests without the mod see the same total, with these coins listed under **Table Bonuses**.

## Host settings

With PreferenceSystem installed, open **Options → PreferenceSystem → Tip The Scales** from the main menu or pause menu. Changes apply to the next table that leaves, even mid-day. The menu is split into pages so it fits on screen:

| Page | Setting | Range | Default |
| --- | --- | --- | --- |
| Tips | Seating tip | Off, 1–10% | 5% |
| Tips | Food tip | Off, 1–10% | 10% |
| Streak | Streak bonus | Off, +1–10% per fast table from the 3rd | +2% |
| Streak | Max streak tables | 5–15 | 6 |
| Late food penalty | Late food penalty | Off, 5–30% in steps of 5 | 5% |
| Late food penalty | Late food threshold | Below 5–30% in steps of 5 | Below 10% |

The top page also has **Reset to defaults**.

## Reporting a problem

Please [open an issue](https://github.com/oquincyy/PlateUp-TipTheScales/issues/new/choose). The most useful things to include are:

- The `[Tip The Scales]` lines from `Player.log` around the problem (Windows: `%USERPROFILE%\AppData\LocalLow\It's Happening\PlateUp\Player.log`). Each table writes one line.
- Your other mods, and whether you were hosting or joining.
- Whether the game was solo or co-op. A live session with a guest who doesn't have the mod hasn't been tested yet, and reports of how that goes are especially welcome.

## Build from source

The build uses the game's assemblies and the PreferenceSystem DLL from your Steam library. PreferenceSystem is needed to build the mod, but players can run it without PreferenceSystem. Subscribe to it on the Workshop, or point `PreferenceSystemDirectory` at its folder.

By default the project looks for PlateUp in `C:\Program Files (x86)\Steam\steamapps\common\PlateUp\PlateUp`. If yours is elsewhere, copy `local.props.example` to `local.props` and set the folder that contains `PlateUp.exe`, or set `PLATEUP_DIR`.

```powershell
dotnet build TipTheScales.csproj -c Release
```

Copy `bin/Release/net472/TipTheScales.dll` to `Mods/TipTheScales/`. Design notes and game internals are in [docs/DESIGN.md](docs/DESIGN.md).

### In-game tests

`tests/` holds a separate test mod that builds isolated game worlds and checks the scoring, tip jar, menu pages and earnings screen. It is never shipped. Because it needs the game, it can't run on a hosted CI server.

```powershell
dotnet build tests/TipTheScales.Tests.csproj -c Release
# copy tests/bin/Release/net472/TipTheScales.Tests.dll to Mods/TipTheScalesTests/
PlateUp.exe -tipthescales-test -logFile "$env:TEMP\tts-tests.log"
```

The game quits with exit code 0 when every case passes, or 1 if any fails. Without the `-tipthescales-test` flag the test mod does nothing. Delete `Mods/TipTheScalesTests` afterwards.

## Credits and license

Released under the [MIT License](LICENSE). Settings menu built on [PreferenceSystem](https://steamcommunity.com/sharedfiles/filedetails/?id=2949018507) by its authors. Recipe values in `docs/` are from the [PlateUp! wiki](https://wiki.plateupgame.com/recipes).

This is an unofficial fan mod. PlateUp! and its assets belong to their respective owners, and no game assets are included here.
