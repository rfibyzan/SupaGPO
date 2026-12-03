# Custom title bar and app icon (short design)

Mockups: `docs/design/supagpo-logo-revision.png` (source: `docs/design/supagpo-logo-options.figcraft`).

## Intent

SupaGPO has no icon of its own (taskbar and `.exe` show the default one) and spends two rows on top of the window:
the Windows title bar, then a 56 px in-app header with an "S" tile, the name, a tagline and the connection badge.
The owner wants a brand of its own built from the app's display font, Finger Paint, slanted: one title bar row
that carries the name, and a plain "S" as the icon.

## Decisions (owner)

- Title bar: variant 2 of the revision mockup. One 40 px row: the word "SupaGPO" in Finger Paint slanted 12°,
  white, on the left; the connection badge and the minimize, maximize and close buttons on the right. It replaces
  both the Windows title bar and the 56 px header.
- Icon: the letter S in Finger Paint slanted 12°, white, no tile, with a 1.5 px dark (#09090B) outline at 24 px
  (scaled with the icon), so it shows on both the dark and the light Windows taskbar.

## Approaches considered

- A: "S" icon, full word in the title bar (chosen, then refined in the revision).
- B: the full word inside the icon. Unreadable at 32 px and below: rejected.
- C: "SG" icon. Cramped at 16 px: rejected.
- Revision: S without a tile (chosen); title bar with S only (variant 1, rejected: repeats the taskbar icon)
  or the word only (variant 2, chosen).

## Goals

- One title bar row, 40 px, in the app's existing colours (Sh.Bg, Sh.Border, Sh.FgMuted).
- The window still moves by dragging the bar, maximizes and restores on a double-click, and resizes from its edges.
- A multi-size `.ico` (16, 20, 24, 32, 48, 256) used for the `.exe`, the window, the taskbar and Alt+Tab.

## Non-goals

- No change to the tabs, pages or the overlay and fishing spot windows.
- No light theme for the app.
- No artwork from GPO or One Piece.

## My calls (correct me)

- The tagline "Fishing client for Grand Piece Online" is dropped from the bar, as in the mockup; the window title
  stays "SupaGPO" for the taskbar and Alt+Tab.
- The wordmark is a text element (Finger Paint, skewed 12° in the app), not an image, so it stays sharp at any
  display scaling.
- The window buttons are drawn by SupaGPO, as in the mockup (close turns red on hover, as in Windows). The cost:
  the Windows 11 snap layout menu that appears when hovering maximize may not appear; Win+Z and dragging to the
  screen edges still work.
- The icon is rendered once per size from the slanted S path (`docs/design/slant-s.svg`), the outline weight set
  per size, then packed into one `.ico`.

## Left to the builder

- How Avalonia's extended client area is configured, and how drag, double-click and resize are wired.
- The exact padding and hover colours of the window buttons, within the mockup and the app's palette.
