# SupaGPO UI Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the busy Fishing-tab UI with a shadcn-style four-tab app (Home, Automation, Webhooks, Settings), a
movable in-game overlay, a built-in route to Blacksmith Sen, a periodic status-report webhook, and a README setup guide.

**Architecture:** Testable logic goes in `SupaGPO.Core` (overlay placement math, settings summaries, webhook embeds and
scheduling, route recording); `SupaGPO.Presentation` gets a hand-written shadcn theme in `App.axaml`, one view model +
view per tab, and an overlay adjust window. `RuntimeHost` stays the single bridge between UI and macro.

**Tech Stack:** C# / .NET 8, Avalonia 11.3.22 (Fluent theme underneath), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-03-ui-redesign-design.md` · mockups in `docs/superpowers/specs/ui-mockups/`
(`01-home.png` … `06-webhooks.png`, source `supagpo-ui.figcraft`).

## Global Constraints

- No new NuGet packages (approach A: own theme in `App.axaml`).
- Colors: background/card `#09090B`, border `#27272A`, muted surface `#18181B`, input border `#3F3F46`, text
  `#FAFAFA` / `#A1A1AA` / `#71717A`, primary button `#FAFAFA` with `#18181B` text, success `#22C55E` on `#052E16`
  (text `#4ADE80`), warning `#FBBF24` on `#422006`.
- Font `Inter, Segoe UI`; sizes 12/13/14/15/16/20; radius 6 (controls), 8 (surfaces), 12 (cards).
- Window 960 × 680, minimum 780 × 520. UI copy in English, short labels; no long explanatory paragraphs. Where
  the old view explained something a player needs (bait order, sell keeps Legendary, offsets after Roblox updates,
  screen-detection fallback), it becomes a one- or two-sentence tooltip on a small "?" next to the label.
- Tabs: Home · Automation · Webhooks · Settings. The Halloween placeholder is removed.
- Status report: every N minutes, default 30, range 5–240, only while fishing runs; unreadable values show "—".
- Overlay default: bottom center, 24 px from the edge; adjust mode never stays clickable while fishing runs.
- Build/test: stop `SupaGPO.Presentation.exe` first (it locks the DLLs), then
  `$env:Path = "D:\Tools\dotnet;" + $env:Path; dotnet test src/SupaGPO.Core.Tests` and
  `dotnet build src/SupaGPO.Presentation`. Run the app from `src\SupaGPO.Presentation\bin\Debug\net8.0-windows`.
- Work on a new branch `ui-redesign` from `phase1-fishing-foundation`. Commit steps run only once the user has OK'd
  committing for this plan; never push without being asked.
- Correction to the spec: the "Fishing started / stopped / catch" webhooks were never wired (settings only).
  Task 4 wires them; "Every catch" defaults to off and existing preferences are migrated off (prefs version 4),
  so turning the wiring on does not start spamming players who never chose it.

## Review Focus

1. Overlay on a second monitor or after a resolution change: the saved placement must land inside the working area
   of the monitor that holds Roblox, never off-screen (Task 1 clamp tests; Task 10 monitor choice).
2. Webhook URL empty or not a Discord URL while reports are due: nothing is sent and nothing throws (Task 4 test).
3. Old `prefs.json` without the new fields: loads with defaults, no reset of other settings (Task 1 test).
4. Recording a route and stopping before reaching Sen, or with fewer than 2 samples: no file is written, the built-in
   route stays in use, the player sees why (Task 3 test; Task 9 message).
5. Interval edited while fishing runs (e.g. 30 → 5): the next report follows the new value from the next schedule,
   never sends a burst (Task 4 test).

---

## File Structure

Core (new):
- `src/SupaGPO.Core/Overlay/OverlayPlacement.cs`: anchors, placement math, snapping.
- `src/SupaGPO.Core/Settings/SettingsSummary.cs`: one-line texts shown on Home/Automation/Settings.
- `src/SupaGPO.Core/Net/FishingWebhooks.cs`: `StatusSnapshot`, `FishingEmbeds`, `FishingWebhookNotifier`.
- `src/SupaGPO.Core/Fishing/RouteRecorder.cs`: records a route in the `fishing-crafting-route.json` format.
- `src/SupaGPO.Core/Fishing/Routes/sen-route.json`: the built-in route (added in Task 11).

Core (modified): `Settings/AppSettings.cs` (new fields), `Fishing/RecordedFishingRoute.cs` (`LoadBuiltIn`),
`SupaGPO.Core.csproj` (embedded resource).

Presentation (new): `ViewModels/HomeViewModel.cs`, `AutomationViewModel.cs`, `SettingsViewModel.cs`,
`Views/HomeView.axaml`, `AutomationView.axaml`, `SettingsView.axaml`, `Views/OverlayAdjustWindow.axaml`.

Presentation (rewritten): `App.axaml` (theme), `MainWindow.axaml`, `ViewModels/MainWindowViewModel.cs`,
`ViewModels/WebhookViewModel.cs`, `Views/WebhookView.axaml`, `Views/OverlayWindow.axaml(.cs)`, `App.axaml.cs`,
`RuntimeHost.cs` (additions listed per task).

Presentation (deleted once replaced): `FishingViewModel/View`, `PlaceholderViewModel/View`, `OverlayViewModel/View`,
`HotkeyViewModel/View`, `OffsetsViewModel/View`, and the stray `RuntimeHost.cs.new` / `RuntimeHost.cs.tmp`.

---

### Task 1: Overlay placement and its settings

**Files:**
- Create: `src/SupaGPO.Core/Overlay/OverlayPlacement.cs`
- Modify: `src/SupaGPO.Core/Settings/AppSettings.cs` (`GeneralSettings`)
- Test: `src/SupaGPO.Core.Tests/OverlayPlacementTests.cs`

**Interfaces:**
- Produces:
  - `enum OverlayAnchor { TopLeft, TopCenter, TopRight, MiddleLeft, Center, MiddleRight, BottomLeft, BottomCenter, BottomRight }`
    (row-major, so `(int)anchor / 3` = row, `% 3` = column).
  - `readonly record struct PixelRect(int X, int Y, int Width, int Height)`
  - `sealed record OverlayPlacement(OverlayAnchor Anchor, int OffsetX, int OffsetY)` with
    `const int EdgeMargin = 24`, `static OverlayPlacement Default` (= `For(BottomCenter)`),
    `static OverlayPlacement For(OverlayAnchor a)` (offset 24 on edge axes, 0 on center axes),
    `(int X, int Y) TopLeft(PixelRect area, int width, int height)`,
    `static OverlayPlacement Snap(PixelRect area, int width, int height, int left, int top)`.
  - `GeneralSettings` gains `OverlayAnchor OverlayAnchor = OverlayAnchor.BottomCenter, int OverlayOffsetX = 0,
    int OverlayOffsetY = 24` and a computed `OverlayPlacement Placement => new(OverlayAnchor, OverlayOffsetX, OverlayOffsetY)`.

Offset meaning per axis: left/top column or row → distance from that edge; center → signed shift from centered;
right/bottom → distance from that edge. `TopLeft` clamps the result inside `area`. `Snap` picks the zone that holds
the overlay's center (thirds of the area, clamped to 0..2) and returns the offsets that reproduce `left, top`.

- [ ] **Step 1: Write the failing tests**

```csharp
static readonly PixelRect Area = new(0, 0, 1920, 1040);

[Fact] public void Default_IsBottomCenter24() =>
    Assert.Equal((810, 936), OverlayPlacement.Default.TopLeft(Area, 300, 80));
[Fact] public void TopRight_Is24FromBothEdges() =>
    Assert.Equal((1596, 24), OverlayPlacement.For(OverlayAnchor.TopRight).TopLeft(Area, 300, 80));
[Fact] public void SecondMonitor_IsOffsetByItsOrigin() =>
    Assert.Equal((1920 + 810, 936), OverlayPlacement.Default.TopLeft(new PixelRect(1920, 0, 1920, 1040), 300, 80));
[Fact] public void Snap_TopRightDrop() =>
    Assert.Equal(new OverlayPlacement(OverlayAnchor.TopRight, 20, 30), OverlayPlacement.Snap(Area, 300, 80, 1600, 30));
[Theory, InlineData(0, 0), InlineData(810, 480), InlineData(1620, 960), InlineData(100, 900), InlineData(1500, 400)]
public void Snap_ThenTopLeft_RoundTrips(int x, int y) =>
    Assert.Equal((x, y), OverlayPlacement.Snap(Area, 300, 80, x, y).TopLeft(Area, 300, 80));
[Fact] public void HugeOffset_StaysInsideTheArea() =>   // saved on a bigger monitor
    Assert.Equal((0, 960), new OverlayPlacement(OverlayAnchor.BottomRight, 5000, -50).TopLeft(Area, 300, 80));
[Fact] public void OldPrefsWithoutOverlayFields_LoadDefaults()
{
    // JsonPreferenceStore on a temp dir; prefs.json containing only {"General":{"MacroHotkey":"F6"}}
    // → MacroHotkey "F6", Placement == OverlayPlacement.Default
}
```

- [ ] **Step 2: Run them to see them fail**

Run: `dotnet test src/SupaGPO.Core.Tests --filter OverlayPlacementTests`
Expected: build error, `OverlayPlacement` does not exist.

- [ ] **Step 3: Implement `OverlayPlacement` and the `GeneralSettings` fields** (look at `JsonPreferenceStore` for the
  file name it reads in the prefs test).

- [ ] **Step 4: Run the tests**: same command, all pass; then the full suite passes.

- [ ] **Step 5: Commit** `feat(overlay): anchor placement with snapping and saved position`

---

### Task 2: Settings summaries

**Files:**
- Create: `src/SupaGPO.Core/Settings/SettingsSummary.cs`
- Test: `src/SupaGPO.Core.Tests/SettingsSummaryTests.cs`

**Interfaces:**
- Consumes: `FishingSettings`, `OverlayPlacement` (Task 1).
- Produces (all `static string`, class `SettingsSummary`):
  `Refill(FishingSettings s)`, `Sell(FishingSettings s)`, `Craft(FishingSettings s)`,
  `OverlayPosition(OverlayPlacement p)`, `BaitName(BaitChoice b)` (short names for the select:
  "Auto (best first)", "Legendary", "Rare", "Common").

- [ ] **Step 1: Write the failing tests** (exact copy from the mockups)

```csharp
[Fact] public void Refill_Threshold() => Assert.Equal("Buys at the vendor when 50 or fewer are left",
    SettingsSummary.Refill(new FishingSettings(RefillWhen: RefillTrigger.CommonAtOrBelow, RefillThreshold: 50)));
[Fact] public void Refill_EveryN() => Assert.Equal("Buys at the vendor every 10 catches",
    SettingsSummary.Refill(new FishingSettings(RefillWhen: RefillTrigger.EveryCatches, RefillEvery: 10)));
[Fact] public void Sell() => Assert.Equal("Every 25 catches · Legendary fish are kept",
    SettingsSummary.Sell(new FishingSettings(SellEveryCatches: 25)));
[Fact] public void Craft() => Assert.Equal("Every 50 catches at Blacksmith Sen",
    SettingsSummary.Craft(new FishingSettings(CraftEvery: 50)));
[Fact] public void Overlay_Default() => Assert.Equal("Bottom center, 24 px from the edge",
    SettingsSummary.OverlayPosition(OverlayPlacement.Default));
[Fact] public void Overlay_Moved() => Assert.Equal("Top right, moved",
    SettingsSummary.OverlayPosition(new OverlayPlacement(OverlayAnchor.TopRight, 20, 30)));
```

"…, moved" whenever the placement differs from `OverlayPlacement.For(anchor)`. Anchor names in sentence case:
"Top left", "Top center", "Top right", "Middle left", "Center", "Middle right", "Bottom left", "Bottom center",
"Bottom right".

- [ ] **Step 2: Run to see them fail** (`--filter SettingsSummaryTests`, build error).
- [ ] **Step 3: Implement `SettingsSummary`.**
- [ ] **Step 4: Run: pass.**
- [ ] **Step 5: Commit** `feat: one-line settings summaries for the new UI`

---

### Task 3: Route recorder and built-in route loading

**Files:**
- Create: `src/SupaGPO.Core/Fishing/RouteRecorder.cs`
- Modify: `src/SupaGPO.Core/Fishing/RecordedFishingRoute.cs`, `src/SupaGPO.Core/SupaGPO.Core.csproj`
- Test: `src/SupaGPO.Core.Tests/RouteRecorderTests.cs`

**Interfaces:**
- Produces:
  - `sealed class RouteRecorder` with `const long SampleMs = 250`, `const float MinStepStuds = 0.5f`,
    `bool Recording`, `int Count`, `void Start(Vector3 at, long nowMs)`, `void Sample(Vector3 at, long nowMs)`
    (adds only when ≥ 250 ms since the last kept sample and ≥ 0.5 studs from it), `string Finish()` (stops; returns
    JSON `{"samples":[{"position":[x,y,z]},…],"checkpoints":[{"name":"fishing","index":0},{"name":"crafting","index":last}]}`;
    throws `InvalidOperationException("Walk further: the route needs at least 2 points")` below 2 samples), `void Cancel()`.
  - `RecordedFishingRoute.BuiltInResource = "SupaGPO.Core.Fishing.Routes.sen-route.json"` and
    `static RecordedFishingRoute? LoadBuiltIn()` (null when the resource is absent or invalid).
- csproj: `<EmbeddedResource Include="Fishing\Routes\sen-route.json" Condition="Exists('Fishing\Routes\sen-route.json')" LogicalName="SupaGPO.Core.Fishing.Routes.sen-route.json" />`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Finish_ParsesBackWithBothCheckpoints()
{   // Start at (0,0,0) t=0, Sample (2,0,0) t=250, (4,0,0) t=500
    var route = RecordedFishingRoute.Parse(rec.Finish())!;
    Assert.Equal(3, route.Samples.Count);
    Assert.Equal(0, route.Checkpoints["fishing"]);
    Assert.Equal(2, route.Checkpoints["crafting"]);
    Assert.False(rec.Recording);
}
[Fact] public void Sample_TooSoon_IsSkipped()      // (2,0,0) at t=100 → Count stays 1
[Fact] public void Sample_StandingStill_IsSkipped() // (0.2,0,0) at t=250 → Count stays 1
[Fact] public void Finish_WithOnePoint_Throws()     // Assert.Throws<InvalidOperationException>
[Fact] public void BuiltIn_WhenShipped_HasBothCheckpoints()
{
    var r = RecordedFishingRoute.LoadBuiltIn();
    Assert.True(r is null || (r.Checkpoints.ContainsKey("fishing") && r.Checkpoints.ContainsKey("crafting")));
}
```

- [ ] **Step 2: Run to see them fail** (`--filter RouteRecorderTests`).
- [ ] **Step 3: Implement `RouteRecorder` and `LoadBuiltIn`** (`Assembly.GetManifestResourceStream`); use invariant
  culture when writing numbers.
- [ ] **Step 4: Run: pass, full suite green.**
- [ ] **Step 5: Commit** `feat(route): record a route to Sen and load a built-in one`

---

### Task 4: Fishing webhooks (status report, started, stopped, every catch)

**Files:**
- Create: `src/SupaGPO.Core/Net/FishingWebhooks.cs`
- Modify: `src/SupaGPO.Core/Settings/AppSettings.cs` (`WebhookSettings`)
- Test: `src/SupaGPO.Core.Tests/FishingWebhooksTests.cs`

**Interfaces:**
- Consumes: `DiscordEmbed`, `DiscordEmbedField`, `DiscordEmbedFooter`, `WebhookDispatcher.IsDiscordWebhookUrl`.
- Produces:
  - `sealed record StatusSnapshot(string? Account, int? Peli, int? LegendaryBait, int Catches, TimeSpan Session)`
  - `static class FishingEmbeds`: `const int Green = 0x22C55E, Gray = 0x71717A`;
    `string Duration(TimeSpan t)` ("2h 00m"); `DiscordEmbed StatusReport(StatusSnapshot now, StatusSnapshot? previous, int intervalMinutes)`;
    `DiscordEmbed Started(string? account)`; `DiscordEmbed Stopped(StatusSnapshot now)`; `DiscordEmbed Catch(StatusSnapshot now)`.
  - `sealed class FishingWebhookNotifier(Func<WebhookSettings> settings, Func<StatusSnapshot> snapshot,
    Func<string, DiscordEmbed, Task> send, Func<long> nowMs)` with `const int MinMinutes = 5, MaxMinutes = 240`,
    `void OnRunningChanged(bool running)`, `void OnCatch()`, `void Tick()`.
  - `WebhookSettings` gains `bool StatusReport = true, int StatusReportMinutes = 30`; `CatchNotify` default becomes `false`.

Embed copy: report title `"Fishing status · {Duration}"`, inline fields Account / Peli / Legendary bait / Catches,
footer `"SupaGPO · every {n} min"`, color Green. Peli `"1,284,500 (+96,300)"`, Catches `"148 this session (+37)"`;
a delta appears only when both values are known; numbers `N0` invariant; unknown values `"—"`.
Started: title `"Fishing started"`, description the account or `"—"`, Green. Stopped: `"Fishing stopped"`, description
`"{Duration} · {Catches} catches"`, Gray. Catch: `"Catch #{Catches}"`, description `Duration`, Green.

Notifier rules: does nothing when the URL is not a Discord webhook URL. Start: sends Started (if enabled), schedules
the first report at `now + interval`, forgets the previous snapshot. `Tick`: when running, `StatusReport` on and due,
sends the report, keeps the snapshot as previous, schedules `now + interval` with the interval read at that moment,
clamped to 5–240. Stop: sends Stopped (if enabled) and cancels the schedule. `send` failures are caught and written
to `AppLog` (Core); the notifier never throws.

- [ ] **Step 1: Write the failing tests**

```csharp
// embed
[Fact] public void Report_FieldsAndDeltas()
{
    var prev = new StatusSnapshot("PlayerName123", 1_188_200, 230, 111, TimeSpan.FromMinutes(90));
    var now  = new StatusSnapshot("PlayerName123", 1_284_500, 214, 148, TimeSpan.FromHours(2));
    var e = FishingEmbeds.StatusReport(now, prev, 30);
    Assert.Equal("Fishing status · 2h 00m", e.Title);
    Assert.Equal(["PlayerName123", "1,284,500 (+96,300)", "214", "148 this session (+37)"], e.Fields!.Select(f => f.Value));
    Assert.Equal("SupaGPO · every 30 min", e.Footer!.Text);
    Assert.Equal(FishingEmbeds.Green, e.Color);
}
[Fact] public void Report_Unknowns_ShowDash_AndNoDelta()     // Account null, Peli null, Legendary null, previous null
[Fact] public void Report_PeliDown_ShowsMinus()              // 1,000 less → "(-1,000)"
// notifier (fake clock, sends collected in a list)
[Fact] public void NoReportBeforeTheInterval()               // start t=0, Tick at 29:59 → only Started
[Fact] public void ReportsEveryInterval()                    // Ticks at 30:00 and 60:00 → 2 reports; 2nd delta vs 1st
[Fact] public void IntervalChange_AppliesFromNextSchedule_NoBurst() // 30 → 5 after first report: next at 35:00, one send
[Fact] public void IntervalBelowMinimum_IsClampedTo5()       // StatusReportMinutes = 1 → first report at 5:00
[Fact] public void Stop_SendsStopped_AndCancelsReports()     // stop at 10:00, Tick at 30:00 → no report
[Fact] public void NotADiscordUrl_SendsNothing()             // "" and "https://example.com" → zero sends, no throw
[Fact] public void SwitchesOff_AreRespected()                // FishingStarted/Stopped/CatchNotify/StatusReport false
[Fact] public void SendThrows_NotifierDoesNot()              // send returns a faulted Task / throws
```

- [ ] **Step 2: Run to see them fail** (`--filter FishingWebhooksTests`).
- [ ] **Step 3: Implement `FishingWebhooks.cs` and the `WebhookSettings` fields.**
- [ ] **Step 4: Run: pass, full suite green.**
- [ ] **Step 5: Commit** `feat(webhook): status report every N minutes and wired fishing events`

---

### Task 5: shadcn theme

**Files:**
- Modify: `src/SupaGPO.Presentation/App.axaml`

**Interfaces:**
- Produces (resource keys and style classes every later view uses):
  - Brushes: `Sh.Bg`, `Sh.Border`, `Sh.Muted`, `Sh.Input`, `Sh.Fg`, `Sh.FgMuted`, `Sh.FgSubtle`, `Sh.Primary`,
    `Sh.PrimaryFg`, `Sh.SuccessBg`, `Sh.SuccessFg`, `Sh.SuccessDot`, `Sh.WarnBg`, `Sh.WarnFg`.
  - `Border.card` (radius 12, padding 18 16, 1 px `Sh.Border`), `Border.row` (top 1 px separator, padding 0 9),
    `Border.surface` (`Sh.Muted`, radius 8), `Border.badge` + `.success` / `.warning` / `.neutral`, `Border.kbd`,
    `Border.status-ok` / `Border.status-todo` (20 px circles).
  - `TextBlock.title` (15 SemiBold), `.h-section` (16 SemiBold), `.desc` (13 `Sh.FgMuted`), `.label` (14),
    `.hint` (12 `Sh.FgSubtle`), `.stat` (20 SemiBold), `.caps` (11 SemiBold, tracking).
  - `Button` default = outline (`Sh.Bg`, `Sh.Input` border, radius 6), `Button.primary`, `Button.ghost`, `Button.sm`.
  - `ToggleSwitch` 36 × 20 with no On/Off text (On = `Sh.Primary` track, dark thumb); `TextBox`, `NumericUpDown`,
    `ComboBox` (radius 6, `Sh.Input` border, height 30); `ListBox.tabs` (segmented, as in the mockup tab strip) and
    `ListBox.segmented` (smaller, for "Buy when").
  - `ToolTip` (`Sh.Muted` background, `Sh.Border` border, radius 6, 12 px text, max width 260) and
    `Button.help` (16 px circle "?" in `Sh.FgSubtle`, shows its `ToolTip.Tip` on hover and click).
- The old `Of*` brushes stay until Task 12 removes them with the last view that uses them.

- [ ] **Step 1: Add the tokens and styles** (window font `Inter, Segoe UI`).
- [ ] **Step 2: Build** `dotnet build src/SupaGPO.Presentation`: 0 errors, no new warnings.
- [ ] **Step 3: Visual check:** launch; the old tabs still render (they use `Of*`), and a throwaway sample in the
  Fishing tab showing each new style matches the mockup tokens. Remove the sample before committing.
- [ ] **Step 4: Commit** `feat(ui): shadcn-style theme tokens and control styles`

---

### Task 6: Shell and Home page

**Files:**
- Modify: `MainWindow.axaml`, `ViewModels/MainWindowViewModel.cs`, `RuntimeHost.cs`
- Create: `ViewModels/HomeViewModel.cs`, `Views/HomeView.axaml(.cs)`, and empty
  `AutomationViewModel`, `SettingsViewModel` + views (title only, filled by Tasks 7 and 9)
- Delete: `PlaceholderViewModel.cs`, `Views/PlaceholderView.axaml(.cs)`

**Interfaces:**
- Consumes: `SettingsSummary` (Task 2), theme classes (Task 5).
- Produces on `RuntimeHost`:
  - `bool? OffsetsMatch` (null when not attached or unknown) and `string? RobloxVersion`, both from the logic in
    `VersionStatus`.
  - `(int? Peli, int? Common, int? Legendary) BaitCounts` (cached 2 s; `BaitInfoText` is rebuilt on top of it).
  - `event Action? OverlayAdjustRequested` and `void RequestOverlayAdjust()` (listener added in Task 10).
- `MainWindowViewModel.Tabs` = Home, Automation, Webhooks, Settings (default Home); `ConnectionBadge`:
  "Connected · Roblox {version}" (success), "Update offsets" (warning, when `OffsetsMatch == false`),
  "Roblox not running" (neutral).
- `HomeViewModel : IPageViewModel`: `Running`, `ToggleCommand`, `ToggleText` ("Start fishing" / "Stop fishing"),
  `Hotkey`, `Subtitle` ("At your saved spot · {bait} selected" or "Where you stand · {bait} selected"), `StatusText`,
  `SessionTime` (hh:mm:ss), `Catches`, `BaitLabel` + `BaitValue` ("Legendary bait" / "287 / 300", "—" when unknown;
  Auto shows Legendary while it has any, else Common), `Progress` (0–100) + `ShowProgress` (Reel phase),
  setup items `RobloxReady`, `OffsetsReady`, `SpotSaved` with their detail texts and `AttachCommand`,
  `UpdateOffsetsCommand`, `SaveSpotCommand` (keeps the 3-2-1 countdown), `SetupSummary` ("All ready" / "2 of 3 ready"),
  automation switches `AutoRefillBait`, `AutoSellFish`, `AutoCraft` with `RefillText`, `SellText`, `CraftText`,
  `ShowOverlay`, `OverlayText` (`SettingsSummary.OverlayPosition`), `ChangeOverlayPositionCommand` → `RequestOverlayAdjust()`.
- Layout follows `01-home.png`: left column session card + automations card, right column (300 px) setup + overlay.
  The setup footer reads "First time here? The setup steps are in the README." and opens
  `https://github.com/rfibyzan/SupaGPO#readme`.

- [ ] **Step 1: Add the `RuntimeHost` members; build.**
- [ ] **Step 2: Rewrite the shell (header, badge, tabs) and `MainWindowViewModel`; build.**
- [ ] **Step 3: Write `HomeViewModel` + `HomeView`; build.**
- [ ] **Step 4: Visual check** against `01-home.png`: attached and detached Roblox, running and stopped, no spot saved.
- [ ] **Step 5: Commit** `feat(ui): new shell and Home page`

---

### Task 7: Automation page

**Files:**
- Modify: `ViewModels/AutomationViewModel.cs`, `Views/AutomationView.axaml(.cs)`
- Delete: `FishingViewModel.cs`, `Views/FishingView.axaml(.cs)` once Tasks 7 and 9 cover all their members
  (delete in Task 9 if something is still only there)

**Interfaces:**
- Consumes: `SettingsSummary.BaitName`, `RecordedFishingRoute.LoadBuiltIn` (Task 3).
- Produces on `RuntimeHost`: `LoadCraftRoute()` returns the own route (`CraftRoutePath` or `DefaultRoutePath`, when
  it parses) else the built-in one; `RouteSource Source` with `enum RouteSource { Own, BuiltIn, None }`;
  `string RouteSourceText` ("Built in · nothing to set up", "Own route", "No route: Auto Craft cannot run").
- Cards (as `02-automation.png`), all bound straight to `FishingSettings` the way `FishingViewModel` does today:
  - Fishing: Bait (ComboBox, 4 options), Rod slot (1–9), "Recast if no bite after" `BiteTimeoutSec` (5–120 s),
    "Equip the rod when starting", "Restore the saved camera" with a "Restore now" ghost button.
  - Refill Common bait: switch; "Buy when" segmented ("Bait runs low" / "Every N catches"); "At or below" `RefillThreshold`
    (0–299, suffix "bait") or "Every" `RefillEvery` (suffix "catches"); "Fill up to 300" `RefillFillToMax`, and when
    off "Amount" `RefillAmount` (1–300).
  - Sell fish: switch; "On start, then every" `SellEveryCatches` (≥ 1, suffix "catches").
  - Auto Craft Legendary bait: switch; "Every" `CraftEvery`; route line `RouteSourceText`.
  - "Buy Legendary bait at the Trading Hub": disabled card with a "Coming soon" badge.
- `CraftClicks` and `GuiInsetY` are not shown: no code reads them.

- [ ] **Step 1: Route source in `RuntimeHost`; build.**
- [ ] **Step 2: Write the view model and view; build.**
- [ ] **Step 3: Visual check** against `02-automation.png`; change every control, restart the app, values persist.
- [ ] **Step 4: Commit** `feat(ui): Automation page`

---

### Task 8: Webhooks page and wiring

**Files:**
- Modify: `ViewModels/WebhookViewModel.cs`, `Views/WebhookView.axaml`, `RuntimeHost.cs`

**Interfaces:**
- Consumes: `FishingWebhookNotifier`, `StatusSnapshot`, `FishingEmbeds` (Task 4), `BaitCounts` (Task 6).
- `RuntimeHost`: builds the notifier with `snapshot = new StatusSnapshot(account, BaitCounts.Peli,
  BaitCounts.Legendary, _macro.Minigames, _macro.Elapsed)` where account = `Instances.GetName(LocalPlayer)` (null
  when 0); `send` = `_webhook.SendPayloadAsync(url, new DiscordWebhookPayload("", [embed]))`; subscribes
  `_macro.RunningChanged` and `_macro.MinigameCompleted`; a 10 s `Timer` calls `Tick()`.
- Prefs migration 4: `Webhook = Webhook with { CatchNotify = false }`, `PrefsVersion = 4`, logged like the others.
- View as `06-webhooks.png`: URL + "Send test" (existing test command, result shown under the field), switches
  "Fishing starts", "Fishing stops", "Every catch", "A devil fruit spawns" (`Loot.FruitSpawnNotifier`, status line
  `FruitSpawnStatus` under it), Status report card (switch, "Every N minutes" 5–240, preview built from
  `FishingEmbeds.StatusReport` with the live snapshot, or sample values while not attached).

- [ ] **Step 1: Wire the notifier and the migration in `RuntimeHost`; build.**
- [ ] **Step 2: Rewrite the view model and view; build.**
- [ ] **Step 3: Live check** with a real Discord webhook and the interval set to 5: Started on start, one report
  after 5 min with all four fields, Stopped on stop; "Every catch" off sends nothing per catch.
- [ ] **Step 4: Commit** `feat(ui): Webhooks page with status report`

---

### Task 9: Settings page, route recording

**Files:**
- Modify: `ViewModels/SettingsViewModel.cs`, `Views/SettingsView.axaml(.cs)`, `RuntimeHost.cs`
- Delete: `HotkeyViewModel/View`, `OffsetsViewModel/View`, `OverlayViewModel/View` (Presentation ones), and
  `FishingViewModel/View` if still present

**Interfaces:**
- Consumes: `RouteRecorder`, `RecordedFishingRoute.LoadBuiltIn` (Task 3), `OverlayPlacement`, `SettingsSummary` (Tasks 1–2).
- Consumes also `RuntimeHost.Source` / `RouteSourceText` (Task 7).
- `RuntimeHost`:
  - `void UseBuiltInRoute()` deletes `DefaultRoutePath` and clears `CraftRoutePath`.
  - `string StartRouteRecording()` / `string StopRouteRecording(bool save)` and `bool RecordingRoute`: a 100 ms timer
    feeds `CharacterPosition()` into the recorder and finishes by itself when `SenCraftGui.SenPromptVisible` turns true
    (keep the `SenCraftGui` built in the constructor in a field). Saving writes `DefaultRoutePath`; fewer than
    2 points returns the recorder's message and writes nothing. Refused while fishing runs.
- `SettingsViewModel` + view as `03-settings.png`:
  - Overlay: switch, 3 × 3 anchor picker (clicking a cell sets `OverlayPlacement.For(cell)`), position text,
    "Drag it in game" → `RequestOverlayAdjust()`.
  - Start / stop hotkey: key badge + "Change" (capture logic moved from `FishingViewModel`, Esc cancels).
  - Roblox offsets: status row (`OffsetsMatch`, version, offsets count), "Update offsets", "Source URL…" expander
    with the URL box, Update & Save, Reload from file.
  - Advanced: "Test the bait refill once" (Run), "Save a GUI dump for a bug report" (Dump), "Screen-detection
    fallback" expander (walk to vendor switch, Save bait vendor spot, walk timeout), "Own route to Blacksmith Sen"
    (source text; Record / Stop, Import, and "Use built-in" when an own route is active). Results go to one
    status line at the bottom of the card.

- [ ] **Step 1: `RuntimeHost` route recording and `UseBuiltInRoute`; build.**
- [ ] **Step 2: View model and view; build.**
- [ ] **Step 3: Live check:** record a short route (stops at Sen's prompt), Auto Craft uses it; "Use built-in"
  switches back; anchor picker moves the overlay; hotkey change works.
- [ ] **Step 4: Commit** `feat(ui): Settings page and route recording`

---

### Task 10: Overlay restyle, monitor, adjust mode

**Files:**
- Modify: `Views/OverlayWindow.axaml(.cs)`, `App.axaml.cs`
- Create: `Views/OverlayAdjustWindow.axaml(.cs)`

**Interfaces:**
- Consumes: `OverlayPlacement`, `PixelRect` (Task 1), `RuntimeHost.OverlayAdjustRequested` (Task 6), `RuntimeHost`
  client-rect read already used by the macro (`_screen.GetClientRect(ProcessId)`; expose `PixelRect? RobloxWindowRect`).
- Overlay card as `04-overlay-in-game.png`: 300 px wide, `#D909090B` background, `#27272A` border, radius 10, status
  dot (green running / gray stopped) + status + reel %, session line "hh:mm:ss · N catches · {bait} {count}",
  4 px progress bar.
- Placement: the working area of the screen that holds the center of `RobloxWindowRect` (primary when null),
  `Settings.General.Placement.TopLeft(area, width, height)`; re-applied when the size changes and every 2 s (Roblox moved).
- Adjust mode (`05-overlay-adjust.png`): `App` listens to `OverlayAdjustRequested`, hides the overlay and opens
  `OverlayAdjustWindow`: full working area, topmost, `#59000000` scrim, dashed 3 × 3 guides, highlighted target
  zone, a draggable copy of the overlay card on a `Canvas`, bottom toolbar "Drag the overlay anywhere · Snaps to:
  {zone} · Reset · Done". Done saves `OverlayPlacement.Snap(...)` into `GeneralSettings`; Reset moves the copy to
  `OverlayPlacement.Default`; Esc closes without saving; `Macro.RunningChanged(true)` closes without saving. The
  overlay shows again (click-through) after any close.

- [ ] **Step 1: Restyle `OverlayWindow` and place it with `OverlayPlacement`; build; check bottom center on the
  Roblox monitor.**
- [ ] **Step 2: `OverlayAdjustWindow` and the `App` wiring; build.**
- [ ] **Step 3: Live check:** drag to the top right → Done → overlay sits there after restart; Esc keeps the old
  spot; starting fishing (F-key) during adjust closes it; clicks pass through the overlay afterwards.
- [ ] **Step 4: Commit** `feat(overlay): shadcn overlay, follows Roblox's monitor, drag to place`

---

### Task 11: Built-in route and README

**Files:**
- Create: `src/SupaGPO.Core/Fishing/Routes/sen-route.json`
- Modify: `README.md`

- [ ] **Step 1: The user records the route** with Settings → Advanced → Record (from their fishing spot to Sen's
  prompt). Copy `%APPDATA%\SupaGPO\fishing-crafting-route.json` to `src/SupaGPO.Core/Fishing/Routes/sen-route.json`.
- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter BuiltIn_WhenShipped_HasBothCheckpoints`: PASS, and
  `LoadBuiltIn()` is non-null (add `Assert.NotNull` now that the file ships).
- [ ] **Step 3: Live check:** delete the own route ("Use built-in"), Auto Craft walks to Sen and back.
- [ ] **Step 4: README:** what SupaGPO does; requirements (Windows, Roblox, GPO); download and run; first-time setup
  (open GPO, wait for "Connected", stand at your fishing spot and Save spot, pick bait, press Start or the hotkey);
  the automations and what each needs (Sen route built in, vendor/buyer found automatically); overlay positioning;
  Discord webhook + status report; "after a Roblox update: Settings → Update offsets"; troubleshooting
  (GUI dump, logs in `%APPDATA%\SupaGPO`).
- [ ] **Step 5: Commit** `feat: ship the built-in Sen route; README setup guide`

---

### Task 12: Cleanup

**Files:**
- Modify: `App.axaml` (remove `Of*` brushes and old classes no view uses), any leftover references
- Delete: `src/SupaGPO.Presentation/RuntimeHost.cs.new`, `RuntimeHost.cs.tmp`

- [ ] **Step 1:** `git grep -n "Of[A-Z][a-zA-Z]*}" src/SupaGPO.Presentation` returns nothing after the removal; build 0 errors.
- [ ] **Step 2:** Full suite green; click through all four tabs, overlay and adjust mode once more against the mockups.
- [ ] **Step 3: Commit** `chore(ui): drop the old theme and leftovers`
