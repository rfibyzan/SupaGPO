# Fishing Spot Sessions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Face the water before every cast (shift lock on/off, checked from memory), and replace "Save again" with a
Save session (tap the water) and an Edit session (walk back, restore, drag the circle, test cast).

**Architecture:** Two Core state machines, `FacingAligner` (used by the macro and the sessions) and
`SpotEditSession` (walk → camera → facing → adjust → test cast), stepped like `CameraAligner`. RuntimeHost drives the
session on a background loop; a new `SpotSessionWindow` covers Roblox's client area and switches between
click-through and mouse-catching.

**Tech Stack:** C# / .NET 8, Avalonia 11.3.22, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-03-fishing-spot-sessions-design.md` (mockups 09, 10, 11 in
`docs/superpowers/specs/ui-mockups/`).

## Global Constraints

- dotnet at `D:\Tools\dotnet` (prepend to PATH); stop `SupaGPO.Presentation.exe` before building.
- Tests: `dotnet test src/SupaGPO.Core.Tests` (whole suite green at the end of each task).
- UI copy in English, no em dash, card titles in Finger Paint (`Classes="display"`), zinc tokens from `App.axaml`.
- No keyboard hotkeys for the sessions; buttons only.
- `FishingSetup` keeps its fields; the Edit session changes only `CursorU`/`CursorV`.
- A test cast never plays a minigame. A session never leaves keys or buttons held or a window on top.
- Live steps: the player is present; announce before opening a window or sending input. Never push.

## Review Focus

1. The Roblox window moved or resized between saving and casting: the click point is stored as a fraction of the
   client area, so it must be computed from the window that covers exactly the client area (any DPI).
2. Roblox closes or detaches while a session is open: the session cancels, keys and buttons are released, the window
   closes.
3. The character's facing cannot be read (respawn, loading): the facing step fails, fishing still casts.
4. A fish bites during the test cast's watch time: the rod slot is pressed twice, no reel click is sent.
5. F1 (or the Start button) while a session is open: fishing does not start.

---

### Task 1: FacingAligner

**Files:**
- Create: `src/SupaGPO.Core/Fishing/FacingAligner.cs`
- Create: `src/SupaGPO.Core.Tests/FacingAlignerTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public enum FacingState { Aligned, Working, Failed }
  public sealed class FacingAligner(IInput input, Func<(double X, double Z)?> characterLook,
      Func<(double X, double Z)?> cameraLook)
  {
      public const double ToleranceDeg = 20;
      public const ushort ShiftKey = 0xA0;        // VK_LSHIFT: Roblox's shift lock switch
      public const int SettleMs = 250;            // after each Shift press
      public const int MaxTries = 2;
      public string Status { get; }
      public int WaitMs { get; }                  // how long to wait before the next Step while Working
      public FacingState Step(long now);
      public void Reset();
      public static double AngleDeg((double X, double Z) a, (double X, double Z) b);
  }
  ```

- [ ] **Step 1: Write the failing tests** in `FacingAlignerTests.cs`, with a `SimBody` whose character look follows
  the camera look while shift lock is on (each `TapKey(0xA0)` on `FakeInput` toggles the lock through a callback):
  - `AngleDeg_IsTheAngleBetweenDirections`: `AngleDeg((1,0),(0,1)) == 90`, `AngleDeg((1,0),(-1,0)) == 180`,
    `AngleDeg((1,0),(1,0)) == 0` (within 1e-9).
  - `AlreadyFacingTheCamera_PressesNothing`: body 10° off → first `Step` returns `Aligned`, no `TapKey160` in
    `FakeInput.Calls`.
  - `FacingSideways_ShiftOnThenOff_ThenAligned`: body 90° off → `Step` sequence (advancing `now` by `WaitMs`) ends
    `Aligned`; `Calls` holds exactly two `TapKey160`.
  - `ShiftLockOff_FailsAfterTwoTries`: the sim ignores Shift → ends `Failed`, exactly four `TapKey160`, `Status ==
    "Character is not facing the water. Turn on Shift Lock Switch in Roblox settings."`.
  - `UnreadableFacing_Fails`: `characterLook` returns null → `Failed`, `Status == "Cannot read the character's
    facing"`, no keys.
  - `Reset_StartsOver`: after `Failed`, `Reset()` then a body that now faces the camera → `Aligned`.

- [ ] **Step 2: Run** `dotnet test src/SupaGPO.Core.Tests --filter FacingAlignerTests`. Expected: build fails,
  `FacingAligner` not defined.

- [ ] **Step 3: Implement `FacingAligner`.** `Step` is a no-op returning `Working` while `now` is before the next
  allowed time. Order per try: check (within tolerance → `Aligned`), Shift (lock on), wait `SettleMs`, Shift (lock
  off), wait `SettleMs`, check. After `MaxTries` tries → `Failed` with the message above. Angles compare the two
  horizontal directions only (`atan2` of the cross and dot product), so the yaw convention does not matter.

- [ ] **Step 4: Run** the filter again. Expected: PASS (6 tests).

- [ ] **Step 5: Commit** `feat(fishing): FacingAligner turns the character to the camera with shift lock`

### Task 2: The macro faces the water before every cast

**Files:**
- Modify: `src/SupaGPO.Core/Fishing/GpoFishingMacro.cs` (constructor, `FishingPhase.CastDown`, `CastUp`)
- Modify: `src/SupaGPO.Presentation/RuntimeHost.cs` (construction near `_camera`)
- Test: `src/SupaGPO.Core.Tests/FacingAlignerTests.cs`

**Interfaces:**
- Consumes: `FacingAligner` (Task 1).
- Produces: `GpoFishingMacro(..., FacingAligner? facing = null)` (last optional parameter); `RuntimeHost` field
  `_facing` (Task 4 uses it).

- [ ] **Step 1: Write the failing tests** (pattern of `CameraAlignerTests.Macro_RestoresTheCameraBeforeCasting`):
  - `Macro_FacesTheCameraBeforeCasting`: body 90° off, a saved spot, macro stepped until `Phase == CastUp`; in
    `FakeInput.Calls` two `TapKey160` come before the first `LeftDown`.
  - `Macro_AlreadyFacing_NoShift`: body facing the camera → no `TapKey160`, still reaches `CastUp`.
  - `Macro_FacingFails_CastsAnyway`: sim ignores Shift → reaches `CastUp`; `StatusText` was set to the facing
    message plus " · fishing anyway" at some step (record statuses through `StatusChanged`).
- [ ] **Step 2: Run** the filter. Expected: fails (constructor has no `facing` parameter).
- [ ] **Step 3: Implement.** In `CastDown`, right after `RestoreFishingCamera`: `if (FaceCamera(now) is int wait)
  return wait;` where `FaceCamera` returns `WaitMs` while `Working`, logs and sets `"{Status} · fishing anyway"` once
  on `Failed`, and null otherwise. `CastUp` calls `_facing?.Reset()` so the next cast checks again. Skip the step when
  `_setup()` is null (no saved spot: nothing to face). In RuntimeHost: `_facing = new FacingAligner(_input, () => {
  _characterReader.Refresh(); return _characterReader.CharacterLook; }, () => _characterReader.CameraLook);` and pass
  `facing: _facing` to the macro.
- [ ] **Step 4: Run** the whole suite. Expected: all pass.
- [ ] **Step 5: Commit** `feat(fishing): face the water before every cast`

### Task 3: SpotEditSession

**Files:**
- Create: `src/SupaGPO.Core/Fishing/SpotEditSession.cs`
- Create: `src/SupaGPO.Core.Tests/SpotEditSessionTests.cs`
- Modify: `src/SupaGPO.Core.Tests/CameraAlignerTests.cs`, `Fakes.cs` (move `SimCamera` to `Fakes.cs` as a public
  test helper so both test files use it)

**Interfaces:**
- Consumes: `FacingAligner` (Task 1), `CameraAligner`, `RouteWalker`, `FishingSpotApproach.Plan`,
  `FishingUiReading`.
- Produces:
  ```csharp
  public enum SpotEditState { Idle, Walking, Camera, Facing, Adjust, TestCamera, TestFacing, TestCast,
      TestWatch, TestReelIn, TestPutAway, Failed, Cancelled }
  public sealed class SpotEditSession(IInput input, RouteWalker walker, Func<Vector3?> position,
      Func<RecordedFishingRoute?> route, CameraAligner camera, FacingAligner facing, Func<PixelRect?> client,
      Func<FishingUiReading?> fishingUi, Func<FishingSettings> settings)
  {
      public const int WatchMs = 2000;            // time to see where the line lands
      public const int PutAwayGapMs = 400;        // between the two rod slot presses
      public SpotEditState State { get; }
      public string Status { get; }               // the step text the window shows
      public string? Error { get; }               // set with Failed
      public bool Begin(FishingSetup setup, long now);
      public int Step(long now);                  // wait in ms before the next Step
      public bool TestCast(double u, double v, long now);   // only from Adjust
      public void Cancel();
  }
  ```

- [ ] **Step 1: Write the failing tests** (FakeInput, `SimCamera`, a `SimBody` as in Task 1, position func):
  - `Begin_AtTheSpot_TurnsCameraFacesThenAdjust`: position = spot → states visit `Camera`, `Facing`, end `Adjust`;
    no walking keys (`KeyDown87` absent).
  - `Begin_AwayFromTheSpot_WalksFirst`: position 6 studs away → `State == Walking` after `Begin`; after the position
    func starts returning the spot, stepping ends in `Adjust`.
  - `Begin_PositionUnreadable_Fails`: `Begin` returns false, `State == Failed`, `Error == "Cannot read character
    position"`.
  - `Begin_CameraFails_FailsWithTheCameraMessage`: a camera that never moves → `Failed`, `Error` starts with "Could
    not turn the camera".
  - `TestCast_CastsWaitsThenReelsInWithAClick`: from `Adjust`, `TestCast(0.25, 0.5, t)`; the calls after it contain
    `MoveCursor` at (client.X + 0.25·W, client.Y + 0.5·H), `LeftDown`, `LeftUp`, and after `WatchMs` a second
    `LeftDown`, `LeftUp`; no rod slot `TapKey`; ends in `Adjust`.
  - `TestCast_FishBites_PutsTheRodAwayAndBack`: `fishingUi` returns an `Active` reading during the watch → exactly
    one `LeftDown`, two `TapKey` of `0x30 + RodSlot`, ends in `Adjust`.
  - `TestCast_OutsideAdjust_IsRefused`: during `Walking`, `TestCast` returns false.
  - `Cancel_ReleasesKeysAndButtons`: during `Walking`, `Cancel()` → `State == Cancelled`, `HeldKeys` empty,
    `ReleaseAll` in `Calls`.
- [ ] **Step 2: Run** `--filter SpotEditSessionTests`. Expected: build fails, `SpotEditSession` not defined.
- [ ] **Step 3: Implement.** `Begin` plans with `FishingSpotApproach.Plan(from, spot, route())` (error → `Failed`
  with that error), empty path → `Camera`. Walking: `walker.Step`, Arrived → `Camera` (`camera.Reset()`), failure →
  `Failed` "Could not walk to the fishing spot". Camera: `camera.Step(setup.CameraTarget(), cursor at the saved
  point)`, Aligned → `Facing` (`facing.Reset()`), Failed → `Failed` "Could not turn the camera: {camera.Status}".
  Facing: Aligned or Failed → `Adjust` (a facing failure keeps its message in `Status`). Test cast: `TestCamera` →
  `TestFacing` → `TestCast` (move cursor to (u, v), `LeftDown`, after `settings().CastClickMs` `LeftUp`) →
  `TestWatch` (minigame Active → `TestPutAway`; `WatchMs` passed → `TestReelIn`) → `TestReelIn` (same click) or
  `TestPutAway` (rod key, `PutAwayGapMs`, rod key) → `Adjust`. Status texts: "Walking to the fishing spot",
  "Turning the camera", "Facing the water", "Casting", "Watching the line", "Reeling in", "Putting the rod away".
- [ ] **Step 4: Run** the whole suite. Expected: all pass.
- [ ] **Step 5: Commit** `feat(fishing): SpotEditSession walks back, restores the view and test casts`

### Task 4: RuntimeHost session API

**Files:**
- Modify: `src/SupaGPO.Presentation/RuntimeHost.cs`

**Interfaces:**
- Consumes: `SpotEditSession` (Task 3), `_facing` (Task 2), the existing walker, camera, fishing UI reader.
- Produces:
  ```csharp
  public bool SpotSessionOpen { get; }
  public event Action? SpotSessionChanged;          // raised on every session state change (any thread)
  public SpotEditSession? SpotEdit { get; }
  public string? CanStartSpotSession();             // null when allowed, else the reason (not attached, fishing runs)
  public string SaveFishingSetup(double u, double v);   // replaces the cursor-based SaveFishingSetup()
  public void OpenSpotSave();                       // marks the session open (the window does the tap)
  public string? BeginSpotEdit();                   // null on start, else the reason; focuses Roblox first
  public bool TestCastSpot(double u, double v);
  public void EndSpotSession(bool save, double u = 0, double v = 0);   // Edit: saves CursorU/V when save
  ```
- [ ] **Step 1: Implement.** `SaveFishingSetup(u, v)` keeps today's reads and result text without the cursor
  checks. `BeginSpotEdit` focuses Roblox (`_input.TryFocusWindow`), waits 300 ms, `Begin`s the session and runs a
  background loop that calls `Step` until `Adjust`, `Failed` or `Cancelled` (again after each `TestCastSpot`),
  raising `SpotSessionChanged` on state or status change. `EndSpotSession` cancels the session, stores
  `Settings.FishingSetup = setup with { CursorU = u, CursorV = v }` when saving, clears `SpotSessionOpen`. Detach
  while open → `EndSpotSession(false)`. Every place that starts fishing (`Toggle` from the hotkey and the Home
  button) refuses while `SpotSessionOpen` with status "Finish the fishing spot session first".
- [ ] **Step 2: Build** `dotnet build src/SupaGPO.Presentation`. Expected: errors only at the old
  `SaveFishingSetup()` caller in `HomeViewModel` (fixed in Task 5); the suite still passes.
- [ ] **Step 3: Commit** with Task 5 (the build is red until the view model moves).

### Task 5: SpotSessionWindow and the Home buttons

**Files:**
- Create: `src/SupaGPO.Presentation/Views/SpotSessionWindow.axaml`, `.axaml.cs`, `SpotSessionBar.axaml`, `.axaml.cs`
- Modify: `src/SupaGPO.Presentation/App.axaml.cs`, `Views/HomeView.axaml`, `ViewModels/HomeViewModel.cs`

**Interfaces:**
- Consumes: Task 4's API.

- [ ] **Step 1: Window.** Borderless, topmost, no taskbar, transparent, placed exactly over
  `App.Host.RobloxWindowRect` (physical pixels: set `Position` and size through `RenderScaling`). Modes:
  - `Save` (mockup 09): catches the mouse; scrim `#59000000`, card "Tap the water" (display font) with "Click where
    your line should land. Position, facing and camera are saved with it.", bar "Save fishing spot · Esc or Cancel
    keeps the old spot · Cancel"; a dashed 36 px ring follows the pointer. Left press: `u = x / Bounds.Width`,
    `v = y / Bounds.Height` → `SaveFishingSetup(u, v)` → close and show the result in Home. Esc or Cancel → close.
  - `Ready` (mockup 10): click-through (`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`, as `OverlayWindow`), because the
    camera drag starts at the saved point and must reach Roblox; card "Getting your spot ready" with the three steps
    (current one marked), bar "Edit fishing spot · Hands off the mouse and keys for a moment · Cancel". On `Failed`:
    the card shows the error.
  - **The bar is its own small window** (`SpotSessionBar`, never click-through, no activate), centred at the bottom of
    the Roblox area, so its buttons work in every mode while the big layer lets the camera drag through.
  - `Adjust` (mockup 11): catches the mouse; circle 52 px at the saved point, dashed ring at the old point once it
    moved, bar "Drag the circle onto the water · At your spot · camera and facing restored · Test cast · Cancel ·
    Save".
  - `Testing`: click-through, bar text from `SpotEdit.Status`; back to `Adjust` when the session is in `Adjust`.
  Switching click-through on and off toggles the extended style on the window handle.
- [ ] **Step 2: Home.** The "Fishing spot saved" row gets **Save** and **Edit** (Edit only when a spot is saved);
  both disabled while fishing runs, while not attached, or while a session is open; the countdown command is
  removed. While a session is open the row shows "Editing the fishing spot".
- [ ] **Step 3: App.** Open and close the layer and the bar together like `OpenOverlayAdjust` (hide the status
  overlay while they are open, show it after); close both on `SpotSessionChanged` when the session ends.
- [ ] **Step 4: Build and run the suite.** Expected: build OK, all tests pass.
- [ ] **Step 5: Commit** `feat(ui): Save and Edit fishing spot sessions over Roblox`

### Task 6: Live check (player present)

- [ ] **Step 1 (announced):** Save session at the current spot: the card shows, the ring follows the pointer, one
  click saves (log line "Fishing spot saved at …"), the click does not cast.
- [ ] **Step 2:** Edit session from a few studs away: the character walks back, the camera turns, the character faces
  the water, the circle sits on the saved point. Drag it, Test cast: the line lands at the circle and is reeled in
  after about 2 s. Save; the new point is in `preferences.json`.
- [ ] **Step 3:** Fishing with Auto Craft (Every 1): after the trip back from Sen the log shows the facing step and
  the cast lands in the pond.
- [ ] **Step 4:** Restore the owner's settings and own route from `%APPDATA%\SupaGPO\backup-livecheck\` (app closed)
  unless the owner keeps the new spot.
