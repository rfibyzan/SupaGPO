# SupaGPO

A fishing client for Grand Piece Online on Roblox. It casts, reels and keeps a session going on its own: it refills
Common bait, sells fish, crafts Legendary bait at Blacksmith Sen, shows a small status overlay over the game and can
post updates to a Discord channel.

SupaGPO only reads Roblox's memory and sends normal keyboard and mouse input. It injects nothing into the game.

## Requirements

- Windows 10 or 11
- Roblox (the desktop player, `RobloxPlayerBeta.exe`) with Grand Piece Online
- A Discord webhook URL, only if you want Discord messages

## Download and run

Get the latest build from the [Releases](https://github.com/rfibyzan/SupaGPO/releases) page, unzip it anywhere and
run `SupaGPO.exe`. To build it yourself, see [Development](#development).

## First-time setup

1. **Open Grand Piece Online** and wait until SupaGPO shows **Connected** in the top right. If it does not connect
   on its own, press **Attach** on the Home page.
2. **Stand at your fishing spot**, face the water with the camera where you want it, and press **Save spot** on
   Home. SupaGPO walks back here after selling, refilling and crafting.
3. **Pick your bait** on the Automation page (Auto, Legendary, Rare or Common) and set the hotbar key that holds
   your rod.
4. **Press Start fishing**, or press the hotkey (F1 by default) while Roblox is focused. The same key stops it.

The Setup card on Home shows which of these steps are still open.

## Automations

All of them are on the Automation page and can be switched on or off while you fish.

| Automation | What it does | What it needs |
|---|---|---|
| Refill Common bait | Walks to the bait vendor and buys more when you run low | Nothing: the vendor is found automatically |
| Sell fish | Sells the rarities you tick (Common, Rare and Epic by default, Legendary too if you want) on start and every N catches, without taking Peli past 1,000,000: a stack whose Sell All would go over is sold one fish at a time | Nothing: the buyer is found automatically |
| Auto Craft Legendary bait | Walks to Blacksmith Sen, crafts Legendary bait and walks back | Nothing: the route to Sen is built in |

Catch counts for Auto Craft, Sell fish and "Refill every N catches" carry over when you stop and start fishing again:
stopping at 140 of 150 leaves 10 to go. They start from zero when SupaGPO is closed.

If the built-in route to Sen stops working (for example after a map change), record your own: Settings → Advanced →
Record, then walk from your fishing spot to Sen. Recording stops by itself at his prompt. **Use built-in** goes back
to the shipped route.

## Overlay

A small card over Roblox shows the status, session time, catches and bait left. Clicks go through it to the game.

- Turn it on or off on Home or in Settings.
- **Change position** (Home) or **Drag it in game** (Settings) dims the screen and lets you drag the card anywhere.
  It snaps to the nearest of nine zones. **Done** saves, **Esc** keeps the old spot, **Reset** puts it back at the
  bottom center. This mode closes by itself if fishing starts.
- The overlay follows Roblox to whichever monitor it is on.

## Discord webhook and status report

1. In Discord: channel settings → Integrations → Webhooks → New Webhook → Copy Webhook URL.
2. Paste it on the Webhooks page and press **Send test**.
3. Choose which messages to send: fishing starts, fishing stops, every catch (off by default, it gets noisy) and
   devil fruit spawns.
4. **Status report** posts a summary every N minutes (30 by default, 5 to 240) while fishing runs: account, Peli,
   Legendary bait and catches, each with the change since the last report. Values it cannot read show "n/a".

## After a Roblox update

Roblox updates move the memory offsets SupaGPO reads. When the Setup card on Home says "Roblox updated: update them",
or fishing stops reacting after an update: join [Dumper9000](https://www.roblox.com/games/113264082193197/Dumper9000) once
without moving the camera and run `Dump Offsets.bat` (RbxDumperV2, `dist` folder). It saves the offsets to
`%ProgramData%\SupaOffsets\<Roblox version>\`; SupaGPO loads them by itself, for every Windows user on this PC.

## Troubleshooting

| Problem | Try this |
|---|---|
| Stays on "Roblox not running" | Start Roblox first, then press Attach. Run SupaGPO without admin rights unless Roblox runs as admin |
| Connects but nothing reacts | Dump the offsets again (see above) |
| Casts but never reels | Settings → Advanced → Screen-detection fallback |
| Walks the wrong way to Sen | Record your own route (see Automations) |
| Anything else | Settings → Advanced → **Dump** saves a GUI dump; attach it and the latest log to your bug report |

Files live in `%APPDATA%\SupaGPO`:

- `preferences.json`: your settings
- `logs\supagpo-YYYY-MM-DD.log`: one log per day
- `debug\gui-dump-*.txt`: GUI dumps
- `fishing-crafting-route.json`: your own route to Sen, if you recorded one

## Development

C# / .NET 8 / Avalonia 11. The .NET 8 SDK is installed per user at `D:\Tools\dotnet`; put it on the PATH for each
shell session. Stop a running `SupaGPO.exe` before building, since it locks the DLLs.

```powershell
$env:Path = "D:\Tools\dotnet;" + $env:Path
dotnet build SupaGPO.sln
dotnet test src/SupaGPO.Core.Tests
```

Layout:

- `src/SupaGPO.Core`: memory reading, offsets, fishing loop, automations, input, overlay placement, webhooks,
  settings
- `src/SupaGPO.Presentation`: the Avalonia app (Home, Automation, Webhooks, Settings), overlay and adjust window;
  `RuntimeHost` is the bridge between the UI and the macro
- `src/SupaGPO.Core.Tests`: xUnit tests

How it attaches: find `RobloxPlayerBeta` by process, open it with query and read access only, resolve the module
base and DataModel through the offsets, then poll game state and act on it.

## Guardrails

- No license or entitlement gate, no short-URL activation.
- No anti-cheat bypass, no bypass of Roblox protections, no hardcoded third-party channel links.
- Roblox not running is a normal state; the app never crashes on startup because of it.
- Live offsets files are git-ignored; only samples are committed.
