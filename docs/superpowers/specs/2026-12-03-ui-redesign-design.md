# SupaGPO UI redesign (shadcn style) and movable overlay

Date: 2026-12-03 · Status: draft, waiting for approval with the FigCraft mockups

## Intent

The current window is too busy to use: one long Fishing page mixes every setting with long paragraphs of
explanation. The app will be shared with other GPO players, so someone opening it for the first time should see at a
glance what to press and what is not ready yet. The look follows shadcn/ui (zinc palette, 8 px radius, 1 px borders,
quiet typography). The in-game overlay gets the same look and can be placed where the player wants it.

## Goals

- One obvious main action: Start / Stop fishing, with the hotkey shown next to it.
- A setup checklist that says what is missing (Roblox connected, offsets match, fishing spot saved, route imported)
  with the button that fixes each item on the same row.
- Every automation (bait refill, fish selling, Auto Craft) is one switch; its few settings sit under it.
- Long explanations move behind a small "?" tooltip; labels stay short.
- Overlay: choose a position preset, or drag it once and lock it; the position is saved.

## Non-goals

- No in-app step-by-step onboarding: the first-run guide goes to the README.
- No other behaviour change in the macro beyond the two additions below (built-in route, status report).
- The Halloween placeholder tab is dropped (nothing behind it yet); it comes back when the feature exists.

## Anti-goals

- Hiding something the player needs during a session behind several clicks.
- An overlay that steals focus or clicks from Roblox outside the explicit "adjust position" mode.

## Approaches

| | Approach | Trade-off |
|---|---|---|
| **A (picked)** | Own shadcn-style theme in `App.axaml` (tokens + styles for Button, Switch, Card, Badge, Tabs, Input, Select, Tooltip) | No dependency, full control, overlay styled the same way; every component is written by hand |
| B | ShadUI library (0.2.x) | Ready components; early release, Avalonia 11.3 compatibility unverified, may clash with the Fluent theme |
| C | ShadowUI | Most complete shadcn port, but needs Avalonia 12: a full migration for a reskin |

The player picked A. Mockups are made with FigCraft headless (the live connection is unavailable).

## Structure

Window 960 × 680 (min 780 × 520). Top bar: logo, "SupaGPO", connection badge ("Connected · version-…").
Tabs: **Home · Automation · Webhooks · Settings**.

- **Home**
  - Session card: Start/Stop button, hotkey badge, status line, session time, catches, reel progress.
  - Setup checklist: Roblox · Offsets · Fishing spot (Save again). No route item: the route is built in.
  - Automations: switches for Bait refill, Sell fish, Auto Craft; Overlay card with "Change position".
- **Automation** (one card per feature, switch in the card header)
  - Fishing: rod slot, bait (Auto / Legendary / Rare / Common), bite timeout, equip rod on start,
    restore camera (+ "Restore now").
  - Common bait refill: trigger (at or below N / every N catches), fill to 300 or amount N.
  - Sell fish: every N catches (Legendary is always kept).
  - Auto Craft: every N catches; route line reads "Built in · nothing to set up" (or "Own route" when imported).
  - Trading Hub Legendary bait: disabled, "Coming soon" badge.
- **Webhooks**: URL + Send test; event switches (fishing starts, stops, every catch, devil fruit spawns);
  Status report card (switch, interval, live preview of the Discord message).
- **Settings**: Overlay (show, 3 × 3 position, "Drag it in game"), Hotkey (change), Offsets (status, update,
  source URL), Advanced (test bait refill, GUI dump, screen-detection fallback, own route Import).

## Built-in route to Blacksmith Sen

The player decided: the route ships with the app instead of being imported from the original macro, which other
players do not have. Sen does not move unless the game changes the map, so one route serves everyone.

- The route is an embedded resource in the same `fishing-crafting-route.json` format `RecordedFishingRoute` reads.
- Used whenever no own route is set; "Import" in Advanced keeps the current behaviour as an override.
- Home loses the route item; Auto Craft no longer needs any setup.
- *Builder call:* the shipped route is one the player recorded themselves (not the original macro's file, which
  is that macro's data). That needs a way to record it: a "Record" action next to Import in Advanced, which logs
  the character position every 0.25 s from the fishing spot until the "Blacksmith Sen · Interact" prompt shows,
  then saves in the same format. The player records once; the file is copied into the app's resources.
- A player whose spot is far from the route still walks straight to the nearest route point first (known limit;
  obstacle-aware pathfinding from memory is a separate spike, not part of this work).

## Status report webhook

Sent to the same Discord webhook every N minutes (default 30, range 5–240) while fishing is running. Turned on and
set in the Webhooks tab.

| Field | Source |
|---|---|
| Account | `LocalPlayer` instance name (the Roblox username) |
| Peli | `BaitShopGui.Peli()` (HUD `Main/Peli/TextLabel`), plus the change since the last report |
| Legendary bait | `FishingBaitSelector.CountOf(Legendary)` |
| Catches | `GpoFishingMacro.Minigames` this session, plus the change since the last report |

- Title "Fishing status · <session time>", green accent; footer "SupaGPO · every N min".
- A value that cannot be read shows "n/a"; the report is still sent.
- *Builder call:* "Catches" counts finished minigames, as the rest of the app does (Sell / Refill every N catches).
  A minigame the fish escapes from still counts; telling the two apart is not attempted here.
- *Builder call:* the timer starts when fishing starts and stops with it; no report while the app is idle. The
  first report comes N minutes after start (the "Fishing started" message covers the start).
- Found while planning: the "Fishing started / stopped / every catch" switches were never wired to anything. They
  are wired with the status report; "Every catch" defaults to off and is migrated off for existing preferences.

## Overlay

- Card ~280 px wide, zinc-950 at ~85 % opacity, 1 px zinc-800 border, radius 10: status dot + status text,
  session line (time · catches · mode), thin progress bar.
- Position: 3 × 3 anchor picker (corners, edge centres, centre) + offset. "Adjust position" turns off
  click-through, shows a dashed outline with "Drag to move · Done"; Done saves and restores click-through.
- Saved in preferences (anchor, offset X/Y). *Builder call:* relative to the monitor the overlay is on; the
  default stays bottom-centre as today.

## Mockups

`ui-mockups/` next to this file: `supagpo-ui.figcraft` (source) and PNG exports
`01-home`, `02-automation`, `03-settings`, `04-overlay-in-game`, `05-overlay-adjust`, `06-webhooks`.

Tokens used: background `#09090B`, card `#09090B` with `#27272A` border, muted surface `#18181B`, input border
`#3F3F46`, text `#FAFAFA` / `#A1A1AA` / `#71717A`, primary button `#FAFAFA` on `#18181B` text, success `#22C55E`
on `#052E16`, warning `#FBBF24` on `#422006`. Font Inter (fallback Segoe UI), 12/13/14/15/16/20 px, radius 6
(controls), 8 (surfaces), 12 (cards).

## Calls made while drafting (check these)

- Session stats: Session = `Elapsed`, Catches = `Minigames`, third tile = count of the bait in use from
  `FishingBaitSelector.CountOf` (shows "n/a" until the bait menu has been read).
- "Change position" on Home and "Drag it in game" in Settings both start the in-game adjust mode directly.
- Dragging snaps to the nearest of the 9 zones; the offset is the distance from that zone's edge. Picking a cell
  in the anchor picker resets the offset to 24 px. Reset in adjust mode = bottom center, 24 px.
- The overlay goes on the monitor that holds the Roblox window (primary monitor when Roblox is not found).
- Adjust mode ends on Done, Esc, or when fishing starts, so the overlay never stays clickable during a session.
- Halloween tab removed; Webhooks keeps its own tab because it has a URL and a test button.

## Left to the builder

Exact spacing, icon set (Lucide-style outline icons drawn as paths), tooltip wording, how the checklist reads each
status from the existing view models.
