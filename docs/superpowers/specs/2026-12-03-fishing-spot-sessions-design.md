# Fishing spot: Save and Edit sessions, facing the water

Date: 2026-12-03 · Branch: ui-redesign · Mockups: `ui-mockups/09-save-spot-tap-water.png`,
`10-edit-spot-getting-ready.png`, `11-edit-spot-move-circle.png` (`supagpo-fishing-spot.figcraft`)

## Why

- **Facing.** After any walk (Blacksmith Sen, bait vendor, Fish Buyer, the walk to the spot at start), SupaGPO
  restores the camera and the cursor but not the character's facing. The character keeps facing the way the last
  key moved it (after D it faces right, at worst backwards), so the line does not reach the pond even though the
  click is on the water. The saved facing (`CharLookX/Z`) is stored today but never used.
- **Saving the spot is a one-shot.** "Save again" counts down 3 s in the SupaGPO window while the player looks at
  Roblox, then takes position, camera and cursor in that one moment. If any part is off, everything is redone with
  the same preparation. There is no way to see the saved click point or to adjust it.

## Goals

1. Before every cast that follows a walk, the character faces the camera direction, and this is checked.
2. **Save session:** the player sets position, facing and camera in Roblox, presses Save in SupaGPO, then taps the
   water on an overlay. That tap saves everything at once. No countdown.
3. **Edit session:** SupaGPO walks to the saved spot, restores camera and facing, then shows the saved click point
   as a circle the player drags. Test cast shows where the line lands; Save keeps the new point.

## Non-goals

- No keyboard hotkeys for these sessions: everything is started and finished with buttons (owner's call).
- No change to how fishing, refill, selling or Auto Craft work, apart from the facing step.
- No new stored fields: `FishingSetup` stays as it is.

## Anti-goals

- A test cast must never catch a fish or play a minigame.
- A session must never leave the macro half-running or a full-screen window stuck on top.
- The overlay must not swallow the camera drag or the walking keys while SupaGPO restores the spot.

## Approaches

| | Approach | Trade-off |
|---|---|---|
| A | **Overlay on top of Roblox** (picked) | Live: the point is seen on the real game view; needs a window over Roblox that catches the mouse only when the player is meant to click or drag |
| B | Screenshot of Roblox inside SupaGPO, click the picture | No window over the game, but the picture is frozen: any camera change means a new screenshot |
| C | Hotkeys in Roblox (F2 point, F3 camera) | No overlay needed, but the owner does not want keyboard keys |

The owner picked A, then shaped it into two sessions (Save and Edit) with the mockups above.

## Design (as decided with the owner)

### Facing the camera (shift lock on, off, check)

- Runs after the camera is restored and before the cast, whenever the character walked since the last cast (Sen,
  bait vendor, Fish Buyer, the walk to the spot), and in the Edit session and Test cast.
- Step: press Shift (Roblox shift lock on), wait a moment, press Shift again (off). With shift lock on the character
  turns to the camera's direction; it keeps that facing after it is off.
- Check: read the character's facing from memory (`GpoCharacterReader.CharacterLook`) and compare it with the
  camera's horizontal direction. Within 20° is a pass. Otherwise repeat once.
- Still off after the retry: log it and show "Character is not facing the water. Turn on Shift Lock Switch in
  Roblox settings." The cast goes ahead (the next cast tries again). Fishing is not stopped.

### Save session (mockup 09)

- Home, "Fishing spot" row: **Save** (new spot, or a new place or camera) and **Edit** (only when a spot is saved),
  replacing "Save again". Both are disabled while fishing runs and while Roblox is not attached, and fishing
  cannot start while a session is open.
- Save: the player has already placed the character, its facing and the camera. SupaGPO covers the Roblox client
  area with the dim layer, the card "Tap the water" and the bar "Save fishing spot · Esc or Cancel keeps the old
  spot · Cancel". A dashed ring follows the pointer.
- The tap is not passed to Roblox. At the tap SupaGPO reads position, facing, camera (direction, tilt, zoom) and
  uses the tap as the click point (`CursorU/V` relative to the Roblox client area), saves, closes the layer and
  shows the result line in Home as today ("Fishing spot saved at …").
- Esc or Cancel closes it and keeps the old spot.

### Edit session (mockups 10, 11)

- **Getting ready (10):** the layer lets every mouse and key event through to Roblox (the camera drag must reach
  the game). Card "Getting your spot ready" with three steps: walking to the fishing spot, turning the camera,
  facing the water. SupaGPO walks to the spot (the walk used before the first cast), restores the camera, then the
  facing step. Cancel stops and closes. If the walk or camera fails, the card says which step failed with Cancel.
- **Move the circle (11):** the layer catches the mouse. The circle sits at the saved click point; the old point
  stays as a faint dashed ring once the circle moves. Bar: "Drag the circle onto the water · At your spot · camera
  and facing restored · Test cast · Cancel · Save".
- **Test cast:** the layer lets events through, Roblox is focused, camera and facing are restored again, the cursor
  goes to the circle, one cast click, about 2 s to see where the line lands, then one more click reels it in (the
  same click the macro uses when no fish bites). If the minigame shows up in that time (read from memory), the rod
  slot key is pressed twice instead (the line comes back at once and no minigame is played). Then the circle is
  shown again.
- **Save** stores only the new click point. **Cancel** keeps the old one.

### Where it lives

- The overlay is a new window in the style of `OverlayAdjustWindow` (dim layer, dark bar, Finger Paint title), placed
  over Roblox's client area like it. It switches between "click-through" and "catches the mouse".
- The session logic is in Core so it can be tested without a window; RuntimeHost wires it to the reader, the input
  and the walker the macro already uses.

## Left to the builder

- Exact wait between the two Shift presses, and how the facing check reads the camera direction (camera look or the
  saved camera yaw after restore).
- How the layer becomes click-through (window style) and how the dashed pointer ring follows the pointer.
- Sizes and exact positions of the card, circle and bar, within the mockups.
- Test names and how the session is split into testable steps.
