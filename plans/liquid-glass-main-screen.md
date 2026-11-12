# Liquid Glass Main-Screen Redesign — Plan

**Target:** Shotlink main screen (the `MainWindow` in `src/Shotlink.Desktop/`), the three tab pages (Shot / Link / Transfer), the shared panes, and the surrounding chrome.
**Goal:** A cohesive "liquid glass" aesthetic — translucent, refractive, edge-lit surfaces over a rich backdrop — while keeping every command, binding, and dialog handler exactly where it is. Nothing in `Shotlink.Core` changes.

---

## 1. Design Direction

**Concept:** "Frosted Prism" — a dark, cinematic backdrop (as if looking at a film-editing suite at night) through which frosted-glass panels float. Each surface is a real composited glass layer: it blurs what lies behind it, catches a soft inner rim of light, and refracts a faint prism accent. The active tab is the one surface lit brightest.

**Tone:** Refined, dark, cinematic. Glass is the hero; color is used sparingly as sharp accents (a cool cyan/violet prism, warm amber for the "incomplete" status). No purple-on-white slop, no generic Inter everywhere.

**Differentiator (the one thing remembered):** A real `ExperimentalAcrylicBorder`-backed glass surface per panel with a thin animated edge highlight that tracks the active tab, so the app reads as floating glass slabs against a living backdrop.

---

## 2. Technical Approach (researched)

Avalonia 12 already ships the primitives needed for liquid glass. Two viable routes:

**Route A — Native primitives (recommended, no new dependency):**
- Window-level backdrop: `TransparencyLevelHint="AcrylicBlur"` + `Background="Transparent"` + `ExtendClientAreaToDecorationsHint="True"` + `WindowDecorations="BorderOnly"` (already border-only). On Windows this gives a real acrylic blur behind the whole window.
- Per-surface glass: `Avalonia.Media.ExperimentalAcrylicMaterial` inside `Avalonia.Controls.ExperimentalAcrylicBorder`:
  ```xml
  <controls:ExperimentalAcrylicBorder CornerRadius="14"
       IsHitTestVisible="False"
       Material="{StaticResource GlassSurface}">
    <controls:ExperimentalAcrylicBorder.Material>
      <ExperimentalAcrylicMaterial BackgroundSource="Digger"
          TintColor="#FF1E2A3A" TintOpacity="0.28"
          MaterialOpacity="0.16" FallbackColor="#12161C"/>
    </controls:ExperimentalAcrylicBorder.Material>
  </controls:ExperimentalAcrylicBorder>
  ```
  Set `IsHitTestVisible="False"` so the glass layer is purely decorative and does not swallow pointer events.
- `ExperimentalAcrylicMaterial` needs `BackgroundSource="Digger"` to sample deeper content. FallbackColor guards older renderers.

**Route B — Library (if Route A needs more "liquid" refraction):**
- `Fluid.Avalonia.Acrylic` 1.0.0 (a maintained, MIT fork of `LiquidGlassAvaloniaUI`, confirmed for Avalonia 12) or `LiquidGlassAvaloniaUI`. Adds vibrancy + rounded-lens refraction. Prefer Route A first; only add the NuGet if the native effect is insufficient. **Do not add a dependency without explicit approval** (project rules).

**Cross-platform caution:** `AcrylicBlur` at the window level is strongest on Windows; on Linux/macOS it degrades. Wrap the backdrop so it only activates where supported:
- Check `window.ActualTransparencyLevel` at runtime and fall back to an opaque dark surface.
- Keep the glass `ExperimentalAcrylicBorder` surfaces usable even when the window backdrop is not acrylic (they still look good with the `FallbackColor`).

**Fonts:** Replace the default Inter with a distinctive pair, loaded as bundled fonts (see Phase 4): a characterful display face for the app title / tab labels and a clean, high-legibility face for list text and fields. This is a Desktop-layer change only.

---

## 3. What Stays Untouched (invariants)

- **Everything in `Shotlink.Core`** — no changes. ViewModels, entities, services, DI.
- **DataContext wiring** in `App.axaml.cs` (MainWindowViewModel composition, dialog wiring, launcher).
- **All command bindings** and all `*.axaml.cs` event handlers in `MainWindow.axaml.cs` and the panes (drag handling, caption buttons, file pickers, dialogs, unlink, export).
- **All value converters** in `Helpers/DisplayConverters.cs`.
- **`FileEntry` identity, DB init, short-lived DbContext pattern.**
- **Behavior of the TabControl selection** via `PageToIsSelectedConverter`; the visual chrome changes, the enum→TabItem binding does not.

The redesign is purely the Desktop visual layer (`*.axaml`, new `.axaml` styles/resources, and decorative code-behind if needed).

---

## 4. Phased Plan (actionable by a coding agent)

### Phase 0 — Baseline & safety
1. Run `dotnet build Shotlink.slnx` and `dotnet test` to capture a green baseline. Save output to `plans/liquid-glass-main-screen-baseline.txt`.
2. Take a screenshot of the current main screen for before/after comparison.
3. Confirm the target OS/runtime supports `AcrylicBlur` (Windows 11). Note fallback behavior.

### Phase 1 — Glass material tokens (App.axaml)
Create a reusable glass resource set so every surface looks consistent.
1. In `App.axaml`, add a `<Application.Resources>` block (after `<Application.Styles>`):
   - `GlassSurface` (`ExperimentalAcrylicMaterial`, Digger, dark tint, low material opacity, `FallbackColor`).
   - `GlassSurfaceStrong` / `GlassSurfaceWeak` variants (tint/material opacity).
   - `GlassRimBrush` — a thin linear gradient (near-white 12% → transparent) used for edge highlights.
   - `BackdropBase` — the deep cinematic background gradient (see palette).
   - Color palette as named brushes/colors (see §5).
2. Keep `FluentTheme` as the base so stock controls (buttons, text boxes, menus, dialogs) still theme correctly. Glass is an overlay, not a full theme replacement.

### Phase 2 — Window backdrop (MainWindow.axaml root)
1. Set on `<Window>`: `TransparencyLevelHint="AcrylicBlur"`, `Background="Transparent"`, keep `ExtendClientAreaToDecorationsHint="True"` and `WindowDecorations="BorderOnly"`.
2. Replace the current title-bar `Background="#6e0087"` solid border with a glass title bar: wrap its content in an `ExperimentalAcrylicBorder` using `GlassSurfaceStrong` + a subtle bottom rim.
3. Add a full-window backdrop panel (a `Panel` behind everything) painted with `BackdropBase` gradient. Put a few soft, blurred color "orbs" (radial gradients, low opacity, high `BlurEffect` radius) to give the glass something interesting to refract — this is what makes liquid glass read as liquid. These orbs are static decorative `Border`s with a `BlurEffect`.
4. Guard backdrop at runtime in code-behind: if `ActualTransparencyLevel` is not acrylic, disable the blur and rely on `FallbackColor` so it still looks correct.

### Phase 3 — Glass surface components (new user controls)
Create reusable glass panels so pages don't repeat glass XAML.
1. `Views/Controls/GlassPanel.axaml` — a `Border`-based control (or `UserControl`) parameterized by `Material` strength and `Rim` visibility. Exposes `CornerRadius` (default 14–16) and optional inner glow.
2. `Views/Controls/GlassCard.axaml` — a smaller glass panel for badges, toolbar chips, and the status-severity accent.
3. Register these controls' namespaces in each page that uses them.

### Phase 4 — Typography & fonts
1. Add font TTFs (OFL-licensed) under `src/Shotlink.Desktop/Assets/Fonts/` and reference them in `Shotlink.Desktop.csproj` as `<AvaloniaResource Include="Assets\Fonts\**" />` (already globbed by `Assets\**`).
2. Define `FontFamily` resources: e.g. a display face (e.g. **"Fraunces"** or **"Major Mono Display"** for the app title; **"Sora"** or **"Archivo"** for tab labels) and a body face (e.g. **"Spectral"** or **"Work Sans"**). Pick ONE distinctive pair; do not use Inter/Roboto/Arial.
3. Add the fonts in `Program.cs` if needed via `AppBuilder` — actually fonts are resolved via `avares://` URIs in the `FontFamily` resource, so no Program.cs change required unless bundling logic differs. Confirm the chosen fonts load.

### Phase 5 — Shot page (ShotListPane + ShotEditorPane)
1. Wrap the Shot list `Border` in `GlassPanel`; add a thin animated rim; keep the exact `ListBox`/`ItemTemplate`/bindings.
2. Style the "Shots" header and Add/Import toolbar buttons as glass chips (keep commands, tooltips, `IsEnabled` bindings).
3. Wrap the Shot editor pane (`ShotEditorPane`) in a glass surface; theme its `TextBox`es with a glass-field style (subtle inner border, translucent fill) — keep code-behind (`OnSaveClicked`, `OnCancelClicked`) intact.
4. Preserve status badges (Missing/Incomplete/Complete) via the existing `StatusToBadgeBrushConverter`.

### Phase 6 — Link page
1. Wrap both panes (media-files list + shot list) and the center "Link Clip" button in glass surfaces.
2. Keep every handler (`OnAddVideoFilesClicked`, `OnRefreshMetadataClicked`, `OnAddShotClicked`, `OnEditShotClicked`, `OnUnlinkClipClicked`) and every binding identical.

### Phase 7 — Transfer page
1. Wrap the two panes (ShotListPane + TransferClipsPane) and the Export dropdown / Copy-to-Folders button in glass surfaces.
2. Keep all export click handlers and bindings intact.

### Phase 8 — Tab strip chrome
1. Restyle the bottom `TabControl` strip: glass tab items with the active tab brighter (lit rim + slightly higher material opacity), hovered tab with a subtle highlight.
2. Reuse the existing `PageToIsSelectedConverter` binding — only the visual template changes.
3. Keep the hand cursor on tabs.

### Phase 9 — Dialogs & flyouts (cosmetic parity)
1. Give the common dialogs (LauncherModal, NewProject, Add/Edit Shot, About) a glass treatment via a shared `GlassPanel` so they match. Keep all dialog logic/handlers.
2. Style `MenuFlyout`/`MenuItem` with a translucent glass background so popups read as glass.
3. Do NOT touch dialog code-behind behavior.

### Phase 10 — Motion & micro-interactions (light, high-impact)
1. One staggered reveal on main-window open (subtle opacity+translate on the panes) — optional, keep subtle.
2. Hover/pointer-over transitions on glass chips and tabs (opacity + rim glow). Use `Transitions` on `Opacity`/`OpacityMask`.
3. Active-tab rim highlight animates when switching tabs.
4. Keep everything performant: blur is expensive; avoid animating blur radius, only opacity/transform.

### Phase 11 — Light/Dark variant support
1. Drive glass tint/opacity from theme variants (`SystemColors`-style variants) so the glass reads correctly in both light and dark system themes. Default to a dark cinematic backdrop; provide a lighter variant.
2. Test both `RequestedThemeVariant` states.

### Phase 12 — Fallback & regression
1. On a platform/VM without acrylic, confirm the `FallbackColor` surfaces render cleanly (no black window, no lost pointer events).
2. Verify `IsHitTestVisible="False"` glass layers never block clicks on buttons/text/list.
3. Re-run `dotnet build Shotlink.slnx` and `dotnet test`; ensure green.
4. Compare against the Phase 0 screenshot.

### Phase 13 — Polish audit
1. Check contrast/readability of list text over frosted glass (keep body text at high opacity; glass is only behind secondary chrome).
2. Verify empty states, "File missing" red, and status badges remain legible.
3. Confirm window drag region still works (title-bar press handler) and caption buttons still function.

---

## 5. Palette & Materials (reference values)

**Backdrop (deep cinematic):**
- Base: `#0B0F16` → `#141B28` vertical gradient.
- Prism orbs (decorative, blurred): cool cyan `#22D3EE`, violet `#7C3AED`, warm amber `#F59E0B` — each at ~10–18% opacity, heavily blurred.

**Glass surfaces:**
- `GlassSurface` (panels): `TintColor="#E8EEF5"`, `TintOpacity=0.16`, `MaterialOpacity=0.22`, `FallbackColor="#14181F"`, corner radius 14–16.
- `GlassSurfaceStrong` (title bar, primary CTAs): `TintOpacity=0.30`, `MaterialOpacity=0.34`.
- `GlassRimBrush`: linear gradient `#FFFFFF` @14% → `#FFFFFF` @0% (bottom edge highlight).

**Accents (sharp, sparing):**
- Missing status: `#DC2626` · Incomplete: `#D97706` · Complete: `#16A34A` (existing converter colors — preserve).
- Active-tab lit glow: cool cyan `#22D3EE` at low opacity.

**Type:**
- Display (title/tabs): one characterful face.
- Body (lists, fields): one high-legibility face.

---

## 6. Files Expected to Change (Desktop layer only)

- `src/Shotlink.Desktop/App.axaml` — glass resources, fonts, theme-variant tokens.
- `src/Shotlink.Desktop/MainWindow.axaml` — window backdrop, glass title bar, page surfaces.
- `src/Shotlink.Desktop/MainWindow.axaml.cs` — runtime transparency fallback guard (minimal, additive).
- `src/Shotlink.Desktop/Views/Controls/GlassPanel.axaml` (+ `.cs` if custom control) — new.
- `src/Shotlink.Desktop/Views/Controls/GlassCard.axaml` — new.
- `src/Shotlink.Desktop/Views/ShotListPane.axaml`, `ShotEditorPane.axaml`, `TransferClipsPane.axaml` — glass wrapping + field styles.
- `src/Shotlink.Desktop/Views/Dialogs/*.axaml` — optional glass parity for common dialogs.
- `src/Shotlink.Desktop/Shotlink.Desktop.csproj` — font resource include (if fonts need explicit globbing; `Assets\**` already covers it).
- `src/Shotlink.Desktop/Assets/Fonts/*` — new font TTFs.

**No files in `Shotlink.Core` or `tests/` change.**

---

## 7. Mermaid — Build Order & Guard

```mermaid
flowchart TD
  A[Phase 0 Baseline build+test+screenshot] --> B[Phase 1 Glass tokens in App.axaml]
  B --> C[Phase 2 Window backdrop + glass title bar]
  C --> D[Phase 3 GlassPanel/GlassCard controls]
  D --> E[Phase 4 Fonts]
  E --> F[Phase 5 Shot page]
  F --> G[Phase 6 Link page]
  G --> H[Phase 7 Transfer page]
  H --> I[Phase 8 Tab strip chrome]
  I --> J[Phase 9 Dialogs/flyouts]
  J --> K[Phase 10 Motion]
  K --> L[Phase 11 Light/Dark variants]
  L --> M[Phase 12 Fallback + regression build+test]
  M --> N[Phase 13 Polish audit]
  M -.->|if acrylic unsupported| O[FallbackColor surfaces render cleanly]
```

---

## 8. Open Questions (for approval)

1. **Dependency:** Proceed with Route A (native primitives only, no NuGet), or is adding `Fluid.Avalonia.Acrylic` acceptable for stronger refraction?
2. **Fonts:** Is bundling new OFL fonts acceptable, or must we stay within system fonts? If bundling, do you have a preferred display/body pair, or should the agent pick one?
3. **Scope:** Confirm dialogs (LauncherModal, etc.) are in scope for glass parity, or limit the redesign to the main window + three pages.
4. **Platform:** Primary target is Windows 11 (full acrylic)? Or must Linux/macOS also look polished (favor `FallbackColor`)?
