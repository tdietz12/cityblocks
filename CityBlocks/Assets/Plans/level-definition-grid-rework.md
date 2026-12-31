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

---

# Levels 10–20 — Current Requested Redesign
This extension supersedes earlier prohibitions on rebalancing published content **only for Level010–Level020**. Previous implementation sections remain historical context, not instructions to repeat migration, simulator development, or parking-lot work.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Redesign eleven campaign puzzles using the existing match-and-merge rules and the visual/puzzle grammar of levels 6–9. Normal levels favor reliable progress and clear recovery space; level 18 provides the first deliberate challenge spike.
- Players: Single player; existing editor-only bot for numeric verification.
- Inspiration / Reference Games: Current City Blocks levels 6–9 are the primary references; no new external mechanics.
- Tone / Art Direction: Preserve existing tower, parking-lot, and fixed-obstacle art. Vary board silhouettes rather than adding visuals.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait 1080x1920 presentation unchanged.
- Render Pipeline: URP-HighFidelity unchanged.

## User-confirmed acceptance and authorization
- Modify level definition files for levels **10, 11, 12, 13, 14, 15, 16, 17, 18, 19, and 20**; levels 6–9 are read-only design references.
- Obstacles may only be **one-hit BreakableCell** and **FixedUnbreakableCell**. Numbered towers and empty cells remain allowed. No two-/three-/four-hit breakables, falling unbreakables, holes, or new special piece types.
- Level 18 is the first Hard level. All other redesigned levels are Normal. Inspection confirms levels 1–9 already are Normal; preserve those files. Levels 21+ are outside scope.
- User selected **move budget only**: each authored moveLimit is 20–30 inclusive; winning sooner is valid and there is no minimum winning-move requirement.
- User explicitly authorized separate seeded simulations of each of the eleven named levels. No simulations of levels 6–9 or other published levels; no automatic catalog/range runner.
- Measure original-budget completion with **BotPolicyMode.None**, inventory `[0,0,0,0]`, and **MaxContinues=0**. No powers, paid/free continues, ads, cloud calls, player saves, or real resource usage.
- Normal acceptance: measured completion strictly **>90% per level**. Hard acceptance: **65–75%**, targeting 70%. These are existing-bot measurements, not calibrated human-player guarantees.
- Exact starting layouts, objective thresholds, queue weights and prefixes below are initial design candidates, not claimed verified solutions. Tune only the eleven definition files in response to recorded results.

# Game Mechanics
## Core Gameplay Loop
Drop a numbered tower, create adjacent merges, clear one-hit parking lots, open useful space, and finish all configured objectives before the move budget or board-full failure. Preserve orthogonal adjacency, fixed-obstacle behavior, queue visibility, score/combo rules and objective settlement timing.

### Reference cues verified in current assets
- **Level006:** 5x6; full bottom breakable row plus a central two-cell breakable spine; symmetric 3/4 support towers; two scripted opening drops; weighted matching sources; tower-8 plus clear-all objectives; 20 moves.
- **Level007:** 4x6; six breakables form a staircase with 4/3/2/1 towers at its edge; scripted opening; tower-8 objective; 40 moves. Borrow the staircase, not its out-of-range budget.
- **Level008:** 3x5; fixed-unbreakable step wall, three one-hit breakables, 9/7/5 supports, matching opening and strongly biased weights; score-2000 objective; 20 moves. Its existing tutorial stays untouched.
- **Level009:** 5x7; three bottom breakable layers, 9/10/11/10/9 support row, three empty entry rows, clear-all plus score-2000 objectives; 30 moves.

### Design approach and tradeoffs
1. **Recommended/selected through verification choice: short authored opening + weighted tower tail.** Establish an understandable first merge, then provide genuinely varied runs. Match the reference levels' approach; maintains agency and lets queue variation expose weak layouts. Requires seeded iterative tuning.
2. **Alternative: mostly scripted puzzle queue.** Easier to demonstrate a solution, but repeats may make a percentage misleading and provide less replay variety. Do not convert this task into a deterministic puzzle campaign just to force a win rate.

Using MDA, the existing merge/obstacle mechanics should produce readable lane-opening and cascade dynamics. Using SDT competence, Normal boards give several useful choices and spare capacity; level 18 increases planning burden with constrained channels rather than new rules or multi-hit obstacles. Levels 19–20 relax immediately after the spike.

### Initial design matrix
Notation: `B` = existing one-hit BreakableCell; `X` = existing FixedUnbreakableCell; integer = existing numbered tower prefab; `.` = null. Rows listed start at logical **r0**, the bottom/far edge shown at the top of the Inspector. Unlisted higher rows are entirely empty. Columns are left-to-right. Fixed pieces occur only on starting boards; all ordered/weighted queue entries below are towers.

`Clear` means RemoveAllBreakables with useRemovalTarget=false (complete finite starting population); `Tower N` means ReachTowerLevel with actual numbered prefab N; `Score N` means ReachScore target N. Multiple goals are AND. For unused objective fields, use existing schema-compatible defaults, not stale unrelated tower references.

| Level | Size | Budget | Initial rows r0 upward | Opening queue | Initial objectives | Motif |
|---|---|---:|---|---|---|---|
| 10 | 5x6 | 24 | `B B B B B / 8 9 B 9 8 / . . B . .` | 8,9,8 | Clear + Tower 11 | Level-6 symmetry with level-9 tower scale; broad recovery space |
| 11 | 4x6 | 25 | `B B B 9 / B B 8 . / B 7 . . / 6 . . .` | 6,9,8,7 | Tower 11 | Level-7 staircase; clearing creates useful space but is not mandatory |
| 12 | 5x7 | 26 | `B B B B B / B B B B B / 8 9 10 9 8` | 8,9,8 | Clear + Score 1800 | Two-layer introduction to level-9 clearing pattern |
| 13 | 4x6 | 24 | `9 X X X / B 8 X X / B B 7 X` | 7,8,9 | Score 1800 | Level-8 diagonal fixed wall; three open entry rows |
| 14 | 5x6 | 25 | `B B X B B / 8 9 X 9 8 / . . X . .` | 8,9,8 | Tower 11 | Twin merge bays; fixed divider does not occupy entry row |
| 15 | 5x7 | 27 | `B B B B B / B B B B B / B . B . B / 9 10 11 10 9` | 9,10,9 | Clear + Score 2000 | Layered park with two relief pockets |
| 16 | 5x6 | 26 | `X B B B X / X 8 9 8 X / . B . B .` | 8,9,8 | Clear + Tower 11 | Fixed edge foundations with accessible outer clearing lanes |
| 17 | 5x7 | 28 | `B B B B B / B B B B B / 9 10 B 10 9 / . . 11 . .` | 9,10,9 | Clear + Score 2200 | Synthesis of central spine and layered clearing; still forgiving |
| 18 | 4x6 | 25 | `X B B X / X B B X / 9 10 10 9 / . B B .` | 9,10 | Clear + Score 2600 | **Hard:** two constrained inner channels, upper clearing decisions, less spare capacity |
| 19 | 5x7 | 28 | `B B B B B / B . B . B / 8 9 10 9 8` | 8,9,8 | Clear + Tower 11 | Post-hard relief: broad symmetric board and fewer required lots |
| 20 | 5x7 | 30 | `B B B B B / B B B B B / B B B B B / 9 10 11 10 9` | 9,10,9 | Clear + Score 2400 | Normal chapter capstone directly echoing level 9 |

Initial weighted tower profiles (tower:number weight; normalized by existing sampler):
- Levels 10,11,12,14,16,19: `6:1, 7:1, 8:4, 9:4, 10:2`.
- Level 13: `7:8, 8:6, 9:5, 6:1, 10:1`.
- Levels 15,17,20: `7:1, 8:2, 9:4, 10:4, 11:1`.
- Level 18: `7:1, 8:2, 9:3, 10:3, 11:1`.
- Keep meaningful random tails; do not extend every ordered list beyond the winning move to manufacture deterministic rates. Refine a level's matching distribution when simulation reveals queue starvation; keep at least two positive tower sources and report trace diversity.
- Do not preserve existing target-5/score-170–210 filler objectives or Level020's score-10000/5-move combination. Replace with coherent objectives attached to the redesigned board.
- Tuning order: fix accessibility/required-breakable bottlenecks first, then matching weights, then objective thresholds, then move budgets within 20–30. Hard tuning may adjust fixed layout/channel capacity while keeping all breakables one-hit.
- Do not increase difficulty by hiding information, changing runtime rules, enlarging bot search only for a preferred result, or silently lowering the acceptance target.

## Controls and Input Methods
Existing tap-to-column placement and Legacy Input Manager unchanged. Definitions are edited through existing prefab-aware authoring/serialization APIs; no runtime controls, packages or settings change.

# UI
No UI edits, icons, new tutorials, geometry changes, or store redesign.
```text
Existing level start / HUD:
Level 10–17,19–20: Normal      Level 18: Hard
Moves: authored 20–30 budget
Goals: existing tower / score / clear-breakables cards
Board: existing tower, one-hit parking lot and fixed-block art
```
Existing difficulty-derived rewards synchronize to Normal=20 coins and Hard=50. Preserve after-win ad flags (currently true for all eleven), non-coin rewards, names, level numbers, catalog references, format versions and GUIDs. Server reward export/deployment is **outside the requested definition-file scope**; report changed coin configuration and any release follow-up without exporting/deploying automatically.

# Key Asset & Context
## Verified current state / impact
- Only writable gameplay content: `Assets/Resources/Levels/Level010.asset` through `Level020.asset`.
- All eleven currently valid, all Hard, all have empty ordered queues and uniform tower-1–6 random sources. Level010–019 currently have moveLimit=0; Level020 has moveLimit=5. Several Level013–020 boards reference a two-hit prefab which must disappear from redesigned definitions.
- Level006–009 use the current canonical prefab schema; no migration or compatibility refactor required.
- Read actual `LevelDefinition.cs`, `LevelDefinition.Prefabs.cs`, `BoardPieceDefinition.cs`, and editor simulation definition/options/runner/report sources. `ConfigurePrefabData(...)` is the existing explicit authoring API; serialized prefab rows/queues are private backing fields. `BoardPieceDefinition.Durability` supplies actual one-hit identity.
- Dedicated dependency tool is unavailable in this session. Read-only `AssetDatabase.GetDependencies(path,false)` and reverse direct-dependency inspection found no direct asset dependents for the eleven target definitions. Dependencies include catalog, numbered prefabs, obstacle prefabs and LevelDefinition script. Resources loading remains an indirect runtime consumer; no scene edits are needed.
- Existing `LevelSimulationDefinition.Capture(level)` validates and snapshots definitions. Existing `LevelSimulationBatchRunner` accepts ONE definition, requires explicit Start, supports bounded Editor updates and cancellation, and honors zero continue cap. Reuse it without adding a range runner.
- Current scene MainMenu; preserve scene/editor state and user-authored work. Earlier plan checkpoint lists unrelated user changes; do not restore those from historical baselines.

## Files read/reused but not changed
- `Assets/Resources/Levels/Level006.asset`–`Level009.asset`.
- `Assets/Scripts/Gameplay/LevelDefinition.cs`, `.Prefabs.cs`, `BoardPieceDefinition.cs`, runtime grid/tower/objective rules as needed for diagnostics.
- `Assets/Resources/BoardPieceCatalog.asset`, numbered Resources prefabs, `Assets/Prefabs/Obstacles/BreakableCell.prefab`, `FixedUnbreakableCell.prefab`.
- `Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs`, `LevelSimulationBatchRunner.cs`, `LevelSimulationReport.cs`, `LevelSimulationReplay.cs`, `LevelBotPolicy.cs`, `LevelSearchBot.cs`; existing simulator window.
- No new persistent tooling or test-source changes except the **user-approved single editor-only public bridge**, `Assets/Editor/LevelCalibrationBridge.cs`. The command interface cannot import System.Reflection and cannot directly access the existing internal simulation classes; two launch attempts were rejected before any trial ran. Add a thin public wrapper in the existing editor assembly to explicitly start, cancel and inspect ONE named Level010–Level020 job at a time, using the unchanged runner/settings/export APIs. No range runner, automatic next-level job, runtime code change, powers or continues. Compile before running. All other simulator/runtime/test sources remain unchanged.

## Evidence
Simulation exports may be saved through existing safe export APIs under `Temp/CityBlocksLevelSimulation/Levels10-20/<level>/<revision>/` with unique paths. Each export contains exactly one named level. No result assets are imported into Assets. Review/handoff records may refine this plan sequentially; never parallel-write the same file.

# Implementation Steps
## Redesign Step 1 — Author all eleven definition candidates
**Dependencies:** Approval of this extension; renewed exact file and prefab dependency audit.
1. Capture current byte hashes and semantic snapshots for Level001–Level100 and the target files' GUIDs/metadata, plus relevant protected source/prefab/scene/settings/package state. Re-read levels 6–9 to preserve the current user-authored references. No published-level simulations during baseline capture.
2. Resolve actual existing tower and obstacle references from the catalog. Verify BreakableCell metadata kind=Breakable/durability=1 and FixedUnbreakableCell kind=FixedUnbreakable. Preserve source prefab identity/art.
3. Configure the entire initial design matrix in Level010–Level020 using canonical prefab data and valid dimensions; unlisted rows are null, with no mirrored/reversed coordinate conversion. Modify actual level files only; do not edit runtime scripts or add a level-generation system.
4. Set move limits from the table, difficulty Normal except Level018 Hard, and the table's AND objectives/ordered prefixes/weighted profiles. No new tutorial references; existing target queues have none. Fixed unbreakables remain board-only; no obstacles in weighted/ordered queues.
5. Synchronize difficulty-derived coins through existing policy; preserve all non-coin rewards, ad flags, IDs, catalog/format metadata and unrelated fields. Avoid reserialization of non-target levels.
6. Save/reload the eleven assets and validate canonical prefab references, exact grid dimensions/coordinates, objective validity and allowed kinds/durability.
**Verification/review stop:** One consolidated definition/serialization/diff pass for the full eleven-level authoring batch. Report the new layouts and difficulty/reward changes; rates remain unverified. Stop for user review before the calibration batch.

## Redesign Step 2 — Calibrate each explicitly named level, then independent verification
**Dependencies:** Step 1 complete and reviewed; no unresolved schema/runtime-parity blocker.
1. Run each explicitly authorized level as a **separate single-level simulation**. Do not introduce or invoke a range/catalog runner. Execute jobs sequentially with bounded editor updates/cancellation; no long blocking call covering the full campaign.
2. Fixed primary settings for all levels: policy None, inventory `[0,0,0,0]`, MaxContinues=0; search horizon=4, nodes=2000, beam=3, chance samples=4, no time guard by default. MaxPlacements=100 (above every 20–30 move budget) so normal gameplay resolves before the cap. Capture exact versions/settings/fingerprint/seeds.
3. Initial tuning cohort: 100 runs per level, base seed 12345. Inspect failures, unfinished goals, required-breakable access, blocked columns and duplicate traces. A complete authored board change may be tuned through additional 100-run cohorts, always one level per job, with revisioned evidence.
4. Adjust only that level's definition fields in the documented tuning order. Do not mark a level ready merely because one favorable seed or sample passes. If an unresolved simulation error, runtime mismatch, excessive cancellation or inaccessible required obstacle appears, stop and report it rather than disguising it as difficulty.
5. Limit blind iteration: if three substantive tuning revisions for a level fail to converge, stop and show its traces/bottleneck with a proposed change for user review. Other levels' passing results must not compensate for that level's failure.
6. Freeze candidate definitions, then run **1000 independent-seed trials per level**, one job/level, base seed 987654321; keep the same search and resource settings. Final validation seed is not used for initial tuning. If a failed final cohort causes further edits, its old statistics become stale: use a newly recorded disjoint verification seed for the revised definition.
7. Accept Normal only with >900/1000 wins; aim for 95%+ during tuning to avoid borderline estimates. Accept Level018 with 650–750/1000 wins, target 700. Report actual 95% Wilson intervals, not just rounded percentages. A stricter confidence-bound guarantee is not promised.
8. Require 1000 completed gameplay outcomes per final level, zero boosts/continues, zero errors/cancelled/capped rows, and meaningful random-tail/trace diversity. Do not exclude gameplay losses, collapse duplicate traces into pretend independent evidence, or use eventual-with-continues completion rates. If the full cohort is unfinished, explicitly label it pending.
9. Re-capture each final asset and match its fingerprint against its report. Record successful-run min/mean/median/P90/max moves as descriptive metrics only; faster than 20 is allowed. Report board-full vs move-limit failures separately.
**Verification/review stop:** One consolidated final report/diff/acceptance pass across the eleven individually measured results, then stop for user review. Do not promise all criteria can be met before observing results.

# Verification & Testing
- All target definitions pass `IsValid(out error)` before and after save/reload; canonical board dimensions/rows are correct and every reference is in the existing catalog.
- Every special piece in all starting rows/ordered entries/weighted entries is either a durability-1 breakable or fixed unbreakable; fixed unbreakables are forbidden in both queue sources, including zero weights. Initial design queues contain towers only. No falling-removal objectives remain.
- All eleven move limits are 20–30; Level018 alone is Hard in 1–20; other target levels Normal and levels 1–9 unchanged.
- No holes, top-entry fixed barriers, missing prefabs, invalid duplicate weight keys, non-finite weights, all-zero distributions or already-satisfied starting tower objectives. Required clear-all lots have plausible adjacent merge access; simulation traces are needed to confirm paths, not just static validation.
- Preserve GUIDs, level numbering, ad flags, catalog IDs/versions, non-coin rewards and all levels outside 10–20. Confirm only expected difficulty-derived coin changes in target files; no reward exporter/server/configuration changes.
- No C# modifications or runtime behavior changes; use existing validation/isolated numeric tests if needed without starting the live scene. Do not enter Play Mode, initialize services, touch player progress, run purchases or build/deploy.
- Final per-level table: number, size, difficulty, budget, goals, fingerprint/report path, sample count, no-power/no-continue completion %, Wilson interval, success-only moves, board-full/move-limit counts, tool errors/caps/cancellations, duplicate diversity, and pass/pending/fail.
- Final rates refer to this bounded-search bot and this seed distribution. Human completion/engagement remain unmeasured; explicitly distinguish them.
- Protected-state diff audit separates pre-existing/user/editor changes from this task and never overwrites unrelated work to obtain a clean baseline.
- No simulation of published levels outside the eleven specifically authorized names; no automatic reference-level pilot or catalog sweep.
- Execute meaningful full-step batches, one verification pass per batch, then review stop. Same-file edits and jobs are sequential.

## Execution checkpoint — Redesign Step 1 authored; review stop
- All eleven candidates now match the initial design matrix in their actual Level010–Level020.asset files. Budgets are 24/25/26/24/25/27/26/28/25/28/30; Level018 alone is Hard, all other targets Normal.
- 11/11 passed IsValid after forced reimport. Verification checked every grid coordinate, dimensions, allowed obstacle kind/durability, tower-only queues, exact prefixes/weights/goals, non-initially-satisfied tower targets, identity/GUID/catalog/version/ad flags/non-coin rewards and other semantic-field preservation. Difficulty-derived coins are 20 for Normal and 50 for Level018.
- Protected disk baseline audit: exactly eleven target level assets changed; zero unexpected differences across Scripts, Editor, Resources, Prefabs, Scenes, ProjectSettings and Packages. Levels outside 10–20 were unchanged. No gameplay/prefab/scene/settings/package source edits or reward export/deployment.
- **Scene-state check failed:** MainMenu stayed open and its on-disk file was unchanged, but its in-memory dirty flag changed from False to True. Cause not established. The scene was not saved, discarded, reverted or forcibly marked clean; preserve this state for user inspection. Editor is outside Play Mode.
- No published-level simulation occurred. Completion rates and practical solvability are still unmeasured; these are candidates, not accepted difficulty results. Step 2 awaits the agreed full-batch review before running individual no-power/no-continue calibration and independent verification cohorts.
- Evidence: Library/CityBlocksLevelSimulation/Levels10-20/authoring-20261216-000131/authoring-verification.txt, baseline-hashes.tsv, baseline-levels.tsv, changed-protected-files.txt and unexpected-differences.txt. Original eleven target YAMLs were copied into the same non-imported evidence directory before editing.

## Execution checkpoint — Step 2 tuning completed; independent verification in progress
- User approved the single public editor-only bridge; it compiled. Bridge advances the unchanged single-level runner in bounded Editor-update slices (up to 16 transitions / approximately 20ms before yielding, bounded by a single decision), preserving horizon4/nodes2000/beam3/chance4 and separate environment/policy RNG. It never starts another level automatically.
- Separate initial 100-run cohorts (seed12345, None, zero inventory/continues) completed for every named level. All Normal levels initially measured99–100%; Level018 initially97%, too easy. No simulation errors/caps/cancellations or resources used in completed cohorts.
- Levels011,014,016,019 were mostly deterministic within their authored openings. Each retains its board/tower/clear goals and now additionally requires score1200; their revised 100-run cohorts measured100%, with greater trace diversity and mean successful moves8.17/7.53/8.89/6.79 respectively.
- Level018 retains its fixed-channel board and all six one-hit breakables. Revision1:20moves/score2900 measured58%; revision2:20moves/score2650 measured82%; revision3:20moves/score2800 measured70% (95% Wilson60.42–78.11%). Three substantive revisions completed; any failure to meet the target in final verification requires the agreed review rather than more blind tuning.
- Latest tuning rates (100 runs each): 10=100%,11=100%,12=100%,13=100%,14=100%,15=99%,16=100%,17=100%,18=70%,19=100%,20=99%. These are tuning results, NOT final accepted measurements or human completion guarantees.
- All eleven tuned candidates frozen in Library/CityBlocksLevelSimulation/Levels10-20/frozen-20261216-012743/frozen-levels.tsv. Independent seed987654321 and 1000 trials per individually started level are underway. Level010 completed1000/1000 wins (95% Wilson99.62–100%), mean4.511 moves, P906,790 duplicate traces (210 distinct). Level011 completed1000/1000 wins (same interval), mean8.106, P9011,291 duplicates (709 distinct). No errors/caps/cancellations/powers/continues. Level012 is currently running; later individual levels remain pending.
- Each complete captured definition/settings/seed/trace JSON and summary/run CSV is under Temp/CityBlocksLevelSimulation/Levels10-20/<number>/<count>-seed-<seed>-<timestamp>/. No published level outside10–20 has been simulated. No runtime/gameplay/prefab/package/settings changes, Play Mode, real resources, cloud calls or deployment.

---

# Fresh Levels 10–18 Redesign — Current Work
This section supersedes the previous level-layout designs, rate bands and unfinished simulation work for levels10–18. Previous checkpoints are history, not current verification evidence. Preserve levels19–20 and every other level exactly as found at reconnect.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Nine genuinely new campaign board compositions using existing drop-and-merge mechanics. An easy opening group progresses into two more demanding Normal levels and the first Hard level at18.
- Players: Single player; editor-only bot verification.
- Inspiration / Reference Games: Existing City Blocks rules and art only. Prior levels are **exclusion references**, not templates to scale, mirror, rotate, or recolor.
- Tone / Art Direction: Existing casual urban tower/parking-lot/fixed-block visuals unchanged.
- Target Platform: iOS; Unity6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait presentation unchanged.
- Render Pipeline: URP-HighFidelity unchanged.

## Current decisions
- Writable content: Level010.asset–Level018.asset only. New goals: >90% for10–15;80–90% for16–17;60–70% forHard18. Levels10–17 remain Normal;18 remains first Hard in1–18.
- Carry forward the user's obstacle and move-budget restrictions: one-hit breakables and fixed unbreakables only; numbered towers/null also allowed;20–30 authored moves, faster wins valid.
- User explicitly selected **100 independent verification trials per level** for this fresh redesign. Use100-run tuning cohorts and a separate100-run holdout cohort; report95%Wilson intervals and bounded-bot/human limitations.
- No powers or continues: None policy, inventory[0,0,0,0], MaxContinues0. Search unchanged: horizon4/nodes2000/beam3/chance4; MaxPlacements100; no time guard.
- Each named level is explicitly started separately. No automatic range/catalog runner or reference-level simulation. Old captured definitions/rates cannot validate the new layouts.
- Execute this as one meaningful complete redesign/calibration/verification batch, with final review stop. Do not stop after tiny asset edits. If a genuine blocker appears, preserve evidence and ask for input.

# Game Mechanics
## Core Gameplay Loop
Drop towers, choose accessible merge lanes, clear parking lots when required or useful, and complete score/tower objectives within the budget. Keep all existing merge, score, gravity, fixed-obstacle, queue-visibility and objective-settlement rules.

## New layout design direction
- Recommended: asymmetric pocket/island/pillar compositions plus a short1–2-piece opening and genuinely random tower tail. New topology provides player agency and competence-building progress (MDA/SDT) without copying earlier levels' visual grammar.
- Alternative: long deterministic puzzle queues. Easier to prove one solution, but repeated scripted wins would not establish the requested varied-run completion bands. Do not use this alternative just to manufacture percentages.
- Reject the old full-bottom breakable carpets, breakable staircases, diagonal fixed-block wall, centered spine over a full breakable row, symmetric two-bay divider, and symmetric9/10/11/10/9 support-row variants.
- Numeric substitutions, reflecting/rotating an old occupancy pattern, or merely adding/removing one cell are not a fresh layout. Check initial and gravity-settled silhouettes; unsupported towers must not collapse into a previous template.
- All nine boards should also differ meaningfully from each other. Do not tune away their defining topology to chase a rate.

### Initial candidates
Rows are logicalr0 upward; higher unlisted rows are entirely null. `B`=existing1-hit BreakableCell;`X`=existing FixedUnbreakableCell. Numbers are actual numbered tower prefabs. Fixed pieces remain starting-board-only. These are unverified candidates; thresholds/weights/budgets may be calibrated while preserving novel topology.

| Level | Size | Moves | Initial rows r0 upward | Opening | Initial goals | Distinct composition |
|---|---|---:|---|---|---|---|
|10|5x6|25|`7 . X . 8 / B . . B . / . 8 B . 7`|7,8|Clear all + Score1400|Separated lots around one offset fixed island|
|11|4x6|25|`X 7 B . / . B 8 7 / . . X B / 8 . . .`|8,7|Score1500|Disconnected corner pillars with staggered tower pockets|
|12|5x6|26|`8 B . 7 X / . 7 X B . / B . . 8 . / . . B . 9`|7,8|Clear all + Score1600|Alternating islands and two separated support posts|
|13|5x6|25|`B 9 . X 7 / 8 B X . B / . . 7 B . / . X . . 9`|8,9|Score1700|Raised offset post and uneven open channels|
|14|4x6|26|`7 X 9 . / . B . 8 / B 8 X . / . . B 9`|8,9|Clear all + Score1700|Opposite-height pockets with split fixed foundations|
|15|5x6|26|`. 8 X 7 B / X . B 9 . / 8 B . X 9 / . . 7 . B`|8,9|Clear all + Score1800|Scattered courtyard islands, no continuous wall|
|16|4x5|20|`9 B X 8 / B 8 . X / . X B 9 / 8 . . B`|8,9|Clear all + Score1900|Compact alternating pocket maze; target85%|
|17|5x5|20|`X 9 B . 8 / B . X 8 B / 9 B . X . / . . 8 B X`|9,8|Clear all + Score2200|Staggered ledges with asymmetric upper lot; target85%|
|18|4x5|20|`B X 10 8 / 9 B . X / X 8 B 9 / . B X .`|9,8|Clear all + Score2200|Tight offset junctions and competing merge lanes; Hard target65%|

Initial weights:
-10–12:`6:1,7:4,8:4,9:2,10:1`.
-13–15:`6:1,7:2,8:4,9:4,10:2`.
-16–17:`7:1,8:4,9:3,10:2`.
-18:`7:1,8:3,9:3,10:2`.
- Queue entries are towers only; no new tutorial assignments. Clear-all is a no-target finite removal objective; no obstacle random sources.
- Validate accessibility before tuning numbers. A lot beneath a fixed post still needs a reachable adjacent merge; occupancy geometry alone is not proof of solvability.
- Tune weights, score thresholds and20–30 move budgets using failed traces/deficit data. Aim96%+ for10–15,85% for16–17,65% for18. Avoid long scripted prefixes and initially satisfied goals.

## Controls and Input Methods
Existing Legacy Input Manager and tap-to-column controls unchanged; no input/prefab/runtime architecture changes.

# UI
No UI edits. Existing start/HUD displays authored moves, score/clear goals and Normal/Hard label:
```text
10–15 Normal: forgiving pocket boards
16–17 Normal: tighter boards, greater planning pressure
18 Hard: first hard badge and constrained junction puzzle
```
Preserve ad flags, non-coin rewards, prefab visuals, names/GUIDs, catalog and format metadata. Existing Normal20/Hard50 coin synchronization remains; no reward configuration export, backend or deployment.

# Key Asset & Context
- Reconnect confirmed editor outside Play Mode, EndlessMode.unity loaded and clean. Preserve this scene, not the historical MainMenu scene state. Existing public LevelCalibrationBridge reported Idle; no active job was cancelled and no prior LastJsonPath was retained.
- Current assets still contain the old10–18 layouts and prior tuning changes. Levels7/8 have user-authored changes versus old history; preserve them. All inspected1–20 definitions pass validation;1–17Normal,18Hard.
- Old Temp/CityBlocksLevelSimulation/Levels10-20 report directory was not found in the reconnect audit. Historical rates are conversation context only, not available fresh evidence.
- Reuse existing LevelDefinition canonical prefab schema, BoardPieceDefinition/catalog and unchanged editor numeric simulator. Existing public editor-only LevelCalibrationBridge supports explicit100-run jobs, status/cancel and safe report export. No source edits are expected; any needed extension requires impact review and approval.
- Renew dependency/serialized-value checks for each target before edits. Dedicated dependency queries when available; AssetDatabase dependency/consumer inspection as fallback.
- Modify `Assets/Resources/Levels/Level010.asset` through `Level018.asset` only. Read-only exclusions: levels1–9 and19–100; all gameplay/editor sources, prefabs, scenes, settings/packages and player persistence.
- Save non-imported original YAML/hash/semantic snapshots and new reports in Library/Temp using unique directories. Do not overwrite historical evidence or revert unrelated user changes.

# Implementation Steps
## Fresh Step1 — Baseline and whole nine-level authoring
**Dependencies:** Approval of this revision.
1. Read target assets/prefab identities/dependencies and actual bridge/simulator APIs; ensure no active obsolete job and Edit Mode. Capture baseline hashes, all100level semantics/GUIDs, current clean scene state and protected roots; preserve any pre-existing work.
2. Resolve existing numbered6–10/B1/X prefabs from catalog. Prevalidate all nine complete candidate definitions in isolated ScriptableObject clones before modifying assets. Keep catalog/format/IDs/ad/non-coin rewards intact.
3. Apply the new grid/size/opening/weights/goals/budgets/difficulty for all nine actual assets. Save only target assets; never concurrent-write one file.
4. Validate/reimport and compare exact coordinates, kind/durability and metadata. Check novelty against prior1–9, previous10–18 snapshots, and each new level; include kind-only occupancy comparisons under mirrors/rotations and manually described composition differences. Do not alter1–9 or19–100.

## Fresh Step2 — Individual calibration and held-out verification
**Dependencies:** Step1 passes schema/novelty checks; no parity blocker.
1. Explicitly start one named level at a time:100trials, tuning seed314159, unchanged search/resources. Maintain responsive bounded Editor updates, no live gameplay scenes/services.
2. Inspect completion, failing goals, blocked columns, removal accessibility and random-tail/trace diversity. Adjust only that level's definition, preserving distinctive topology and20–30 budget. Record each revision and invalidate its old statistics.
3. Use bracketed threshold/weight/budget evidence rather than blind guessing. Up to six substantive tuning revisions per level; if still off-target or an inaccessible mandatory lot/parity error appears, stop that level with evidence and request a specific review, not hidden runtime changes.
4. Freeze candidates once tuning reaches the target bands. Final100-run holdout seed271828182 (different from prior verification/tuning seeds); same policy/settings. Each export contains one explicitly selected level only.
5. Acceptance:10–15 at least91/100wins;16–17 at80–90/100;18 at60–70/100. Require all100final runs resolved, zero errors/caps/cancellations/boosts/continues. No rounded90.0% passes strict>90%; do not exclude gameplay losses.
6. If final results miss, report the miss and revise based on failures within the revision budget, then use a newly recorded disjoint holdout seed for the edited candidate. No stale report or earlier design rate can validate new content.
7. Report exact rates,95%Wilson intervals, sample count, successful min/mean/median/P90/max moves, loss causes, duplicate traces and source fingerprint/settings/seed. Human-player completion is uncalibrated.

## Fresh Step3 — Consolidated handoff
**Dependencies:** Steps1–2 complete or blockers honestly documented.
1. Match each final report fingerprint/definition against its unchanged final asset; schema/save/reimport checks and protected-state audit once for the complete batch. Confirm18firstHard and all previous/out-of-scopelevels byte-identical.
2. Confirm no gameplay/prefab/scene/settings/package/persistence changes and bridge idle. Do not save/discard/revert a scene if an unexpected dirty flag arises; report it.
3. Update this plan with actual checkpoints/results/evidence and provide one concise nine-level final table. Final review stop; no build/deploy/cloud/purchase actions.

# Verification & Testing
- All nine definitions valid after save/reimport; only one-hit breakables and fixed unbreakables as special pieces; all queue entries towers; no holes/falling objectives/new mechanics.
- Each level a genuinely new asymmetric composition, not a scaled/reflected/number-swapped previous pattern. Check initial and settled topology; all mandatory lots plausibly reachable with existing orthogonal merging.
- Only Level018 Hard in1–18;10–17Normal;20–30 budgets. Faster wins allowed, but final traces should actually use varied random-tail play.
- Target bands verified separately per level with100held-out trials and stated uncertainty; no aggregate campaign rate substitutes for one failed level.
- Exact counts/denominators and original-budget results; zero powers/continues/service/player-save effects. Incomplete jobs/cancellations are pending evidence, not passed difficulty.
- Preserve user-authored7/8 and19/20 changes, current EndlessMode scene/state, IDs/catalog/rewards/ad flags and all non-target content. Never restore from obsolete historical baselines.

## Fresh execution checkpoint — Tuning complete; held-out10 active
- All nine fresh layouts saved; exact grid/schema/reimport checks passed. Kind-only initial and simple column-gravity-settled shapes differed from every previous1–18 layout and each other under all eight rectangular rotations/reflections. No gameplay/source changes.
- Baseline and original nine YAMLs: Library/CityBlocksLevelSimulation/Fresh10-18/20261216-203042; contains baseline-hashes.tsv (including player-file hashes), baseline-levels.tsv, editor-state.txt, authored-seeds.txt and frozen-levels.tsv. SessionState key CB.Fresh.Evidence points there.
- Fresh tuning seed314159 complete for all nine. Levels010–015100/100wins each; Level016 initially99%, increased score1900→2400 with board/budget20 unchanged, then86%; Level01786% atscore2200/budget20; Level01863% atscore2200/budget20. All100resolved per job; zero errors/caps/cancellations/boosts/continues and zero duplicate traces. Only Level016 has one substantive tuning revision; other new layouts remain as first authored.
- Successful tuning mean/P90 moves:10=11.46/14,11=13.1/17,12=11.56/14,13=12.88/16,14=15.5/19,15=15.22/18,16=16.895/20,17=17.640/20,18=17.492/20. These are tuning results, not held-out acceptance or human calibration.
- Frozen nine candidates; explicitly started fresh held-outLevel010100trials with seed271828182. Held-out11–18 pending. Do not rerun completed tuning jobs or revive previous-layout1000-run work.
- Reports: Temp/CityBlocksLevelSimulation/Levels10-20/<level>/100-seed-<seed>-<timestamp>/; active job is available through public EditorTools.LevelCalibrationBridge.Status/CaptureCurrentJson/LastJsonPath. It never launches another level automatically.
- EndlessMode scene's dirty flag briefly becameTrue during authoring despite no disk edit; reconnect found itFalse. Do not attribute the change or restore/save anything; final protected audit remains pending. Editor outsidePlayMode.

## Fresh held-out checkpoint — Seven pass;16/18 corrections in progress
- Held-out seed271828182: levels010–015 all100/100wins (95%Wilson96.30–100%); Level01789/100 (81.37–93.75%), in its80–90 band. These seven final candidates remain frozen/unchanged.
- Level016's score2400 first holdout94/100 failed80–90 band. Revision2score2600 tuning72/100 was too hard. Revision3 now score2450/budget20, unchanged novel board; tuning pending. Measured tuning bracket2400=86%,2600=72%. At most6substantive revisions; currently3used.
- Level018's score2200 first holdout76/100 failed60–70 band despite tuning63%. Revision1 now score2250/budget20, unchanged novel board. Its tuning job is currently active. At most6substantive revisions; currently1used.
- Once tuning passes, independently retest16/18 with unused seed271828183. Do not reuse inspected271828182 or call stale first-holdout reports acceptance. If further edits are needed after a new holdout failure, record another disjoint seed.
- Current baseline evidence directory unchanged. holdout-reports.tsv lists every first-holdout report, including **stale/failed16 and18**; append replacement report paths and final verification selects the last matching final definition per level. frozen-levels.tsv is stale for16/18 and must be refreshed after calibration.
- All completed jobs100resolved, zero errors/caps/cancellations/powers/continues. Only level definition fields have changed during fresh work; no gameplay/source/prefab/settings changes. Final protected audit and metadata/fingerprint verification still pending.

## Fresh final checkpoint — Redesign and verification completed
This is the current handoff; the preceding in-progress checkpoints are historical.
- All nine genuinely new asymmetric layouts are saved in Level010–Level018.asset. Level018 alone is Hard in1–18; other targets Normal. All special pieces are one-hit breakables or fixed unbreakables, all queues towers, budgets20–26. Original1–9 and19–100 level files are byte-identical to the fresh baseline.
- Only score targets were changed after initial new-board authoring: Level016 final2450 (three revisions, bracketed from measured1900/2400/2600 outcomes); Level018 final2220 (two revisions, bracketed from2200/2250 outcomes). Every new topology, opening and weight profile remains as first authored. frozen-levels.tsv was refreshed before corrected holdouts and matches every final asset.
- **Final independent no-power/no-continue results (100 resolved trials each):**

|Level|Size|Difficulty|Budget|Score goal|Win rate|95%Wilson interval|Successful mean / median / P90 moves|Board-full / move-limit losses|
|---|---|---|---:|---:|---:|---|---|---|
|10|5x6|Normal|25|1400|100%|96.30–100%|11.15 / 11 / 14|0 / 0|
|11|4x6|Normal|25|1500|100%|96.30–100%|12.52 / 13 / 16|0 / 0|
|12|5x6|Normal|26|1600|100%|96.30–100%|11.50 / 11.5 / 14|0 / 0|
|13|5x6|Normal|25|1700|100%|96.30–100%|12.67 / 13 / 15|0 / 0|
|14|4x6|Normal|26|1700|100%|96.30–100%|15.45 / 15 / 19|0 / 0|
|15|5x6|Normal|26|1800|100%|96.30–100%|14.88 / 14 / 18|0 / 0|
|16|4x5|Normal|20|2450|86%|77.86–91.47%|16.663 / 17 / 19|0 / 14|
|17|5x5|Normal|20|2200|89%|81.37–93.75%|17.270 / 18 / 20|0 / 11|
|18|4x5|Hard|20|2220|69%|59.37–77.22%|17.739 / 18 / 20|4 / 27|

- Final holdout seeds:271828182 for10–15 and17; unused replacement seed271828183 for corrected16/18. Earlier16score2400 holdout94% and18score2200 holdout76% failed their bands and were invalidated after edits. No stale/cherry-picked unchanged-source holdout is used for acceptance. All final100trials per level resolved, zero errors/caps/cancellations/boosts/continues/notional coins; no duplicate final traces except one on10 (99distinct).
- **357 consolidated assertions passed:** exact final report fingerprints/sourceGUIDs match reimported frozen assets; dimensions/budgets/difficulty and identity preserved; canonical schema/allowed special pieces/tower-only queues valid; initial and simple column-gravity topology distinct under all8rotations/reflections versus old1–18 and each other; non-coin rewards/ad/catalog/version and every other unrequested semantic field preserved; search/resources/settings/denominators/rates/outcomes correct;18firstHard; editor outsidePlayMode and bridge idle.
- **Protected-scope audit caveat:** exactly nine expected level files changed, with one unexpected difference: `Assets/Scenes/EndlessMode.unity`. Its saved modification timestamp is2026-12-16T21:25:15.3251652Z, after the20:30:42fresh baseline. No fresh command changed scene GameObjects or calledSaveScene, but exact content difference/author/cause is unproven because baseline scene bytes were only hashed, not copied. Final scene remains loaded and dirty; it was not saved/discarded/reverted/forcibly marked clean. Do not claim the entire protected audit passed. All protected gameplay/editor sources, Resources outside targets, prefabs, settings/packages and captured player files had zero other differences.
- No fresh C# changes, runtime/PlayMode tests, cloud/service actions, purchases, real resources, builds, reward export or deployment. Results describe the existing bounded-search bot and selected seed cohorts, not human completion guarantees. Human calibration and manual visual playthrough are unperformed.
- Evidence: `Library/CityBlocksLevelSimulation/Fresh10-18/20261216-203042/final-results.csv`, `final-verification.txt`, `final-changed-files.txt`, `final-unexpected-differences.txt`, `scene-difference-note.txt`, `holdout-reports.tsv`, `frozen-levels.tsv` and original9YAML/baseline snapshots. Each captured JSON/full run CSV/summary is under the corresponding `Temp/CityBlocksLevelSimulation/Levels10-20/<number>/100-seed-<seed>-<timestamp>/` path listed in final-results.csv.
- All three fresh steps complete; final review stop. Do not resume superseded10–20/1000-run work or modify19–20 as part of this request.

---

# Reorderable Level Catalog — Current Requested Extension
This extension is the current implementation proposal. All previous sections remain historical context, not authorization to repeat level redesign, simulation, migration, parking-car work, or release operations. Catalog/identity integration may modify the specifically listed sources and hidden compatibility metadata; it must preserve every level's gameplay content.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Keep the existing urban drop-and-merge puzzle, but author the campaign through one editor-accessible ordered catalog. Developers add level assets and drag rows to change play order; player-visible level numbering comes from the list, not a manually authored field in each definition.
- Players: Single player; developer-only authoring and isolated synthetic verification.
- Inspiration / Reference Games: Existing City Blocks mechanics and presentation; no new gameplay references.
- Tone / Art Direction: Existing casual urban puzzle art and runtime UI unchanged.
- Target Platform: Existing iOS application, Unity 6000.4.5f1. Preserve its live bundle identifier and installed packages.
- Screen Orientation / Resolution: Existing portrait presentation (historically 1080x1920); no orientation/resolution changes.
- Render Pipeline: URP-HighFidelity unchanged.

## Selected decisions and tradeoffs
1. User explicitly chose **Preserve campaign position** rather than preserve previously unlocked assets. `highestUnlockedLevel` remains a one-based campaign-position frontier. After reordering, access through position N still means positions 1..N of the new list; some formerly accessible assets can become locked and different assets can become available. This is intentional and must be explained in the editor.
2. Completions, attempt counters, active runs, pending continues, first-win claims, and historical reward receipts must follow **stable level identity**, never the current list index.
3. Use automatically maintained **positive integer stable IDs in catalog metadata**, seeded from the existing legacy level numbers. This is a refinement of the previously proposed hidden stable-ID design, not an additional number developers must enter. It preserves the existing integer save/Cloud Code claim contracts and avoids an unnecessary string-ID/backend migration.
4. Existing level IDs 1..100 retain their original asset mapping. New assets get monotonically allocated unused IDs, independent of list position; removed IDs are reserved permanently. Renaming/moving an asset or reordering it cannot allocate a new identity. Replacing content inside an existing asset still represents the same level; a genuinely new reward-bearing level must be a new asset/identity.
5. List index is zero-based internally; displayed campaign number is index + 1. A level asset's filename remains an optional human-readable label. No catalog operation renames level files or writes a displayed number back into LevelDefinition.
6. Prefer a single catalog ScriptableObject with a serialized reorderable list and the existing editor authoring conventions, not a separate campaign window/framework migration. A simple modern UI Toolkit inspector is viable for this new catalog type, but not required for a list-only workflow; use Unity's serialized Inspector list or the existing IMGUI/ReorderableList pattern to keep this change small. Preserve the existing LevelDefinition IMGUI inspector.
7. Keep the existing local/cloud payload field names for wire compatibility: `highestUnlockedLevel` means position; `completedLevels`, run `levelNumber`, and attempt-counter `levelNumber` continue to carry stable integer identity. Remove ambiguous uses in gameplay APIs through explicit naming/adapters, not by changing server schemas.
8. Identity and campaign position must have distinct API names. Do not repurpose `LevelCatalog.Get(int)` silently to mean position in some callers and identity in others. Replace/audit ambiguous helpers with `GetByPosition`, `GetById`, `GetPosition`, `GetId`, and next-in-order lookup.
9. No gameplay rebalance, automatic simulations, real player-progress reset, purchases, service startup, cloud writes, deployment, package/settings changes, store geometry changes, or iPhone build/reinstall are authorized by this extension.
10. Execute meaningful full-step batches, perform one consolidated verification pass per batch, and stop for review. Never edit the same file concurrently.

# Game Mechanics
## Core Gameplay Loop
Runtime placement, merging, gravity, obstacle durability, objectives, coin continues, tutorials, ads, and first-win-only rewards remain unchanged. Catalog order determines the next campaign puzzle and its displayed number. Completing a puzzle records its stable ID, then unlocks its successor's current position; replaying an earlier position must not lower the frontier.

### Progression and compatibility rules
- New players start at catalog position 1, whichever asset occupies the first row. Do not hard-code stable ID 1 as the first campaign puzzle.
- Existing numeric frontier values retain their exact meaning as positions because the initial migrated catalog preserves today's 1..100 order. Completed IDs, run IDs, attempt IDs/counters and pending reward IDs need no renumbering.
- A reorder leaves the saved frontier and completion IDs unchanged. Completion badges follow the original assets even when their displayed numbers change.
- Continue prioritizes a resolvable existing active run by stable ID. If that asset moved beyond the unlocked frontier, permit resuming that particular already-saved attempt without increasing the frontier or unlocking arbitrary new starts. Otherwise select the highest available unlocked position.
- Ordinary selection/retry after the active attempt is discarded respects the current position-based unlock rule. Preserve existing exit-to-menu/discard behavior; do not silently retain runs that are currently discarded.
- If the catalog shrinks, clamp the selectable target to its current length without lowering the saved permanent frontier. If it grows, previously saved frontier values become applicable again.
- If an active-run asset is removed or unavailable, do not load a different asset at its old numeric position. Keep its data and report it as unavailable; offer an explicit fresh-run path rather than wiping progress. Preserve unresolved completion/attempt/reward IDs, including IDs not in the current playable list.
- The final level has no successor; avoid indexing past the list. Empty/missing/invalid catalogs produce clear authoring/start errors rather than silently falling back to Resources.LoadAll or renumbering around invalid entries.
- Existing tutorial-completion boolean stays intact. First-launch routing uses the first catalog entry, and per-entry tutorial behavior remains definition-driven. Do not reset tutorial history due to reordering.
- Preserve historical integer IDs for analytics and existing reward/continue operation contexts. Player-facing labels use campaign position. Do not change deployed analytics schemas as part of this task; document the distinction where historical event parameters still say levelNumber.

## Controls and Input Methods
- Runtime remains tap-to-column using the existing Legacy Input Manager; no input changes.
- Editor: select the canonical Level Catalog asset, add/pick/drag LevelDefinition assets, and drag row handles to reorder. Support multi-asset drop where practical, appending in explicit drop order; adding cannot silently sort the whole list.
- Remove is a catalog membership edit, not deletion of the underlying asset or its persistent identity. Re-adding the same asset restores its ID. Undo/Redo must restore membership/order without recycling identity allocations.
- Test This Level resolves the selected asset's live catalog position, prepares a fresh local test at that position using the existing isolated local-test workflow, and starts that exact asset. A non-catalog asset shows an actionable Add to Catalog option or instruction rather than receiving an automatic runtime slot.

# UI
## Catalog Inspector wireframe
```text
Level Catalog                            [Open / select via menu]
Unlock policy: player frontier follows list position.
Reordering changes which puzzles existing players can access.

Campaign Levels (100)
  Drag   Position     Level Definition                Action
  [::]   Level 1      [Intro asset]                    [Select] [Test]
  [::]   Level 2      [Parking Lots asset]             [Select] [Test]
  [::]   Level 3      [Level013 asset]                 [Select] [Test]
  ...
  [+ Add Level]  [- Remove Selected]
Validation: Ready / explicit row errors
Stable identities: automatic, not editable
```
- The visible list consists of asset references and automatically computed position labels. Stable IDs/allocation history are hidden/read-only diagnostic metadata, not a second editable numbering column.
- Use serialized editing/Undo/Redo, valid project-asset object fields, and clear duplicate/null/missing/invalid-level errors. Invalid slots remain visible at their original position; do not skip them and change numbering.
- Add `Tools/City Blocks/Levels/Open Level Catalog` (or the project's established equivalent) to select/ping the canonical asset. Prefer this to a new custom window.
- Optional row Test delegates to the same Test This Level implementation; no parallel testing mechanism or automatic run on selection/reorder.

## Existing LevelDefinition Inspector
```text
Campaign Position     Level 13 (read-only, from catalog)
                      or Not in Level Catalog [Open Catalog]
Asset Label           Unity asset name; optional rename via Project window
Difficulty / Board / Queue / Objectives / Rewards: existing controls
[Test This Level]
```
- Remove editable Level Number. Keep legacy numeric metadata hidden solely for initial import/backward data reading, never as runtime authority. Do not add an editable level-name field.
- Standalone level validation remains possible before adding it to the catalog. Pure definition validation must not require catalog membership, call back into catalog validation, or mutate assets.
- Runtime main-menu button, start/HUD headers, win/loss labels, store context labels, and next-level availability use current position with existing layout/style unchanged. No TMP/font/badge/store-shape redesign.

# Key Asset & Context
## Verified current state
- Read the existing approved plan first; this extension refines that file instead of creating a new plan.
- MainMenu currently loaded, clean, outside Play Mode. Preserve actual editor/scene state during implementation; historical dirty-scene checkpoints are not instructions to save/revert today's scene.
- `Assets/Scripts/Gameplay/LevelCatalog.cs` currently caches Resources.LoadAll definitions in a static list, sorts by definition.levelNumber, and Get/Next compare those numbers. It has no explicit authoring asset or cache refresh/reset.
- `LevelFlow.StartLevel(int)` currently treats its argument as both identity and unlock position. Continue uses the run number/frontier directly and falls back to the numerically last catalog entry.
- `LevelSession` currently uses definition.levelNumber for resume matching, attempts, retry, completion, next navigation, analytics, reward enqueue and ad context. These must be deliberately classified as identity versus position; a computed replacement field alone is unsafe.
- `LevelProgressData` stores highestUnlockedLevel=1, completedLevels integers, activeRun.levelNumber and per-level attempt counters. `Complete` currently records the numeric level and Maxes the numeric next level into the frontier.
- `LevelProgressStore` uses the local level-progress.json and atomic temporary-file replacement. Preserve that persistence path and no-reset behavior.
- `CloudProgressData` includes frontier and completed integer list, not active boards. `ProgressMerge` Maxes frontier and unions completion IDs; CloudProgressSync applies the same fields. The user's position policy lets these existing cloud contracts remain valid without new server unlock infrastructure.
- `CityBlocksCCM/CityBlocks/ProgressMutation.cs` uses the same max/union payload semantics; LiveEnabled is currently false. Do not enable it or change its guard.
- `LevelWinRewardQueue` persists integer IDs under cityblocks_level_reward_queue, binds claims to the account owner, and retains invalid-server-catalog claims for later retry. Server LevelRewardClaim/receipt deduplication is integer-based. Preserve those IDs and ownership/fence/retry safeguards.
- `RewardConfigurationExport` currently scans Resources/Levels and sorts/export keys by definition.levelNumber. It must consume canonical identities, not displayed positions, or reordering could grant an already-claimed puzzle again.
- `LevelButton_MainMenu` hard-codes ID 1 for first-launch routing and displays the numeric target. `LevelRulesUI` uses definition.levelNumber for HUD and next-level state. StoreScreen displays it in context labels. These are concrete presentation consumers.
- `SaveDataManagerWindow.TestLevel` checks definition validation, catalog equality, enabled scenes and Edit Mode before setting local progress and entering play. The stale cache is a plausible reported testing cause, not a reproduced error. Tests must establish correct post-edit membership behavior rather than claim that hypothesis proven.
- `LevelDefinition.Prefabs.cs` currently includes levelNumber in validation and error messages; remove the positive-number authoring requirement while preserving all gameplay validation.
- `LevelSimulationDefinition.Capture` currently snapshots definition.levelNumber plus asset GUID. Simulator/report/replay integration must preserve captured identity and make current position labeling explicit without automatically running levels.
- Read-only AssetDatabase dependency inspection found 100 LevelDefinition asset dependents and LevelsMenuButton.prefab as a direct LevelButton_MainMenu dependent. C# scripts had no serialized asset edges for most runtime/static relationships, so exact source consumer searches were also performed. Repeat exact dependency/dependent audit before each edit batch; do not treat absent serialized edges as absent C# impact.

## Planned assets and primary files
- New `Assets/Scripts/Gameplay/LevelCatalogDefinition.cs` and canonical `Assets/Resources/LevelCatalog.asset`: ordered references plus hidden stable-ID registry/allocation version. Do not collide with the existing static LevelCatalog type.
- New `Assets/Editor/LevelCatalogEditor.cs` only if a custom list/row actions are needed; otherwise use the serialized Inspector plus a small menu/authoring utility. Reuse project conventions, no new packages.
- New `Assets/Editor/LevelCatalogMigration.cs`: explicit dry-run/import of the current 100 assets, identity baseline validation, idempotent canonical-catalog creation/update, and no automatic importer on script reload.
- Modify `Assets/Scripts/Gameplay/LevelCatalog.cs`: explicit position/ID/reference lookup, next-in-order, authoritative catalog validation and safe editor invalidation/runtime reset.
- Modify `Assets/Scripts/Gameplay/LevelDefinition.cs`, `LevelDefinition.Prefabs.cs`, `Assets/Editor/LevelDefinitionEditor.cs`, `.Prefabs.cs`: retire editable number, isolate legacy import metadata, computed read-only membership display, and number-independent pure validation/errors. Preserve gameplay schema and content.
- Modify `Assets/Scripts/Gameplay/LevelFlow.cs`, `LevelSession.cs`, `.CoinContinue.cs`, `LevelProgressData.cs`, `LevelProgressStore.cs` where needed for explicit identity/position rules and unavailable-run handling.
- Modify `Assets/Scripts/UI/LevelButton_MainMenu.cs`, `LevelRulesUI.cs`, `LevelTutorialController.cs`, `.Queue.cs`, `StoreScreen.cs` only at the affected identity/position call sites. Audit `GameController.cs`, `PrefabRunPersistence.cs`, `PowerUpStore.cs`, `UnityAdsProvider.cs` and replace only campaign number uses, not tower levels or Endless level counters.
- Modify `Assets/Editor/SaveDataManagerWindow.cs`, `RewardConfigurationExport.cs`, `LevelRewardResetAdmin.cs`, and legacy LevelGridMigration helper partials where required to stop using manually authored level numbers. Destructive admin actions remain explicit and are not run.
- Modify `Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs`, `LevelCalibrationBridge.cs` and affected simulator window/report labeling only if necessary to distinguish stable identity/captured position. Preserve numeric engine/search behavior and saved replay semantics; schema-version any newly added capture metadata and keep legacy reports readable.
- Review `CloudProgressData.cs`, `ProgressMerge.cs`, `CloudProgressSync.cs`, `CloudProgressService.cs`, `LevelWinRewardQueue.cs`, `CloudFunctions.cs` and `LevelWinRewardResult.cs` for compatibility. Expected changes are documentation/naming adapters or narrow client call sites only; no new cloud schema/endpoint/authority mechanism.
- Add focused `Assets/Editor/Tests/LevelCatalogTests.cs`, `LevelCatalogMigrationTests.cs`, `LevelCatalogProgressTests.cs`, and `LevelCatalogAuthoringTests.cs`, following existing isolated/editor-hosted harness patterns. Update affected existing level/progress/reward/simulator synthetic fixtures without weakening assertions.
- Existing `Assets/Resources/Levels/*.asset` retain GUIDs, filenames and gameplay bytes/semantics. If legacy metadata reserialization is necessary, make only reviewed hidden compatibility edits and prove board/queue/objective/reward/tutorial/ad values unchanged. Do not rename them to match their position.
- No expected gameplay scene/prefab edits. No package source, ProjectSettings, runtime geometry, imported art, live Cloud Code source or generated binding changes.

# Implementation Steps
## Catalog Step 1 — Whole catalog/identity foundation and authoring batch
**Dependencies:** Approval of this extension; repeat exact source/dependency/serialized-state audit before edits.
1. Capture current level GUID-to-legacy-number mapping, hashes/semantic snapshots for all 100 levels, current reward JSON keys, clean scene state and relevant protected sources/settings/persistence baselines. Do not use old redesign baselines to overwrite user work. Validate each legacy number unique/positive and each level valid; ambiguity blocks import rather than guessing from filenames.
2. Introduce the catalog type with an ordered serialized list and hidden identity registry. Seed existing IDs from the verified legacy mapping and preserve exact current order. New identities are allocated only by editor authoring/migration, not during runtime reads, validation or serialization callbacks. Track removed assets by persistent editor GUID in hidden registry history so remove/re-add and rename/move preserve identity; retain retired IDs and never assign them to another asset.
3. Make ID allocation robust to duplicate asset creation, null slots, replacement, removal, Undo/Redo and editor reload. A duplicated LevelDefinition asset receives a fresh identity when first added; a re-added original receives its prior ID. Reorder touches order only. Copy/paste setup on existing definitions must not copy identity. Keep registry repair explicit and diagnostic; validation cannot silently rewrite IDs.
4. Add canonical catalog selection/menu and serialized list authoring. Reject duplicate references/IDs, missing/invalid levels and wrong object types with row-specific messages. Support drag reorder/add/remove, readable one-based labels, Undo/Redo and save/reload; test the actual editor list interaction, not only sorting helpers.
5. Add explicit runtime catalog APIs for ID, position, asset-reference membership and next-in-order. The canonical Resource asset is the only campaign authority; do not automatically discover/sort additional level assets at runtime. Direct references allow listed levels outside the historical Levels folder.
6. Remove permanent stale snapshot behavior: invalidate/rebuild indexes after catalog membership/order edits and relevant asset imports/Undo, reset transient static state at subsystem registration, and ensure editor test lookup reads current membership. Do not implement AssetDatabase reads in player builds or self-invalidating recursion during validation. Disable authoring/testing during play transitions/import/compilation as appropriate.
7. Keep compiling adapters until all old identity/position consumers are converted in Step 2. Do not expose new positional APIs while leaving gameplay to accidentally interpret the same integer as ID. Retire editable Level Number in the definition inspector and make standalone gameplay validation independent of catalog membership; isolate hidden legacy metadata for importer compatibility only.
8. Run the explicit catalog migration after its full dry-run passes; save the new catalog without rewriting gameplay content, renaming assets, touching player saves or regenerating/deploying reward JSON. Add foundation/authoring/migration synthetic tests.
**Verification/review stop:** One consolidated compile + catalog/ID/editor-list/import pass. Report 100 preserved identities/order, add/remove/reorder/Undo results, exact changed files, and any unperformed visual checks. Runtime progression integration remains pending until Step 2; no live test launch automatically.

## Catalog Step 2 — Whole campaign progression, UI, testing and persistence integration batch
**Dependencies:** Catalog Step 1 complete and reviewed.
1. Convert LevelFlow to explicit Start-at-position versus Start/Resume-by-ID paths. Resolve selected references through the current catalog; initialize the exact definition by stable identity. Continue resolves a saved active ID before choosing the current frontier position, including the narrowly scoped beyond-frontier active-run resume policy.
2. Convert LevelSession: hold resolved stable ID and campaign position separately; persist identity in run/attempt/completion fields, record successor position in the frontier, route next/retry by the correct contract, and preserve attempt/continue operation IDs and board data. Completion of final/earlier/reordered levels must not confuse identity magnitude with campaign progression.
3. Update LevelProgressData helpers so unlock checks consume positions and completion/attempt helpers consume identities. Preserve existing integer serialized field names and values. LevelProgressStore keeps atomic write semantics and unknown IDs; shrink cannot destructively clamp permanent frontier. No wholesale migration/reset of actual local player data.
4. Verify existing cloud capture/merge/apply remains max(position frontier), union(stable IDs), OR tutorial completion, with active boards outside cloud payload. Do not add new payload fields or enable fenced progress endpoints. Any discovered incompatible service requirement is a blocker requiring plan revision, not permission to expand backend scope.
5. Convert main-menu/first-launch, HUD/start/win/loss, next-level availability, store context and tutorial call sites. Use position for visible Level N and selection, identity for recorded completion/analytics/claims/attempts. Never change Endless counters, tower levels, queue-entry indices, store shape settings or ad policy.
6. Update Test This Level and Player Reset Tool to accept current position/reference, resolve IDs, and mark preceding catalog entries complete by their IDs rather than by integer ranges. Keep existing cloud-sync pause/local-test behavior and preserve power-ups/account/streak/Endless files under existing options. Nonmembers cannot test silently; add them through the catalog first. Testing is never triggered by list edits, imports or selection.
7. Ensure unavailable active IDs do not map to a different asset. Preserve saved board/attempt data and provide an actionable explicit fresh-run path using existing UI/error surfaces; do not erase the whole save or make unavailable IDs invalidate unrelated progress.
8. Update synthetic fixtures and focused progress/flow/UI tests. Use isolated data/injected routing rather than live scene startup or real persistence. Preserve today's scene/editor settings and the existing service-isolation guards.
**Verification/review stop:** One consolidated compile + synthetic progression/identity/UI/test-routing/cloud-merge regression pass. Show a three-entry reorder example proving frontier stability, completion/attempt/run identity stability and correct new numbering. No actual player reset, service call, purchase, deployment or automatic Level013 playtest.

## Catalog Step 3 — Reward/export and developer-tool compatibility, final handoff batch
**Dependencies:** Catalog Steps 1–2 complete and reviewed.
1. Keep reward enqueue/claim/receipt integer values equal to stable catalog IDs. Update misleading client helper names/docs as needed; do not send displayed positions to AwardLevelRewards. Existing pending queue entries need no rewrite, even when their assets move/remove.
2. Change RewardConfigurationExport to use canonical catalog membership plus stable identity, not Resources scanning or order-derived keys. Keep existing output schema/field name levelNumber for server compatibility. Reorder alone must not change identity-to-reward mapping or difficulty-derived amounts.
3. Preserve already-exported historical reward entries for removed/retired IDs so pending claims and historical receipts remain resolvable; validate existing configuration/identity registry before merge, do not drop or reuse IDs. Active entries can explicitly update their own rewards through the existing export command. Missing/conflicting historical mapping blocks destructive export; do not invent amounts. Keep daily rewards and firstWinOnly semantics unchanged.
4. Do not regenerate the actual reward JSON automatically as a side effect of catalog migration/reorder/testing. Verify export serialization in isolated memory/temp fixtures. Existing/new reward configuration drift is reported; actual user-requested export and live deployment are separate actions. New IDs absent from the deployed catalog continue to use the existing retained-for-retry behavior, never local reward fallback.
5. Update legacy migration/admin tooling and simulator capture/labels to resolve the catalog explicitly. Captured replay definitions remain immutable and GUID-based; old reports do not change identity or get silently renumbered. Fresh snapshots may carry separate position metadata with backwards-compatible/versioned reads. Keep unlisted synthetic definitions usable through explicit test metadata, not by inserting fixtures into the real catalog.
6. Rerun exact levelNumber/LevelCatalog consumer searches across Assets and relevant server contracts. Classify every remaining numeric reference as hidden legacy import metadata, stable ID/wire field, campaign position, tower level, or Endless counter. Remove obsolete runtime sorting and direct authored-definition numbering; do not globally rename unrelated variables.
7. Perform final consolidated catalog/authoring/progress/cloud/reward/simulation-fixture regression and protected-file/level-semantic audit. Verify IDs/order/catalog references after save/reload, all 100 existing gameplay definitions unchanged, and no unexpected scene/prefab/settings/package/player-data writes.
8. Document how to add a new asset, drag reorder, select/test it, interpret existing-player position behavior, remove/re-add safely, and release a genuinely new reward-bearing level. List unperformed real-device/live-service/export checks and stop for review.
**Verification/review stop:** Final compile/regression/diff report and concise editor workflow demonstration. No Monte Carlo run, published-level rebalance, cloud deployment, device build, account action or real spending.

# Verification & Testing
## Catalog and authoring
- Exactly today's 100 assets imported once in current numerical order; legacy IDs preserved per original asset GUID. Migration dry-run/import/repeat is idempotent and cannot overwrite an existing custom order on rerun.
- Reorder A/B/C to C/A/B: visible numbers become 1/2/3 while IDs remain C/A/B's original values. No asset filename or definition board/queue/objective/reward/ad/tutorial value changes.
- Add a new asset, remove/re-add it, rename/move it, duplicate it as a genuinely new asset, replace a row reference, Undo/Redo all actions, and reload scripts/editor. Existing identities stable; new identities unique; retired IDs never reused. Registry/allocator state cannot become invalid due to Undo.
- Duplicate references/IDs, null/deleted assets, wrong object types, empty catalog, missing canonical asset and invalid definition yield clear diagnostics. Invalid slots never silently disappear and shift numbering. Catalog validation and standalone definition validation are pure and nonrecursive.
- Directly referenced level outside Resources/Levels works. Unlisted assets in that folder are not automatically playable or exported as new active entries.
- Test current membership/order immediately after adding/reordering/Undo/reimport without restarting Unity. No selection/reorder/import/recompile triggers testing or simulation automatically.

## Identity versus position / save compatibility
- Legacy JSON fixtures retain completed integer IDs, run ID, attempt counters, attemptId, pending continue metadata, obstacle/queue/tutorial state, purchases/entitlements/inventory and unrelated progress without renumber/reset.
- Frontier 2 under A/B/C grants A/B; after C/A/B grants C/A. Completed B remains completed B, not the new asset at its former position. Max/union cloud merges remain correct and preserve unknown retired IDs.
- Saved run B moved to position 3 resumes B through the active-attempt exception without raising frontier 2; arbitrary new starts at position 3 remain locked. After discarding that run, normal current unlock rules apply.
- Completing position 2 unlocks position 3 regardless of stable-ID magnitude; completing an earlier position does not decrease frontier. Last-level completion, all-completed campaign, frontier above current count and later catalog growth handled safely.
- Removed/unresolvable active ID never resumes another asset or clears all progress. Explicit fresh-run routing does not erase unrelated completions, attempts, claims or frontier.
- First launch starts current first list entry, not ID 1. Existing tutorial completion/history is preserved. Current HUD/menu/next/store labels use position, with runtime UI geometry unchanged.

## Rewards and developer tools
- Stable ID 13 moved to position 2 still enqueues/exports/claims ID 13; reordering cannot grant it twice. Already claimed/pending claims retain owner-binding and idempotence. Use fake stores/in-memory fixtures, never live Economy calls.
- Reward export under unchanged membership/order produces the same ID-to-amount map as the verified baseline; current pre-existing configuration drift is reported separately, not silently repaired.
- New identities do not collide with published/retired keys. Removed levels' historical export entries remain available for pending claims. Invalid/ambiguous historical JSON leaves previous export untouched. Daily rewards unchanged.
- Editor reset/test fixture completes preceding list entries by ID, uses selected asset's current position, and preserves existing local-test safeguards. Test guards still reject Play Mode/import/compilation and missing enabled scenes.
- Synthetic simulator capture/report/replay remains deterministic with unchanged rules. Reorder may update current display position, never mutate captured replay data. No published-level Monte Carlo, pilots or catalog sweeps: only user-explicit single-level runs outside this implementation verification.

## Safety and final evidence
- One verification pass per meaningful full batch and review stop. Report actual assertions/results, not promises of passed testing.
- Preserve current scene/dirty state, real player files/preferences, wallet/receipts, cloud/account guards, package/settings/bundle ID, store shape settings, art/prefabs and all level gameplay content. Never restore unrelated user changes from old historical checkpoints.
- Do not call real Test This Level during automated verification because its current implementation writes local progress and starts services; use isolated/injected routing fixtures. Any requested manual end-to-end playtest must explicitly disclose local-test progress effects and follow existing isolation safeguards.
- No package or Unity-generated feature defines, compatibility-guard weakening, new backend infrastructure, runtime authority bypass, live configuration export/deployment, purchase/device/reinstall actions.
- Evidence should include initial GUID/identity mapping, catalog/order snapshot, changed-file and semantic comparisons, synthetic test summaries, and remaining manual editor interaction/device/live-service limitations. End outside Play Mode, with original scene/reload settings preserved.

## Catalog execution checkpoint — Step 1 complete; review stop
- Created `Assets/Resources/LevelCatalog.asset` with all 100 existing levels in their original order. Stable integer IDs preserve the exact original GUID-to-number mapping. Identity history is a separate hidden subasset; Undo of membership/order never recycles identity allocations.
- Added LevelCatalogDefinition, LevelIdentityRegistry, LevelCatalogMigration and LevelCatalogEditor. Menu: **Tools / City Blocks / Levels / Open Level Catalog**. Inspector supports serialized reorder handles, object-field assignment, append-by-drop, null-row diagnostics, add/remove and explicit identity registration. The catalog was opened for user review.
- Replaced Resources.LoadAll/sorting/static-list snapshots with canonical-catalog lookup and explicit GetByPosition/GetById/GetPosition/GetId/NextInOrder APIs. Transitional Get/Next adapters remain identity-based pending Step 2. Editor import/Undo invalidation and subsystem reset are implemented.
- Hid legacy authored levelNumber metadata, removed number requirements from standalone legacy/prefab validation, and replaced the editable number in the existing definition Inspector with read-only catalog position. Legacy runtime consumers still exist until Step 2; **do not play a reordered/new-entry campaign yet**. The catalog Inspector explicitly warns about this integration boundary.
- **333 synthetic Edit Mode assertions passed**: all 100 original order/ID/lookups; import idempotence; arbitrary ID-versus-position/next/bounds; standalone definition validation with number 0; serialized reorder/Undo/Redo; null/duplicate rows; remove/re-add identity; fresh IDs for duplicates; pure validation; persistent rename, save/reimport, levels outside Resources/Levels, deleted-reference history and never-reused IDs. No published-level simulation, real Test This Level launch, service startup or progress reset was performed.
- All changed/new scripts compiled; final Console check had zero errors and seven existing deprecation/unused-field warnings in unrelated editor sources. Two ad-hoc audit-command compilations failed on an editor-runner ISet assembly-reference limitation; audit was moved into the full editor test assembly and completed. These were command compilation failures, not unresolved project errors.
- Disk audit: four expected existing source files changed, twelve new source/meta/catalog files created, **zero unexpected baseline file differences**. All existing level assets, scenes on disk, prefabs, settings/packages, reward JSON and captured player files were byte-identical to the starting baseline. No new gameplay scene/prefab wiring.
- **In-memory scene-state preservation failed:** MainMenu started clean and finished dirty despite its disk bytes remaining unchanged. Exact cause is unproven. It was not saved, discarded, reverted or forcibly marked clean. Editor finished outside Play Mode with the original DisableDomainReload + DisableSceneReload options unchanged. Do not claim every editor-state invariant passed.
- Physical mouse drag/drop and pixel-level Inspector layout were not screenshot-verified; serialized list manipulation, Undo and persistence were verified. End-to-end runtime progression/reward integration remains pending in Steps 2–3.
- Evidence: `Library/CityBlocksLevelCatalog/20261218-015318/legacy-mapping.tsv`, `baseline-hashes.tsv`, `editor-state.txt`, `foundation-tests.txt` (333 assertions), `changed-files.txt`, `created-files.txt`, `unexpected-differences.txt` and `audit-summary.txt`. SessionState key `CityBlocks.LevelCatalog.Evidence` points to this directory.
- Step 1 review stop; Step 2 (position-based progression/UI/testing with stable save identity) and Step 3 (reward export/developer-tool compatibility/final handoff) are pending. Preserve the current custom order and all user work at reconnect; do not rerun the importer to reset ordering or repeat old level redesign/simulation tasks.

## Catalog execution checkpoint — Step 2 complete; review stop
- The current handoff is this checkpoint; Step 1's integration warning/pending-state notes are historical. Implemented explicit StartAtPosition, StartById and Continue routing with a pure TryResolveStart helper. Legacy StartLevel remains a stable-ID adapter for older callers, not a positional API. Requested identity is resolved before adding the session in the shared gameplay scene.
- LevelSession now exposes StableId and CampaignPosition separately. Run matching, attempt counters, completion IDs, reward enqueue and existing analytics/ad operation contexts use stable IDs. Next-level lookup follows the catalog list and advances the saved frontier using successor position. Retry respects current unlock position before discarding its attempt. Existing board/queue/obstacle/tutorial/continue state and exit-discard behavior remain intact.
- LevelProgressData's unlock helpers consume positions; completion/attempt fields keep their existing stable integer wire identities. Continue can resume the particular saved attempt beyond its moved frontier, but arbitrary starts and retries there remain locked. Missing/removed active IDs cannot silently become another asset. Pending continue operations cannot be overwritten by a different puzzle.
- To fulfill the approved keep-unavailable-run-data requirement, added a local-only unavailableRuns archive. The main menu offers a two-tap explicit fresh-start confirmation for an unavailable saved level; only after confirmation is the run archived and a fresh frontier puzzle selected. Archive retains the full board/attempt/queue/tutorial/continue record and survives local JSON serialization. Unknown runs with a pending continue cannot be archived or replaced; the UI explains that limitation. No archived boards were added to CloudProgressData or server schemas.
- Main-menu first launch uses the first catalog entry, not ID 1. Continue/completion/difficulty labels, runtime HUD header, next-button availability, store context and developer reset-window summaries use current position. Tutorial/booster/continue telemetry keeps stable identity. Existing Endless unlock remains attached to its original stable requirement ID; only its displayed required-level number follows current catalog position. No UI geometry, store shape, Endless counters, art or scene/prefab changes.
- Test This Level resolves selected-asset membership/current position through GetTestPosition, saves the catalog before its explicit manual launch, prepares local test progress by preceding list IDs, and uses the stable objective-preview key. Its existing cloud-sync pause and account/streak/Endless/power-up safeguards remain. Player Reset Tool slider bounds are position-based; optional user-triggered developer reward reset resolves the selected position to stable ID. Neither destructive tool was executed in this batch.
- Reviewed actual cloud capture/merge/apply: existing max(frontier position), union(completion stable IDs), OR tutorial completion remains valid. Existing active boards and local unavailable-run history stay outside cloud snapshots. No cloud source, payload fields, endpoint guard, package, purchase or backend infrastructure changes.
- **51 isolated catalog/progression assertions passed**, covering C/A/B reorder with identities 20/41/7, frontier preservation, completion/attempt identity, saved B resume at moved position 3, new-start rejection, UI Continue/Done labels, first-entry routing, current-asset test selection, preceding-ID test progress, final/earlier completion, shrink-safe frontier, legacy JSON/continue/receipt fields, pure cloud merge and actual ApplyLevels behavior, unavailable-run/pending-operation protection, archive round-trip, missing/empty/out-of-range catalogs and original catalog/custom-order preservation. Existing **21 ProgressMergeTests checks passed** separately in the same consolidated verification invocation.
- All edited/new C# sources compiled successfully; final Console query had zero errors and existing obsolete/unused-field warnings in unrelated purchase/UI sources. No runtime gameplay script still uses Definition.levelNumber, definition.levelNumber, ambiguous LevelCatalog.Get/Next, or LevelFlow.StartLevel for campaign navigation. Remaining legacy metadata/other editor consumers are for Step 3's audit.
- Protected-disk audit: exactly **15 expected existing sources changed**, plus the new LevelCatalogProgressTests.cs and its meta; **zero unexpected baseline differences**. All existing level definitions, canonical catalog/order/registry, scenes, prefabs, ProjectSettings, Packages, reward JSON and captured player files were byte-identical to this batch's fresh baseline. Apple plug-in tooling logged its normal generated Editor-support synchronization outside those protected roots; no manual plug-in/package edit was made.
- Scene-state audit **passed for this batch**: MainMenu began and ended clean; editor remained outside Play Mode with original DisableDomainReload + DisableSceneReload options unchanged. No scenes were saved/discarded/reverted, and Step 1's historical dirty flag was not forcibly cleared by this work.
- No real Test This Level/Player Reset invocation, Play Mode gameplay, service startup, live cloud operation, purchase, reward export, published-level simulation, deployment or device build. Isolated route/state/label behavior is verified; actual rendered layout, mouse interaction and live manual play/resume remain unverified. Do not claim end-to-end device/service verification.
- Evidence: `Library/CityBlocksLevelCatalog/step2-20261218-021827/baseline-hashes.tsv`, `editor-state.txt`, `scene-baseline.unity`, `progress-tests.txt`, `changed-files.txt`, `created-files.txt`, `unexpected-differences.txt` and `audit-summary.txt`. SessionState key `CityBlocks.LevelCatalog.Step2Evidence` points there.
- Step 2 review stop. Step 3 remains pending: authoritative reward export with retired-ID preservation, remaining editor migration/admin/simulator compatibility, final consumer/regression audit and handoff. Do not automatically export/deploy, run published-level simulations, reset progress, or repeat catalog import/old redesign work.

## Catalog final checkpoint — All three steps complete
This is the current handoff. Earlier pending-state checkpoints are history, not instructions to repeat work.
- Completed canonical-catalog reward export: active entries are keyed by stable ID, sorted for deterministic output independently of list order; removed entries retain their historical reward rows. First-win-only schema and daily/non-coin reward fields remain unchanged. Missing, duplicate, fractional, negative, unsupported or unmapped historical configuration is rejected before writes. Actual export uses a temporary file/atomic replacement and remains an explicit menu action; no export was performed during implementation.
- Added hidden exported-ID history to the existing identity registry. Imported the 100 IDs from the already-existing local reward JSON into catalog metadata only; this does not claim that the local JSON matches the deployed service. Previously exported/retired IDs cannot be silently dropped or reused, while removed allocations that were never exported do not require invented reward amounts. No claim receipts or real player data were rewritten.
- Simulator project snapshots now require valid canonical membership and retain stable identity separately from current one-based position. In-memory fixtures use an explicit CaptureSynthetic path. Position metadata is versioned separately (catalogMetadataVersion=1), while legacy records restore position 0/unknown and retain their original ID/fingerprint. Position is excluded from gameplay fingerprints, so reordering does not rewrite captured replays or make unchanged gameplay falsely stale. Batch format remains compatible; existing columns keep their stable-ID meaning and CSV appends campaign_position (N/A for legacy captures).
- Updated simulator/calibration labels and catalog-based calibration selection; preserved the existing single-level/no-autorun/range restrictions. Developer reward-reset messages identify stable IDs. Legacy prefab conversion preserves existing ad policy rather than deriving it from obsolete authored numbering. Runtime prefab validation/Inspector errors identify the level asset by name, not a manual number. Legacy number fields remain hidden only for initial import/historical schema compatibility; remaining wire/operation fields retain stable-ID semantics.
- The reconnect audit confirmed the interrupted last diagnostic edit had not persisted; finished the remaining objective/reward diagnostics before verification. No completed import or published-level run was repeated.
- **Final consolidated verification passed:** 240 reward/export/capture compatibility assertions; 333 catalog foundation assertions; 51 catalog progression assertions; 10061 synthetic numeric-engine assertions; 157 synthetic bot assertions; 2332 synthetic batch/statistics/replay assertions; and the existing 21 progress-merge checks. Total: **13195 assertions/checks**. Synthetic 100/1000 one-placement probes are harness fixtures, not published-level Monte Carlo runs. Tested persistent fixture rename/reimport, original identity preservation, pure reward preparation, retired-ID history, strict invalid-config rejection, explicit stable-ID reset filtering, new/legacy capture round trips, position-independent fingerprints and appended CSV semantics. No project compilation errors remain.
- Final disk audit: 14 expected existing files changed (13 sources plus canonical catalog metadata), and LevelCatalogFinalTests.cs/meta added. **Zero unexpected baseline file differences.** All existing 100 level-definition assets, scene files on disk, prefabs, settings/packages, actual reward JSON and captured player files stayed byte-identical to the fresh Step 3 baseline. Tests preserved the real catalog membership/order; only its hidden exported-ID history was intentionally added.
- **Editor-state caveat:** MainMenu began clean and finished dirty in memory despite unchanged scene bytes on disk; exact cause is unproven. It was not saved, discarded, reverted or forcibly marked clean. The editor is outside Play Mode with original DisableDomainReload + DisableSceneReload settings. Do not claim every editor-state invariant passed.
- **Existing local reward configuration drift:** 17 stable IDs (4–17 and 19–21) currently export 50 coins in the old local JSON but their current Normal definitions imply 20. This pre-existing mismatch was reported via an in-memory proposed export; neither level rewards nor the actual JSON were modified. ID 18 remains Hard/50. Live deployment status is unverified. Correcting the local export/deploy requires a separately requested action.
- No real Test This Level/Player Reset launch, published-level simulation, service startup/claim, account action, purchase, device build, actual reward export or deployment occurred. Actual rendered Inspector/runtime UI, physical drag/drop, manual Play Mode resume and live/iPhone behavior remain unverified. Existing runtime parity fixtures were updated to explicit synthetic capture but not rerun in Play Mode.
- Evidence: `Library/CityBlocksLevelCatalog/step3-20261218-170432/baseline-hashes.tsv`, `reward-baseline.json`, `editor-state.txt`, `final-verification.txt`, `reward-drift.txt`, `consumer-audit.txt`, `changed-files.txt`, `created-files.txt`, `unexpected-differences.txt` and `audit-summary.txt`. SessionState key `CityBlocks.LevelCatalog.Step3Evidence` points there. The catalog was opened for user review.

# Level 11 — Centered cascade merge regression (proposed follow-up)

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Drop numbered towers, match neighbors, and trigger gravity cascades. Fix the case where a side tower claims a merge even though the middle tower can absorb both sides.
- Players: Single player.
- Inspiration / Reference Games: Existing City Blocks rules and the authored Level 11 opening.
- Tone / Art Direction: Existing urban tower art and feedback unchanged.
- Target Platform: iOS; Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait layout (1080×1920 reference).
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- After gravity settles, a ready tower that can absorb both matching side neighbors should win over a competing side tower that can absorb only one. Example: `3 3 3` → `. 5 .` in one batch, before subsequent gravity/chain steps. The middle is relative to the match, not the board.
- Prefer the larger batch only when eligible ordinary merges compete directly. Preserve current scheduling for ties and unrelated batches, passive-neighbor behavior, full-column placements, existing chains, orthogonal matching, vertical descent, and score/damage/combo semantics. Local arbitration makes the visible match predict the result (MDA); a Level 11 workaround leaves the shared bug, and global largest-first ordering can change unrelated combos.

## Controls and Input Methods
- Existing Legacy Input Manager and tap-to-column controls unchanged.

# UI
No interface or animation redesign. Existing absorption motion should take both sides into the middle survivor.
```text
Settled before batch: [3] [3] [3]
After that batch:     [ ] [5] [ ]
```

# Key Asset & Context
- `Assets/Resources/LevelCatalog.asset` resolves displayed position 11 to `Assets/Resources/Levels/Level011 - teaches falling unbreakables.asset`; the legacy serialized number is not the current position. Its opening has tier-1 towers on both sides of an empty center, falling-unbreakable supports above them, and tier-3 towers above those supports. The first queued tower is tier 1. A center drop creates tier 3 and can bring the two side tier-3 towers down to meet it. This is a source-based reproduction hypothesis, not a verified runtime result. Preserve the level and catalog.
- `Assets/Scripts/Gameplay/TowerController.cs`: `Update` waits for movement before claiming ownership; `MergeBatch` gathers directly adjacent matches. `Assets/Scripts/Gameplay/GridController.cs`: `TryBeginMerge` grants ownership to the first caller without comparing candidates. `GridController.ObstacleRules.cs` and `ResolveGravity` provide the support-removal context. These rules are shared through `EndlessMode.unity` and `Tower.prefab`; neither needs edits.
- `Assets/Editor/LevelSimulation/LevelSimulationEngine.cs`: settlement picks owners by creation identity. Mirror the rule so the tool remains in parity. Check `LevelSimulationReplay.cs` version routing: old captures must not silently use the new rule or be rewritten. Retain supported historical playback only if existing routing supports it without broad changes; otherwise clearly report that the old engine version is incompatible.
- Test entry points under `Assets/Editor/Tests/`: `LevelSimulationRuntimeParityTests.cs`, `LevelSimulationEngineTests.cs`, `TowerAnimationFeedbackTests.cs`, `MergeMultiplierTests.cs` and existing replay tests. Reuse isolated fixtures; no new menu/package/persistence schema.

# Implementation Steps
1. **Pin the reproduction.** Dependency: approval and refreshed asset/script impact review. Add a deterministic Level-11-shaped fixture with the actual support types and first center placement. Capture ordinary merge owner/neighbor footprint and assert the contested tier-3 batch fails before the fix. If the opening does not reproduce, request the actual move sequence rather than treating a different fixture as the reported bug.
2. **Arbitrate before claiming ordinary ownership.** Dependency: failing reproduction. In `GridController.cs`/`TowerController.cs`, use the same eligibility predicate as absorption to compare ready adjacent owners only after existing movement/exit gates. If a directly competing tower can absorb strictly more matching neighbors, defer without clearing the smaller request; strict improvement prevents mutual deferral. Leave ties, unrelated requests, no-match cleanup, full-column acquisition, active chains, settlement, and animation timing alone. Do not promote passive neighbors to owners or apply a global board sweep that starts merges.
3. **Mirror and verify.** Dependency: runtime rule. Apply equivalent deferral to the numeric engine before choosing among remaining requests, preserving its tie order. Version the rule change and make replay handling explicit. Compile and perform one consolidated regression and scope audit, then stop for review.

# Verification & Testing
- The Level-11-shaped fixture resolves the contested step into one center tier-5 survivor, clears both side source cells, emits one batch with the correct score and damage footprint, then settles before input/objectives advance. Assert the intended runtime and numeric results independently before comparing them.
- Exercise left-first and right-first readiness/order with mirrored and off-center arrangements, single-match and tied cases, independent and passive matches, vertical and special full-column merges, and a multi-stage obstacle cascade. Check no duplicate scoring/damage, no lost requests, and no stuck ownership. Run relevant animation, multiplier, and replay regressions.
- Use guarded isolated runtime fixtures only when safety prerequisites are already satisfied. If not runnable, identify the missing runtime verification explicitly. No live campaign launch, `Test This Level`, player-save/reset effects, settings changes to force tests, service calls, published-level Monte Carlo, builds, or deployment. Verify level/catalog, scenes/prefabs, settings and real progress are preserved.

---

### Completed editor workflow
1. Open **Tools / City Blocks / Levels / Open Level Catalog**, or select `Assets/Resources/LevelCatalog.asset`.
2. Create a LevelDefinition through **Assets / Create / City Blocks / Level Definition**, configure its board/queue/objectives, and give its asset any useful descriptive filename. No manually authored campaign number/name is required.
3. Add/pick/drop the level asset in the catalog. Stable identity is automatic. Drag row handles to reorder; displayed level number is index + 1. Resolve null/duplicate/invalid-row errors before testing. Removing a row does not delete its asset or recycle its identity; re-adding the original asset restores its identity. A genuinely new puzzle/reward identity should use a new asset, not overwrite a previously claimed asset.
4. Select the level asset and click **Test This Level** in its Inspector. This is an explicit local test: it changes local progression to that catalog position, marks preceding entries complete by stable ID, and starts a fresh attempt under the existing local-test/cloud-sync-pause workflow. It is not a no-save operation; do not run it against valuable local progress without accepting those effects.
5. Existing players retain their numeric unlocked frontier when order changes; access through position N applies to the new list. Completions, saved runs/attempts and reward claims follow asset identities, not positions. A saved run moved beyond the frontier may resume that particular attempt; arbitrary new starts remain locked. Unavailable saved runs require an explicit fresh-start confirmation, retain full data in the local archive, and cannot discard a pending continue.
6. For genuinely new reward-bearing entries, explicitly request/use **Tools / City Blocks / Cloud / Export Reward Configuration** and separately deploy the backend configuration. Reordering alone does not create a new claim. The existing reward queue retains IDs absent from the deployed catalog for retry; no local reward fallback was added.
7. Manual editor interaction, Play Mode/device checks and export/deployment are separate follow-up actions. All implementation batches are complete; final review stop.

---

# Stadiums — Proposed Gameplay Extension

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Add a one-use, tap-activated Stadium to the existing drop-and-merge puzzle. Players can spend a turn to clear space, remove obstacles and score points without using their next queued piece.
- Players: Single-player campaign authoring and play. The shared gameplay scene also runs Endless, but its generator is unchanged.
- Inspiration / Reference Games: Existing City Blocks scoring, board obstacles, queue, and parking-lot cosmetic prefab selection.
- Tone / Art Direction: Existing colorful 2.5D city; use imported Stadium art and the in-game score-feedback style.
- Target Platform: Existing iOS target, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait presentation (1080×1920 design reference); no settings change.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- Designers can place a Stadium on the starting grid, in the ordered queue, or in the weighted queue. It drops like other placeable non-tower pieces and becomes fixed at its landing cell. It never merges, receives ordinary merge damage, or triggers a neighboring Stadium. A queued Stadium cannot merge into a full column. No published level or Endless spawn table receives Stadiums automatically.
- A valid tap spends one move, removes the Stadium, and snapshots and removes every tower and breakable on the same logical row or column or in any of the eight surrounding cells (the diagonals extend the cross). Cross coverage spans the board, regardless of intervening blockers. The simultaneous snapshot prevents gravity or repeated enumeration from changing targets. Skip empty/invalid cells, all other Stadiums, and fixed/falling unbreakables. Multi-hit breakables are destroyed outright and count once toward the existing removal objectives, including authored-piece provenance. No points for the Stadium itself; a valid tap with zero targets still spends the move and clears the Stadium.
- Direct awards are 50 per actual tower or breakable, exactly once, unmultiplied and with no second breakable-removal award. Apply ordinary gravity once removals are committed; any resulting merges/falling-piece exits follow existing rules and award their own normal points. Use standard settlement, save and objective handling, including a win earned on the final move. A reachable Stadium with moves available remains a legal action even when no column can accept the current queue head.
- Prefer the existing typed obstacle and prefab-catalog path over a parallel special-piece grid or a TowerController subclass. This reuses drop, occupancy, stable IDs and resume while keeping Stadiums out of numeric merges. Board clear versus a normal drop creates a readable tactical choice (MDA); no blanket change to other piece rules.

## Controls and Input Methods
- Keep the Legacy Input Manager and existing cell hit routing. In normal play, a Stadium-cell tap takes priority over a column drop and never falls through to placement, even if activation is blocked. Block during unsettled/resolving moves, paused/modal/booster states, input-blocking tutorial steps and exhausted move budgets; preserve placement-specific tutorial restrictions without treating activation as placement. Preview objects cannot receive board taps. Use one authoritative hit per press and ensure Stadium art colliders do not intercept the cell ray.
- Activation increments the normal move counters and advances move-duration effects (e.g. Look Ahead) once, but does not dequeue a piece, advance the ordered cursor, consume a queue-entry tutorial, send a tower-placement event, or spend a booster. Keep ordinary falling-piece replacement behavior if triggered by later settlement.

# UI
```text
Board before tap       On confirmed removal (near original cells)
[ tower ][ Stadium ]   [tower icon +50]   [empty Stadium cell]
[  lot  ][  tower  ]   [ lot icon  +50]   [tower icon +50]
Score HUD: +150 from the Stadium; move HUD: −1 move
```
- Extend the existing uGUI score-feedback layer and pooled score popups with non-raycast per-cell tower vs. breakable icons. Use or add project-style category silhouettes with distinct shapes; clear the icon on pool reuse for normal merges. Keep point accounting independent of feedback availability. Reserve width for the icon when clamping to the safe area; use short stagger or bounded spacing if same-row/column popups crowd on narrow portrait screens. Preserve existing HUD layout and merge multiplier effects.
- In the Stadium prefab Inspector, expose a list of art-only Stadium prefabs and a fallback visual. Randomly choose one valid entry using cosmetic-only randomness like parking-lot cars. Maintain the chosen visual between preview and placement; on reload preserve it if a stable visual key is available, and gracefully fall back if its art was removed. Do not vary gameplay identity, weight, score or collision by appearance. Existing level Inspector board, queue and weights continue to accept prefab references and display Stadium as its own kind.

# Key Asset & Context
- `Assets/Resources/Stadium.prefab` is an existing art prefab with a MeshCollider referencing imported City 1 art, not a playable cell. AssetDatabase dependency inspection found no direct project-authored asset referencing it. Use it and several suitable `Assets/Import/City */Prefabs/stadium*.prefab` choices behind a new `Assets/Prefabs/Obstacles/StadiumCell.prefab` wrapper; leave imported assets unmodified. Normalize render transforms and make art children noninteractive before exposure. `BoardObstacle.ParkingCars.cs` demonstrates independent cosmetic selection.
- `BoardPieceDefinition.cs`, `LevelDefinition.cs`, `LevelDefinition.Prefabs.cs`, `PrefabRunPersistence.cs`, `LevelProgressData.cs`, `BoardPieceCatalog.cs`, `Assets/Resources/BoardPieceCatalog.asset`, and `Assets/Editor/LevelDefinitionEditor.Prefabs.cs`: append typed kind(s) without renumbering, use a stable prefab ID, update explicit mapping/validation, preserve legacy saves. Several published definitions directly reference the board-piece catalog; catalog change is additive only. Legacy obstacle code must not silently map a Stadium to a falling piece or vice versa.
- `GameController.cs`, `GameController.Prefabs.cs`, `GridController.cs`, `GridController.Prefabs.cs`, `GridController.ObstacleRules.cs`, `BoardObstacle.cs`, `LevelSession.cs` and `Assets/Scripts/UI/Cell.cs`: reuse the settled action flow. `GetCellHit(col,row)` currently drops by column; `FinishPiecePlacement` couples queue progression and move accounting; split/reuse only the common move bookkeeping. `RecordObstacleRemoval` already awards 50 and updates counters; make the Stadium score path explicit to prevent double scoring. Shared `EndlessMode.unity` serializes the board/game/HUD controllers, and `LevelRulesUI.prefab` has its own score-feedback controller; touch only needed feedback wiring and shared popup assets after checking their exact dependencies. Do not touch recovery scenes or baked lighting.
- `Assets/Scripts/UI/ScoreFeedbackController.cs` and `MergeScorePopup.cs`: existing pooled score popups and pending displayed score; add a dedicated typed Stadium feedback path, not a merge award. `Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs` currently models the existing piece kinds; `LevelSimulationEngine.cs` has no Stadium activation action. This plan keeps simulation changes narrow: explicitly reject Stadium definitions and captured Stadium snapshots with an actionable unsupported-mechanic message until simulator support is separately requested; keep existing rules, traces and reports unchanged. This is preferable to silently misrating levels, and avoids expanding the feature into bot policy/search and replay work.

# Implementation Steps
1. **Build the playable piece and persistence.** Dependency: approval and refreshed dependency/consumer audit. Add the prefab and cosmetic variant selection, append enum values, register the new ID, wire the prefab authoring/queue/board/save pipeline and audit every fallback type switch. Exercise preview-to-placement continuity and optional cosmetic restore against old saves. No authored campaign changes.
2. **Wire activation, settlement and feedback.** Dependency: playable typed board piece. Add a deduplicated target collector and validate the source, snapshot typed targets and positions, lock input, charge one move, commit occupancy/removals and objective provenance, award direct score once, resolve affected columns and use existing settlement/save flow. Update full-board legality and tutorial/input gates, then add typed pooled popups in the existing HUD; do not depend on visuals for scoring.
3. **Guard tooling and verify as one feature batch.** Dependency: activation and UI wired. Reject unsupported Stadium definitions/snapshots in simulation entry paths, including start-grid, ordered, and positive-weight sources. Add focused `Assets/Editor/Tests/StadiumGameplayTests.cs` plus relevant authoring, persistence, score feedback and tooling fixtures. Compile, run one consolidated isolated pass and stop for review. Do not invoke real Test This Level, reset progress, run published-level Monte Carlo, build a device app, or deploy.

# Verification & Testing
- Center, edge, corner and rectangular boards: union/deduplication, diagonals, distant cells behind blockers, exact 50 per direct target, zero-target activation, immunity of other Stadiums and both unbreakable kinds. Assert that multi-hit breakables increment finite and target objectives once, never generate duplicate score, and that only later normal cascades add their own awards.
- Starting grid, ordered and positive-weight queue placements; full-column rule; no merging or auto-trigger on landing/adjacent merges; direct tap leaves queue identity/index/provenance intact and spends one move once, including fast/double taps and touch plus emulated mouse. Check lookahead and tutorial semantics, modal/booster gating, full board with and without a legal Stadium, final-move win and final-move fail.
- Isolated old and new save round trips: saved Stadium/queue restores, consumed Stadium stays removed, score/objective counters and move count persist, old IDs and obstacle durability keep their meaning. Check missing/null/single/multiple art choices, fallback, visual preview handoff, and no gameplay RNG advancement.
- Validate per-cell tower vs. lot icons and +50, pooled reuse/reset, missing-art/UI bindings, edge clamping, busy portrait-board readability, and unchanged merge feedback. Prefer isolated runtime fixtures; if rendered/input/device coverage cannot safely be run, report it separately rather than claiming it passed.
- Verify the simulator refuses Stadium content without affecting existing synthetic captures or published level definitions; no Monte Carlo or automatic runs. Audit exact changed assets, clean compilation, published level/catalog order and level content unchanged, no unintended scene/prefab changes, no package/settings/backend/wallet/cloud changes or real player-save writes.

---

# Stadium Rework — Upgrade Towers, Destroy Breakables
This revision supersedes the old tower removal/direct tower scoring and combined-footprint descriptions. The existing implementation, not the original feature proposal, is the baseline for unchanged behavior.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: A tap consumes a Stadium to upgrade towers and clear breakables. Upgrades and the space opened by the blast can set off ordinary merges.
- Players: Single-player; shared board code, no changes to Endless generation.
- Inspiration / Reference Games: Existing City Blocks Stadium and merge mechanics; no new reference game.
- Tone / Art Direction: Existing colorful 2.5D urban puzzle, unchanged.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait, 1080×1920 design reference; unchanged.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- Tap a settled Stadium to spend one move and consume it, without using the queued piece. Direct effects use exactly the prefab's existing Row, Column, or Eight Neighbors pattern, not a union. Snapshot eligible occupied board cells once. Other Stadiums and both unbreakable kinds are immune to the direct effect. Existing gravity can still move them; another Stadium never activates as collateral.
- Each affected numbered tower stays in its cell for the direct effect and gains exactly one tier simultaneously with all other targeted towers. Use existing level/art behavior and report the new high through existing tracking so a direct upgrade can meet Reach Tower. Do not grant points for direct upgrades. Guard integer overflow without imposing an art-prefab cap.
- Destroy every targeted breakable outright regardless of remaining hits. Record its removal/provenance once and award 50 direct points once via the Stadium score path, subject to existing saturation. There is no direct adjacency damage beyond selected cells and no award for the Stadium itself. Empty activation still consumes it and costs a move.
- User chose immediate ordinary merge checks for upgraded towers, including those that stay in place. Once gravity and movement permit, upgraded and falling towers use the existing merge scheduler; normal merges can reach outside the direct footprint, with ordinary combo scoring and breakable damage. No board-wide passive merge scan or change to ordinary merge arbitration. This keeps the direct rule readable while rewarding setup for cascades.

## Controls and Input Methods
- Keep Legacy Input Manager and current board-cell tap routing, full-board Stadium legality, tutorial/modal/move gates, Look Ahead turn bookkeeping, queue and single-action lock. Keep objective, win/loss and save evaluation after resolution.

# UI
```text
Direct:  [Tower 3 → Tower 4] [Stadium → empty] [Breakable → empty, +50]
Then:    Existing gravity/merge animation and merge score popups, if earned
```
- Reuse the tower badge/art refresh to show +1 tier and the existing breakable icon/+50 feedback. No tower +50 popup, new upgrade popup, HUD redesign, or change to the Stadium pattern badge. Keep ordinary popup pooling and merge feedback unchanged.

# Key Asset & Context
- `Assets/Scripts/Gameplay/GridController.Stadium.cs`: current `ClearStadium` removes both types within one prefab-selected pattern, calls `RecordObstacleRemoval(... awardScore: false, notify: false)` for lots, then resolves affected columns. Replace its effect/result with an upgrade-and-destroy transaction and breakable award positions; preserve movement and obstacle-progress integration.
- `Assets/Scripts/Gameplay/GameController.Stadium.cs`: `CommitStadiumMove` already owns input gates, move count, combo reset and settlement; currently awards the same points to all returned targets. Restrict direct awards to breakables; reuse `GameController.IncrementLevel` for highest tracking without changing Level Up booster behavior.
- `TowerController.cs` and `GridController.cs`: existing update refreshes changed tower art, checks drops before ordinary merges, and enforces movement/ownership gates. Reuse the existing flags and resolution path; only consider a narrow change outside the Stadium partials if a fixture proves a Stadium upgrade request is lost during gravity.
- `Assets/Scripts/UI/ScoreFeedbackController.cs` and `MergeScorePopup.cs`: existing typed feedback can display breakable-only awards without scene or prefab rewiring. Preserve serialized compatibility and ordinary popups. `Assets/Editor/Tests/StadiumGameplayTests.cs` encodes prior tower deletion and scoring expectations and is the primary test edit. Reuse isolated runtime/parity test conventions where applicable; simulator already rejects Stadium content and will continue to do so.
- Dependency impact: read-only AssetDatabase reverse lookup found `StadiumCell.prefab` referenced by `Level025.asset` and `BoardPieceCatalog.asset`; its gameplay changes through code only. Score feedback is referenced by `LevelRulesUI.prefab` and `EndlessMode.unity`. No authored level, catalog, art, prefab, scene, settings, save schema or backend edits intended.

# Implementation Steps
1. **Commit the direct effects together.** Dependencies: review approval and refresh of exact source/asset consumers. In GridController.Stadium, snapshot targets from the current pattern before changing occupancy or levels. Consume the source, keep and upgrade valid towers, remove matched breakables through existing bookkeeping without a duplicate generic score award, then mark upgraded towers for ordinary merge checks and resolve columns affected by support removal. Apply all upgrades before any merge can observe them. Refresh highest-level tracking and notify obstacle progress coherently.
2. **Keep the action lifecycle and feedback aligned.** Dependency: direct transaction. In GameController.Stadium, keep the current gates and one-move lifecycle, award 50 only at each breakable's original location using existing score/popup flow, and let existing settlement run through all pending gravity/merge work before objective/save evaluation. Preserve the Stadium move, queue, pattern and visual wiring.
3. **Run a consolidated feature verification and stop for review.** Dependencies: both edits complete. Update StadiumGameplayTests for new direct outcomes, add isolated cascade and objective checks, and run focused ordinary merge/removal/scoring regressions. Check compilation and scoped diff. If runtime fixture prerequisites are unmet, disclose which timing/UI checks remain unverified instead of starting a live scene or changing service guards.

# Verification & Testing
- Row/column/eight-neighbor on rectangular boards, center/edge/corner and distant targets behind blockers: each selected tower gets +1 and remains present before settlement; disjoint cells and immune obstacles receive no direct effect. Other Stadiums cannot chain-activate. Multi-hit breakable is destroyed and recorded once, +50 once. Tower-only and zero-target actions award no direct score; verify mixed blasts, saturation and pooled feedback.
- Deterministic fixture for non-falling `3 → 4` next to an unaffected `4`: immediate eligibility under ordinary rules and one ordinary merge award, with normal collateral damage. Fixture for adjacent affected equal towers verifies simultaneous upgrades before any matching. Gravity fixture tests upgraded and untouched falling towers, no early merge/lost request, normal scoring and breakable damage beyond the direct footprint only through a merge.
- One move consumed, queue identity/position unchanged, repeat tap rejected; preserve full-board availability and last-move win/fail order. Direct Reach Tower and clear-breakable progress count correctly. Settled save/restore retains upgraded tower tiers and score/removal counters without resurrecting the Stadium or requiring schema changes.
- Stadium simulator rejection was out of scope for this historical gameplay rework. The following editor-only extension replaces that rejection. No published-level Monte Carlo, test tool that changes live progress, settings changes, real player-save writes, build or deployment. Use synthetic fixtures and report any unperformed manual portrait/animation verification separately.

# Stadium Support for the Level Playtesting Bot and Monte Carlo Simulator

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Bring Stadium puzzles into the same editor-only numeric playtesting loop as other levels. The bot can choose where to place a queued Stadium and whether to activate a placed Stadium now or set up a better activation later.
- Players: Single-player game; automated editor playtester.
- Inspiration / Reference Games: Existing City Blocks merge puzzles and Stadium rules; no new reference game.
- Tone / Art Direction: Existing 2.5D urban game and numeric editor replay; no art changes.
- Target Platform: iOS game, Unity 6000.4.5f1; simulator runs in the Unity Editor only.
- Screen Orientation / Resolution: Existing portrait 1080×1920 design reference; simulator keeps its resizable editor window.
- Render Pipeline: URP-HighFidelity unchanged; numeric evaluation does not render the gameplay board.

# Game Mechanics
## Core Gameplay Loop
- Capture the authored board/queue/pool and each Stadium prefab's actual target pattern. Use ordinary obstacle placement and gravity for Stadiums. They can drop when support disappears, remain at the bottom, do not merge and never chain-activate.
- At each settled board, consider both a legal placement and each legal on-board Stadium activation. Activation consumes the source and one board move (even with no targets); it ticks Look Ahead even though it does not pop the queue, advance its ordered cursor or draw a new piece. Ordinary settlement may still append a falling-obstacle replacement where the real game would. Queued Stadiums cannot be activated until placed.
- Match current shipped-path source, not the historical feature wording: apply only the selected Row, Column, or eight-neighbor footprint from `BoardObstacle.StadiumTargetsOffset`. Snapshot all targets first; towers gain one tier simultaneously (guard `int.MaxValue`), update highest tower and receive no direct score. Each targeted breakable takes **one durability hit**, not guaranteed destruction; award +50 and removal credit only for a final hit. Other Stadiums and both unbreakable kinds take no direct effect. Upgraded and falling towers then use ordinary merges, combo score and collateral damage, including beyond the direct footprint.
- Evaluate objectives after settlement with the current runtime win/failure priority. A non-exhausted board with no legal queue placement is not board-full if an on-board Stadium can activate. With zero moves, Stadiums no longer prevent board-full; allow a virtual continue only when the runtime-equivalent failure is moves-limit.
- Keep the existing objective-first bounded search. Prefer moves that improve chances of meeting all goals, not activation simply for spectacle or immediate score. Search counts Place and ActivateStadium against board-move depth, not booster depth. Activation is a deterministic branch with respect to queue draws; expiring Look Ahead hides the third preview without revealing anything new. Keep the existing imperfect-information model for unknown future pieces. Verify wait-vs-tap choices on tiny boards, not a claim of optimal play on all levels.

## Controls and Input Methods
- Active legacy input is unchanged. Editor actions are numeric (column, row); the runtime touch path and tutorial gates are not rewired. Continue using `CityBlocks/Level Testing/Difficulty Simulator`, one explicitly selected level and an explicit Run press. No new settings toggle or catalog runner.

# UI
Keep the current editor window and replay layout. Adjust only the labels/legend needed to understand Stadium actions and move counts; no new in-game UI.
```text
Selected level [one asset]   Search horizon [board moves]   [Run]
Result: 8 moves = 6 placements + 2 Stadium activations
Replay board/queue: S-R row | S-C column | S-N neighbors
Step: Activate Stadium (column, row) — costs 1 move; uses no power-up
```

# Key Asset & Context
- `Assets/Scripts/Gameplay/{GameController.Stadium,GameController.Prefabs,GridController.Stadium,GridController,BoardObstacle.Stadium,BoardObstacle,LevelSession}.cs`: runtime sources of truth; read-only. Reuse existing public pattern matcher and removal score constant. The three `Assets/Prefabs/Obstacles/StadiumCell*.prefab` variants and `Assets/Resources/BoardPieceCatalog.asset` are data sources only.
- `Assets/Editor/LevelSimulation/{LevelSimulationDefinition,LevelSimulationState,LevelSimulationEngine}.cs`: immutable pattern data, provenance/fingerprints/cache keys, action enum, legal targeting and gravity/settlement. `LevelBotPolicy.cs` and `LevelSearchBot.cs`: observations, candidate generation, emergency policy, turn-depth bookkeeping, objective scoring and explanations.
- `Assets/Editor/LevelSimulation/{LevelSimulationBatchRunner,LevelSimulationReplay,LevelSimulationReport}.cs` and `Assets/Editor/LevelDifficultySimulatorWindow.cs`: move ledgers/caps, JSON/CSV/trace validation and editor labels. `Assets/Editor/LevelCalibrationBridge.cs` is a consumer; check progress/report assumptions but do not expand its authorization or run it. C# references and editor asset dependency inspection identify no need to edit scenes, prefabs, packages or services.
- Tests: `Assets/Editor/Tests/{StadiumGameplayTests,LevelSimulationEngineTests,LevelSimulationRuntimeParityTests,LevelSearchBotTests,LevelSimulationBatchTests,LevelDifficultyWindowTests}.cs`; reuse the existing synthetic isolation launcher. Replace assertions that deliberately expect Stadium capture rejection; preserve unrelated runtime assertions.
- Approach: Extend the existing numeric engine and prove parity with the gameplay harness. It keeps search fast and isolated, with a maintenance cost when runtime rules change. Driving live GameObjects for every search branch would reuse the live resolver but run animations/lifecycle and be too costly for current batches; sharing a new resolver would reduce duplication but change runtime code and risk existing levels. Neither is needed for this extension; if parity reveals a necessary runtime change, stop for revised approval.

# Implementation Steps
1. **Implement numeric Stadiums and verify gameplay parity.** Dependency: approval. In Definition/State, capture and validate the prefab pattern for starting/ordered/weighted/fallback pieces, include it in identity conflict checks, fingerprints and search keys (including a variant visible only in the current queue). Append `ActivateStadium` without renumbering booster actions. In Engine, add placement/activation legality, atomic target resolution, one-hit durability and removal credit, highest level, move and visibility updates. Track actual placements and activations separately; total board moves is their sum. Include Stadiums in every relevant gravity check, including the settle-between-merge gate; they stay distinct from falling unbreakables and must not trigger exit/replacement themselves. Extend engine/runtime fixtures and compare runtime `TotalMoves` with total board moves; resolve test prefabs by variant, not just kind/durability. Compile and do one consolidated parity/engine pass, then review before the next batch. A mismatch blocks the bot/results claim.
2. **Wire search, batches, replay and reports end to end.** Dependency: Step 1 parity and review. In Policy/Search, enumerate taps for all policies (including no-power-ups), consider safe taps in emergency gating, use exact settled effects and correct observation/queue handling, and show an activation-specific reason. In BatchRunner, debit a finite move bank on both action types, leave the placement heatmap and existing placement cap specifically about actual placements, and account for taps in the safety action bound with a finite, overflow-safe allowance (at most one activation per starting or placed Stadium). In Replay/Report, serialize the pattern, target coordinates, source piece identity and separate counters; verify target/identity, move ledger, score and hashes during import/replay. Persist the non-falling fallback if needed to reconstruct a captured Stadium source. Continue reporting actual placements distinctly; successful-run move statistics count both placements and taps. Version changed formats/semantics and follow the existing version policy: unsupported old archives get a clear version error and are never overwritten or silently reinterpreted. Make the minimal replay legend/label changes in the window. Compile and run one consolidated synthetic search/batch/replay/window regression pass, then review.

# Verification & Testing
- Capture all three prefab variants in board, ordered and positive-weight random sources; cover zero-weight entries and non-falling fallback without fabricating a draw. Validate pattern-sensitive fingerprints, same-ID conflicts, and queue/board distinctions in belief keys. Confirm the next generated piece stays identical after a tap, except for an actual runtime-rule replacement append.
- Compare numeric and isolated real runtime settlement: row/column/eight-neighbor at edges and center, B1 vs multi-hit breakable and provenance, simultaneous tower upgrades, stationary/off-footprint merges, gravity-triggered collateral damage, a Stadium falling after support removal without activating, and both unbreakable types interacting with gravity. Cover empty activation, repeat/invalid/off-board taps, score saturation, highest-tower objectives, full board with a legal tap, exhausted full board, unlimited and one-move wins/losses, and Look Ahead expiry. Compare settled board, score, highest tier, durability, removals, queue identity/cursor/visibility, move counters and objective/failure outcome. Use existing isolation; if launcher prerequisites are unmet, report the blocked runtime checks without changing project settings or starting a live scene.
- Search: tiny reference fixtures where (a) immediate activation is the only win, (b) placing a piece before activating wins but tapping now loses or scores less on an unfinished objective, (c) the best of two Stadium targets differs, and (d) one must first place a queued Stadium. Recheck all policy modes, no hidden-queue leakage, bounded/cancellable search and deterministic repeated decisions. No claim of global optimality.
- Synthetic batches: round-trip seeded traces with mixed placements/taps and virtual moves from boosters/continues; verify actual placements, activations, total moves, heat map, placement and action caps, score, and replay hashes. Reject corrupt pattern/target/totals and incompatible archives clearly. Re-run existing non-Stadium engine/search/batch/replay regressions. No published-level runs, automatic pilots, settings or player-save writes, builds, or deployment.

---

# Parking Structure — Stadium-Only Breakable Extension

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Add a fixed Parking Structure that occupies a board cell until a Stadium hits it directly. Players plan around the obstacle and use the correct Stadium footprint to open the space and advance breakable objectives.
- Players: Single-player campaign; no Endless generation change.
- Inspiration / Reference Games: Existing City Blocks parking lots and Stadiums.
- Tone / Art Direction: Colorful 2.5D city; a compact multi-deck garage with a readable silhouette distinct from the flat lots and steel blockers.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait, 1080×1920 design reference.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- User selected starting grid only and inclusion in the existing Clear All Breakables objective. Parking Structures are fixed supports; no ordered queue entries, weighted entries (even at zero weight), automatic fallback spawns, or placement in existing levels.
- One direct hit from the activated Stadium's own Row, Column, or Eight Neighbors footprint removes a Parking Structure. It does not move when unsupported and is not treated as a fixed-unbreakable exit trigger for falling obstacles. Adjacent merges, including Stadium-triggered cascades outside the direct footprint, cannot damage it. Delete and Level Up cannot target it; keep all ordinary parking-lot and Stadium rules unchanged, including one durability hit per direct blast on an ordinary lot.
- A destroyed Parking Structure gives the existing +50 Stadium breakable award once, subject to the existing score cap, and increments breakables-removed progress once. A finite Clear All Breakables objective includes each authored Parking Structure in its required total and occurrence checks. An explicit target counts each destruction once like any other breakable; it may be met by ordinary lots if those alone meet the target. Gravity and ordinary merges resolve after the blast, using existing scoring and save/objective timing.

## Controls and Input Methods
- No new taps or input changes. Use the existing Stadium activation and Legacy Input Manager. A Garage cell is not an activation target and does not change the normal column-tap rules.

# UI
```text
LevelDefinition → Starting Grid: [Parking Structure]   Queue: not eligible
Board: [flat Parking Lot] [multi-deck Parking Structure] [Stadium]
On direct hit: existing Stadium strike and breakable +50 feedback
```
- Use the existing level Inspector prefab picker/type cues and the existing breakable objective row and feedback. No new HUD, badge, tutorial or objective type. Make the prefab name and visual distinct; confirm visibility with the existing board camera and scale.

# Key Asset & Context
- New `Assets/Prefabs/Obstacles/ParkingStructure.prefab`, root `BoardObstacle` and `BoardPieceDefinition`, with a unique stable ID such as `parking-structure`. Make its one-cell garage visual from existing project materials and simple deck geometry; no collider that intercepts board taps, no inherited random parking-lot tiles/cars or hit pips, and no edits to imported art or existing obstacle prefabs. Add only the reference in `Assets/Resources/BoardPieceCatalog.asset`.
- `Assets/Scripts/Gameplay/{BoardPieceDefinition,LevelDefinition,LevelDefinition.Prefabs,BoardObstacle,GridController.Stadium,GridController.ObstacleRules,GridController.Prefabs,PrefabRunPersistence,LevelSession.Objectives}.cs` and `Assets/Editor/LevelDefinitionEditor.Prefabs.cs`: append distinct kinds without renumbering; distinguish breakable objective membership from merge damage and from queue eligibility. Current objective code uses exact-kind totals/provenance and remaining obstacles; update all three, not just the progress counter. Preserve the legacy format and use existing prefab ID/type/provenance in run records. Check generic catalog builder and queue diagnostics for contradictory fixed-only wording.
- Dependency inspection found the shared catalog and `LevelDefinition` used by 35 level assets; `BreakableCell.prefab` and Stadium assets also have existing authored-level/scene dependents. Keep changes additive, leave these levels and existing prefabs untouched, and refresh dependency/consumer checks against the final edit set before implementation.
- `Assets/Editor/LevelSimulation/{LevelSimulationDefinition,LevelSimulationEngine}.cs` and existing replay/state/legend consumers: mirror only the new fixed, Stadium-only target behavior and objective accounting; retain typed identities in captures/replays and existing unchanged-level replay semantics. Primary fixtures: `Assets/Editor/Tests/{StadiumGameplayTests,LevelDefinitionPrefabTests,LevelSimulationEngineTests,LevelSimulationRuntimeParityTests}.cs` and relevant existing save/replay harnesses.

# Implementation Steps
1. **Prefab, authoring and identity.** Dependencies: approval and refreshed impact audit. Append `ParkingStructure` to `BoardPieceKind` and `BoardObstacleType`. Configure the prefab and catalog, map the prefab kind explicitly on board load/save, and avoid resurrecting legitimately destroyed structures on resume. Validate that this is starting-grid-only in prefab authoring, ordered/weighted validation, queue restoration and runtime placement. Keep it out of automatic fallback and legacy obstacle conversion; retain existing IDs and record layout.
2. **Explicit Stadium interaction and shared progress.** Dependency: Step 1. Add an explicit Stadium direct-hit path in `BoardObstacle`/`GridController.Stadium`: ordinary lots still take their current one hit, Parking Structures are removed in a single direct hit, and ordinary merge `Damage()` remains unable to remove them. Route both through existing award, removal, and settlement flow without double score or stale occupancy. Share or consistently apply the breakable objective group predicate in required totals, remaining count, required IDs, progress counters and Inspector target computation. Keep generic fixed-unbreakable behavior, Stadium tower upgrades, cascade rules, move accounting and queue behavior unchanged.
3. **Simulator parity and a consolidated verification pass.** Dependencies: Steps 1–2. Accept Parking Structures only on the starting grid in numeric capture and replay validation; keep them fixed and merge-immune. Include them in Stadium targeting and breakable objective accounting, with the same score and provenance. Check replay capture and display for the new kind; no bot or UI redesign. Execute Steps 1–3 as one feature batch, compile, run focused synthetic tests once, then stop for review. If isolated runtime testing is blocked, report what was not verified rather than starting a live scene or changing project settings/service guards.

# Verification & Testing
- Use synthetic row, column and eight-neighbor boards to distinguish in-footprint from off-footprint targets, including edges and two structures hit at once. Verify direct destruction, one +50 award and one progress occurrence per structure, no repeat awards, unchanged one-hit damage on durable lots, and no collateral activation of other Stadiums.
- Verify a structure is fixed when unsupported, supports towers, survives ordinary adjacent/full-column merges, survives an off-footprint merge caused by a Stadium and is immune to Delete/Level Up. When it is removed, check that newly unsupported towers can fall and merge with normal scoring and ordinary lot damage.
- Verify board-only validation (ordered and weighted, including zero weight), existing queue and fallback behavior, finite and explicit-target objectives with mixed lots, save/restore before and after destruction, rejection of invalid prefab IDs/type mismatches, and compatibility with legacy and existing ordinary saves.
- Compare live isolated and numeric settlement, score, breakable progress and objective result; validate capture/replay round trips and regress unchanged Stadium and non-Stadium fixtures. Inspect the prefab silhouette/footprint and existing feedback in an isolated portrait setup if available. No campaign asset edits, published-level simulations, settings, backend changes, real player-save writes, builds or deployments.

---

# Parking Structure — Durability Tiers and Matching Lot Badge

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Give stacked Parking Structures the same readable durability UI as flat breakable lots, with one-, two-, and three-hit versions that lose parked cars as Stadiums damage them.
- Players: Single-player campaign; no Endless generation change.
- Inspiration / Reference Games: Existing City Blocks breakable parking lots and Stadium puzzles.
- Tone / Art Direction: Existing colorful 2.5D city. Keep the three randomized existing parking lot decks at 0.2 local units apart and use the exact existing lot badge artwork.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait, 1080×1920 design reference.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- This revision supersedes the previous one-hit-only/no-badge implementation. Keep all tiers starting-grid-only, fixed, and immune to ordinary merges, Stadium-induced collateral merges, Delete and Level Up. Only a direct hit in a Stadium's selected footprint removes one durability, once per activation; ordinary turns do not remove cars. Continue using the existing activation and settlement flow without changing how Stadium moves or queue events are counted.
- User selected thinning cars on every deck rather than clearing a whole deck. Use the existing lot progression as the reference: full at 3, reduced at 2, sparse at 1, empty at 0. Use the existing occupancy rule per deck; verify each intermediate hit visibly removes cars on each authored deck under the current bay counts, and handle sparse future layouts sensibly. Choose each deck's car models and bay order once per spawn with cosmetic-only RNG; remove cars from that order without reshuffling or moving surviving cars. No deck is removed before the last hit. Reuse the existing car departure treatment where it works for stacked decks; departures are cosmetic and must not affect occupancy, taps, or settlement.
- Partial hits keep the cell occupied and award no score or objective progress. On the last hit, remove the entire structure, award the existing +50 Stadium score once, count one breakable removal, and let unsupported pieces fall and merge under existing rules.

## Controls and Input Methods
- No changes to Legacy Input Manager, board taps, boosters or Stadium activation controls.

# UI
```text
Direct Stadium hit: [3 remaining bars] → [2 bars] → [1 bar] → [cell cleared, +50]
Starting Grid: [ParkingStructure] [ParkingStructure2] [ParkingStructure3]
```
- Copy/reuse the flat lot's original world-space uGUI Canvas and badge hierarchy only, not the lot gameplay component or flat art. Preserve sprites, materials, colors, position/orientation relative to the cell, geometry, sorting, noninteractive settings, and image multipliers (1000 frame, 1600 inset, 4400 bars). Match the flat lot's runtime badge visibility for each remaining durability, including the last bar, rather than relying on prefab-time active flags. Check that the stack does not obscure the badge at the board camera angle. No HUD, menu, or ordinary lot prefab changes.

# Key Asset & Context
- `Assets/Prefabs/Obstacles/ParkingStructure.prefab` becomes the one-hit base; keep its GUID and `parking-structure` ID. Level035 already references it, so leave that level asset unchanged and retain its one-hit gameplay. Add `ParkingStructure2.prefab` and `ParkingStructure3.prefab` as variants with unique IDs (`parking-structure-2`, `parking-structure-3`). Append both in `Assets/Resources/BoardPieceCatalog.asset` and preserve all three through `Assets/Editor/BoardPiecePrefabSetup.cs` catalog rebuilds without dropping existing Stadium variants.
- `BreakableCell.prefab` and its 2/3-hit variants are read-only badge references. `BoardObstacle.cs` uses `_durabilityBadge` and `durabilityPips`; `BoardObstacle.ParkingCars.cs` already spawns 3 stacked lot layouts for structures and has flat-lot car count, spawning, and departure logic. Keep structure car state separate from merge previews.
- `BoardPieceDefinition.cs`, `BoardPieceCatalog.cs`, `GridController.Prefabs.cs`, `PrefabRunPersistence.cs`, and `GridController.Stadium.cs`: support 1–3 configured and saved structure hits without weakening lot validation, changing enum values, or introducing new queue eligibility. Old v1 structure records stored zero durability; normalize zero only for the original one-hit `parking-structure` ID to one remaining hit, never restore absent/destroyed pieces, and reject invalid or mismatched records for new variants.
- `Assets/Editor/LevelSimulation/{LevelSimulationDefinition,LevelSimulationEngine}.cs` and `Assets/Editor/LevelDifficultySimulatorWindow.cs`: numeric hit progression, durability-aware replay labels, and compatibility for pre-tier captures whose original structure has zero metadata durability. Keep old capture fingerprints intact at decode (interpret the original zero as one effective hit) or use the existing explicit replay-version rejection policy if compatibility cannot be achieved without changing recorded hashes. Do not silently reinterpret existing reports.
- Read-only dependency inspection found Level035 and the shared catalog referencing the existing structure; the flat-lot prefab and variants are broadly used. Before edits refresh exact dependency/consumer impact. Prefer copying just the authoritative Canvas over introducing a shared badge prefab now: this prevents changing existing lots, at the cost of a duplicate badge hierarchy on the structure base; both new variants inherit that single structure copy.

# Implementation Steps
1. **Author the three tiers and shared badge.** Dependency: approval and exact impact audit. Update the existing base and create its two variants; wire cloned Canvas/badge/pips to each through inheritance. Add IDs and durable catalog lookup that can distinguish the variants. Keep all current authoring/queue restrictions and existing references intact.
2. **Step down durability, cars and badge together.** Dependency: Step 1. Initialize cars and badge from actual remaining durability, including on resume. Apply a structure-specific hit only in the direct Stadium path; preserve the ordinary lot damage path. Keep the same stack layouts, select and order parking slots per deck once, and remove only surplus cars on a hit. Synchronize badge on hit, no synthetic UI clicks. Persist remaining hits and handle original zero-valued save records narrowly. Preserve score, objective and gravity timing on final removal.
3. **Update simulator and verify as one feature batch.** Dependencies: Steps 1–2. Mirror tier durability and Stadium-only damage, replays and remaining-hit labels. Extend existing synthetic engine/authoring/controller tests; verify in isolated preview where practical. Compile, run one consolidated pass, and stop for review. Use the existing isolated Play Mode harness only if its prerequisites are enabled; no settings changes to force it.

# Verification & Testing
- Compare each structure tier's world-space badge configuration to the equivalent lot, including active bars at initialization and after hits, retained non-raycast settings and matching portrait-board presentation. Verify three decks at 0.2 spacing, car clearance, and no re-randomization of survivors or changes to gameplay RNG. Check all decks lose cars on each hit under current authored layouts.
- Verify base destroys in one hit, tier two in two, tier three in three. A partial hit still supports towers and adds no points or removal credit. The final hit scores once, advances the objective once and triggers normal gravity/cascade. Off-footprint structures and other Stadiums are unaffected, ordinary adjacent merges and power-ups cannot remove cars or alter the badge, and flat lot behavior is unchanged.
- Verify saved hit counts and badge/car restoration at each tier, legacy zero normalization for the one-hit ID only, removed structures not resurrected, catalog rebuild preservation, and ordered/weighted rejection for every tier. Check numeric engine parity and legacy replay handling using synthetic fixtures only. No authored level edits, published-level runs, service activity, builds, or deployments.

---

# Playtest Bot — Current Gameplay Parity Refresh

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Keep the editor-only difficulty bot aligned with current drop-and-merge gameplay so it can plan around Stadiums and multi-hit Parking Structures and report trustworthy results.
- Players: Single-player campaign; automated editor playtester.
- Inspiration / Reference Games: The current City Blocks implementation, not historical proposal wording.
- Tone / Art Direction: Existing colorful urban puzzle; unchanged.
- Target Platform: iOS game, Unity 6000.4.5f1; bot runs in the Unity Editor only.
- Screen Orientation / Resolution: Existing portrait game presentation; resizable editor window unchanged.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- Start with what already works: capture knows Stadium patterns and Parking Structure durability, and the numeric engine already applies direct hits to both structure and lot types. Extend and test this implementation rather than re-adding either piece or changing the game.
- A settled Stadium tap consumes the Stadium but **no placement, move, Look Ahead turn, queue entry, or booster**. It uses just its prefab's row, column, or eight-neighbor footprint. Directly targeted towers gain one tier simultaneously and award no direct points. Eligible breakables take one hit; only final hits earn +50 and removal credit. Other Stadiums never activate as collateral. After the direct effect, upgraded or falling towers can trigger ordinary merges and collateral lot damage outside the footprint. Apply current runtime legality, including the moves-remaining gate and full-board handling.
- Parking Structures are fixed, board-only supports with 1–3 hits. Only direct Stadium hits lower durability. A partial hit keeps support and grants neither points nor objective credit; the final hit removes it and credits one breakable occurrence. Ordinary adjacent merges, Stadium-induced collateral merges, and tower boosters cannot damage structures. A structure is not a fixed-unbreakable exit trigger. Finite Clear All must include remaining structures; explicit-target objectives can be satisfied by any qualifying removals.
- Keep bounded visible-information search, with Stadium taps consuming one **search action** even though they're free in the game. Give partial structure damage a bounded planning signal for an unfinished breakable objective, below actual removal credit and never as a substitute for a win. Use real settlement and prefab geometry to compare tap now, save the Stadium, place one first, or choose another footprint. Do not favor spending an empty tap over a demonstrably stronger setup or give credit for future authored pieces the player cannot see.
- Reuse the numeric engine and independent runtime fixtures. This keeps batches fast and isolated; it requires explicit parity coverage when rules change. Running live GameObjects for every search branch is slower and introduces lifecycle effects; extracting a shared resolver would expand into player runtime code. Neither is needed for this maintenance pass.

## Controls and Input Methods
- Legacy Input Manager and runtime taps unchanged. Keep the current single-level selector and explicit Run in **CityBlocks / Level Testing / Difficulty Simulator**. No autorun, catalog sweep, or published-level test as part of this request.

# UI
- Keep the existing simulator and replay layout. Update only inaccurate copy; clarify that `P1`–`P3` are remaining structure hits and that search depth includes taps while game moves and placement heatmaps do not.
```text
Board: P3 = Parking Structure, 3 hits left | S-R / S-C / S-N
Replay step: Activate Stadium (column, row) — no move or booster spent
Summary: 6 moves used · 6 queue placements · 2 Stadium activations
```

# Key Asset & Context
- Runtime authority, read-only: `Assets/Scripts/Gameplay/{GameController.Stadium,GameController.Prefabs,GameController,GridController.Stadium,GridController.ObstacleRules,BoardObstacle,BoardPieceDefinition,LevelDefinition.Prefabs,LevelSession.Objectives}.cs`. The three Stadium and three Parking Structure prefab variants and `Assets/Resources/BoardPieceCatalog.asset` are read-only fixture inputs.
- `Assets/Editor/LevelSimulation/{LevelSimulationDefinition,LevelSimulationState,LevelSimulationEngine,LevelBotPolicy,LevelSearchBot}.cs`: capture, settle, derive objective/search states and model visible queues. Confirmed from source: `LevelBotPolicy.Met` checks only exact `Breakable` when scanning the remaining board for a finite clear goal. This disagrees with the numeric engine's shared breakable predicate and can declare a belief-state win if the count is high enough while a structure remains. The policy has no explicit partial-structure progress signal. `LevelSearchBot.Chances` also still samples positive falling weights as if eligible for ordinary refills; runtime excludes them and uses a catalog fallback when necessary.
- `Assets/Editor/LevelSimulation/{LevelSimulationBatchRunner,LevelSimulationReplay,LevelSimulationReport}.cs` and `Assets/Editor/LevelDifficultySimulatorWindow.cs`: inspect action classification, budgets, stats, hashes, archive version checks and minimal replay copy. `Assets/Editor/LevelCalibrationBridge.cs` is a read-only consumer, not a test launch path. Existing replay validates versions strictly; old captures are not silently replayed with changed logic.
- Tests: `Assets/Editor/Tests/{LevelSimulationEngineTests,LevelSimulationRuntimeParityTests,LevelSearchBotTests,LevelSimulationBatchTests,LevelDifficultyWindowTests,StadiumGameplayTests}.cs`. Existing numeric fixtures cover some tier and Stadium mechanics; search fixtures currently lack dedicated Stadium/Structure cases. MainMenu is clean; domain and scene reload are disabled. The existing isolated runtime launcher requires Domain Reload, so runtime Play Mode checks are blocked under current settings. Use isolated Edit Mode fixtures where possible and do not flip settings or bypass the launcher.

# Implementation Steps
1. **Pin current rules and audit drift.** Dependency: approval and refreshed exact file-impact checks. Review all current piece/objective enum cases against capture, engine transition, visible policy, and replay, emphasizing Stadium and falling queue/cascade changes. Add focused synthetic reproductions before adjusting behavior. Confirm placement-only move accounting, settlement/failure order, target provenance, and actual prefab IDs; preserve already-correct numeric transitions. Fix additional confirmed discrepancies on these editor paths only; report unrelated or runtime discrepancies separately.
2. **Close policy and queue gaps.** Dependency: targeted reproductions. In `LevelBotPolicy`, reuse the removal-kind predicate for finite remaining-board checks; preserve count/uncertainty for unseen finite occurrences and target-mode semantics. Add a bounded, monotonic partial-hit planning signal in the breakable-goal evaluation for visible structures; no fake score or completion. In `LevelSearchBot` and observation/definition code as needed, use the same known non-falling weights and deterministic fallback for chance/refill branches and emergency probes. Model visible falling pieces and rule-driven replacements separately from normal draws; don't expose hidden ordered entries, unpublished queue cursor, hidden third preview, or environment RNG to policy. Check look-ahead and tap branches for stable visibility and no fabricated draws. Keep cancellation, budgets and deterministic tie-breaking.
3. **Verify end to end in one reviewable batch.** Dependency: steps 1–2 complete. Review BatchRunner/Replay/Report and minimal window copy for placement-versus-activation labeling and ledger/cap correctness; change only what verification finds necessary. Version changed policy/search semantics and bump engine version only if transition rules change; keep existing explicit unsupported-version diagnostics and never rewrite historical reports. Compile, run the consolidated synthetic suite and protected-file/scene audit, then report results and stop for review. No production measurements are authorized.

# Verification & Testing
- **Stadium:** synthetic row, column and neighbors fixtures at edges and center; targeted towers upgrade simultaneously, stationary and falling towers can merge, direct-versus-collateral effects are separate, and other Stadiums never auto-fire. Verify legal full-board tap with moves remaining, rejection at zero moves or after consumption, Look Ahead unchanged, and queue/cursor/RNG unchanged except for an actual rule-driven falling replacement. Compare actual placements and activation counts separately.
- **Parking Structure:** all three current prefab IDs and remaining durability, partial hits with no score/progress/free space, final hit +50 and one removal/provenance record, release of supports and ensuing ordinary cascade. Off-footprint and ordinary merge/booster immunity, no falling exit from landing on a structure, mixed lots/structures and both finite/target objectives. Verify starting-grid-only capture and ordered/weighted rejection, including zero weights, plus legacy base-ID zero handling without changing historical fingerprints.
- **Bot decisions:** immediate tap wins; placing first or preserving a Stadium is better; queued Stadium must land before activation; two Stadiums with unequal footprints; two-/three-hit structures need multiple taps and the first partial hit ranks usefully; a still-standing structure cannot produce a finite-clear win. Cover all policy modes, hidden-information invariance, ordinary non-Stadium regressions, falling-only weighted fallback and mixed-weight refills, seeded repeatability, and bounded search/cancellation.
- **Batch/replay:** synthetic mixed-action runs verify unchanged placement cap semantics, move ledger, heatmap, tap source/coordinates, score, type/durability and hashes. Verify JSON/CSV reporting, corrupt trace rejection, and clear diagnostics for archives from unsupported versions.
- Use in-memory synthetic levels and existing isolated harnesses. Do not run published levels, `Test This Level`, reset progress, initialize services, spend resources, modify authored levels/scenes/prefabs/settings/packages, or build/deploy. Preserve the current scene/dirty state and player data. Report any unrun Play Mode parity separately from passed Edit Mode and numeric checks.

---

# Rezone — Current Implementation Proposal
Prior sections are historical context, not authorization to repeat previous work.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Color-coded districts start sealed; reaching a familiar objective opens the district and can set off new drops and merges. Only the main level objectives determine victory.
- Players: Single-player campaign; shared board code must leave Endless unchanged.
- Inspiration / Reference Games: Existing City Blocks objective cards and urban drop-and-merge gameplay.
- Tone / Art Direction: Existing colorful 2.5D city. Locked districts use genuinely monochromatic art and a readable in-board objective overlay.
- Target Platform: iOS, Unity 6000.4.5f1.
- Screen Orientation / Resolution: Existing portrait 1080 × 1920 design reference; no settings changes.
- Render Pipeline: URP-HighFidelity, unchanged.

# Game Mechanics
## Core Gameplay Loop
- Confirmed choices: count existing **level-wide totals**, make gates **optional for victory**, and treat locked cells as **solid barriers**. Plan drops in the accessible space, make progress toward the goal shown over a district, and watch the newly accessible cells settle normally. This makes the boundary readable while letting designers decide whether opening a district is strategically necessary.
- One unique opaque color means one zone and one `LevelObjective`, even if its cells are disconnected. Unpainted means no zone. Same-colored cells unlock atomically; different colors operate independently. Use the existing Reach Score, Reach Tower Level, Remove All Breakables, and Remove All Falling Unbreakables definitions, targets, grouping, and provenance. Reach Tower includes the existing historical starting high; removal targets count qualifying removals outside locked cells until those cells unlock. No separate progress reset, counters, rewards or move cost for gates.
- Locked cells keep their actual starting prefabs and occupancy, including empty cells. Nothing can place in, pass through, move, merge with, activate, upgrade, delete, damage, preview damage on, or force an exit from those cells. An empty locked cell supports pieces above it. A locked entry cell prevents column placement and cannot be bypassed by looking for another top row. A direct tap on a locked cell does not fall through to placement or spend a booster. Stadium direct footprints keep their current reach across the board but skip locked source/target cells as appropriate; this does not shield an unlocked target beyond a locked cell from a row/column blast. Locked obstacles remain real members of existing finite removal objectives; they are not credited as removed or treated as ordinary steel by falling-exit rules.
- First load applies the lock mask before initial gravity. At each normal stable boundary (including first setup, moves, Stadium/booster effects and resumed resolution), evaluate all still-locked objectives with the existing evaluator. Open all qualifying zones in one wave, refresh visuals, then settle affected columns. Use ordinary merge eligibility on newly opened boundaries: former locked pieces and unlocked towers with newly available neighbors may request a normal check; do not globally activate passive matches elsewhere. Repeat until no new gate opens, then run normal win/board-full/move-limit/save/UI handling. An open gate never closes. No synthetic placement, score, queue change, tutorial advance, Look Ahead tick or move charge from the unlock itself; normal cascades keep their effects. Preserve existing first-load victory policy and win-before-loss during resolved actions. A previously failed run stays in its normal failure/continue flow.
- Prefer a separate, queryable lock mask over fake occupants or reusing legacy availability: the existing availability checks can skip cells vertically, and fake pieces would distort saves, scoring and objective totals. The mask keeps authored prefabs visible, with a shared guard at board rule boundaries.

## Controls and Input Methods
- Keep existing Legacy Input Manager and tap-to-column targets. Keep board input locked through unlock settlement, and existing tutorial, booster, start/pause and failure gating intact. No new player controls.
- Author with a paint color/previous-color swatch and Eraser in the existing LevelDefinition Inspector. Use Undo/Redo and the same row/column ordering, dimensions and resize overlap rules as the starting grid. The paint layer does not overwrite starting prefabs.

# UI
```text
LevelDefinition — Starting Grid (unchanged)     Rezone Grid — same dimensions
                                                 [Paint color] [Existing swatches] [Erase]
                                                 r0  [Blue] [Blue] [ — ]
                                                 r1  [Blue] [ — ]  [Gold]
Rezone Objectives
  Blue · 3 cells    [Reach Score v]           [800]
  Gold · 1 cell     [Reach Tower Level v]     [Tower 6 prefab]

Board: blue-tinted district footprint + one panel over the zone
       [lock] Reach Score   350 / 800
       Gate opens: panel, cell wash and monochrome tint clear together.
```
- Auto-create one row per painted color and reuse it when that color is painted again. Use exact canonical RGB bytes, with a separate unpainted state. Persist a stable zone key independently of display/order; an explicit per-zone recolor changes all its painted cells without losing the objective, and cannot silently merge into another zone. Erasing the last cell removes the row with Undo preserving its goal. Use stable swatch/order plus cell count and diagnostics for unassigned goals, malformed grids, or duplicate/dangling references. Legacy absent layer reads as all unzoned without reserializing campaign assets.
- Treat the runtime modal as a **non-blocking, board-local overlay**: style and format it like an existing objective card, but do not add a full-screen input catcher or dismiss button. Cover the union of marked cell footprints (including empty cells), not the entire bounding rectangle. Show one objective panel per color, anchor over its largest connected component using the board camera and keep it legible in portrait; same-colored disconnected cells share that card and color. Apply deterministic spacing/offset for competing labels and preserve top-level modal/tutorial priority. Use an icon and objective text/progress in addition to hue; avoid relying on color alone. Use existing objective art and Image multiplier 8 for new panels; do not change board-piece badges or their original settings.
- Tint rendered children of each locked prefab (main art, nested visual variants, parking lots/decks/cars, and badge graphics/text) by mapping their original luminance/alpha to the authored hue. A simple base-color multiplier is not sufficient for multicolor textures. Prefer instance-local tint rendering with a compatible luminance shader/material path for actual renderer types and per-instance UI treatment. Audit material slots, transparency, nested variants and child creation before selecting implementation details. Preserve silhouettes and readability, restore original material/property/graphic state exactly on unlock, and never change shared materials, prefab assets or queue-preview colors. Keep the card itself in readable UI colors. Prove representative visuals in isolation before relying on the tint; no global post-process that recolors unrelated art or HUD.

# Key Asset & Context
- `Assets/Scripts/Gameplay/LevelDefinition.Prefabs.cs` and `Assets/Editor/LevelDefinitionEditor{,.Prefabs}.cs`: canonical prefab authoring and IMGUI; add narrowly scoped `.Rezone.cs` partials for authoring/data as useful. Extract shared `LevelObjective` field rendering/validation for reuse; do not restructure the level catalog, queue or normal goal ordering. Keep Rezone authoring on canonical prefab definitions.
- `Assets/Scripts/Gameplay/{GridController,GridController.Prefabs,GridController.ObstacleRules,GridController.Stadium,TowerController,GameController,GameController.Prefabs,GameController.Stadium}.cs`: audit entry-row and landing helpers, both tower/obstacle gravity, falling exits, direct taps/boosters, merge candidates and damage preview/commit, Stadium eligibility/effects and full-board legality. `IsAvailable` is a structural query and should not discard locked prefabs on load. `FindLandingRow` and falling gravity currently skip unavailable rows; explicitly stop at zone barriers without altering legacy behavior.
- `Assets/Scripts/Gameplay/{LevelSession,LevelSession.Objectives,LevelProgressData,PrefabRunPersistence}.cs`: initialize lock state from the active attempt before initial gravity, reuse `ObjectiveCurrent`, `ObjectiveTarget`, and `IsObjectiveMet`, and persist versioned unlocked zone keys in the local attempt. Current move resolution takes a board-full result from GameController; move that decision after the final unlock/cascade wave on zoned levels, without changing unzoned rule order. Verify the post-action paths for Stadium, power-ups, offline effect resume, continues and initial settlement. No cloud/reward/schema changes outside local active runs.
- `Assets/Scripts/UI/{ObjectiveCardUI,LevelRulesUI,Cell}.cs`, `Assets/Prefabs/UI/LevelRulesUI.prefab`: runtime uses uGUI and existing objective formatter/art. Reuse those bindings via a dedicated `RezoneOverlayUI` and zone presentation component/prefab under project-owned UI paths; wire only the needed campaign reference or spawn through existing campaign setup. Keep the common HUD and the shared Endless scene visually unchanged. Inspect direct dependents of any actual UI/shader asset before edit.
- Read-only dependency audit found 40 direct LevelDefinition assets, GridController serialized on the shared `EndlessMode.unity` and recovery scene, and both UI scripts used by `LevelRulesUI.prefab` and `EndlessMode.unity`. Preserve all authored level content, shared materials and recovery assets. Refresh the exact dependency and source-consumer checks before implementation.
- `Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs` and its capture/validation paths: explicitly reject nonempty Rezone definitions with a message that the bot does not model locks yet. This is a scope guard, not simulator support. Existing unzoned reports/rules stay unchanged; no published-level Monte Carlo or auto-run.

# Implementation Steps
1. **Build authoring, gameplay and persistence as one functional batch.** Dependencies: approval and refreshed asset/source impact audit. Add the optional dimensions-aligned grid, stable keys, swatch painting and automatic objective rows. Reuse existing validation, show actionable errors for missing goals/invalid entries, reject finite clear-all objectives that require removing a piece in the zone they open, and flag obvious unreachable removal counts, inter-zone dependencies and all-entry/initial-action deadlocks without claiming a general solvability proof. Add board lock queries, guard source and destination paths identified above and preserve loaded occupied cells. Wire the unlock/settle loop before full-board/win/save handling with an explicit completion bound (each wave opens at least one remaining gate). Save unlocked keys alongside the settled board; restore before spawning or gravity on resume, keep them across continues, reset on retry, and never infer them from occupied cells. Validate bad/unknown keys and incompatible goal/footprint changes with a clear incompatible-attempt diagnostic that preserves the run; cosmetic recolors should not break resume. Old unzoned saves work unchanged; if a legacy save predates a newly zoned layout, do not silently freeze a progressed board, reset progress or fabricate gate history. Add the simulator guard and synthetic authoring/runtime/save tests. Compile and run one consolidated functional pass, then review.
2. **Deliver the district visuals and verify the whole mechanic.** Dependencies: Step 1 functional pass and review. Create the zone overlay/presenter and test luminance tint on actual tower, breakable/deck, car, badge and Stadium renderer/UI types before wiring. Attach to correctly projected locked-cell footprints, bind the same goal/progress formatter, update without restyling the main HUD, and cleanly release per-instance visual state at unlock or teardown. Confirm the entry side, empty/irregular/disconnected zones, late-created art, overlapping labels and modal ordering. Compile, run one consolidated end-to-end synthetic verification and scoped diff check, then stop for review. Use existing service-isolated runtime prerequisites; if unavailable, report missing rendered/timing verification rather than starting the live scene or forcing settings changes.

# Verification & Testing
- Author on 3×3 and 7×7 rectangular cases: coordinate parity, resize overlap, same RGB reuses one row, distinct RGBs yield distinct rows, disconnected cells share one row, paint/recolor/erase/Undo/Redo/serialize, missing goals, known self-deadlocks, and untouched legacy assets.
- Exercise empty and occupied locks at entry, between open cells, and at row 0. Towers, queued obstacles, Stadiums and falling unbreakables cannot enter, cross, move or exit from protected cells. Test full-column special merges, merge owner/neighbor selection, damage preview and actual durability, Stadium source/footprint, both targeted boosters, and a locked cell tap with no move/inventory spend. No residual animation flag stalls settlement.
- Evaluate all existing objective types, including explicit/finite removal goals and qualifying starting towers. Test two zones opening together and a cascading unlock after freshly released gravity/merges. Check optional gates at victory, board-full deferral, win on final move, real board-full when no gate opens, and ammo/queue/tutorial/Look Ahead/counter invariants. Re-run unchanged Stadium, obstacle, tower, progression and Endless fixtures.
- Save/resume before and after an unlock; confirm keys are restored before board motion, no duplicate progress/feedback, correct after continue and retry, no real save writes from fixtures, and clear errors for changed/corrupt saved metadata. Unzoned legacy attempts remain unchanged.
- Verify true monochrome on multi-material/nested textured art, empty-cell coverage, crisp objective progress, no color/tint leak to adjacent cells, queue/shared UI or materials, intact restored materials and badge states, narrow portrait/asymmetric bounds and multiple zones. Use non-raycast overlays and verify that unlocked cells under the edge of a card still accept input. Audit all new assets and ensure no authored levels/catalog, settings/packages, backend, actual player saves, builds or deployments changed. No published-level simulation; use synthetic fixtures only, and confirm unsupported Rezone captures fail explicitly without changing existing simulator results.

---

# Rezone — Monte Carlo and playtest AI support
This editor-only extension replaces the historical simulator rejection of zoned levels. It does not reopen runtime Rezone presentation or level-authoring work.

# Project Overview
- Game Title: City Blocks.
- High-Level Concept: Extend the existing seeded Difficulty Simulator so its numeric engine and playtest bot can plan and settle real Rezone rules, then replay the resulting board states.
- Players: Single-player campaign; automated editor playtester.
- Inspiration / Reference Games: Existing City Blocks Rezone gameplay and objective-first playtest bot.
- Tone / Art Direction: Existing world art and player HUD unchanged; use existing numeric replay with zone labels/swatches.
- Target Platform: iOS game; tools run only in Unity 6000.4.5f1 Editor.
- Screen Orientation / Resolution: Existing portrait game presentation; resizable tool window unchanged.
- Render Pipeline: URP-HighFidelity, unchanged. Numeric simulation does not render the game board.

# Game Mechanics
## Core Gameplay Loop
- User chose **gameplay parity only**: model zones in engine, bot and replay; keep Monte Carlo aggregate metrics and table unchanged. Keep single-level explicit Run, current seeds/options, virtual boosters/continues, and original-budget versus recovery reporting. No automatic published-level pilots or sweeps; this approval doesn't name a level to run.
- Snapshot the validated Rezone footprint, stable zone key, display swatch and existing objective semantics as immutable numeric data. Distinct zones remain distinct; disconnected cells with one key open together. A locked cell can be empty or occupied, still counts its real piece in level-wide removal accounting, and is solid for placement and gravity. Do not model it as a piece or ordinary steel. Reject locked entry rows, merge ownership and neighbors, damage and exits, targeted boosters and Stadium source/target interactions. Stadium row/column footprints still reach unlocked cells beyond locks. Preserve present-day runtime behavior (including falling replacement, free Stadium taps, score, and move bookkeeping), not older spec wording.
- Apply locks before initial gravity. At each runtime-equivalent settlement boundary, use the same level-wide score, historical highest tower and target/finite removal criteria. Snapshot all qualifying zones, open them atomically, mark the same boundary tower requests, settle gravity and ordinary merge/damage again, then evaluate the next wave. Stop after no unlocks (at most the number of zones). Match initial load's no-auto-win behavior and resolved-action win-before-loss order, including the all-entry-locked board-full case and locked Stadium availability. An unlock itself costs no placement, booster, move, Look Ahead turn, score, or RNG draw; normal consequences of settlement still count. Only main goals determine wins.
- Keep bounded numeric search, not a promise of optimal play. Supply only visible topology, active goals, progress and masks plus already-allowed queue information. Do not leak hidden entries, queue cursor, future RNG or hidden occurrence identities. Carry state through the belief/search engine: separate known visible remaining removals from uncertainty about hidden ordered occurrences; avoid reporting a finite gate as guaranteed open when its remaining requirement is unknown. Use a bounded, secondary value for gate progress and newly reachable space, prioritizing actual objective completion and avoiding optional-gate chasing. Reuse existing search budgets and seeded tie-breaking. Extending the numeric engine keeps Monte Carlo fast; executing GameObjects on every search branch would avoid duplicating some rules but introduces timing and lifecycle side effects. Use runtime controllers only as the differential oracle.

## Controls and Input Methods
- Keep the existing IMGUI Difficulty Simulator: one explicitly selected level, then Run; no automatic launches on selection, opening, import or replay. No gameplay input or Legacy Input Manager changes.

# UI
```text
Existing Difficulty Simulator → Replay
Board: [Z1 lock + 4] [Z1 lock + empty] [open 3]
Z1 (red) locked · Points 350 / 800
After a recorded action: Z1 opened → cascades → Z2 opened
Monte Carlo summary: existing win / moves / continue / booster metrics
```
- Distinguish lock state by marker/label as well as hue, keep underlying numeric piece/durability legible, and show progress for locked zones. Show ordered unlock waves, including initialization before action 1. No new aggregate zone diagnostics, chart, runtime HUD or art changes.

# Key Asset & Context
- `Assets/Scripts/Gameplay/GridController.Rezone.cs` opens qualifying zones as a wave and queues merge requests at opened boundaries. `LevelSession.Objectives.cs` evaluates goals only at the runtime settlement boundaries; read current `GridController*`, `TowerController`, `GameController*` and `LevelSession*` paths for legality and action/failure sequencing. These are read-only runtime authorities. If parity would require a runtime behavior fix, report it for separate approval.
- `Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs` currently rejects `HasRezoneData`. `LevelSimulationState.cs`, `LevelSimulationEngine.cs` own state/observation, transitions, gravity and outcome. `LevelBotPolicy.cs` and `LevelSearchBot.cs` derive beliefs and choose visible legal actions; both currently focus on main goals. `LevelSimulationReplay.cs` currently requires matching archive/engine versions and checks fingerprints. `LevelSimulationBatchRunner.cs`, `LevelSimulationReport.cs`, `Assets/Editor/LevelDifficultySimulatorWindow.cs` handle batches/reports/replay UI. Calibration remains an explicit single-level consumer.
- Inspect direct and source-code consumers before edits. Existing tests include `Assets/Editor/Tests/{RezoneGameplayTests,LevelSimulationEngineTests,LevelSimulationRuntimeParityTests,LevelSimulationParityLauncher,LevelSearchBotTests,LevelSimulationBatchTests,LevelDifficultyWindowTests}.cs`. Use in-memory fixtures and existing service isolation. No level asset, scene, prefab, player-save or package changes.

# Implementation Steps
1. **Capture zones and verify engine parity.** Dependencies: approval and refreshed impact audit. Add an optional immutable zone map and normalized goal records; validate coordinates/keys/typed goals without mutating authored assets. Include rule-affecting data in fingerprints and live lock state in clone/equality/cache hashes. Implement lock guards at every runtime-equivalent rule entry and bounded unlock waves in settlement, including initialization. Record ordered wave keys separately from actions and retain enough initial metadata for rewind. Replace the blanket capture rejection only once supported. Run one consolidated synthetic engine/runtime differential pass and review. If reload/isolation prerequisites block Play Mode, preserve settings, report the missing tests, and do not present zoned statistics as runtime-verified.
2. **Deliver bot, replay and Monte Carlo integration.** Dependencies: engine batch review; resolve known parity mismatches before treating results as trustworthy. Carry zone state and observable goals into belief reconstruction and search keys, then tune the bounded secondary gate value with deterministic fixtures. Serialize zone definitions, waves, and states needed for verification; validate corrupt footprint/key/wave data and state hashes. Version engine/search/replay as appropriate; preserve old unzoned archive playback only if the existing version dispatch supports it safely, otherwise produce an explicit version error and never overwrite archives. Add replay indicators and unlock-wave text to the existing window. Keep batch statistics and single-level execution contract unchanged. Compile, run one consolidated synthetic end-to-end pass, and stop for review. No named published level is authorized to run by this request.

# Verification & Testing
- Test locked empty support, protected occupants at ground and entry, full-column merges, falling/steel exits, direct and collateral Stadium/booster effects, and real board-full versus an opening that creates space. Compare the settled board, scores/highest tower, durability, removal provenance, queue and move counters, zone states and outcome against isolated runtime fixtures.
- Exercise all four goal types, explicit and finite removals, initial qualifying tower, same-wave and cascade unlocks, multiple disconnected cells, transient progress, optional gates left closed at victory, final-move wins and continues. Verify no duplicate awards, free draws or placement counts from unlocking alone.
- Bot cases: use a gate when it enables the only winning line; leave an irrelevant optional zone locked; never return an illegal targeting action; hidden RNG/queue variations cannot change decisions under identical observations. Cover all existing policy modes, budget/cancel, and deterministic repeats.
- Round-trip captured zoned definitions, seeded synthetic batches and replay seek/rewind across initial and subsequent waves. Verify unchanged metric meaning and settings, supported or explicitly rejected older archives, malformed records, and no unzoned regression. Confirm no production progress, service calls, purchases, builds, deployment or published-level runs. Report any Play Mode parity checks that could not be run separately.
