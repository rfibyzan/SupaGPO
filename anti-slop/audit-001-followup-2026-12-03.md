# antislop audit 001 follow-up · SupaGPO UI (branch ui-redesign)

Date: 2026-12-03 · Mode: after · Audit: `audit-001-2026-12-03.md`

The owner approved findings 1–9 and 11–13, with 12 and 13 resolved by the Finger Paint direction (Finger Paint for the
brand, card titles, big numbers and the Start button; Segoe UI for the rest). Finding 10 was left as it is.

Fixes: commit `9312644`, plus the tooltip placement below (found during the click-through). Build passes; Core tests
385/385.

## Status per finding

| # | Finding | Status | How it was checked |
|---|---|---|---|
| 1 | Hint text below 4.5:1 | Fixed: `Sh.FgSubtle` `#808089` (5.08:1 on `#09090B`, 4.53:1 on `#18181B`), placeholder uses the same | Computed; seen on all four tabs |
| 2 | "Coming soon" card faded | Fixed: opacity removed | `tab-automation.png` |
| 3 | Unlabeled sample values in the preview | Fixed: "Sample values. Attach Roblox to see yours." while Roblox is not attached | `tab-webhooks.png` |
| 4 | Em dashes in UI text | Fixed: commas, colons and "n/a"; 2 tests updated (RED seen, then GREEN). Only code comments still hold dashes (antislop-code) | grep of string literals; `tab-home.png` bait tile shows "n/a" |
| 5 | "?" tips need a mouse | Fixed: the tip opens on click and on Tab focus, closes when focus leaves, and is the button's accessible name. Tip now opens below the button instead of at the pointer | UI Automation click + Tab walk, screenshots |
| 6 | Anchor picker has no names | Fixed: "Overlay position Middle right, selected" etc.; the current cell also carries a dot | UI Automation read all 9 names; `tab-settings.png` |
| 7 | No pressed / disabled look | Fixed: ghost, help and cell buttons have pressed styles; ghost and cell have disabled styles; disabled number boxes use the zinc tokens | `tab-automation.png` (disabled "Every 1 catches") |
| 8 | No click-through | Done: see below | |
| 9 | Tabs announced as a list | Fixed: tab strip is Tab, items are TabItem | UI Automation tree |
| 10 | Pointer cursor | Not fixed, by the owner's choice: a desktop app keeps the arrow cursor on buttons, like Windows' own apps | |
| 11 | "PREVIEW" in spaced capitals | Fixed: "Preview" label | `tab-webhooks.png` |
| 12 | Inter not bundled | Fixed by direction: Finger Paint bundled (SIL OFL, license file shipped next to the app), Segoe UI named on purpose for text | Finger Paint renders in every screenshot |
| 13 | No identity | Fixed by direction: Finger Paint titles give the GPO feel | Same |

## Click-through (finding 8)

Run on the Debug build, Roblox not running, driven through Windows UI Automation and keys sent to the SupaGPO window.
Every setting touched was put back to its old value; the anchor cells were not clicked, because picking one resets a
dragged overlay position.

- **Tabs:** all four selected by UI Automation and by the Right arrow key in the tab strip; each renders
  (`tab-*.png`).
- **Switches:** a Webhooks switch toggled off and on again; the Status report switch turned off disables the minutes
  box and greys the preview, on again enables both.
- **Number box (report minutes, 5–240):** typing 45 then Tab keeps 45; typing 3 then Tab goes back to the previous
  value; typing 999 stops at 99 (the third digit is refused). No value outside the range is ever saved. Restored to 30.
- **Anchor picker:** the 9 cells have names, the selected one says so and shows a dot.
- **"?" tips:** a click opens the tip; a Tab focus opens it below the button; Tab away closes it.
- **Tab order on Home:** tab strip → Start fishing → the three automation switches → Attach → offsets "?" → Save
  again → README → Overlay switch → Change position → back to the tab strip. Left column, then right column. The focus
  ring (white outline) shows on every stop.
- **Change position:** opens the full-screen placing layer with guides and the "Drag the overlay anywhere · Reset ·
  Done" bar; Esc closes it and the overlay comes back at its old position.
- **Minimum size:** asking for 400 × 300 gives 780 × 520. Nothing is cut off sideways on any tab; the content scrolls
  vertically (`min-780x520-*.png`). Window size restored.
- **Finger Paint:** renders in the brand, card titles, the session numbers and the Start button on every tab.

Evidence: `anti-slop/audit-001-evidence/` (window-only captures).

## New findings from the click-through

Not part of the approved numbers, so not fixed. Tell me which to fix.

### HIGH

14. **R-25 · controls without an accessible name.** A screen reader hears:
    - the Start / Stop button as "Avalonia.Controls.StackPanel" (its content is a panel, so the class name leaks);
    - the hotkey button ("F1 Change") as "Avalonia.Controls.StackPanel";
    - every switch (Home, Automation, Webhooks, Settings) as an unnamed button;
    - the number boxes and the webhook URL box as an unnamed edit field.

    Fix: `AutomationProperties.Name` on each: the Start button bound to its text ("Start fishing" / "Stop fishing"),
    the hotkey button as "Start / stop hotkey, F1, change", each switch named after its row label ("Sell fish"), each
    number box after its row ("Report every, minutes"), the URL box "Discord webhook URL".

### MEDIUM

15. **Privacy · the masked webhook URL is readable through UI Automation.** The box shows dots, but its value pattern
    returns the full URL, so any program on the PC that reads UI Automation can copy the secret. Fix: a small
    `TextBox` subclass whose automation peer reports the field as a password field and returns no value while it is
    masked.

### LOW

16. **R-25 · square focus ring on the round "?" button.** The ring is drawn as a square around a circle. Fix: give
    the help button a round focus adorner.

17. **R-27 · out-of-range numbers go back without a word.** Typing 3 in a 5–240 box silently returns the old value.
    Fix: a hint under the box ("5 to 240 minutes") while the typed value is out of range, or keep it as is: no wrong
    value is ever saved.

## New findings fixed

The owner asked to fix 14–17. Build passes; Core tests 385/385. Checked again in the running app through UI
Automation (keys posted to the SupaGPO window only).

| # | Fix | Check |
|---|---|---|
| 14 | `AutomationProperties.Name` on every switch, number box, text box and the bait list, named after its row; the Start button reads its own text ("Start fishing" / "Stop fishing"); the hotkey button reads "Start / stop hotkey F1, change" (or "press a key, Esc cancels" while binding); a number box passes its name to the text field inside it | Unnamed buttons, edits and lists on the four tabs: 0 of 69 |
| 15 | `SecretTextBox` (Views/SecretTextBox.cs) for the webhook URL: its automation peer returns no value while the text shows dots | Value read through UI Automation: empty |
| 16 | Round focus ring on the "?" button, drawn outside it (the adorner is not clipped to the 20 × 20 button) | Zoomed capture after a Tab |
| 17 | While a typed number is outside the box's range, a tip under it says "Enter a number from 5 to 240" (the box's own range); it closes when the value fits or focus leaves | Typed 3 in the report minutes: tip shown; typed 30: tip gone; saved value 30 |
