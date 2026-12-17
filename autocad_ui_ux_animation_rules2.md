# UI/UX, Aesthetic & Animation Rules for AutoCAD Standalone Modeless Window (Antigravity)

## 1. Window Architecture & GPU Acceleration
* **Window Host:** Always use a WPF **Standalone Modeless Window** launched via `Autodesk.AutoCAD.ApplicationServices.Application.ShowModelessWindow(window)` with a **Singleton** lifecycle. Do NOT use `PaletteSet` or WinForms.
* **Frameless GPU Rendering:** NEVER set `AllowsTransparency="True"` (forces CPU Layered Window rendering and causes severe FPS drops/dragging lag). Always keep `AllowsTransparency="False"` and use `WindowChrome` or `WPF-UI` (`FluentWindow`) for custom titlebars and Windows 11 rounded corners.
* **Frame Rate & Caching:** Set `Timeline.DesiredFrameRate="60"` on storyboards and apply `CacheMode="BitmapCache"` on heavy animated containers during transitions.

## 2. Modern Dark Aesthetic & Anti-Clutter Rules (Linear / Fluent Style)
* **No Heavy Borders:** Strictly **ban `GroupBox`** and thick nested borders. Separate visual hierarchy using **3-Tier Dark Elevation**:
  * **Base (Window Background):** `#18181B`
  * **Surface (Cards / Sidebar):** `#222226` with `CornerRadius="8"`, `BorderThickness="1"`, `BorderBrush="#2E2E34"`
  * **Control (Inputs / Secondary Buttons):** `#2A2A30`
* **Single Accent Color Rule:** Use only **one** accent color (e.g., `#3B82F6` or `#0EA5E9`) exclusively for the primary CTA button and active tab indicators. Keep all secondary buttons neutral or transparent (Ghost Buttons).
* **Typography Hierarchy:**
  * **Page Header:** `16px`, `SemiBold`, `#F4F4F5`
  * **Section Label:** `11px`, `UPPERCASE`, subtle letter-spacing, `#A1A1AA`
  * **Body / Input Values:** `13px`, `Regular`, `#E4E4E7`
* **Iconography:** Use crisp, thin-stroke vector icons (`Segoe Fluent Icons` or `1.5px` outline SVGs) instead of verbose text labels where appropriate.

## 3. Clean 3-Zone Layout Structure
Avoid stacking all inputs vertically on one screen. Always structure the window into 3 distinct zones:
1. **Compact Icon Sidebar (Left, `48px–56px` width):** Houses navigation icons with tooltips and a smooth sliding/fading accent indicator bar for the active view.
2. **Card-Based Scrollable Content (Center):** Group related settings into clean Cards (`Padding="12"`, `Margin`/`Spacing="12px–16px"`). Hide rarely used or advanced parameters inside a collapsible `Expander` ("Tùy chọn nâng cao" / "Advanced").
3. **Sticky Footer Action Bar (Bottom):** Docked at the bottom with a concise status indicator on the left (e.g., selection count) and action buttons on the right (Secondary Cancel/Reset + Single Accent Primary CTA).

## 4. Sequential Animations & Micro-Interactions
* **Easing Curves:** Never use linear transitions. Use `CubicEase` or `QuinticEase` with `EasingMode="EaseOut"` for entrances and `EaseIn` for exits.
* **Duration:** Keep transitions snappy between **200ms – 350ms**.
* **Staggered View Entrance:** Every sidebar tab switch or view change must animate child cards sequentially:
  * **Properties:** `Opacity` (`0` -> `1`) + `TranslateTransform.Y` (`16px` -> `0px`).
  * **Stagger Delay:** Offset `BeginTime` by **40ms – 60ms** per logical block (`0ms` Header -> `50ms` Primary Card -> `100ms` Secondary Card/List).
* **Micro-Interactions:**
  * Smooth hover background/border highlight (`120ms`).
  * Subtle button press feedback using `ScaleTransform` (`1.0` -> `0.97` -> `1.0`).

## 5. AutoCAD STA Safety, Ghost Mode & Performance
* **Zero-Freeze Threading:** Never block the UI thread. Offload file I/O, block scanning, and data filtering to `Task.Run` with `async/await`. Marshal back to the AutoCAD main thread with `using (doc.LockDocument())` before starting any `Transaction`.
* **CAD Picking (Ghost Mode):** Before prompting user selection or point picking in AutoCAD:
  1. Call `Autodesk.AutoCAD.Internal.Utils.SetFocusToDwgView()`.
  2. Smoothly animate window `Opacity` down to `0.25` and set `IsHitTestVisible="False"` (do not close/reopen the window).
  3. Smoothly restore `Opacity` to `1.0` and `IsHitTestVisible="True"` once picking completes.
* **List Performance:** Enable UI virtualization on all `ListBox`, `ListView`, `DataGrid`, and `ItemsControl`:
  * `VirtualizingStackPanel.IsVirtualizing="True"`
  * `VirtualizingStackPanel.VirtualizationMode="Recycling"`
  * `ScrollViewer.CanContentScroll="True"`
* **Search Debounce:** Apply a `150ms–250ms` debounce on live search/filter boxes.