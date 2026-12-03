# Custom Title Bar and App Icon Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the Windows title bar and the 56 px header with one 40 px SupaGPO title bar, and give the app its own slanted-S icon.

**Architecture:** The main window extends its client area over the system title bar (Avalonia `ExtendClientAreaToDecorationsHint`, no system chrome) and draws one bar: slanted Finger Paint wordmark, connection badge, three window buttons. The icon is rendered per size in FigCraft from the slanted S path and packed into one `.ico` that the project and the window both use.

**Tech Stack:** C# .NET 8, Avalonia 11.3.22 (Fluent), FigCraft headless (icon renders), Windows PowerShell 5.1 (ICO packing).

**Spec:** `docs/superpowers/specs/2026-12-03-custom-title-bar-design.md` (mockup: `docs/design/supagpo-logo-revision.png`, variant 2).

## Global Constraints

- UI copy in English, no em dash.
- Colours only from `App.axaml` (Sh.Bg `#09090B`, Sh.Border `#27272A`, Sh.Muted `#18181B`, Sh.Fg `#FAFAFA`, Sh.FgMuted `#A1A1AA`), plus the Windows close-hover red `#C42B1C`.
- Wordmark: text "SupaGPO", Finger Paint (`Sh.Display` / class `display`), skewed 12° (top leaning right), white.
- Icon: S in Finger Paint skewed 12°, fill `#FAFAFA`, no tile, outline `#09090B` outside, 1.5 px at 24 px and scaled with the size; ICO sizes 16, 20, 24, 32, 48, 256.
- Title bar height 40 px; the window keeps edge resize, drag to move, double-click to maximize or restore.
- No change to tabs, pages, the overlay or the fishing spot windows. Never push.
- The Presentation project has no test project: UI steps are verified by build and by the live check in Task 3 (ruling below).

## Review Focus

1. Maximized window: content cut off at the screen edges by the extended frame. Expect the bar and pages fully visible when maximized.
2. Pressing on the badge or a window button must not start a window drag; double-clicking a button must not maximize.
3. Display scaling 125 % and 150 %: the wordmark stays sharp and the bar stays 40 px in DIPs.
4. Light Windows taskbar: the icon stays visible (the outline).
5. Dragging the bar to the top edge still maximizes (Aero Snap) and Win+arrow keys still work.

Ruling (plan): no automated tests for the XAML view and the ICO script: there is no Presentation test project, and the behaviour lives in Avalonia windowing that a unit test cannot drive. Verified instead by the ICO read-back in Task 1, the build, and the live check in Task 3 — cost if wrong: a window behaviour regression found by the owner rather than by a test.

---

### Task 1: App icon

**Files:**
- Create: `docs/design/icon/s-16.png` … `s-256.png` (renders), `docs/design/pack-ico.ps1`
- Create: `src/SupaGPO.Presentation/Assets/supagpo.ico`
- Modify: `src/SupaGPO.Presentation/SupaGPO.Presentation.csproj`
- Modify: `src/SupaGPO.Presentation/MainWindow.axaml` (Icon only)

**Interfaces:**
- Produces: `avares://SupaGPO.Presentation/Assets/supagpo.ico` (window icon) and `<ApplicationIcon>Assets\supagpo.ico</ApplicationIcon>`.

- [ ] **Step 1: Render the sizes in FigCraft.** In `docs/design/supagpo-logo-options.figcraft`, for each N in 16, 20, 24, 32, 48, 256 make a frame `Icon/S N` of N×N with no fill holding a copy of the slanted S vector (from component `Icon/S outlined 24`) scaled by N/24 (24 px: x 2.3, y 1.6, w 19.4, h 20.8), fill `#FAFAFA`, stroke `#09090B` outside at 1.5 × N / 24. Export each at scale 1 as PNG to `docs/design/icon/s-N.png`. Save the file.
Expected: six PNGs, each exactly N×N with a transparent background (check one with `screenshot`).

- [ ] **Step 2: Write `docs/design/pack-ico.ps1`** taking `-Pngs <paths>` and `-Out <path>`: writes ICONDIR (reserved 0, type 1, count), one 16-byte entry per PNG (width/height byte, 0 for 256; colours 0; reserved 0; planes 1; bpp 32; data size; data offset), then the PNG bytes in order. PowerShell 5.1 compatible.

- [ ] **Step 3: Pack and read back.**
Run: `powershell -File docs/design/pack-ico.ps1 -Pngs (ls docs/design/icon/s-*.png) -Out src/SupaGPO.Presentation/Assets/supagpo.ico`, then for each size `New-Object System.Drawing.Icon(<ico>, N, N)` and print `.Width`.
Expected: 16 20 24 32 48 256 printed, no exception.

- [ ] **Step 4: Wire it.** csproj: `<ApplicationIcon>Assets\supagpo.ico</ApplicationIcon>` in the PropertyGroup and `<AvaloniaResource Include="Assets\supagpo.ico" />`. MainWindow: `Icon="/Assets/supagpo.ico"`.
Run: stop `SupaGPO.Presentation.exe` if it runs, `dotnet build src/SupaGPO.Presentation`, then `[System.Drawing.Icon]::ExtractAssociatedIcon(<exe>).Width`.
Expected: Build succeeded; prints 32.

- [ ] **Step 5: Commit** `feat(ui): slanted S app icon` (icon renders, script, ico, csproj, MainWindow).

### Task 2: Title bar

**Files:**
- Modify: `src/SupaGPO.Presentation/MainWindow.axaml`, `src/SupaGPO.Presentation/MainWindow.axaml.cs`, `src/SupaGPO.Presentation/App.axaml` (caption button styles)

**Interfaces:**
- Consumes: the window icon from Task 1 (taskbar and Alt+Tab only; the bar itself shows no icon).
- Produces: nothing other tasks use.

- [ ] **Step 1: Window chrome.** On `MainWindow`: `ExtendClientAreaToDecorationsHint="True"`, `ExtendClientAreaChromeHints="NoChrome"`, `ExtendClientAreaTitleBarHeightHint="40"`. The root Grid takes `Margin="{Binding $parent[Window].OffScreenMargin}"` so a maximized window is not cut off. Rows become `40,Auto,*`.

- [ ] **Step 2: The bar.** Row 0: a Border `TitleBar` (Background Sh.Bg, bottom border Sh.Border 1 px) with a Grid `*,Auto,Auto`:
  - col 0: TextBlock "SupaGPO", class `display`, FontSize 20, Margin `14,0,0,0`, vertically centred, `RenderTransform` `SkewTransform AngleX="-12"`, `IsHitTestVisible="False"`.
  - col 1: the existing connection badge, moved here unchanged, Margin `0,0,12,0`.
  - col 2: three Buttons, class `caption` (46×40, glyphs: 10×1 line; 10×10 outline square, or two offset squares when maximized; 10×10 X as a Path), the last also class `close`. `ToolTip.Tip` Minimize / Maximize or Restore / Close.
  Remove the old 56 px header and its tagline.

- [ ] **Step 3: Caption styles in App.axaml.** `Button.caption`: transparent background, no border, corner radius 0, glyph stroke Sh.FgMuted; pointer-over background Sh.Muted and glyph Sh.Fg; `Button.caption.close` pointer-over background `#C42B1C`, glyph white.

- [ ] **Step 4: Behaviour in code-behind.**
  - `TitleBar.PointerPressed`: left button only; ignore when the source is inside a Button or the badge; `e.ClickCount == 2` toggles Maximized/Normal; otherwise `BeginMoveDrag(e)`.
  - Buttons: minimize sets `WindowState.Minimized`; maximize toggles Maximized/Normal; close calls `Close()`.
  - On `WindowState` change, swap the maximize glyph and its tooltip.

- [ ] **Step 5: Build.**
Run: stop the app if running, `dotnet build src/SupaGPO.Presentation -v q`, then `dotnet test src/SupaGPO.Core.Tests`.
Expected: Build succeeded, 0 warnings added; Core suite all passed (unchanged count).

- [ ] **Step 6: Commit** `feat(ui): one-row custom title bar with the slanted wordmark`.

### Task 3: Live check (owner present)

Announce before closing and relaunching SupaGPO; ask the owner to stop fishing first if it runs.

- [ ] **Step 1:** Relaunch the built app; capture the window and compare with `docs/design/supagpo-logo-revision.png` variant 2.
Expected: one 40 px bar, wordmark slanted right, badge and buttons on the right, no Windows title bar.
- [ ] **Step 2:** Owner checks: drag to move, double-click maximize and restore, drag to top edge snaps, Win+Up/Down, resize from each edge, minimize, close; maximized content not cut off; taskbar and Alt+Tab show the S on their taskbar theme.
- [ ] **Step 3:** Fix what fails (each fix: build, then the owner re-checks that item), commit, ledger.
