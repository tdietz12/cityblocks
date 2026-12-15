# Project Overview
- Game Title: City Blocks
- High-Level Concept: A 2.5D match-and-merge puzzle game where players drop numbered towers and merge them to reach higher tower levels, manage obstacles, and satisfy level objectives within move limits.
- Players: Single player
- Inspiration / Reference Games: 2048, Drop The Number, City Bloxx
- Tone / Art Direction: Casual, clean, colorful urban-puzzle aesthetic
- Target Platform: iOS (Mobile)
- Screen Orientation / Resolution: Portrait 1080x1920
- Render Pipeline: URP-HighFidelity

# Game Mechanics
## Core Gameplay Loop
Players place the next queued board piece in a column, merge numbered towers, clear breakables, and meet every configured objective before the move limit or board-full failure. Levels author prefab references rather than strings, tower numbers, and random-range queue entries. Breakables and falling unbreakables can be supplied by the queue. Fixed unbreakables are starting-board pieces only. Falling unbreakables move toward logical row 0 and exit the board at that edge.

## Controls and Input Methods
- Runtime remains tap-to-place using the existing Legacy Input Manager. No input-backend or package changes.
- Editor board cells accept prefab drag-and-drop/object picking. Each cell contains either a prefab reference or null (empty). There is no Hole state or separate cell-state selector. All cells within the rectangular board are playable unless occupied by a piece.
- Row 0 (logical bottom, farthest from the player) appears at the TOP of the Inspector grid. The highest row (entry side, nearest the player) appears at the BOTTOM. Columns remain left to right. Change display ordering only: do not reverse serialized coordinates or physically mirror existing levels.
- The ordered queue is a list of `(prefab, tutorial-step list)` pairs. Duplicate prefabs are valid because order and repeated drops matter. Every entry is exact; remove editable type, exactLevel, minimumLevel, maximumLevel, and randomMaximumLevel fields after migration.
- After generating all ordered entries, replenish from a prefab-to-weight map. Each draw is independent: weights 1/1 are equal; 1/2 yields probabilities 1/3 and 2/3. Support finite nonnegative numeric weights, zero as excluded, unique prefab keys, and at least one positive weight. Invalid distributions produce an actionable validation error, not an infinite reroll or a silent unrelated tower.
- Fixed unbreakables are forbidden in both the ordered list and weighted table, including zero-weight entries. An attempted assignment must produce a clear developer error identifying the level, entry/key, and prefab. Validate in the Inspector, asset/build checks, and runtime queue construction; reject invalid configuration rather than silently skipping, substituting, or spawning that piece.
- Tutorial steps belong to the particular ordered entry, not all occurrences of its prefab. Show them when that entry reaches the FRONT, never during preview generation. Buttons advance its steps without consuming the piece. A valid placement closes that entry's tutorial and allows the next entry's guidance to appear. Preserve `advanceOnGameMove=false`: its required button must be completed before placement advances that instruction. Invalid taps do not advance anything. Random-tail entries have no tutorial steps.
- Fixed breakables become durable prefabs requiring 1, 2, or 3 distinct adjacent merge events. Use existing orthogonal adjacency and once-per-obstacle-per-merge deduplication; chain merges count separately. Level-up power-ups alone no longer damage breakables, per user selection.
- Fixed unbreakables never merge or move. They can be assigned to starting-board cells only. Queued breakables move to their placement cell first, then become fixed; they cannot merge into a full column.
- Falling unbreakables do not merge or take damage. They move if unsupported and exit when they reach logical bottom row 0, including when initially placed there. Their departure must free the cell and settle towers above, and exit animation must participate in move-settled checks. No hole pass-through behavior is part of the new level format.
- Objectives: retain Reach Score; Reach Tower uses a numbered prefab reference with the existing highest-achieved-level semantics (`highest >= referenced prefab's level`). Add Remove All Breakables and Remove All Falling Unbreakables. All listed objectives must be satisfied, with checks after the board settles.
- Both removal objectives have an optional positive integer target. With a target, complete when the number of matching obstacles removed during this attempt is at least that target. Other matching obstacles may remain on the board or in the queue, as explicitly selected by the user. Count destroyed breakables, not damage hits; count falling unbreakables only when they exit the board, not each movement.
- Without a target, remove every matching obstacle from the starting board and the complete ordered queue. Future ordered entries count toward the required total even before placement, preventing early wins. Count each starting piece and ordered occurrence once; preview generation does not count as placement or removal. Completion requires the required removals and zero matching obstacles remaining on the board or in unconsumed ordered entries.
- A no-target removal objective is invalid if the weighted table has a positive weight for that obstacle type, because random replenishment has no finite total. Show a developer error requiring a target or removal of that positive-weight source. Zero-weight sources do not create this conflict. For explicit targets, validate attainability from starting/ordered counts or a positive-weight random source. A valid random source makes the count possible, not guaranteed within the move limit.
- First-win coins are determined by difficulty: Normal 20, Hard 50, Very Hard 100. Show coins read-only. Preserve other existing reward types and first-win-only claim behavior.
- `showAdAfterWin` defaults true on new assets. For the 100 existing campaign levels, keep levels 1–9 unchecked and levels 10–100 checked. The user explicitly approved preserving this first-nine-level exception during final regression, superseding the earlier all-on migration choice. Keep no-ads entitlements and existing ad-navigation safeguards intact.

## Decisions and Scope
- User selected **existing art prefabs** over 30 new complete playable tower prefabs. Add lightweight identity metadata to existing `Assets/Resources/1.prefab` through `30.prefab`, preserving their names, GUIDs, art, and the shared Tower gameplay wrapper. This minimizes duplication; the tradeoff is that art prefabs still need the existing wrapper for runtime movement/badges.
- Existing obstacle prefabs receive equivalent identity/default-behavior metadata. Board fields accept numbered towers, breakables, fixed unbreakables, and falling unbreakables; queue fields reject fixed unbreakables.
- User removed the Hole cell state. Keep only prefab references/null in the new grid. Audit old hole/unavailable-cell data before migration; if any exist, stop and request an explicit conversion decision instead of silently making them playable or replacing them with steel. Legacy data stays isolated until that decision, not exposed as a new Hole authoring feature.
- User selected **target count only** for both removal objectives: a configured target does not require an empty board. No-target objectives cover the finite starting-board plus ordered-queue population; positive-weight random sources require a target.
- Unity's built-in serialization does not expose an ordinary dictionary as an editable asset field. Store validated unique prefab/weight pairs as serialized entries, draw them as a dictionary-like table, and build the lookup/sampling data at runtime. Do not add a third-party serialization dependency.
- Refine this existing plan; the previous string-grid implementation is superseded, not a second parallel authoring system.
- No account, purchase, store layout, first-50-level redesign, UI export, package source, project settings, bundle-ID, or backend-infrastructure expansion. Reward configuration export is in scope; live deployment/device builds require separate approval.
- Execute meaningful full-step batches, compile and run one consolidated verification pass per batch, then stop for review. Never concurrently edit the same file.

# UI
## LevelDefinition Inspector (existing IMGUI custom editor)
```text
Level Number       [1]
Difficulty         [Normal v]
First-win Coins    [20] (disabled; difficulty-derived)
Other Rewards      [existing fields, unchanged]
Show Ad After Win  [ ] (existing levels 1–9; new assets default on)
Columns [3]   Rows [3]

                    Col 0          Col 1          Col 2
Far / Bottom r0     [None]          [1.prefab]     [None]
             r1     [Breakable2]    [None]         [None]
Near / Entry r2     [None]          [None]         [FixedSteel]

Ordered Queue (fixed unbreakables forbidden)
  0  Prefab [1.prefab]   Tutorial Steps [step prefab list]
  1  Prefab [2.prefab]   Tutorial Steps []
Weighted Random Queue (fixed unbreakables forbidden)
     Prefab             Weight       Chance (read-only)
     [1.prefab]         [1]          33.3%
     [2.prefab]         [2]          66.7%
Objectives
  Reach Tower                    [3.prefab]
  Reach Score                    [numeric target]
  Remove All Breakables          Use Target [x]  Target [4]
  Remove All Falling Unbreakables Use Target [ ]  Required Total [2] (read-only)
Moves [5]    Validation / migration status
```
- Preserve the project's IMGUI Inspector instead of replacing its framework. Use serialized editing, Undo/Redo, object pickers restricted to prefab assets, color cues, tooltips, clear near/far labels, and horizontal scrolling/appropriate widths for 7-column layouts.
- Each cell is one prefab object field. Assigning null clears the cell. Do not add an Empty/Prefab/Hole selector, hole preset, or unavailable-cell editor.
- Ordered entries are reorderable and expandable; weighted rows prevent duplicate keys and display normalized chances. Both queue controls show an error for fixed-unbreakable assignments, even at weight zero. Removal objectives show a Use Target toggle and positive integer target only when enabled; otherwise show the computed starting-plus-ordered total read-only. Explain that explicit targets count removals even if other matching pieces remain, and that no-target objectives cannot use a positive-weight random source of that type.
- Reuse existing runtime objective-card rows and pulse feedback. Add breakable and falling-unbreakable icons/labels. With a target, display `Breakables removed: 2 / 4` or `Falling unbreakables removed: 1 / 3`. Without a target, show removal progress against the finite required total, including future ordered entries. Show matching start-card instructions and pulse when removal progress increases. Reach Tower still displays the prefab's resolved tower level.
- Tower level-number badge: shrink the ENTIRE badge panel/text group to 75% linear size (about 25% smaller), not just the font. Move it modestly screen-down in the existing rotated world-space Canvas; start with about 0.05 local UI units below its current position and visually tune for the camera. Preserve colors, font asset, tower art, and queue scaling. The exact downward offset is a visual-review value, not an unverified world-Y assumption.
- Keep the existing Canvas-based badge in this targeted change. A switch to mesh text would require a broader panel/component migration and is out of scope; no font atlas or localization changes are needed.

# Key Asset & Context
## Verified Current State
- Unity 6000.4.5f1; iOS; URP-HighFidelity; Legacy Input Manager. MainMenu is currently open. Runtime UI uses uGUI; the level Inspector uses `OnInspectorGUI`.
- Exactly 100 LevelDefinition assets in `Assets/Resources/Levels/`. Existing ordered queue data contains 10 entries, all Exact: no RandomAny/RandomRange entries currently need probabilistic conversion.
- Only Level001 currently has a tutorial-step reference (one prefab). Its initial queue is levels 1, 2, 2. Migrate that tutorial to the first ordered entry.
- Numbered Resources prefabs 1–30 are art-only root Transforms. `TowerController.DisplayTowerForCurrentLevel(int)` instantiates them beneath `Assets/Prefabs/Tower.prefab`; TowerController is on that wrapper, not on numbered art assets.
- Existing obstacles: `Assets/Prefabs/Obstacles/BreakableCell.prefab`, `FixedUnbreakableCell.prefab`, `FallingUnbreakableCell.prefab`. `BoardObstacle` currently receives type/durability from level data, not from prefab defaults.
- `GridController.WorldPosition(column,row)` maps to `z = totalRows - 2 - row + offset.z`. Existing Inspector iterates rows descending, which is opposite the requested screen perception. Existing falling obstacles stop at row 0 instead of exiting.
- `DamageAdjacentBreakables(...)` already deduplicates damage per level-up cell set and supports runtime durability. `ApplyLevelUpPowerUp(...)` also calls damage today; remove that call for the selected merge-only rule.
- Queue creation, preview, placement, full-board detection, and queue saves in GameController assume `GetComponent<TowerController>()` and integers. Obstacle prefabs cannot simply be dropped into the current queue without refactoring these call sites.
- `LevelRunData` stores queue slots as integers and board towers as Vector3(level) values; obstacles store type/position/durability, not prefab identity. New prefab identity must survive resume; Unity object references are not a portable JSON save format.
- `LevelTutorialController` and the fallback in `LevelRulesUI` both consume the old global tutorial list. Both paths must be updated, not only the Inspector.
- `LevelSession.ObjectivesMet()`/`FindFailedObjective()` currently use a two-way tower-or-score branch. `ObjectiveCardUI` currently rejects other enum values; both must become explicit objective switches.
- `RewardConfigurationExport` writes `CityBlocksCCM/CityBlocks/RewardConfiguration.json`. Claims enqueue by level number in `LevelSession.Complete()`; editing the Inspector alone does not update a deployed reward configuration.
- Tower badge hierarchy: `Tower/Canvas/Panel`, with ColorPanel and LevelNumberText. Panel is 0.44 x 0.44; Canvas is world-space rotated 60 degrees around X. Changing this shared prefab affects campaign and Endless.
- AssetDatabase dependency/dependent inspection was used because a dedicated dependency tool is unavailable in this session. LevelDefinition script has 100 asset dependents; Tower prefab is referenced by `Assets/Scenes/EndlessMode.unity` (shared gameplay scene), recovery scene, and lighting data. Recovery/generated lighting assets must not be edited.

## Planned Files / Assets
- Modify `Assets/Scripts/Gameplay/LevelDefinition.cs`: new prefab grid/queue/weight/objective schema, format version, pure validation, computed first-win coin policy, true ad default; retain legacy serialized data only during migration.
- New `Assets/Scripts/Gameplay/BoardPieceDefinition.cs`: lightweight prefab metadata: stable save ID, piece kind, tower level for numbered art, and default breakable durability. Fixed/falling behavior derived explicitly from kind.
- New `Assets/Scripts/Gameplay/BoardPieceCatalog.cs` and `Assets/Resources/BoardPieceCatalog.asset`: minimal build-available stable-ID-to-prefab resolver for saves and prefab lookup for numbered merge levels. IDs remain stable when assets move/rename; no runtime AssetDatabase calls. Detect duplicate/missing IDs. Retain existing high-level tower behavior beyond available art rather than inventing merge caps.
- New `Assets/Scripts/Gameplay/QueuePiecePresentation.cs` (or equivalently narrowly scoped shared queue component): common queue slot animation/presentation for art-wrapper towers and obstacle previews, with entry provenance. Avoid adding TowerController to obstacles.
- Modify `Assets/Editor/LevelDefinitionEditor.cs` and `Assets/Editor/LevelGridMigration.cs`.
- Modify `Assets/Scripts/Gameplay/GameController.cs`, `QueueController.cs`, `GridController.cs`, `TowerController.cs`, `BoardObstacle.cs`, `LevelSession.cs`, `LevelProgressData.cs` for prefab spawning, heterogeneous queue placement, gravity/objectives, and backward-compatible saves.
- Modify `Assets/Scripts/UI/LevelTutorialController.cs`, `LevelRulesUI.cs`, `ObjectiveCardUI.cs`; retain `TutorialStep.cs` unless a minimal lifecycle fix proves necessary.
- Modify existing numbered Resources prefabs 1–30 and existing obstacle prefabs; create `Assets/Prefabs/Obstacles/BreakableCell2.prefab` and `BreakableCell3.prefab` as variants of the 1-hit breakable. Give defaults 1/2/3 and visible remaining-durability pips. Retain any legacy 4-hit level data if discovered instead of silently clamping it to 3; create a compatibility variant only if the migration audit requires it.
- Modify `Assets/Prefabs/Tower.prefab` badge geometry. Modify `Assets/Scenes/EndlessMode.unity` only if needed for new serialized queue/catalog or removal-objective icon wiring; preserve its other components/layout. Add distinct breakable and falling-unbreakable objective icons using existing obstacle art or small project-style placeholder assets, not a general UI redesign.
- Modify all `Assets/Resources/Levels/Level001.asset` through `Level100.asset` via reviewed migration. Do not add new removal objectives to existing levels automatically.
- Modify `Assets/Editor/RewardConfigurationExport.cs` to export difficulty-derived coins while preserving other rewards; regenerate `CityBlocksCCM/CityBlocks/RewardConfiguration.json` through the existing exporter. Do not deploy it automatically.
- Add `Assets/Editor/Tests/LevelDefinitionPrefabTests.cs` and `LevelPrefabGameplayTests.cs` using the project's editor-hosted test harness pattern (no new NUnit/assembly-definition/package dependency). Update affected existing objective/motion tests where necessary without weakening assertions.
- Store breakable-removal and falling-unbreakable-exit counts, finite required totals, and ordered-entry provenance in the active-run save. Add corresponding queries/events to GridController and LevelSession; no removal progress is stored on the shared level asset.

# Implementation Steps
## Step 1 — Prefab identity, authoring schema, and migration preparation
**Dependencies:** None; complete dependency/consumer audit before edits.
1. Capture a read-only semantic baseline for all 100 levels: coordinates, legacy holes/unavailable cells, initial tower levels, obstacle types/durability, queue order, random maximums, objectives, tutorial references, difficulty, rewards, ad flags. Record asset GUIDs and confirm clean recoverable version-control diffs before destructive migration. Any legacy holes are a migration review blocker, not silently converted cells.
2. Add BoardPieceDefinition metadata/catalog to existing art/obstacle prefabs and create 2-/3-hit variants. Preserve original GUIDs/art and make catalog IDs explicit and unique. Define board eligibility and queue eligibility separately; fixed unbreakables are board-only.
3. Introduce versioned grid rows containing prefab references/null only, exact ordered entries with tutorial lists, unique weighted entries, and prefab tower targets. Both removal objective types have an explicit Use Target flag and a positive integer target when enabled. Keep old strings/int fields temporarily hidden for conversion; do not change a serialized string-array field directly to an object-array field and risk losing old data.
4. Make the prefab grid canonical after its format version is migrated. Replace automatic bidirectional resync that can resurrect deleted content; an intentionally empty migrated grid stays empty. Build runtime initial piece data from the canonical grid. Keep Unity object inspection/AssetDatabase operations out of serialization callbacks, which may run off the main thread.
5. Implement pure validation for prefab metadata/kind, dimensions, missing references, queue weights/eligibility, objective targets/source totals, and reward policy. Reject fixed unbreakables anywhere in either queue source, including zero-weight keys. Reject no-target removal objectives with a matching positive-weight random source. Check explicit target availability and show actionable errors without altering data. Establish compatibility adapters so the project remains compilable while runtime consumers move to the new schema.
6. Prepare a dry-run, version-aware migration in LevelGridMigration. Resolve all strings and numeric levels deterministically; invalid/unmapped content or legacy holes stop the migration before writes. No existing levels are persisted in the new schema until the runtime path is ready.
**Verification/review stop:** Compile; run schema/catalog/weight/queue-eligibility/objective/legacy-read tests and dry-run all levels; report mappings and any unresolved data.

## Step 2 — Prefab board/queue runtime and durable save/resume
**Dependencies:** Step 1.
1. Use actual selected art prefab references when creating campaign tower wrappers; resolve metadata levels for scoring/merging. Continue using the existing level progression/art lookup after merges and existing integer-based Endless spawning. Do not instantiate a second art child over the explicitly supplied art.
2. Refactor queue creation/advancement/preview/look-ahead to accept a piece token containing prefab identity and ordered-entry provenance. Reuse the existing animation/layout timing via a shared presentation path for towers, breakables, and falling unbreakables. Audit every TowerController queue assumption, including cached saves and `growOnQueueEntry`. Fixed unbreakables are never valid preview pieces.
3. Generate ordered entries first and then weighted independent random draws. Maintain a next-generation cursor distinct from active-front entry identity because 2–3 previews are generated ahead. Preserve already-generated random previews on resume; do not reroll or skip ordered entries during load/look-ahead. Validate all queue sources before construction; throw a clear runtime configuration error if a fixed-unbreakable prefab bypasses editor validation.
4. Add placement paths for breakables and falling unbreakables: valid empty-top columns accept them, they move to the landing cell and are registered in the obstacle grid; breakables then stay fixed. Fixed unbreakables remain starting-board-only. Full columns allow only the existing valid numbered-tower top merge, never obstacle merges. Invalid moves consume neither queue entries nor moves. Keep obstacle drops out of score/highest-level/merge events.
5. Refactor board-full detection and queue readiness so allowed obstacle entries behave safely in ordinary and look-ahead slots. Preserve total-move analytics and existing no-ads/power-up mechanics.
6. Add versioned stable-ID queue and initial-piece/obstacle save records with remaining durability and entry/tutorial state. Save per-attempt breakables removed, falling unbreakables exited, finite objective source totals, and piece/entry provenance. Resolve IDs through BoardPieceCatalog in builds. Upgrade legacy positive queue levels and Vector3 board records without resetting unlocks, completions, wallet, purchases, attempt IDs, or continue state; preserve first/next/third slots and queueIndex semantics. Restore removal counts without recounting loaded board pieces or counting previews. Do not invent historical removal progress for old saves; existing levels receive no new removal objectives automatically.
7. Keep legacy numeric tower saves supported for Endless and older campaign runs. Handle unknown IDs explicitly with a safe diagnostic/recovery policy for the affected run, never silently convert an obstacle to level 1 or erase account progress.
**Verification/review stop:** Compile; consolidated isolated tests for mixed allowed queues, fixed-unbreakable rejection, weighting, placement legality, look-ahead, and old/new save round trips including removal progress. No device purchases or live service writes.

## Step 3 — Obstacle rules, objectives, and entry-bound tutorials
**Dependencies:** Step 2.
1. Initialize breakable type/durability from the selected prefab; apply damage once per adjacent merge event, never on an ordinary drop or level-up power-up alone. Preserve existing damage deduplication and supported legacy durability. Increment breakables-removed progress exactly once when the obstacle is destroyed, not on each damage hit.
2. Implement falling-unbreakable exit at row 0, including initial unsupported obstacles and queued pieces. Run gravity when a fresh board is initialized and whenever support changes. Continue resolving until both towers and obstacles settle; include departing animations in pending-movement state and prevent stale occupancy/saves or duplicate destruction. Increment falling-unbreakables-removed progress once after a completed board exit, not on movement between cells or scene teardown. Fixed unbreakables never move. New-format boards have no holes.
3. Add remaining-obstacle queries and per-attempt removal progress for each type. Replace two-way objective branches in LevelSession with explicit handling for ReachTower, ReachScore, RemoveAllBreakables, and RemoveAllFallingUnbreakables; include clear failure identifiers. With Use Target enabled, complete at removedCount >= target even if matching pieces remain. Without a target, require removal of the complete finite starting-board-plus-ordered population, zero remaining matching board pieces, and no unconsumed matching ordered occurrences. Preserve provenance so unrelated random removals cannot replace an unremoved required occurrence. Preview generation must not reduce required counts. Evaluate after settlement, including initial exits, without adding surprise auto-win on load.
4. Update ObjectiveCardUI and LevelRulesUI start/HUD bindings with prefab-resolved tower targets and both removal objective labels, icons, and removed/required progress. Preserve objective-card sizing and pulses; pulse on increased removal counts. Explain target-count-only behavior in the Inspector/start card.
5. Replace global tutorial iteration in LevelTutorialController and LevelRulesUI fallback with active-entry tutorial lists. Start only when the relevant piece becomes active; button completion does not consume that piece or skip to a different entry. Preserve required-button instructions, and do not force play state over win/loss/power-up states.
6. Persist current tutorial substep/dismissal for active-run resume; repeated prefabs at different list indices retain independent instruction state. Complete tutorial tracking only when relevant scripted guidance is exhausted, not after the first empty entry. Clean up event subscriptions on exits/retry.
**Verification/review stop:** Compile; one integration pass covering 1-/2-/3-hit rules, chain merges, row-0 exit/gravity cascades, both removal objectives in target/no-target modes, queued future occurrences, saved progress, and tutorial front-entry lifecycle/resume.

## Step 4 — Inspector, reward/ad policy, badge adjustment, and all-level migration
**Dependencies:** Steps 1–3.
1. Replace grid text fields with prefab object fields/null, drawing rows ascending; no Hole state or cell-state selector. Implement reorderable exact queue/tutorial lists, dictionary-like weighted table with computed chances, fixed-unbreakable queue errors, and type-specific objective controls including Use Target and finite required totals. Preserve overlapping coordinates on resize and correct Undo/Redo for every operation.
2. Display difficulty-derived first-win coins disabled, synchronize the compatibility reward value to 20/50/100, and export from the same authoritative policy. Leave non-coin rewards editable/unchanged. New assets default to after-win ads checked on; existing campaign levels 1–9 stay unchecked and levels 10–100 checked, without changing no-ads suppression.
3. Shrink Tower/Canvas/Panel with text and backing together to 0.75 baseline scale, lower it modestly, and verify actual camera screen direction. Do not apply the same reduction twice through font size and parent scale. Check 1-, 2-, and 3-digit labels in grid/front queue/half-size previews.
4. Run dry-run migration and compare the baseline. Map tower strings to numbered prefabs, breakable durability to variants, steel strings to exact obstacle prefabs, and numeric tower objectives to numbered prefabs. No Hole mapping is supplied: if old holes/unavailable cells exist, stop for user review before changing those levels. Convert each level's old random maximum to equal-weight numbered prefab entries 1..maximum to preserve random pacing. Migrate Level001's global tutorial to its first exact entry. If any unexpected old random-range scripted entry or forbidden fixed-unbreakable queue entry appears, stop for review rather than choosing a replacement.
5. Apply the migration across all 100 assets only after every mapping passes. Preserve board world coordinates, move limits, ordered tower sequence, difficulty, score targets, and non-coin rewards. Do not add removal objectives automatically. Intentional differences: prefab authoring with no Hole state, row display, fixed-unbreakable queue restriction, the approved existing-campaign ad policy (1–9 off, 10–100 on), coin policy, entry tutorials, merge-only damage, and falling-unbreakable exit. Any legacy-hole conversion requires its own explicit decision.
6. Save/reload and repeat migration to prove idempotence. Retire obsolete editable fields and old sync actions once conversions are verified; retain only isolated hidden legacy migration/save readers where necessary. Version checks prevent empty grids or queues from being repopulated from old fields.
7. Regenerate the existing reward JSON and verify 100 level entries with 20/50/100 difficulty coins and unchanged daily/non-coin rewards. Report that backend effect is pending separately approved deployment; do not grant rewards locally as a workaround.
**Verification/review stop:** Compile; consolidated full-catalog migration/Inspector/reward diff pass, queue rejection and removal-objective authoring checks, and screenshots for board orientation and badge placement. User reviews asset diffs and visual result.

## Step 5 — Final regression and release handoff
**Dependencies:** Step 4.
1. Run the focused schema and gameplay harnesses plus affected existing TowerAnimationFeedbackTests, UIMotionConsistencyTests, MergeMultiplierTests, ComboCelebrationTests, LevelAnalyticsTests, NoAdsInterstitialTests, and progress/save tests. Reuse the existing isolated harness architecture; restore the previously open scene afterwards.
2. Manually play representative migrated levels (Level001 tutorial, a hard/very-hard level, existing obstacle levels) and isolated fixtures for queue obstacles, weighted distribution, removal objectives, and falling exits. Do not redesign published level content merely to demonstrate new mechanics.
   - Approved post-migration authoring change: in Level004, preserve the user's move of the 1-hit breakable from column 1, row 1 to column 2, row 1. Regression comparisons apply only this specific board exception; all other level content still uses the original migration baseline. Preserve the existing-level ad exception (1–9 off, 10–100 on).
3. Review final changes for unintended scene, recovery, lighting, store, package, bundle-ID, or persistence resets; confirm all 100 levels validate and serialized references survive reload.
4. Prepare a release handoff listing reward export/deployment status, compatibility notes, known visual tuning values, and optional iPhone verification. Do not build/deploy/reinstall or make sandbox purchases without a separate approval gate.
**Verification/review stop:** Report pass/fail results, remaining deployment/device checks, and final visual screenshots; stop for user review.

# Verification & Testing
## Authoring / Migration
- Drag numbered and obstacle prefab assets into board cells; reject scene objects/unidentified art/unsupported prefabs. Null clears a cell and persists after save, reload, Undo/Redo, and migration reruns. Verify that no Hole selector, preset, or new-format unavailable-cell field exists.
- Test 3x3 through 7x7, resizing both axes, overlapping-cell preservation, and a deliberately asymmetric board to prove row 0 displays at top while runtime positions remain identical. All in-bounds new-format cells are playable when empty.
- Compare all 100 migrated levels against the semantic baseline: exact initial positions/type/durability, queue order, move limits, score targets, difficulty, tutorials, and GUIDs. Detect old holes/unavailable cells and block migration until the user decides their conversion; do not silently make them empty or fixed steel. Verify positive equal weights cover precisely each old 1..randomMaximumLevel set. Verify after-win ads are off for existing levels 1–9 and on for 10–100, and each coin value matches difficulty. New assets still default ad-on. No new removal objective is automatically added to existing levels.
- IsValid must not mutate assets. Missing/invalid prefabs, duplicate weight keys, negative/NaN/infinite weights, all-zero/empty maps, invalid objectives, and unresolved catalog IDs produce clear diagnostics. ReachTower rejects obstacles. Both removal types accept a positive target only when Use Target is enabled, and compute finite starting-plus-ordered totals otherwise. Reject no-target objectives with matching positive-weight random sources and unreachable explicit targets with no sufficient finite/random source.
- Fixed unbreakables are valid on the starting board but invalid in either queue source, even at weight zero. Test attempted assignment, serialized invalid data, build validation, and runtime construction bypass. Errors must name the level and offending prefab/entry. Never silently skip, replace, or instantiate the forbidden piece.

## Queue / Persistence / Tutorials
- Ordered A/B/A entries appear in order with distinct tutorial provenance. An empty ordered list immediately draws the weighted tail. Preview/look-ahead generation cannot show tutorials early or skip sequence entries.
- Inject deterministic random samples to test weight boundaries for 1:1 and 1:2; a fixed-seed large sample approximates 50/50 and 33/67 within a stated tolerance. Zero-weight pieces never appear.
- Mix numbered towers, 1-/2-/3-hit breakables, and falling unbreakables in ordered and weighted queues; verify preview scale/animation, legal placement, full-column rejection, queue advance, move count, and zero obstacle merge score. Keep fixed steel in starting-board fixtures only, plus explicit forbidden-queue error cases.
- Old integer-only saves upgrade without rerolling saved slots or resetting progression. New saves round-trip exact prefab identity, queue cursor, remaining durability, both removal counters, finite source totals/provenance, active tutorial substep, attempt/continue IDs, and look-ahead state. Test suspend/resume and retry after placing/removing an obstacle; progress survives resume and resets only for a new attempt. Loading or teardown must not increment counts.
- Tutorial button advancement stays on the same queue entry; placement advances only its permitted move-completion instruction. Repeated prefab entries are independent; dismissed guidance does not restart on resume; loss/win/power-up panels cannot be overridden by tutorial Update.

## Obstacles / Objectives / Visuals
- An adjacent merge reduces durability exactly once for each affected obstacle; diagonals, ordinary placements, and level-up power-ups do not damage it. Separate chain merge events can each count. Destroy at zero and settle support dependents. A 3-hit breakable produces one removal, not three.
- Starting-board fixed unbreakables never move. Falling obstacles exit row 0 from initial state, queued placement, support removal, and stacked obstacles. Mixed tower/obstacle gravity must settle in correct order, free logical occupancy, and keep saving/input/win checks blocked until departure completes. Each completed exit produces one removal, with no duplicate increments from animation/destruction or scene teardown.
- ReachTower references resolve to expected numeric thresholds; ReachScore stays numeric. Both removal objectives with targets complete at removedCount >= target even if matching pieces remain on the board or in future queue entries. Test a target reached by starting, ordered, and weighted pieces; count removals rather than hits/movements.
- Both removal objectives without targets wait for every matching starting-board and ordered-queue occurrence to be removed. Test an empty current board with a future matching ordered entry, repeated prefabs, generated previews, zero initial pieces but later scripted pieces, and no matching pieces anywhere. Matching positive-weight random sources require a target; zero-weight sources do not. Unrelated removals cannot substitute for an unremoved required occurrence.
- Test mixed AND objectives, both removal types together, last-move win before failure, restored partially damaged boards, saved removal progress, and initially empty removal-only levels using existing move-resolution timing rather than auto-winning on load.
- Start card and HUD support all four objective types without unsupported-type warnings; both removal objectives show removed/required progress and pulse when progress increases, without changing score semantics.
- Badge is about 75% previous width/height, visibly lower in the actual game camera, readable for 1/10/100 in the board and smaller queue slots, and does not cover more tower art or distort existing colors.
- Reward JSON contains difficulty-derived coins and unchanged daily/non-coin rewards. First-win-only/replay behavior and no-ads suppression remain intact; exported values are not claimed to be live until deployment is approved and verified.
- Finish each full implementation batch with one consolidated verification pass and review stop. Final iPhone tests/builds, live Cloud Code deployment, destructive resets, and purchase tests remain separate explicit approvals.

---

# Level Difficulty Bot and Monte Carlo — Proposed Extension
Earlier sections remain historical context, not instructions to repeat migration or change existing levels. This extension is the current requested work.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: An isolated developer bot plays authored levels using objective-first bounded search. Seeded simulations measure completion, moves, virtual continues and limited-inventory booster benefits.
- Players: Single-player game; editor-only automated test players.
- Inspiration / Reference Games: Existing match-and-merge mechanics; search-based puzzle playtesting rather than standard 2048 or Match-3 rule assumptions.
- Tone / Art Direction: Preserve current art/runtime UI; existing IMGUI editor convention for tooling.
- Target Platform: Game remains iOS; simulation runs locally in Unity Editor.
- Screen Orientation / Resolution: Existing portrait 1080x1920; resizable developer window.
- Render Pipeline: URP-HighFidelity unchanged; numeric simulation requires no rendering.

## Confirmed decisions
- User chose fast simulator + search, simulated existing coin continues, baseline plus fixed-inventory power-up tests, and player-visible queue only.
- User requires Monte Carlo runs ONLY on a level they specifically request. Implementation approval does not authorize running any published level. No automatic pilot, range, catalog sweep, selected-level test run or remembered-last-level autorun. Developer explicitly chooses one level and presses Run in a dedicated editor menu/window. Assistant-triggered runs require the user to name that specific level first.
- No real spending, purchases, booster consumption, cloud calls, analytics, ads, rewards, authentication or player-save writes. Do not start a live LevelSession for simulation.
- No packages, training infrastructure, settings, bundle-ID, gameplay scene/prefab edits or level rebalance expected. Runtime resolver changes, if parity requires them, need separate plan revision/approval.
- Meaningful complete batches; one consolidated verification per batch, then review stop. Same-file edits sequential.
- Proposed adjustable defaults for approval: 100 runs (selectable 100–1000), 1000 placement cap/run, 20 virtual continue cap, 4-placement search horizon, 2000 transition nodes/decision. Record limits; tune based on measured speed, not promises of optimality.

# Game Mechanics
## Core Gameplay Loop
Snapshot the selected level into immutable numeric data; initialize an independent seeded queue; choose legal objective-first actions; resolve exact cascades; evaluate all objectives after settlement. Record original-budget failure before recovery. Moves-limit failure can virtually buy +5 moves at 500/1000/1500 coins, preserving board/queue. Board-full failure cannot buy more moves. Aggregate seeded outcomes and inspect replay traces.

## Controls and Input Methods
Legacy Input Manager verified active (activeInputHandler=0), unchanged. Add the editor menu `CityBlocks/Level Testing/Difficulty Simulator`. Its window starts with no level selected and Run disabled until one valid level is explicitly chosen. Controls configure that one level, runs, seed, limits, inventory and policies; Run/Cancel/Export and replay stepping. No range/all-level control, auto-run on opening, asset selection or script reload. Bulk analysis runs in Edit Mode without touch input or automatically stopping a user's Play Mode session.

## Bot policy
- Strong bounded search, not a proven optimal solver. Maintain the requested heuristic as reference/rollout policy.
- Known wins first; then probability of completing ALL objectives, resource/placement efficiency and survival, remaining-objective progress, then score/batch merges/chains/board quality. Surplus on a completed score objective must not outweigh unfinished objectives. Normalize/cap progress and consider the bottleneck among AND objectives.
- Evaluate fully settled cascades. Distinguish simultaneous neighbour absorption from successive merge events and compare actual score, not just a double-merge label.
- Without productive immediate matches, prefer accessible higher support with smallest positive level gap (4 on 5 before 4 on 6), unless a safer/winning action is better. Penalize low towers over lower support, trapped pieces, high occupancy, blocked columns and obstacle barriers. Interpret the user's last fallback as the next option after adjacent-higher setup, not permission to relocate pieces.
- Use bounded stochastic look-ahead/expectimax-style evaluation, beam pruning and heuristic leaf rollouts. Average uncertain outcomes BEFORE choosing; deeper decisions use only information available at that hypothetical time, not clairvoyant complete-queue plans.
- Two visible pieces normally; third only during 3-turn look-ahead. Policy cannot inspect hidden generated previews, future authored entries, actual future draws or environment RNG state. Sample unknown futures from authored weights. Separate environment/policy RNG, stable tie-breaking and versioned settings ensure reproducibility.
- Enumerate legal actions only. Cache keys include pending merge activation, queue/provenance, budgets, inventory and visibility. Invalid/no-op placements consume nothing.

## Fidelity and parity gate
- Preserve piece kind, stable ID, numeric tower level, durability and required-occurrence provenance. Support all obstacle types; do not cap numeric towers at available art levels.
- Row 0 is bottom; top-row obstacles block placement. Full columns accept equal-level towers only; queued obstacles require free top cells.
- Ordinary merge gathers eligible equal orthogonal neighbours in runtime order below/above/left/right, increments survivor by matches.Count and moves to the lower neighbour cell when included. Special full-column top merge is a separate +1 event with its own damage footprint.
- Model active merge requests and gravity, not global equal-neighbour merging. Passive starting pieces must retain actual runtime behavior.
- Breakables/fixed unbreakables stay fixed. Damage once per obstacle per merge event across contributing cells; separate cascade events can damage again. Ordinary drops/direct LevelUp do not damage; subsequent genuine merges can. Falling unbreakables exit row 0 and settle support dependents, counting once.
- Score each merge event as resultingLevel * 10 * eventIndexWithinComboTurn, with runtime saturation. Multi-neighbour absorption is one event. Reset combo index for placement/booster turns.
- Match historical highest-level tracking. Direct LevelUp currently increments a tower and schedules merging without calling IncrementLevel itself; test/report rather than silently granting an objective or fixing runtime incidentally.
- AND objectives include tower/score and both removal types. Target-count removal differs from finite no-target removal: track required starting/ordered occurrence IDs and future entries. Evaluate after settlement; victory precedes failure. Simultaneous board-full and move exhaustion selects board_full, preventing a coin continue.
- Initial gravity/removal must not invent initial automatic victory. Ordered entries precede independent weighted draws; preserve generated previews and separate generation cursor from front identity. Suppress tutorial UI; comprehension/guidance is outside the measurement.
- Coroutine/Update merge-owner ordering may affect outcomes. Differential tests must compare isolated live controllers against numeric transitions, including competing merges and timing-sensitive gravity. Known mismatch blocks trusted statistics. Any shared resolver/order change needs separately revised approval, not silently different gameplay rules.

## Power-up testing
- Paired policies: none, emergency-only and search-selected, with identical environment seeds. Configurable fixed virtual inventory; proposed comparison preset is one each Delete/LevelUp/LookAhead/ExtraTurns.
- Include saving inventory as an action. Favor completion with fewer resources, not spending all boosters for score. Emergency use occurs before predicted failure while runtime-legal, never resurrecting a finished board-full loss.
- Delete targets a tower only then settles gravity; LevelUp targets a tower only then follows runtime merges. Neither consumes a placement/queue entry. ExtraTurns grants +3, distinct from continue +5; unlimited moveLimit=0 stays unlimited.
- LookAhead reveals the existing third piece for 3 placement turns without rerolling/advancing. Evaluate possible reveals without reading the hidden actual piece before use.
- Finite inventory/action caps prevent booster loops. Continues are separate post-failure recovery, not free proactive search actions.
- Report use counts/timing/targets, unused inventory, win uplift, moves saved and continues reduced. Tiny exhaustive fixtures validate optimal timing/targets; large-level policies remain budget-limited.

## Monte Carlo reporting
- Original-budget win rate and 95% Wilson interval, separately for booster cohorts; eventual completion after virtual continues separately.
- Successful-run moves: mean/median/nearest-rank P90/min/max/sample count, before versus after continues. Zero winners means N/A, not zero. Include placements to failure/cap to expose survivor bias.
- Continue count per attempted run and eventual winner, 0/1/2/3+ histogram, notional coin total and extra moves granted/used. Preserve first failure and final outcome.
- Final objectives/score/highest, peak occupancy, blocked/legal columns, merge batches/chains, column heatmaps, search nodes and elapsed time.
- Distinguish gameplay losses, invalid definitions, simulation errors, timeout, cap and cancellation. Display requested/completed/eligible denominators. Errors are not gameplay losses; capped runs are incomplete, not proof of impossibility.
- Verified catalog: 100 valid prefab levels; only 1,2,3,20,21,22 have moveLimit=5. Other 94 have moveLimit=0. Unlimited levels show move-budget/continue metrics N/A and completion versus board-full/cap. Do not change assets to fabricate budgets.
- Independent environment seeds across runs; paired seeds across policies. Queue generation is unaffected by searches/boosters; policy RNG separate. Deterministic authored queues can repeat identical traces: label duplicates/diversity, not 100 independent trials.
- 100 runs screen; 1000 increase precision. Near 50% success approximate 95% uncertainty is ±10 points at 100 and ±3 at 1000; display actual intervals and deterministic caveats.
- Capture level GUID/fingerprint/definition, settings, simulator/policy/RNG versions, seeds and action explanations. Replay captured data and flag changed source assets. Never automatically relabel level difficulty.

# UI
Existing IMGUI convention; no runtime layout changes.
```text
CityBlocks / Level Difficulty Simulator
Level [None - explicitly select ONE level] Runs [100] Seed [12345]
Horizon [4] Nodes [2000] Placement cap [1000] Continue cap [20]
Policies [None] [Emergency] [Search] Inventory [1 each]
[Run] [Cancel] [Export CSV/JSON] Progress [level/run/policy]
Level | Policy | First win% CI | Mean/P90 moves | Eventual win% | Continues | Caps
Selected run: seed, first failure, final outcome, unfinished objectives
[Previous] [Next] [Replay] Numeric grid: tower numbers, B1/B2/B3, X, F
Visible queue / moves / score / objectives / inventory / decision reasons
```
Chunk work through Editor updates with bounded search/cancellation. Honest partial results, explicit virtual-cost and success-only metric labels. Numeric replay is sufficient; animated live campaign playback is not required.

# Key Asset & Context
- MainMenu last verified clean/saved/outside Play Mode; campaign shares EndlessMode.unity and dynamically creates LevelSession. No level-bot source existed after reconnect; interrupted earlier plan additions did not persist.
- LevelDefinition.cs/.Prefabs.cs: validated prefab boards, exact/weighted queues and objectives. GameController.cs/.Prefabs.cs: placement, generation of three previews, UnityEngine.Random sampling, combo score and power-up effects.
- TowerController.cs: coroutine Drop/Merge/PlaceAtFullColumn and merge ownership. GridController.cs/.Prefabs.cs/.ObstacleRules.cs: occupancy/gravity/damage/provenance/exits. LevelSession.cs/.Objectives.cs/.CoinContinue.cs: AND goals, resolution precedence and +5/500/1000/1500 rules.
- LevelPrefabGameplayTests.cs provides isolated controller fixtures with GameController.Start disabled and direct actions. Do not retry the previously stalled automatic Play Mode bootstrap unchanged.
- AssetDatabase dependency inspection substitutes for unavailable dedicated dependency tools: gameplay scripts affect Tower.prefab/shared scene/recovery/lighting; LevelDefinition has 100 asset dependents. Rerun exact dependency and C# consumer checks before edits; preserve those dependents.

## Planned files
All new logic under Assets/Editor/ so it is not shipped:
- LevelSimulation/LevelSimulationDefinition.cs: immutable LevelDefinition/catalog snapshot and validation.
- LevelSimulation/LevelSimulationState.cs: numeric state, pending merge activation, queue/provenance, resources/outcomes, cloning/hash.
- LevelSimulation/LevelSimulationEngine.cs: legality and exact settled transitions, virtual boosters/continues.
- LevelSimulation/LevelSimulationRandom.cs: versioned seeded sampling and independent streams.
- LevelSimulation/LevelBotPolicy.cs and LevelSearchBot.cs: heuristic/search, observation boundaries and explanations.
- LevelSimulation/LevelSimulationBatchRunner.cs: incremental paired batches, caps/cancellation/recovery.
- LevelSimulation/LevelSimulationReport.cs and LevelSimulationReplay.cs: statistics/CSV/JSON and captured-data playback.
- LevelDifficultySimulatorWindow.cs: IMGUI menu/window/configuration/table/replay.
- Tests/LevelSimulationEngineTests.cs, LevelSimulationParityTests.cs, LevelSearchBotTests.cs, LevelSimulationBatchTests.cs: existing editor-hosted assertion style, no new packages.
Results default to Temp/CityBlocksLevelSimulation outside imported Assets; explicit local export supported. Never write real save directories. Runtime changes expected: none. Any minimal observation hook or shared resolver refactor needs exact impact review and renewed approval; no live spending bypass APIs.

# Implementation Steps
## Bot Step 1 — Engine and parity gate
**Dependencies:** Approval of this extension; renewed source/dependency audit.
1. Implement immutable definition adapter, validation and independent RNG/state.
2. Implement legal placement, ordered/weighted queue, activated merge scheduler, score/gravity/removals, all virtual boosters and continue rules.
3. Add complete state equality/clone/hash and traces, excluding hidden state from observations.
4. Build hand-calculated rule fixtures and isolated live-controller differential tests with forced identical queues/actions, bounded settlement waits and full state comparisons. Include timing contention and direct power-up effects without calling wallet/TryUseAsync.
**Verification/review stop:** Compile; one consolidated engine/parity pass. Known mismatch blocks trusted simulation. Restore temporary objects/static references/global RNG/scenes and verify real save/preference hashes unchanged. Do not alter gameplay order or weaken assertions to pass.

**Execution checkpoint — Bot Step 1 completed; review stop:**
- Editor-only immutable numeric definitions, isolated versioned RNG, cloneable state/hash/traces, player-visible observations and virtual placement/cascade/obstacle/objective/booster/continue rules are built. Search, batch reporting and the difficulty window remain pending.
- Synthetic numeric harness: 10061 assertions passed. Direct Edit Mode controller checks previously passed 10 assertions. New real Play Mode harness: 643 assertions passed across 12 in-memory fixtures, comparing settled board, score/highest, obstacle durability/provenance, exact queue/cursor, removal progress, placement counts and all objective types. Coverage includes single/multi-neighbour merges, chains/full-column merges, falling exits, durable/queued obstacles, Delete/LevelUp effects and competing gravity/merge owners. This validates these fixtures, not every possible board/timing combination.
- User approved a narrowly scoped no-service test safeguard. New SyntheticLevelTestIsolation is entirely UNITY_EDITOR-only, armed via an expiring SessionState marker. Editor-only early returns guard nine existing runtime source files: CloudBootstrap, SessionTracker, CloudProgressSync, ConnectivityService, LevelWinRewardQueue, UnityAdsProvider, UnityIapProvider, AnalyticsSink and LevelAnalytics. Ordinary startup and player-build paths retain their existing behavior. No package or purchase/account guard was weakened.
- Current editor had Domain Reload disabled. User explicitly approved temporarily enabling it; original DisableDomainReload + DisableSceneReload options were restored after testing. A lost deferred-launch callback was corrected using persisted Scheduled state and an explicit launcher reload; no unchanged stalled bootstrap was repeated. Runtime test ended outside Play Mode with MainMenu saved/clean and isolation Idle/inactive.
- Engine initialization order was corrected to match row-major PrefabRunPersistence records before runtime testing. All changed scripts compiled successfully. Test uses the existing controller logic, not a new runtime merge resolver.
- Post-safeguard protected baseline: runtime source/Resources/prefabs/scenes/settings/packages and ordinary player files unchanged by the test; one Unity Insights archived session_end_event file differed during the editor session. Its cause is not proven and it was not restored/overwritten. Do not claim every persistent file hash stayed unchanged. Baseline comparisons exclude generated editor-native plug-in support outside these protected roots.
- No published level simulation, Monte Carlo catalog/pilot, real spending, cloud/account action, device build or deployment was initiated. Test asserts automatic service components are absent. Numeric checks do not use live session/commerce APIs; the runtime fixtures use synthetic uninitialized sessions only for read-only objective evaluation.
- Durable evidence: Library/CityBlocksLevelSimulation/parity-result.json, parity-baseline.txt and parity-baseline-differences.txt. Menu: CityBlocks/Level Testing/Verify Synthetic Engine Parity (synthetic fixtures only). Ordinary menu launch refuses disabled Domain Reload rather than changing settings without permission.

## Bot Step 2 — Search and limited-inventory policies
**Dependencies:** Bot Step 1 parity passed.
1. Implement goal-first heuristic with exact settled scoring, merge-chain/batch distinctions, support gaps and trap penalties.
2. Implement bounded stochastic search with observation-limited future decisions, stable independent sampling, budgets/caches and explanations.
3. Implement none/emergency/search-selected policies, legal pre-loss usage, inventory saving, +3 turns and look-ahead information value.
4. Compare hand-known choices against tiny exhaustive fixtures; run heuristic/search and search-budget ablations.
**Verification/review stop:** Compile; one consolidated legality/information-boundary/priority/booster pass. Report measured speed and disagreements; do not claim global optimality.

**Execution checkpoint — Bot Step 2 completed; review stop:**
- Added LevelBotPolicy.cs, LevelSearchBot.cs and LevelSearchBotTests.cs. Objective-first evaluation caps finished goals, weighs the AND-objective bottleneck, evaluates settled cascades, scores batch/chain matches and applies legal higher-support/trap/occupancy heuristics. Greedy reference is a no-booster one-placement policy; the main search supports None, Emergency and SearchSelected inventories.
- Search API accepts only LevelSimulationObservation, never the real run state or authored level definition. Visible observations now include move budget/outcome and causal board creation order. A sanitized belief board uses only those observations and public weighted sources; it contains no real queue cursor, hidden third piece, future authored entries or environment RNG state. Historical removal counters/visible finite totals remain pending rather than inventing completion from incomplete reconstructed provenance.
- Chance outcomes are averaged before selecting actions; later decisions may condition on newly visible pieces. Exact weighted branches are used for distributions no larger than ChanceSamples; larger distributions use reproducible stratified approximations. Hidden authored futures are intentionally modelled from the weighted distribution, not inspected. This is a limitation for strongly scripted future queues, not oracle play.
- Default search: four placements, 2000 expanded transition nodes, beam width 3, four chance samples and four booster actions. Root actions get baseline evaluation before deeper fair-share allocations; caches and deterministic tie-breaking are per decision. Inventory/caps bound booster-only paths. Optional time/cancellation guards and budget/pruning notes are exposed. Search winning fractions describe the sampled horizon, NOT calibrated player difficulty or proven global optimality.
- Inventory policies can save boosts, target tower-only Delete/LevelUp, simulate +3 moves, and value 3-turn look-ahead before knowing its result. No proactive coin continues or post-loss resurrection are generated. Engine transitions can skip replay-trace allocation for hypothetical search, with normal recorded execution retaining the default behavior.
- Final consolidated verification: **157 synthetic bot assertions passed**, including a tiny exhaustive placement oracle, exhaustive immediate booster-target oracle, hidden queue/RNG/authoring invariance, deterministic repeats, legal actions, finite no-target removal totals, resource saving, emergency rescue, look-ahead information value, node/cache bounds and cancellation/time guards. **10061 existing numeric assertions passed**. Two handcrafted fixtures were corrected to remove unintended shortcuts (a one-move bridge and a known high tower that already satisfied the goal); assertions were not weakened.
- In the controlled information fixture, ordinary play searches a 0.5 winning fraction; buying look-ahead allows conditional first placements with fraction 1. Actual hidden piece changes do not alter the pre-purchase decision, while revealed variants change the subsequent placement. These are tiny synthetic results, not published-level difficulty measurements.
- Six single-decision synthetic benchmarks at default limits measured approximately **25–113 ms** on this editor run. 3x3 None/Emergency/SearchSelected each used 2000 nodes (~25–27 ms); 7x7 None used 896 nodes (~58 ms), Emergency/SearchSelected used 2000 (~109–113 ms) and disagreed on action as expected from their different resource policies. Budget-limited flags are retained; no universal performance or policy-superiority claim.
- Script edits compiled. No Play Mode, service startup, published-level simulation, Monte Carlo batch, build/deployment or real spending was performed in this step. MainMenu remained clean/outside Play Mode, global UnityEngine.Random was unchanged, and the protected runtime/Resources/prefab/scene/settings/package/player-file baseline had **0 differences**. Existing parking-lot work was not edited.
- Evidence: Library/CityBlocksLevelSimulation/step2-verification.txt and step2-baseline-differences.txt. Bot Step 3 (single-level Monte Carlo/report/replay) and Step 4 (window/menu) remain pending; no published level may run without its specific user request.

## Bot Step 3 — Monte Carlo, statistics and replay
**Dependencies:** Bot Steps 1–2.
1. Implement incremental seeded batches for ONE explicitly requested level and paired policies, main-thread snapshots, progress/cancel. No range/catalog runner or worker-thread UnityEngine/AssetDatabase calls.
2. Record original-budget results, then permitted same-board +5 virtual recovery with exact costs and caps; distinguish board-full and first/final outcome.
3. Compute intervals, labelled successful-move distributions, continue/cost/booster metrics and diagnostics including unlimited/N/A/errors/caps/duplicates.
4. Export captured definitions/versions/seeds/traces and implement reproducible replay with stale/corrupt-data checks.
**Verification/review stop:** Compile; one consolidated runner/statistics/export/replay pass using synthetic all-win/all-loss/mixed/capped fixtures only. 100/1000-run performance probes use synthetic test definitions, never published levels. Timings measured, not promised.

**Execution checkpoint — Bot Step 3 completed; review stop:**
- Added LevelSimulationBatchRunner.cs, LevelSimulationReport.cs, LevelSimulationReplay.cs and LevelSimulationBatchTests.cs. A runner accepts ONE immutable selected definition and requires explicit Start; construction/selection never runs it. Paired policies share per-run environment seeds and domain-separated policy seeds. Manual bounded stepping and opt-in Editor update driving are implemented; cancellation preserves the current partial trace and finalized rows without inventing unstarted attempts. Simulator exceptions stop the batch; timeouts remain separately recorded tool errors.
- Before-continue outcomes are preserved independently of eventual results. Moves-limit failures can virtually grant +5 at 500/1000/1500 (third onward); board-full failures never buy moves. Placement/continue/action limits prevent endless recovery. A FIFO in-memory move bank records granted versus used continue moves separately from +3 booster moves. No wallet, purchase, cloud or live session API is called.
- Reports provide labelled eligible/requested/recorded counts, before-continue and completion-within-cap win rates with Wilson intervals, success-only mean/median/nearest-rank P90/min/max, continue distributions/means/costs, inventory use, objective deficits, settled occupancy/column heatmaps and search work. Placement caps are incomplete, not impossible levels; tool errors/cancellation are not gameplay losses. Unlimited move budgets show continue fields as N/A. Duplicate action/draw signatures are diagnosed rather than treated as guaranteed independent evidence.
- CSV summary/run exports and portable captured-definition JSON include versions, settings, both seed domains, stable IDs/provenance-relevant rules, per-action reasons/merge data and before/after hashes. Batch status and all rate denominators are explicit. Export paths cannot target Assets, Packages, ProjectSettings or real player saves; symbolic-link aliases are rejected. Prior files are never overwritten. Default output is Temp/CityBlocksLevelSimulation; no automatic export or catalog run occurs.
- Replay uses captured definitions/actions, not current assets or rerunning AI. It supports rewind/seek, validates fingerprints, versions, seeds, settings, counters, action legality, hashes and final outcomes, and flags a changed current source. Corrupt actions preserve the last valid replay state. Incomplete error traces are not advertised as verified replays. Structural JSON validation occurs at import; full per-action/state checks occur when replaying the selected run.
- Final consolidated verification: **2332 synthetic runner/statistics/export/replay assertions passed**, plus **157 bot** and **10061 numeric-engine** regressions. Covered all-win/all-loss/mixed/capped/error/cancelled cohorts, paired seeds, exact virtual costs and move banks, +3 boosters, mixed queues/removal objectives, unlimited levels, fractional-weight JSON round trips, corrupt/stale records, invariant CSV culture/quoting and protected export paths. A positive floating-point residue at the zero-success Wilson endpoint (3.4694469519536142E-18) was corrected to its exact mathematical boundary; assertions were not relaxed.
- Synthetic one-placement probes: **100 runs ~16.7 ms; 1000 runs ~74.2 ms** in this editor pass using the small fixture/test search budget. These are NOT throughput promises for authored levels or the default 2000-node search. Editor-window interaction/Editor-loop driving is deferred to Step 4; this step verified explicit manual incremental execution and cancellation.
- Scripts compiled; final MainMenu saved/clean/outside Play Mode, global UnityEngine.Random unchanged, original reload options retained. Protected gameplay/Resources/prefab/scene/settings/package/player-file hashes had **0 differences**. No published level simulation, live service/account/spending action, build or deployment was performed. Existing parking-lot work was not changed.
- Evidence: Library/CityBlocksLevelSimulation/step3-verification.txt and step3-baseline-differences.txt; synthetic export fixtures under Temp/CityBlocksLevelSimulation/Step3Tests. Step 4 remains pending: dedicated single-level menu/window with no selected level or autorun by default. Published-level runs still require the user's explicit request for that level.

## Bot Step 4 — Dedicated editor menu and tool verification
**Dependencies:** Bot Steps 1–3.
1. Add `CityBlocks/Level Testing/Difficulty Simulator` and the IMGUI single-level configuration/results/replay window. Start with no selection and Run disabled; selection/opening/recompile alone cannot run anything. No range/all-level controls. Explicit Run shows the selected level, run count and virtual-resource policy.
2. Verify window/results/replay using synthetic obstacle/removal/bounded/unlimited fixtures only. Do not run any Monte Carlo pilot on published levels during implementation or final verification.
3. Demonstrate synthetic failure and virtual-continue traces; ensure the report explains unlimited budgets and policy limitations. Leave real-level results empty until a specific user-requested run.
4. Verify diffs/invariants and report the tool ready for the user to request a particular level. Human calibration and real-level analysis are separate user-directed actions, not automatic difficulty changes.
**Verification/review stop:** One consolidated compile/UI/synthetic-fixture pass and review. No published-level simulations, device build/deployment, real spending, account actions or level-content changes.

**Execution checkpoint — Bot Step 4 completed; tool ready:**
- Added Assets/Editor/LevelDifficultySimulatorWindow.cs and Assets/Editor/Tests/LevelDifficultyWindowTests.cs. Menu: **CityBlocks/Level Testing/Difficulty Simulator**. Fresh/reloaded windows have no level selected and Run disabled. A valid single project asset, explicit Run and at least one policy are required; there is no range/catalog/selection-change autorun.
- IMGUI controls configure 100–1000 runs per policy, seed, placement/continue caps, fixed virtual inventory and bounded search settings. Results show captured settings separately from next-run controls, progress, eligible counts, confidence intervals, success-only moves, continue costs, caps/errors and duplicate diagnostics. Recorded runs are paged; JSON import/export and numeric previous/next/play/rewind replay are available. Visible queue and target/current objective progress are displayed; no gameplay board or store UI is changed.
- Close/reload cancellation and saved report restoration are implemented without restoring a selected level or restarting a batch/replay. Just-finished jobs are detached before import/clear so they cannot overwrite new data. Empty restored strings no longer generate blank error panels. Saved/captured replay always uses its own definition rather than silently changing to the current asset.
- Final Editor-update integration verification: **26 assertions passed** with **32 in-memory synthetic runs (22 wins, 10 losses)**, exercising explicit start guards, import/clear, live incremental execution, both terminal replays, virtual +5 stepping, nine-cell layout bounds, logical bottom row and two visible queue pieces. These are test fixtures, NOT published-level difficulty measurements. Regressions also passed: **2332 batch/report/replay**, **157 bot**, **10061 numeric** assertions.
- Overview layout was visually inspected. Complete pixel-level replay screenshot verification remained unavailable because screen capture was mis-cropped and the subsequent capture was interrupted; replay geometry/state was verified programmatically. Capture helpers were adjusted for DPI/aspect ratio, but no claim of a fully verified screenshot pipeline is made. Temporary screenshot assets and synthetic test windows were cleaned up; the normal menu was opened successfully.
- Current MainMenu is saved/clean and the editor is outside Play Mode with its original reload options. No published-level Monte Carlo, real spending, cloud/account action, build or deployment was initiated by this implementation. The new window/test sources contain no progress-save, package-management or level-asset-writing paths.
- **Protected-baseline audit did NOT fully pass:** during this long session, Level005.asset, Level006.asset, Packages/manifest.json, Packages/packages-lock.json, local level-progress.json and a Unity Insights session archive differed from the starting hashes. Current data/timestamps and new-code write paths were inspected read-only; their cause remains unverified. They were NOT restored or overwritten. Do not claim all project files or player progress stayed unchanged. Evidence: Library/CityBlocksLevelSimulation/step4-baseline-differences.txt.
- Evidence: Library/CityBlocksLevelSimulation/step4-window-tests.json and step4-regression.txt. All four implementation steps are complete. Actual difficulty runs remain pending until the user specifically requests a level or explicitly selects one and presses Run in the tool.

# Verification & Testing
- Merge fixtures: single/multiple neighbour absorption, chain/special top merge, competing owners, passive equal starting pieces, gravity activation and saturation.
- Obstacle fixtures: B1/B2/B3 deduplication per event, chains versus direct boosters, fixed support, queue legality/provenance and row-0 exits/cascades.
- Objectives: all four, AND combinations, target/no-target future required entries, initial timing, historical highest, final-move win and simultaneous failure precedence.
- RNG: weights/zero/boundaries/distribution, ordered prefixes, exact seeds and no search/booster influence on environment draws. Preserve global RNG.
- Information secrecy: identical visible observation with different hidden actual pieces/RNG gives identical immediate action. Revealed third influences only after legal look-ahead; test action selection averaged over information sets.
- Bot: victory beats surplus score; actual cascades count; 4-on-5 before 4-on-6 when otherwise equal, but winning/safe actions override fallback; never illegal columns.
- Boosters: tower-only targets, finite inventory, save versus use, no queue/placement consumption, +3/+5 distinction, reveal expiry and no illegal resurrection.
- Continues: exact prices/grants, same board/queue, none for board_full, unlimited N/A, cap behavior and safe arithmetic.
- Statistics: known mean/median/nearest-rank-P90, Wilson endpoints, zero winners, correct completed/eligible denominators, gameplay loss/error/cap separation, paired seeds and deterministic duplicates.
- Parity: exact settled board/activation/durability/provenance/score/highest/objectives. Unresolved divergence blocks trusted reports and triggers review.
- Cancellation/replay: bounded work chunks, honest partial exports, stale fingerprints, identical outcomes and corrupt-version diagnostics.
- Execution gate: window starts empty; Run disabled without one valid explicit selection. Opening window, selecting an asset, recompilation, replay inspection and implementation verification cannot start a published-level batch. No range/catalog paths. Tests/performance probes use synthetic definitions only; assistant runs a published level only after the user specifically requests that level.
- Safety: editor-only code; no live session/save/analytics/commerce calls; unchanged levels/catalog/scenes/prefabs/settings/packages and protected persistent files. Restore all temporary fixture/static/scene state.

---

# Parking Lot Cars — Current Requested Extension
Prior migration and simulator sections are historical context, not instructions to repeat that work. This extension is limited to breakable parking-lot presentation.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Existing urban match-and-merge puzzle. Random parked cars give breakable parking lots visual variety and communicate their remaining adjacent-match durability.
- Players: Single player.
- Inspiration / Reference Games: Existing City Blocks gameplay; no new reference-game mechanics.
- Tone / Art Direction: Preserve the existing imported City 3 lot art and user-configured tile transforms.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait presentation, unchanged.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- Existing adjacent merge damage remains unchanged. Cars are decorative children, not board pieces or independent obstacles.
- User selected **spot markers** for authoring and **remaining matches** for occupancy. More remaining durability means more parked cars; cars disappear as damage occurs.
- Occupancy: 3 or more hits remaining = 100%; 2 = approximately 60%; 1 = approximately 25%; 0 = zero cars.
- Compute an integer target from marker count using nearest-integer rounding, clamp to capacity, and ensure at least one car for positive durability when spots and car prefabs are available. Small lots necessarily have coarse ratios; do not invent extra spaces to force exact percentages. At 3 hits every valid configured spot is occupied.
- Shuffle valid spot indices once per lot; choose car prefabs independently from the user list, allowing repeats. One car maximum per spot. Damage removes a subset of existing cars rather than rerolling surviving models or locations.
- Parent cars under their lot's markers so they follow its existing random quarter-turn Y rotation, tile position, scale and queue movement automatically.
- Restored obstacles use saved **remaining** durability for the correct occupancy. Exact cosmetic car choices/spot order may change on a new instance or resume; no save-format expansion in this task.
- Use an independent presentation RNG for new car choices/shuffling, so decoration does not add draws to the global gameplay queue RNG. Existing tile-selection behavior is not refactored incidentally.
## Controls and Input Methods
- Legacy Input Manager stays unchanged; no new player controls.
- Developer edits car prefab list and car scale on BoardObstacle, and positions/rotates child Transform markers in project-owned parking-lot variants.

# UI
No runtime menu/HUD changes. Existing durability pips remain.
```text
BreakableCell / BoardObstacle
  Breakable Tile Visuals
    Parking Lot Tiles [existing list of lot variants]
    Parking Lot Tile Scale [existing X Y Z]
    Parking Lot Tile Position [existing X Y Z]
  Parking Cars
    Car Prefabs [user-populated list]
    Car Scale [X Y Z multiplier, default 1 1 1]

Parking lot variant / ParkingLotLayout
  Parking Spots [Transform references]
Hierarchy
  Lot art
  Parking Spots
    Spot 01 [position at painted bay; Y facing along bay]
    Spot 02 [...]
```
Marker position defines car origin/height; marker rotation defines parking direction. Preserve each car prefab's authored orientation and multiply its scale by the car-scale control. This local scale is additionally affected by lot scale intentionally.

# Key Asset & Context
- Current `Assets/Scripts/Gameplay/BoardObstacle.cs` selects a lot in Awake using BoardPieceDefinition, then Initialize applies saved/current durability. Damage decrements durability and calls RefreshVisual; its current pip-null early return must not prevent car updates.
- Preserve serialized `_parkingLotTiles`, `_parkingLotTileScale`, `_parkingLotTilePosition`, `_defaultTileVisual` and all current user assignments. Do not change the list's serialized type.
- Current configured tiles: City 3 `parking_tile_2x2_001`, `_002`, `_004` under `Assets/Import/City 3/Prefabs/`. Each currently has only a root Transform, with no spot markers. Mesh bounds alone do not identify painted parking spaces.
- Create project-owned variants in `Assets/Prefabs/Obstacles/ParkingLots/` for these three configured tiles; add ParkingLotLayout plus markers there, never edit source imported meshes/materials/prefabs. Switch only existing corresponding list references to their variants, preserving order and all transform settings.
- Add `Assets/Scripts/Gameplay/ParkingLotLayout.cs`: serialized valid spot Transform references and simple validation; no gameplay behavior on markers.
- Modify `Assets/Scripts/Gameplay/BoardObstacle.cs`: car list/scale, cached lot layout, spot order/car references, initial preview population from prefab durability, Initialize synchronization to runtime remaining durability, and Damage refresh.
- `BreakableCell2.prefab` and `BreakableCell3.prefab` inherit the base visuals. Keep save IDs/durability metadata unchanged; fixed/falling unbreakables never receive cars.
- Existing resume path in `GridController.Prefabs.cs` instantiates the obstacle before Initialize(record.durability); handle Awake's temporary default preview correctly without duplicate cars or new layouts after Initialize.
- New `Assets/Editor/Tests/ParkingLotCarTests.cs`, using existing editor-hosted static harness conventions, no package/assembly-definition changes.
- Read-only AssetDatabase dependencies confirmed all three breakable variants depend on BoardObstacle; imported tiles depend on meshes/materials. Dedicated dependency tool is unavailable: repeat AssetDatabase dependencies/dependents and source consumers before implementation.
- Current scene is `Assets/Scenes/BannerBackgrounds.unity`; preserve it, including dirty state. No campaign level, scene, catalog, account, store, bundle ID, cloud, simulator or release changes.

# Implementation Steps
## Parking Cars Step 1 — Complete presentation and authoring batch
**Dependencies:** Approval of this extension; read current source/serialized prefab state and renewed dependency impact audit.
1. Add ParkingLotLayout with serialized marker references; filter null and duplicate references, validate that spots are descendants of their lot and not the lot root. Empty/malformed layouts produce a concise authoring diagnostic and safely omit cars, never break gameplay.
2. Add car-prefab list and car-scale multiplier to BoardObstacle. Leave the user list empty for manual population; do not guess which assets are cars or auto-fill unrelated prefabs. Ignore null entries; an empty/all-null list spawns no cars and does not hide lot art.
3. Implement one-time shuffled spot allocation and independent random model selection. Cache spawned instances and slot order. Populate queue previews using the definition's durability; Initialize synchronizes to actual remaining durability, including lower saved values. Refresh cars before any durability-pip null return. Never reroll surviving cars on Damage, Initialize, MoveTo or repeated refresh.
4. Implement target occupancy and subset removal for 3->2->1->0. Disable removed cars immediately before deferred destruction, clear cached references, and allow parent teardown to clean remaining children. Decorative cars must not introduce new gameplay scripts, active rigidbodies or interaction-blocking colliders; disable decorative physics on spawned instances if present without editing source car prefabs.
5. Create project-owned lot variants for the three currently configured City 3 tiles. Author markers visually at actual painted bays, matching height and facing. Inspect art in the Editor; do not infer painted bays from bounds or use arbitrary grid coordinates. If the available tools cannot establish bay locations, stop that authoring portion and provide explicit manual marker setup rather than claiming placement is finished. Set the marker-reference list and validate unique spots. Preserve source assets.
6. Update base BreakableCell lot references to the corresponding variants only; retain all user tile scale/position values, ordering, empty slots and existing styling. Confirm 2-/3-hit variants inherit layout/car fields. Explain how the user adds car prefabs, adjusts Car Scale and adds additional lot variants/markers.
7. Add the isolated harness and perform one consolidated compilation/verification pass. No full-scene Play Mode entry if domain reload remains disabled or automatic CloudBootstrap would initiate services. Do not alter settings or cloud guards to enable tests. Use Edit Mode isolated fixtures for logic, and explicitly label unperformed runtime/visual checks.
**Verification/review stop:** Report implementation and authored-marker coverage, tests passed/failed, user car-list setup still needed, and any runtime/visual limitation. Stop for review after this meaningful full batch.

# Verification & Testing
- Occupancy calculations for 0/1/2/3 hits and representative capacities 0/1/2/4/8/12; 3 fills every valid marker, 1 is approximately 25%, 2 approximately 60%, respecting integer rounding.
- Invalid/null/duplicate spots, missing layout, empty/all-null cars and missing lot: safe omission, no exceptions or gameplay changes. No loop can reroll indefinitely.
- Random selection only uses listed cars and valid unique spots; repeats of a model are allowed, duplicate occupancy is not.
- 3->2->1->0 reduces car counts; survivors keep the same object/model/spot. Repeated refresh and Initialize never duplicate cars. Restored 1-hit state on a 3-hit prefab immediately displays low occupancy, not full occupancy.
- Test with null durabilityPips to ensure cars still update; breakable removal counts, durability, adjacency deduplication and merge/score behavior remain unchanged.
- Cars follow marker direction and lot 0/90/180/270 rotation; existing lot position/scale and independent car-scale multiplier remain correct. Marker offsets remain local; obstacles and pips do not move.
- Verify parent cleanup, immediate removal visibility and disabled decorative physics. No extra global UnityEngine.Random draws from cars; test global state around car-only refresh/shuffle.
- Verify variants and serialized list values survive save/reload; spot count matches the painted bays on each of the three tile variants. Manual visual review is required to confirm car fit, direction, height, spacing, queue-preview scale and pip readability.
- Car list remains user-authored; empty list is not claimed as a visible completed car scene. No exact cosmetic resume identity guarantee.
- Preserve BannerBackgrounds scene/dirty state, imported source assets, other user settings, stable IDs, gameplay saves, level content and unrelated plan sections. No cloud/service calls, simulations, build, deployment or package/settings changes.


## Further answers and improvements (not additional scope authorization)
- Puzzle automation commonly combines random/heuristic smoke bots, bounded search, Monte Carlo rollouts/MCTS and sometimes learned agents. Tiny boards permit exact search; learned agents need training and held-out validation and are unnecessary infrastructure here. Do not claim a named studio's approach without evidence.
- ML-Agents documents Match-3 board integration and heuristic/action masking, but those rules do not automatically fit CityBlocks and no installation is planned.
- Compare heuristic/search and budget ablations to separate planning from luck. Future novice/competent/expert personas with calibrated mistakes can estimate player difficulty better than one strong bot, subject to follow-up approval.
- Inspect bottleneck objectives, heatmaps, difficult seeds and action disagreement. Difficulty includes planning complexity/resource burden, not only mean moves or win rate.
- Calibrate against human data later: strong-bot performance does not measure comprehension, frustration, SDT competence or the enjoyable feedback/dynamics described by MDA.
