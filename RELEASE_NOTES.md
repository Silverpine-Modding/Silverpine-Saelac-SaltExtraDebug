## SaltExtraDebug v0.29.0

### Performance and reliability

- Free Build now checks for missing tools only in the relevant interactions. It no longer inspects call stacks on unrelated inventory searches. Placement skips the fixed construction delay, and ready sites finish immediately without waiting for another turn.
- Debug lists reuse label measurements and update only rows entering or leaving the visible page. Input protection does less polling when no mouse release is pending.
- Property boundaries reuse unchanged plot data. Whole-tile view handles newly visible and loaded sprites without rescanning the entire scene twice a second.
- The in-game log viewer drops the oldest entries when it passes 1,000, retaining the newest 900. Unity and BepInEx log files are unaffected.
- Actions that need an active NPC conversation, dungeon exit, or shed seller explain what is missing and keep the menu open.
- Loading a save restores its gold balance even with NoGoldDecrease enabled. Infinite Energy now also covers quiet resource changes.
- Custom item icons respect the selected appearance without cloning a template on every read. Item creation, duplication, and NPC teleportation recheck their targets before applying changes.

### Validation

Release build passed without warnings or errors. Automated checks covered native
Harmony patching, all 15 debug-list screens, optional Modding Tools integration,
legacy item migration and cloning, and modeled camera, property, and routine
behavior. Live Unity rendering, gameplay and frame rate were not tested.

## SaltExtraDebug v0.28.1

### Keep Modding Tools shortcuts out of debug searches

- Ignore Modding Tools' Mods-tab shortcut (M by default, or its configured replacement) while the visible debug search field is focused. Typing M no longer opens the Mods tab over the debug menu.
- Restore the original shortcut rules as soon as focus leaves the field. Escape, the X, menu actions, and ordinary typing are unchanged.
- Integrate with Modding Tools only when present, using optional load ordering and a narrowly targeted permission check. No hard dependency, global key interception, or Modding Tools DLL replacement.

### Validation

Release build completed without warnings/errors. All 13 optional-integration
checks passed against the installed Modding Tools assembly, including absence,
real Harmony hook installation, focused-search veto, and focus-release pass-through.
Existing search, layout, routing, input, targeting, and sign checks also passed.
Actual keyboard focus and typing still need an in-game check.

## SaltExtraDebug v0.28.0

### Search every debug-list screen

- Add a live search field and Clear button beneath the header on the main debug menu and every debug-list submenu, including NPC pickers, item lists, inspection lists, and the custom-item wizard.
- Filter the complete list before pagination, using case-insensitive partial-word matching against names and suffixes. Multiple words match in any order; formatting tags do not produce false matches.
- Keep searches and result-page positions separate for each screen. Changing the query starts at the first result; clearing it restores the previous unfiltered page. Nothing is saved to disk.
- Show match counts and a no-results message. Keep the original row callbacks and hide all nonmatching entries, so filtered buttons still act on the correct NPC/item/function.
- Keep world-input protection while typing and ignore non-Escape close-menu bindings while the input has focus. Preserve the inventory-style X and native layouts for unrelated menus.

### Validation

Release build completed without warnings/errors. All 49 focused search checks
passed, covering matching, full-list pagination, action-index mapping, per-screen
memory, clearing, input-key policy, and native TMP wiring. Existing geometry,
menu-routing, input-protection, targeting, and sign checks also passed. Headless
tests do not render Unity UI; actual typing and appearance still need an in-game check.

## SaltExtraDebug v0.27.1

### Free Build sign editing

- While Free Build is on, show the native Edit option for editable signs on any property, including NPC-owned land.
- Restore the native ownership restriction when Free Build is off. Only the permission decision in Sign.OnInteract is changed; property ownership, NPC writing, text validation, writing duration, and serialization are untouched.

### Validation

Release build completed without warnings/errors. All 20 targeted sign checks
passed, covering the Free Build setting, owned/unowned signs, unchanged native
instructions and callback wiring, and Harmony installation on the game's Mono
runtime. Existing page/input/targeting checks also passed. The editor's actual
in-game interaction still needs a manual check.

## SaltExtraDebug v0.27.0

### Paginated, text-aware debug menus

- Enlarge the debug window within the canvas bounds and lay out buttons in up to three aligned columns. Long labels wrap or span columns; ON/OFF and other suffixes have separate measured space.
- Replace the debug scrollbar with Previous/Next controls and a page counter. Preserve row order and each screen's own position across reopening, toggle redraws, and resolution changes.
- Apply to the main menu, all 15 native debug-list draw sites, teleport picker, and custom-item wizard lists. Restore the original layout before unrelated uses of GenericListUI.
- Clone the inventory selection menu's native blue-grey X, including its font and button styling. Clear inventory callbacks and anchor it to the debug window header on every screen.
- Preserve existing world-input protection, action callbacks, and deconstruction targeting fix. No new dependencies or OnDestroy lifecycle hooks.

### Validation

Release build completed without warnings/errors. Automated page geometry/state,
native-routing, input-protection, and targeting checks passed, including 300
randomized layouts. Text heights are modeled in headless tests and measured with
TMP in the game. Actual Unity rendering and button placement require an in-game
visual check.

## SaltExtraDebug v0.26.3

### Instant-deconstruction targeting fix

- Capture the clicked target position before invoking its action. Player facing uses those saved coordinates instead of a crosshair that deconstruction may already have destroyed.
- Detach the clicked crosshair and defer its cleanup until frame end, so Unity can finish its subsequent OnMouseUp event without a destroyed hit object. The target itself is still deconstructed immediately.
- Preserve native target filtering, auto-selection, action/cleanup order, and menu click-through protection. Ignore duplicate marker callbacks and do not turn a replaced or missing player.

### Validation

Release build completed with zero warnings/errors. All 196 targeted checks passed
in the game's Mono runtime, including 26 new targeting-lifetime checks and the
existing 170 menu/input checks. Tests exercise real Harmony callback wiring and
model immediate target destruction, delayed marker cleanup, and cached facing
coordinates. Actual Unity mouse-event/destruction behavior still needs an in-game
deconstruction check.

## SaltExtraDebug v0.26.2

### Debug-menu click-through protection

- Block right-click world interactions, left-click targeting/pickup, player movement/hotkeys, and prefab placement input while the main debug menu or a debug-list submenu is open.
- Add a transparent raycast backdrop behind the menu to intercept covered UI clicks without changing the menu's anchors or scroll layout.
- Consume the closing gesture through its mouse-release frame, so selecting an option or clicking X cannot also act on the world behind the menu.
- Pause existing placement coroutines during menus and resume them afterward. Selected debug actions still run, and the next fresh world click works normally.
- Support the configured close-menu key. Keep protections on the real UI object, without changing Player's input-lock counter or adding OnDestroy cleanup.

### Validation

Release build completed with zero warnings/errors. All 170 targeted menu checks
passed in the game's Mono runtime, including 54 new input-protection checks for
close/release timing, held-button chords, UI replacement, native targeting/pickup
suppression, unchanged input-lock counts, and placement coroutine suspension/resume.
The other 116 checks cover scroll memory and routing of all 15 native debug lists.
The headless host cannot render Unity UI; in-game menu/raycast confirmation remains
necessary.

## SaltExtraDebug v0.26.1

### Independent debug-menu scrolling

- Remember each debug-list screen's own scroll position, including the main menu, Teleport NPC, Spectate NPC, nested native debug lists, and the manual custom-item wizard.
- New screens start at the top. Returning to the main menu or toggling a cheat restores its own position instead of inheriting a submenu's scroll.
- Restore after deferred row destruction and layout rebuilding, stop scroll inertia, and keep rapid close/reopen transitions from overwriting saved positions.
- State belongs to the actual list UI and is not written to saves/config. Unrelated menus sharing GenericListUI are not given debug scroll positions.

### Validation

Release build completed with zero warnings/errors. Passed 116 targeted scroll-state
and native Harmony-routing checks in the game's Mono runtime, covering all 15 native
debug-list draw sites, independent positions, toggle redraws, rapid transitions,
overscroll, and unrelated menus. The headless host cannot render Unity layouts;
in-game scroll-position confirmation is still needed.

## SaltExtraDebug v0.26.0

### Integrated manual custom-item generator

- Moved the manual item wizard and older enchantment-scroll compatibility repair into SaltExtraDebug. The native Generate Custom Item action now opens the integrated wizard.
- Replaced the preloader's save-loading rewrite with a runtime type-resolution handler. Existing appearance/rarity component names and binary data are unchanged; other loaded plugins' serializable types remain discoverable.
- No dependency on CustomItemFreezeFix, CustomItemPromptPatcher, CustomItemLoader, or ModdingTools. No generic-method serialization patches or OnDestroy cleanup.
- Upgrading requires moving both CustomItemFreezeFix.dll and CustomItemPromptPatcher.dll outside the active BepInEx folders, with the game closed. Back up the pair before retiring them.

### Validation

The release build succeeded without warnings/errors. All 43 native Mono migration
checks passed, reading component and full-item fixtures written by the backed-up legacy
plugin in a separate process, preserving appearance, every rarity, durability,
enchantment, component references, and deep cloning. They also verify other
plugin types, late-loaded types, missing-type handling, and real debug-action
Harmony routing without either legacy DLL loaded. Existing debug-mod regression
tests also passed. In-game testing confirmed a generated item remained unchanged
after saving, fully closing/reopening the game, and reloading. This confirms the
tested item; it is not a claim that every wizard combination was manually tested.

## SaltExtraDebug v0.25.1

### Property overlay correction

- Merge each NPC's touching/overlapping plot rectangles into a combined outline with one label per connected property, removing the horizontal strip lines and repeated names.
- Preserve irregular edges, courtyards/holes, disconnected properties, and per-NPC colors. Shared footprints retain inset outlines and stacked labels.
- Cache the merged geometry until the plot signature changes. No changes to actual ownership, native plot objects, or mod dependencies.

### Validation

Release build completed with zero warnings/errors. Passed 821 exact-union
geometry scenarios (47,966 assertions), including every 3x3 tile arrangement,
random overlapping rectangles, negative/large coordinates, shared footprints,
holes, and corner-only contacts. All 97 existing routine/lifecycle/camera
regression assertions also passed. In-game visual confirmation is still needed.

Use the installation instructions below to replace the DLL with the game closed.

## SaltExtraDebug v0.25.0

### New since v0.22.0

- **NPC property boundaries:** toggle colored world-space outlines and owner labels, with a consistent color per NPC and separate outlines for shared plots.
- **Larger property labels:** names maintain an approximately 24-pixel text height as the camera zoom changes.
- **View Whole World Tile:** center and zoom the camera to fit the current tile without moving the player. Turning it off restores the previous camera and visibility settings. Dungeon instances use their loaded turf bounds.
- **Teleport NPC To Player:** choose a loaded NPC to bring beside you. They stand still for three game turns, then resume their previous routine. Repeating the action restarts the wait; summoned NPCs can share a landing tile.

### Fixes and lifecycle handling

- Fixed property overlays disappearing when Silverpine destroys the temporary plugin startup object. The renderer now belongs to the gameplay player and can be recreated after save loading.
- Kept property outlines and labels fixed in world space rather than following player movement or sprite scaling.
- Preserved existing temporary/follower routines beneath the teleport wait, without adding dependencies on other plugins.
- Added camera-state restoration when loading a save, switching to NPC spectating, or disabling the camera controller.

### Installation

Requires Silverpine 1.7.3 with BepInEx 5.

Close the game and replace your existing `SaltExtraDebug.dll` with the one
from the ZIP or the standalone download. For a new installation, extract the
ZIP into `BepInEx/plugins/SaltExtraDebug/`. Keep only one copy of the plugin DLL
under `BepInEx/plugins`, including its subfolders. Existing cheat settings are
preserved. Do not load `debugtest.dll` or `FreeBuild.dll` alongside SaltExtraDebug
because their patches overlap.

Press **O** to open the debug menu. **View Whole World Tile** is a session-only
toggle; it does not load or discover neighboring world tiles.

### Validation

Release build completed without warnings or errors. All 97 offline regression
assertions passed across NPC routines, overlay lifecycle, camera restoration,
zoom fitting, and label sizing. These include modeled-engine tests; they are
not a substitute for in-game visual testing.
