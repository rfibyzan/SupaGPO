# Pathfinding to Blacksmith Sen Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Auto Craft finds its own walkable path to Blacksmith Sen and back when the saved fishing spot is away
from the built-in route, so no player has to record a route.

**Architecture:** Pure pathfinding in `SupaGPO.Core/Navigation` (oriented boxes → 1-stud floor grid → A* →
string-pulled waypoints), a memory reader that turns Workspace parts into boxes, and a small "craft paths"
abstraction so `LegendaryCraftRunner` walks either the recorded route or a planned path. `RuntimeHost` picks which.

**Tech Stack:** C# / .NET 8, xUnit; no new packages.

**Spec:** `docs/superpowers/specs/2026-12-03-sen-pathfinding-design.md`

## Global Constraints

- No new NuGet packages.
- Route choice order: own recorded route → built-in route when the saved spot is within 10 studs of it
  (`ValidateFishingSpot`) and the character within 150 studs (`ValidateStart`) → pathfinding → error.
- Players near the built-in route get exactly today's behaviour (same paths, same messages).
- Pathfinding numbers (`NavOptions` defaults): cell 1 stud, radius 1.0, height 5, step up 2.0, drop 8,
  clearance penalty within 2 studs of a wall, waypoint spacing ≥ 4 studs, goal radius 3, max distance 400,
  read margin 60 studs.
- Workspace children skipped when reading geometry: `Camera`, `PlayerCharacters`, `Terrain`, `Effects`,
  `Projectiles`, `Ragdolls`. Part classes: Part, MeshPart, UnionOperation, WedgePart, CornerWedgePart, TrussPart,
  SpawnLocation, Seat, VehicleSeat, PartOperation, IntersectOperation, NegateOperation. Only CanCollide parts.
- Copy (exact): no path → `No walkable path to Blacksmith Sen from your spot. Record a route in Settings → Advanced.`;
  Sen missing → `Blacksmith Sen not found nearby`; route text → `Found automatically from your spot`.
- Build/test: stop `SupaGPO.Presentation.exe` first, then
  `$env:Path = "D:\Tools\dotnet;" + $env:Path; dotnet test src/SupaGPO.Core.Tests` and
  `dotnet build src/SupaGPO.Presentation`. Commit on branch `ui-redesign`; never push unless asked.

## Review Focus

1. Geometry reads nothing (offsets broken, wrong place): planning returns the start error, Auto Craft is skipped
   with a message, nothing throws (Task 1 empty-world test, Task 4 chooser test).
2. Sen not in Workspace (another island, not streamed in): `Blacksmith Sen not found nearby`, no walk (Task 4).
3. A planned walk gets stuck anyway (mesh shapes are boxes, unseen terrain): the craft failure says to record a
   route, and the next trip does not hammer the same failure every catch (Task 4 test on the failure text;
   back-off already exists via the macro's craft scheduling, checked in Task 5's live run).
4. Character standing on a deck above ground or partly inside a part at the start: the start floor is the
   highest floor at or below the HRP within 6 studs (Task 1 deck test).
5. Start and goal more than 400 studs apart: `Too far` error, no grid built (Task 1).

---

## File Structure

Core (new, folder `src/SupaGPO.Core/Navigation/`):
- `WorldBox.cs`: `WorldBox` record (oriented box) with vertical-line intersection.
- `NavPathfinder.cs`: `NavOptions`, `NavPlan`, `NavPathfinder.Plan(...)`.
- `WorldGeometryReader.cs`: Workspace parts → `WorldBox` list; `SenLocator`.

Core (new, `src/SupaGPO.Core/Fishing/CraftPaths.cs`): `ICraftPaths`, `RouteCraftPaths`, `PlannedCraftPaths`,
`CraftPathChooser`.

Core (modified): `Fishing/LegendaryCraftRunner.cs` (walks `ICraftPaths`), `Fishing/GpoFishingMacro.cs`
(`craftPaths` instead of the route for the craft trip).

Tests (new): `NavPathfinderTests.cs`, `NavSnapshotTests.cs` (+ `GeometrySnapshot.cs`, `WalkCheck.cs` helpers),
`WorldGeometryReaderTests.cs`, `CraftPathsTests.cs`; fixture linked from
`docs/superpowers/specs/sen-pathfinding/fishing-hub-geometry.json`.

Presentation (modified): `RuntimeHost.cs`, `ViewModels/SettingsViewModel.cs`, `ViewModels/AutomationViewModel.cs`.

---

### Task 1: Oriented boxes and the pathfinder

**Files:**
- Create: `src/SupaGPO.Core/Navigation/WorldBox.cs`, `src/SupaGPO.Core/Navigation/NavPathfinder.cs`
- Test: `src/SupaGPO.Core.Tests/NavPathfinderTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record WorldBox(string Path, Vector3 Center, Vector3 HalfSize, float[] Rotation)`
    (`Rotation` row-major 3×3, columns are the box's local axes, as `Primitive.Rotation` stores it);
    `static WorldBox Axis(string path, Vector3 min, Vector3 max)` (identity rotation, for tests);
    `bool VerticalSpan(float x, float z, out float bottom, out float top)` (where the vertical line at x,z
    passes through the box); `(Vector2 Min, Vector2 Max) FootprintXZ()` (world AABB in XZ).
  - `public sealed record NavOptions(float Cell = 1f, float Radius = 1f, float Height = 5f, float StepUp = 2f,
    float Drop = 8f, float ClearancePenalty = 2f, float Spacing = 4f, float GoalRadius = 3f,
    float MaxDistance = 400f, float Margin = 60f)`.
  - `public sealed record NavPlan(IReadOnlyList<Vector3>? Waypoints, string? Error, float Length = 0)`.
  - `public static class NavPathfinder { public static NavPlan Plan(IReadOnlyList<WorldBox> world, Vector3 from,
    Vector3 to, NavOptions? options = null); }` Waypoints are HRP positions; the last one is within
    `GoalRadius` of `to`.
  - Error strings (exact): `Start is not on readable ground`, `Destination is not reachable from here`,
    `Too far (N studs)` with N the horizontal distance rounded.

- [ ] **Step 1: Write the failing tests** (`NavPathfinderTests`, all worlds built with `WorldBox.Axis`; a
  "floor" is a 200 × 1 × 200 slab with top at y = 0; HRP starts at y = 3)

```csharp
[Fact] public void VerticalSpan_RotatedBox_MatchesGeometry()  // 45° about Y, 2×2×2 at origin: line at (1.2,0) misses, (0.9,0) hits -1..1
[Fact] public void OpenFloor_StraightLine_FewWaypoints()      // (0,3,0)→(40,3,0): Error null, last within 3 of goal, Waypoints.Count <= 2, Length in 37..41
[Fact] public void Wall_ForcesDetour()                       // wall x 18..20, z -10..10, y 0..8 between: every segment clears the wall's XZ footprint +1; Length > 40
[Fact] public void StepOf2_Climbed_StepOf3_Refused()         // goal on a raised slab: top +2 → path; top +3 (no ramp) → "Destination is not reachable from here"
[Fact] public void GapNarrowerThanBody_Refused()             // two walls leaving a 1.5-stud gap as the only way → unreachable; 3.5-stud gap → path through it
[Fact] public void Deck_UsedAsFloor()                        // start HRP at y=9 on a deck top y=6 above the ground floor: path stays at deck height (waypoint Y ≈ 9) until a ramp
[Fact] public void EmptyWorld_StartError()                   // no boxes → Error == "Start is not on readable ground"
[Fact] public void FarGoal_TooFar()                          // goal 450 studs away → Error starts with "Too far", no grid built (runs < 50 ms)
[Fact] public void Path_KeepsClearOfWalls()                  // corridor 7 wide: every waypoint ≥ 2 studs from both walls
```

- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter NavPathfinderTests` → FAIL (types missing).

- [ ] **Step 3: Implement `WorldBox`.** `VerticalSpan`: slab method on the line `p(t) = (x, t, z)` in the box's
  local frame (`local_j = Σ_i R[i*3+j] * d_i`); quick reject with the `FootprintXZ` AABB.

- [ ] **Step 4: Implement `NavPathfinder.Plan`.** The algorithm (the tests do not pin it):

```text
if horizontal(from,to) > MaxDistance → Too far
grid = XZ bounds of {from,to} ± Margin, cells of Cell size; bucket each box into the cells its FootprintXZ covers
per cell centre: solid = merged VerticalSpan intervals of its bucket's boxes
  floors = tops of solid intervals with headroom (next interval's bottom - top) >= Height
standable(cell, floor) = no solid interval of the cell itself in (floor+0.25, floor+Height)
  and no solid interval of the cells within Radius in (floor+StepUp+0.25, floor+Height)
wallDist = BFS distance (in cells, 8-neighbourhood) from non-standable cells, capped at ClearancePenalty+1
start = in from's cell, the highest standable floor <= from.Y with from.Y - floor <= 6 → else start error
hrpOffset = from.Y - startFloor
A* over (cell, floorIndex): 8 neighbours; edge to every standable neighbour floor f' with
  f' - f <= StepUp and f - f' <= Drop; diagonal only if both orthogonal cells have such a floor
  cost = step length + (wallDist < ClearancePenalty ? (ClearancePenalty - wallDist) * 2 : 0) + max(0, f'-f) * 0.5
  heuristic = horizontal distance to to; goal = any node within GoalRadius of to (horizontal) with |f - (to.Y - hrpOffset)| <= 6
no goal reached → unreachable error
string-pull: from node path, keep a node only if the segment from the last kept node to the next candidate
  fails lineOK; lineOK samples every 0.5 studs: each sample's cell has a standable floor within StepUp of the
  previous sample's floor and wallDist >= 1
thin to Spacing (always keep the last); waypoint Y = floor + hrpOffset; Length = horizontal polyline length
```

- [ ] **Step 5: Run** `dotnet test src/SupaGPO.Core.Tests --filter NavPathfinderTests` → PASS.
- [ ] **Step 6: Commit** `feat(nav): oriented boxes and grid pathfinder`

---

### Task 2: The pathfinder on the real Fishing Hub

**Files:**
- Create: `src/SupaGPO.Core.Tests/GeometrySnapshot.cs`, `src/SupaGPO.Core.Tests/WalkCheck.cs`,
  `src/SupaGPO.Core.Tests/NavSnapshotTests.cs`
- Modify: `src/SupaGPO.Core.Tests/SupaGPO.Core.Tests.csproj` (link the fixture:
  `<None Include="..\..\docs\superpowers\specs\sen-pathfinding\fishing-hub-geometry.json" Link="Fixtures\fishing-hub-geometry.json" CopyToOutputDirectory="PreserveNewest" />`)

**Interfaces:**
- Consumes: `WorldBox`, `NavPathfinder.Plan`, `NavPlan` (Task 1); `RecordedFishingRoute.LoadBuiltIn()`.
- Produces (test helpers): `GeometrySnapshot.Load()` → `(IReadOnlyList<WorldBox> World, Vector3 Sen, Vector3 Spot)`
  (snapshot fields `sen`, `spot`, `parts[].path/c/size/r`; HalfSize = size/2; parts whose path starts with
  `NPCs/Blacksmith Sen/` left out, as the reader will). `WalkCheck.Blocks(world, from, waypoints)` →
  `IReadOnlyList<string>` part paths that block: the probe's independent simulator (0.5-stud steps, step up 2.5,
  body columns centre ± 0.8 at feet+2.75…feet+5, feet = from.Y − 3 at the start, ground = highest occupied 0.25
  sample ≤ feet+2.5).

- [ ] **Step 1: Write the tests** (`NavSnapshotTests`)

```csharp
[Fact] public void WalkCheck_BuiltInRoute_IsClear()        // oracle calibration: route.PathToCheckpoint(Spot,"crafting") → Blocks is empty
[Fact] public void WalkCheck_StraightLine_IsBlocked()      // [Sen] from Spot → Blocks contains "Islands/Fishing Hub/Buildings/Building/Part"
[Fact] public void Plan_SpotToSen_WalksClear()             // Error null; WalkCheck.Blocks(...) empty; Length <= 165 * 1.2; last within 3 of Sen
[Fact] public void Plan_SenToSpot_WalksClear()             // reverse, same assertions with goal Spot
[Fact] public void Plan_FarSideOfPond_ReachesSen()         // from the route sample farthest from Spot (the far side of the pond): Error null, Blocks empty
```

- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter NavSnapshotTests`. Expected: the two `WalkCheck`
  tests PASS (helpers only); the `Plan_*` tests PASS if Task 1 is right. If a `Plan_*` test fails, fix
  `NavPathfinder` (not the oracle) and re-run; log the waypoint list in the failure message.
- [ ] **Step 3: Commit** `test(nav): pathfinder on the live Fishing Hub snapshot`

---

### Task 3: Reading the world from Roblox

**Files:**
- Create: `src/SupaGPO.Core/Navigation/WorldGeometryReader.cs`
- Modify: `src/SupaGPO.Core.Tests/FakeRobloxWorld.cs` (offsets `Primitive.Size` 452, `Primitive.Flags` 446,
  `PrimitiveFlags.CanCollide` 8; helper `SetBox(long part, Vector3 center, Vector3 size, bool canCollide = true)`
  writing identity rotation, position, size, flags)
- Test: `src/SupaGPO.Core.Tests/WorldGeometryReaderTests.cs`

**Interfaces:**
- Consumes: `RobloxInstances` (`GetChildren`, `GetName`, `GetClassName`, `FindChild`, `FindChildOfClass`,
  `GetPromptObjectText`, `TryGetPartPosition`), `IRobloxMemory.TryReadBytes`, `WorldBox`.
- Produces:
  - `public sealed class WorldGeometryReader(RobloxInstances inst, Func<long> workspace)` with
    `IReadOnlyList<WorldBox> Read(Vector2 min, Vector2 max, string? excludePathPrefix = null)`: CanCollide parts of
    the listed classes whose `FootprintXZ` overlaps [min,max]; `Path` is relative to Workspace
    (`Islands/Fishing Hub/...`); one `TryReadBytes(prim + Rotation, Size + 12 - Rotation)` per part.
  - `public sealed class SenLocator(RobloxInstances inst, Func<long> workspace)` with `Vector3? Find()`:
    HRP (or prompt part) position of `Workspace/NPCs/Blacksmith Sen`, null when missing; `const string ModelPath = "NPCs/Blacksmith Sen"`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Read_KeepsCollidableParts_InTheBox()   // Islands/A/Floor (in box, collide) kept with Path "Islands/A/Floor", center/size exact; NoCollide part dropped; part 500 studs away dropped
[Fact] public void Read_SkipsCharactersAndCamera()        // part under PlayerCharacters/Bob dropped; part under Camera dropped
[Fact] public void Read_ExcludesTheTargetModel()          // excludePathPrefix "NPCs/Blacksmith Sen" drops NPCs/Blacksmith Sen/UpperTorso, keeps NPCs/Romi/UpperTorso
[Fact] public void Read_IgnoresNonPartClasses()           // Model, Folder, Attachment children with no primitive → no box, no throw
[Fact] public void SenLocator_FindsSen_OrNull()           // NPCs/Blacksmith Sen/HumanoidRootPart at (93.7,11.2,-1284.7) → that; no NPCs folder → null
```

- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter "WorldGeometryReaderTests"` → FAIL.
- [ ] **Step 3: Implement** both classes in `WorldGeometryReader.cs` (iterative stack walk, offsets resolved once
  per `Read`; unreadable offsets → empty list).
- [ ] **Step 4: Run** the filter → PASS; full `dotnet test src/SupaGPO.Core.Tests` → PASS.
- [ ] **Step 5: Commit** `feat(nav): read Workspace parts and find Blacksmith Sen`

---

### Task 4: Craft trips walk a route or a planned path

**Files:**
- Create: `src/SupaGPO.Core/Fishing/CraftPaths.cs`
- Modify: `src/SupaGPO.Core/Fishing/LegendaryCraftRunner.cs`, `src/SupaGPO.Core/Fishing/GpoFishingMacro.cs`
- Test: `src/SupaGPO.Core.Tests/CraftPathsTests.cs`; existing `RouteWalkerAndCraftTests` must stay green unchanged

**Interfaces:**
- Consumes: `RecordedFishingRoute` (`PathToCheckpoint`, `ValidateStart`, `ValidateFishingSpot`, `Checkpoints`),
  `NavPlan` (Task 1), `FishingSetup`.
- Produces:
  - `public enum CraftPathKind { OwnRoute, BuiltInRoute, Planned }`
  - `public interface ICraftPaths { CraftPathKind Kind { get; } string? Validate(Vector3 position);
    IReadOnlyList<Vector3>? ToSen(Vector3 from); IReadOnlyList<Vector3>? Back(Vector3 from, Vector3 spot); }`
    `Back` ends with `spot`.
  - `public sealed class RouteCraftPaths(RecordedFishingRoute route, CraftPathKind kind) : ICraftPaths`: today's
    logic moved out of the runner (`Validate` = checkpoint check + `ValidateStart`, `ToSen` =
    `PathToCheckpoint(from,"crafting")`, `Back` = `PathToCheckpoint(from,"fishing")` + spot).
  - `public sealed class PlannedCraftPaths(Func<Vector3, Vector3, NavPlan> plan, Func<Vector3?> sen) : ICraftPaths`:
    `Validate` → `Blacksmith Sen not found nearby` when `sen()` is null, else plans to Sen and caches it; a plan
    error becomes the exact no-path copy (Global Constraints); `ToSen` returns the cached plan; `Back` plans
    from → spot and appends `spot`; `LastPlan` (the last `NavPlan`, for logging).
  - `public static class CraftPathChooser { public static ICraftPaths? Choose(RecordedFishingRoute? own,
    RecordedFishingRoute? builtIn, FishingSetup? setup, Vector3? position, Func<ICraftPaths> planned); }`:
    own → `RouteCraftPaths(own, OwnRoute)`; built-in when `setup` and `position` given, the spot passes
    `ValidateFishingSpot` and the position `ValidateStart` → `RouteCraftPaths(builtIn, BuiltInRoute)`;
    setup given → `planned()`; else null.
  - `LegendaryCraftRunner.Start(ICraftPaths? paths, FishingSetup? setup, FishingSettings settings, long now)`;
    the existing `Start(RecordedFishingRoute? route, ...)` stays and wraps
    `route is null ? null : new RouteCraftPaths(route, CraftPathKind.OwnRoute)`. `Validate` keeps its messages
    (`Crafting route is empty` when paths is null). Walk failures of a `Planned` trip end with
    ` Record a route in Settings → Advanced.`
  - `GpoFishingMacro` constructor gains `Func<ICraftPaths?>? craftPaths = null`; `TryStartCraft` uses
    `craftPaths?.Invoke()` when given, else wraps `_craftRoute()` as today. `craftRoute` stays for the spot walk.

- [ ] **Step 1: Write the failing tests** (`CraftPathsTests`; the route is the small one from
  `RouteWalkerAndCraftTests.Route()`, copied into a local helper; `plan` is a stub returning fixed `NavPlan`s)

```csharp
[Fact] public void Choose_OwnRoute_Wins()                     // own present → Kind OwnRoute even when the spot is far from it
[Fact] public void Choose_BuiltIn_WhenSpotNearIt()            // spot 5 studs from built-in, position on it → Kind BuiltInRoute
[Fact] public void Choose_Planned_WhenSpotAway()              // spot 30 studs from built-in → planned() called, Kind Planned
[Fact] public void Choose_NoSetup_Null()                      // setup null → null (runner then says "Fishing camera not saved")
[Fact] public void Planned_SenMissing_Explains()              // sen() null → Validate == "Blacksmith Sen not found nearby"
[Fact] public void Planned_NoPath_SaysRecord()                // plan returns Error → Validate == "No walkable path to Blacksmith Sen from your spot. Record a route in Settings → Advanced."
[Fact] public void Planned_Back_EndsAtSpot()                  // Back(from, spot)[^1] == spot
[Fact] public void Runner_PlannedTrip_WalksPlanAndBack()      // runner.Start(planned, Setup(), ...) with the sim from RouteWalkerAndCraftTests: walks ToSen waypoints, then Back ends at the saved spot
[Fact] public void Runner_PlannedWalkStuck_SaysRecord()       // walker stalls → FailureReason ends with "Record a route in Settings → Advanced."
```

- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter CraftPathsTests` → FAIL.
- [ ] **Step 3: Implement** `CraftPaths.cs`, then change the runner to keep an `ICraftPaths _paths` instead of
  `_route` (the two `PathToCheckpoint` call sites become `_paths.ToSen(...)` / `_paths.Back(...)`), then the macro.
- [ ] **Step 4: Run** the full suite `dotnet test src/SupaGPO.Core.Tests` → PASS (including the unchanged
  `RouteWalkerAndCraftTests` and `GpoFishingMacroTests`).
- [ ] **Step 5: Commit** `feat(craft): walk a planned path to Sen when the built-in route does not fit`

---

### Task 5: Wiring, route text, live check

**Files:**
- Modify: `src/SupaGPO.Presentation/RuntimeHost.cs`, `ViewModels/SettingsViewModel.cs`,
  `ViewModels/AutomationViewModel.cs`

**Interfaces:**
- Consumes: `WorldGeometryReader`, `SenLocator` (Task 3), `NavPathfinder` (Task 1), `CraftPathChooser`,
  `PlannedCraftPaths`, `GpoFishingMacro(craftPaths:)` (Task 4).
- Produces: `RouteSource.Auto`; `RuntimeHost.CraftPaths()` → `ICraftPaths?`.

- [ ] **Step 1: `RuntimeHost`.** Build `WorldGeometryReader` and `SenLocator` from `_characterReader.Instances`
  and `_reader.ReadWorkspace`. `PlanPath(from, to)`: read boxes over the XZ bounds of from/to ± 60 excluding
  `SenLocator.ModelPath`, run `NavPathfinder.Plan`, log `Path to Sen: {Length:0} studs, {n} waypoints,
  {parts} parts, {ms} ms` or the error, and write the waypoints to `%APPDATA%\SupaGPO\debug\last-path.json`
  (`{"from":[..],"to":[..],"error":..,"waypoints":[[x,y,z],..]}`). `CraftPaths()` = `CraftPathChooser.Choose(own
  route file, BuiltInRoute.Value, Settings.FishingSetup, CharacterPosition(), () => new PlannedCraftPaths(PlanPath,
  senLocator.Find))`; pass `craftPaths: CraftPaths` to the macro. If the geometry read + plan takes over 1000 ms
  in the log, set the status `Auto Craft · finding a path to Blacksmith Sen` before planning.
- [ ] **Step 2: Route source.** `Source` returns `Auto` when there is no own route and the saved spot fails the
  built-in route's `ValidateFishingSpot`; texts: `RouteSourceText` → `Found automatically from your spot`,
  Settings route status → `Finding the path automatically`. `RouteMissing` stays `Source == None`. Save spot
  no longer appends the 10-stud warning when the source becomes `Auto`.
- [ ] **Step 3: Build** `dotnet build src/SupaGPO.Presentation` → `Build succeeded`; full Core suite → PASS.
- [ ] **Step 4: Live check (player present, Roblox open, announced before any window or input):**
  (a) current spot → Automation says `Built in · nothing to set up`, Auto Craft walks the route as before;
  (b) save a spot on the far side of the pond → text becomes `Found automatically from your spot`; Auto Craft
  logs `Path to Sen: …`, walks to Sen without a stall, crafts, walks back, resumes fishing; geometry+plan time
  noted from the log; (c) restore the original spot (Save spot at the old place).
- [ ] **Step 5: Commit** `feat(craft): find the path to Sen automatically from any spot`
