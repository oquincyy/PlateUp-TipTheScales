# Tip The Scales: design notes

Good service earns coins and bad service costs coins, at fixed percentages the host chooses. See the [README](../README.md) for the rules as players see them. This page holds the design goals and the game internals the mod relies on, for anyone reading or extending the code.

## Design goals

- **Everything is money.** The end-of-day earnings screen shows one named row for the day's net tips and fines.
- **Host only.** Guests need nothing installed, and the mod must not conflict with other mods. It never patches, replaces or disables a game system.
- **Never jeopardize a run.** Tips and fines are small, fines never take the wallet below zero, and the mod has no effect on patience, customer counts or lives.
- **No overlap with other mods.** There is no cleanliness scoring, no patience display of its own (Patience Percent already shows it) and no dependency on KitchenLib.
- **Clean build.** No reflection, file, network or process APIs, so Workshop scanning has nothing to flag.

## Rules

"Patience left" is the share of the patience bar remaining.

| Check | Qualifies when | Default tip |
|---|---|---|
| Seating | Shared queue at 50%+ at table assignment, i.e. before the warning shake. An idle or never-started queue counts as full. | 5% |
| Food | Every handoff at 50%+, before the warning shake. The slowest plate of a multi-plate course counts. | 10% |

- Only seating and food handoff are scored. Order-taking and eating time never are.
- A table settles once, at departure. Qualifying percentages are added together.
- **Streak:** a *fast table* has every plate served before the warning. The streak bonus starts at the 3rd fast table in a row (one step), then adds one step per fast table up to the max streak (5–15, default 6). A slower table or a new day resets it.
- The combined tip is capped at 30% of the actual bill.
- Any plate below the late threshold (5–30% in steps of 5, default 10%) replaces the tip with a single fine, 5% of the bill by default.
- **Tip jar:** exact amounts go into a per-day jar in hundredths of a coin. Each table pays or charges the whole coins in it and the remainder carries to the next table. Fines never take the wallet below zero, and debt the wallet can't cover is forgiven. This is needed because real bills are 1–10 coins (see [RECIPE-VALUES.md](RECIPE-VALUES.md)). Without the jar, small tips always rounded to 0 and a rounded-up 5% fine cost half of a 2-coin bill.
- Settings are read at each settlement, so menu changes apply to the next table.
- Nothing is scored in practice mode, on a guest's machine or for walkouts. The game already punishes a walkout.

## Game internals (PlateUp 1.6.0, found by decompiling)

- Gameplay systems need the host's restaurant and service-day markers.
- `IModSystem` types are added to `SimulationSystemGroup` unless they carry `[UpdateInGroup]`.
- Payment happens in `GroupHandleAwaitingOrder` when the order is complete, and **patience resets to the Eating phase at that moment**. The mod records patience while the group has `CGroupAwaitingOrder` and scores when it gains `CGroupEating`.
- The first non-side delivery starts a fresh `GetFoodDelivered` phase, and later plates add a patience bonus. The mod therefore keeps the lowest handoff patience per course.
- `TrackLowestPatience.CLowestPatienceLevel` exists, but nothing seems to add it.
- **The patience warning** (bar shakes, backing flashes red) is `CustomerIndicatorView.UpdateData`: `Patience < 0.5f && IsActivelyDecreasing`, where `Patience = StartTime > 0 ? RemainingTime : 1`. `RemainingTime` is already a 0–1 fraction, because `AddPatience` divides seconds by the phase length. Patience Percent shows `(int)(RemainingTime * 100)`.
- The queue's `CPatience` is default (`StartTime 0`, inactive) at the start of a run until someone waits near the door (`UpdateQueuePatience`). Treat an inactive queue as full patience.
- Queue patience is one shared value. Sample it before the assignment and its queue boost. `CGroupQueue` stays on groups at waiting tables and is removed when the group is assigned a dining table.
- A walkout adds `CGroupStartLeaving` and normally a `CLoseLifeEvent`.
- Money: `SMoney.Amount` is the balance and `SDay.Day` is the day. Record each signed adjustment with `MoneyTracker.AddEvent` and the mod's own category ID. The native earnings screen resolves that ID against a `MoneyTrackerText` label. Clients without the label see these coins under **Table Bonuses** in English.
- Popup: create an entity with `CMoneyPopup`, `CPosition`, `CLifetime(1f)` and `CRequiresView { Type = ViewType.MoneyPopup }` (see `GrantMoneyAfterDuration`). Use a position with no rotation, or a rotated table turns the coins sideways. The stock popup prints a double minus for negative amounts, so fines get no popup.
- PreferenceSystem menus don't scroll. Every row plus Back renders in one column, so each page is kept short (the tests enforce 10 rows or fewer, and the tallest is 8).

## Verification

The `tests/` project is an in-game test mod, never shipped. It builds isolated ECS worlds and checks category registration, real bills and price modifiers, simultaneous courses, departure timing, thresholds, walkouts, the tip jar, walk-in seating, the slowest-plate rule, streaks and caps, practice and client guards, the PreferenceSystem pages and ranges, live settings, popup orientation, and the native earnings screen with and without the mod's label. A normal launch with 33 Workshop mods loaded cleanly.

Not yet verified: a live co-op session with an unmodded guest.

## Roadmap

- **Food critic:** a hidden, randomly chosen table counts triple, in both directions, revealed by a popup.
- **Regulars:** a delighted table makes a later, already-scheduled group a regular who pays more. It never adds extra customers.
- **Optional:** an end-of-day bonus.
