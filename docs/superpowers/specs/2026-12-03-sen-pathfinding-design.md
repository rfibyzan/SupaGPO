# Pathfinding to Blacksmith Sen

## Intent

New players should get Auto Craft working without recording a route. The built-in route (shipped in `3ff2693`)
covers players who fish near it. For a player whose saved fishing spot is away from that route, SupaGPO finds a
walkable path to Blacksmith Sen and back by itself, from the island's geometry read out of Roblox's memory.
Recording stays as the last resort.

## Findings this design rests on (live, 2026-12-03, Fishing Hub)

- Sen is `Workspace/NPCs/Blacksmith Sen`, prompt on `UpperTorso` with ObjectText "Blacksmith Sen", HRP at
  (93.7, 11.2, -1284.7). Same lookup shape as `FishBuyerLocator`.
- Collidable parts are readable: `BasePart.Primitive` → `Primitive.Position` (212), `Primitive.Rotation` (176,
  row-major 3×3, columns = local axes), `Primitive.Size` (452), `Primitive.Flags` (446) bit
  `PrimitiveFlags.CanCollide` (8). 7,809 instances under Workspace; 578 collidable parts around the pond and Sen,
  554 of them `Islands/Fishing Hub`. Every step of both walks below stands on a part, so Terrain is not needed here.
- A walk simulator over those parts (step-up ≤ 2.5, body from feet+2.75 to feet+5, radius 0.8):
  the built-in route from the saved spot to Sen (165 studs) has **0 blocked steps** (calibration); the straight
  line (124 studs) is **blocked at 73 studs** by `Islands/Fishing Hub/Buildings/Building/Part`, a 17 × 1.5 × 10
  slab at body height. Straight-line walking (what vendor and Fish Buyer use) does not reach Sen from this spot.
- `RouteWalker` steers in 8 directions relative to the camera (octants of 45°), passes a waypoint within 3.5
  studs, never jumps or turns the camera, and fails after 3 s without 1 stud of progress.
- Snapshot of the parts for offline tests: `docs/superpowers/specs/sen-pathfinding/fishing-hub-geometry.json`
  (sen, saved spot, and each part's path, class, center, size, rotation).

## Goals

- Auto Craft reaches Sen and returns to the saved spot for a player whose spot is away from the built-in route,
  with nothing to record.
- The path keeps clear of walls, so 8-way steering and the 3.5-stud waypoint radius do not scrape into them.
- The pathfinder is generic (any point to any point on the read geometry), so vendor, Fish Buyer and the
  return-to-spot walk can use it later without changes to it (approach C, not built now).

## Non-goals

- Using it for vendor, Fish Buyer or the start-up spot walk in this step.
- Terrain (voxel ground, water), ladders, ziplines, jumping, swimming.
- Other islands than the one Sen is on.

## Anti-goals

- Changing behaviour for players near the built-in route: they keep the proven route exactly as today.
- A path that leads into water, off a ledge it cannot climb back, or through a gap the character does not fit.
- Silent failure: when no path is found the player is told what to do (record a route).

## Approaches

| | Approach | Trade-off |
|---|---|---|
| **A (picked)** | Pathfinding only as Sen's fallback, when the saved spot is away from the built-in route; pathfinder written generic | Proven route untouched; two systems side by side for now |
| B | Pathfinding first for Sen, route as fallback | Shortest path for everyone, but replaces a proven walk before pathfinding is proven |
| C | Pathfinding for every walk (Sen, vendor, Fish Buyer, return to spot) | Most consistent, largest change and live test; the later step after A proves out |

The player picked A, with the code ready for C.

## Design

### Route choice for the Sen trip (Auto Craft)

1. The player's own recorded route, when it exists and parses: as today.
2. Otherwise the built-in route, when the saved spot is within 10 studs of it
   (`RecordedFishingRoute.ValidateFishingSpot`, the original's rule) and the character within 150 studs of it
   (`ValidateStart`): as today.
3. Otherwise pathfinding: from the character to Sen (found live), and back from Sen to the saved spot.
4. No path: Auto Craft stops with "No walkable path to Blacksmith Sen from your spot. Record a route in
   Settings → Advanced." (shown where Auto Craft errors show today).

The return trip uses the same kind as the trip out: a route trip returns along the route (today's behaviour), a
pathfinding trip plans a new path from the character's position at Sen to the saved spot.

### Geometry (Core, read side)

`WorldGeometryReader` (new, next to `RobloxInstances`): reads collidable parts whose bounds touch a box (the start,
the goal, plus a 60-stud margin), walking Workspace but skipping `Camera`, `PlayerCharacters`, `Terrain`,
`Effects`, `Projectiles`, `Ragdolls`. Part classes: Part, MeshPart, UnionOperation, WedgePart, CornerWedgePart,
TrussPart, SpawnLocation, Seat, VehicleSeat, PartOperation, IntersectOperation, NegateOperation. One read of 288
bytes from `Primitive+176` per part. Returns `WorldBox(Path, Center, HalfSize, Rotation)`. Read once per plan.
NPC bodies are obstacles, except the target NPC's own model (the walk ends at its prompt anyway).

### Pathfinder (Core, pure, testable)

`NavPathfinder.Plan(IReadOnlyList<WorldBox> world, Vector3 from, Vector3 to, NavOptions)` →
`NavPlan(IReadOnlyList<Vector3>? Waypoints, string? Error)`:

- **Grid:** 1-stud cells in XZ over the read box. For each cell, the floors: the tops of solid columns found by
  sampling the cell centre (oriented-box containment, as the probe did). A cell may have several floors
  (a deck above ground).
- **Standable floor:** body space free from floor+0.25 to floor+5 within radius 1.0 around the cell centre
  (character radius 0.8 plus margin).
- **Moves:** to the 8 neighbours. Up at most 2.0 studs, down at most 8 studs. Diagonals only when both side cells
  allow it (no corner cutting).
- **Cost:** horizontal distance, plus a clearance penalty for cells within 2 studs of a wall, so the path keeps to
  the middle of passages, plus a small cost per stud climbed.
- **Search:** A* from the floor under `from` (highest standable floor at or below the HRP, within 6 studs) to any
  standable cell within 3 studs (horizontal) of `to`.
- **Waypoints:** string-pulled. Drop a waypoint when the straight segment between its neighbours stays on
  standable cells with full clearance and no climb above 2 studs along it. Keep waypoints at least 4 studs apart,
  as `RecordedFishingRoute.PathTo` does. Positions are HRP heights (floor + the HRP offset measured at `from`).
- **Errors:** "Start is not on readable ground", "Destination is not reachable from here" (no path; the Sen trip shows the "Record a route" message instead), "Too far"
  (start to goal over 400 studs).
- Character numbers live in `NavOptions` (radius, height, step, drop, clearance, cell size), defaults as above.

### Wiring (Presentation)

- `RuntimeHost` gets `SenLocator` (`Workspace/NPCs/Blacksmith Sen`, like `FishBuyerLocator`) and a
  `Func<Vector3, Vector3, NavPlan>` built from `WorldGeometryReader` + `NavPathfinder`.
- `LegendaryCraftRunner` takes the route choice above: `Validate`/`Start` accept either the recorded route or a
  planned path; walking, the prompt check at Sen and everything at Sen stay as they are.
- `RouteSourceText` (Automation → Route to Blacksmith Sen): "Own route", "Built in · nothing to set up",
  or, when the saved spot is away from the built-in route, "Found automatically from your spot".
- Logging: the plan's length, waypoint count and time; on failure the reason. The last plan's waypoints are written
  to `%APPDATA%\SupaGPO\debug\last-path.json` for bug reports.

### Tests

- On the snapshot: a path from the saved spot to Sen exists, every waypoint segment passes the probe's walk check
  (no blocked step), it does not cross the blocking slab's footprint at body height, and it is shorter than the
  route's 165 studs + 20 %.
- Synthetic worlds: a wall forces a detour; a 3-stud step is refused and a 2-stud one accepted; a gap of 1.5 studs
  is refused (radius); a deck above ground is used as a floor; no floor under the start gives the start error;
  an unreachable goal gives the reachability error.
- Route choice: spot within 10 studs of the built-in route → route; spot 30 studs away → pathfinding; own route
  file → own route regardless.

### Live check

From a saved spot away from the built-in route (for example the far side of the pond): Auto Craft walks to Sen
without getting stuck, crafts, walks back to the spot and resumes fishing. From the current spot nothing changes
(the built-in route is used).

## Left to the builder

- File and class names beyond those above; how `LegendaryCraftRunner` receives the two kinds of path.
- Whether string-pulling samples the segment every 0.25 or 0.5 studs, if both pass the tests.
- How long the geometry read takes on a live client; if it exceeds 1 s, read it on the macro thread before the
  trip starts and say so in the status line ("Auto Craft · finding a path to Blacksmith Sen").
