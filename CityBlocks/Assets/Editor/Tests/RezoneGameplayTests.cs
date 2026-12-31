using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CityBlocks.LevelSimulation
{
    public static class RezoneGameplayTests
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

        public static string Run()
        {
            int checks = 0;
            void Check(bool pass, string reason)
            {
                if (!pass) throw new InvalidOperationException("Rezone: " + reason);
                checks++;
            }

            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            var root = new GameObject("Rezone isolated fixture");
            root.SetActive(false);
            var random = UnityEngine.Random.state;
            try
            {
                var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
                var board = new List<PrefabGridRow>();
                for (int row = 0; row < 4; row++) board.Add(new PrefabGridRow(3));
                definition.columns = 3;
                definition.rows = 4;
                definition.ConfigurePrefabData(catalog, board, new List<PrefabQueueEntry>(),
                    new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = catalog.FindTower(1) } },
                    new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 100 } });
                const int blue = 0x315ba1, gold = 0xcd903d, red = 0xb63737;
                Check(definition.IsValid(out _) && !definition.HasRezoneData, "legacy prefab definition starts unzoned");
                Check(definition.PaintRezoneCell(0, 1, blue) && definition.PaintRezoneCell(1, 3, blue), "paint two separate cells");
                string blueKey = definition.RezoneKeyAt(0, 1);
                Check(blueKey == definition.RezoneKeyAt(1, 3) && definition.Rezones.Count == 1, "same RGB shares one key and row");
                Check(!definition.IsValid(out string invalid) && invalid.Contains("Rezone"), "new row needs a goal");
                definition.Rezones[0].Objective.target = 10;
                Check(definition.PaintRezoneCell(2, 0, gold) && definition.PaintRezoneCell(2, 3, red), "distinct colors create separate rows");
                definition.Rezones[1].Objective.target = 10;
                definition.Rezones[2].Objective.target = 90;
                Check(!definition.RecolorRezone(blueKey, gold), "recolor cannot merge goals");
                definition.ResizePrefabGrid(7, 7);
                Check(definition.RezoneKeyAt(1, 3) == blueKey && string.IsNullOrEmpty(definition.RezoneKeyAt(6, 6)), "resize preserves overlap");
                definition.ResizePrefabGrid(3, 4);
                Check(definition.IsValid(out _), "resized zone layout remains valid");
                var snapshot = LevelSimulationDefinition.CaptureSynthetic(definition);
                Check(snapshot.Zones.Count == 3 && snapshot.ZoneAt(0, 1) == snapshot.ZoneAt(1, 3), "synthetic capture preserves disconnected zone cells");
                var numeric = LevelSimulationEngine.Create(snapshot, 1);
                Check(!LevelSimulationEngine.CanPlace(numeric, 1) && LevelSimulationEngine.CanPlace(numeric, 0), "numeric lock blocks the same entry as the controller");
                Check(LevelSimulationEngine.Apply(numeric, new SimulationAction(SimulationActionKind.Place, 0)) &&
                    numeric.Board[0, 2] != null && numeric.Board[0, 0] == null, "numeric landing rests above the empty locked barrier");
                var clone = numeric.Clone();
                clone.OpenZones = 1;
                Check(!numeric.StateEquals(clone) && numeric.IsLocked(0, 1) && !clone.IsLocked(0, 1), "zone masks are independent and hashed");
                definition.PrefabGrid[0].cells[0] = catalog.FindTower(1);
                definition.PrefabGrid[0].cells[1] = catalog.FindTower(1);
                var openingGoal = definition.Rezones[0].Objective;
                openingGoal.type = LevelObjectiveType.ReachTowerLevel;
                openingGoal.towerPrefab = catalog.FindTower(1);
                var initial = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 1);
                Check(initial.OpenZones == 3 && initial.LastUnlockWaves.Count == 2 && initial.LastUnlockWaves[0] == 1 &&
                    initial.LastUnlockWaves[1] == 2 && initial.Score == 20 && initial.Placements == 0, "starting tower goal opens first, boundary merge opens a second zone without a move");
                Check(initial.Outcome == SimulationOutcome.Playing && initial.IsLocked(2, 3), "initial settlement does not auto-win or open an unmet zone");
                openingGoal.type = LevelObjectiveType.ReachScore;
                definition.PrefabGrid[0].cells[0] = catalog.FindTower(2);
                definition.PrefabGrid[0].cells[1] = catalog.FindTower(2);
                var paired = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 1);
                Check(LevelSimulationEngine.Apply(paired, new SimulationAction(SimulationActionKind.Place, 0)), "numeric accepts an open column beside two locked entries");
                Check(paired.IsLocked(1, 3) && paired.IsLocked(2, 3), "an ordinary placement need not open optional zones");
                definition.PaintRezoneCell(0, 3, red);
                var blocked = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 1);
                Check(blocked.Outcome == SimulationOutcome.BoardFull && blocked.Placements == 0, "all locked entries are board-full when no gate opens");
                definition.PaintRezoneCell(0, 3, null);
                definition.Rezones[1].Objective.type = LevelObjectiveType.ReachTowerLevel;
                definition.Rezones[1].Objective.towerPrefab = catalog.FindTower(2);
                openingGoal.type = LevelObjectiveType.ReachTowerLevel;
                openingGoal.towerPrefab = catalog.FindTower(2);
                var simultaneous = LevelSimulationEngine.Create(LevelSimulationDefinition.CaptureSynthetic(definition), 1);
                Check(simultaneous.LastUnlockWaves.Count == 1 && simultaneous.LastUnlockWaves[0] == 3 && simultaneous.Score == 30,
                    "all qualifying zones open in one wave before boundary settlement");
                openingGoal.type = LevelObjectiveType.ReachScore;
                definition.Rezones[1].Objective.type = LevelObjectiveType.ReachScore;
                definition.PrefabGrid[0].cells[0] = null;
                definition.PrefabGrid[0].cells[1] = null;

                var blockPrefab = catalog.FindObstacle(BoardPieceKind.Breakable, 1);
                definition.PrefabGrid[0].cells[2] = blockPrefab;
                var goldGoal = definition.Rezones[1].Objective;
                goldGoal.type = LevelObjectiveType.RemoveAllBreakables;
                Check(!definition.IsValid(out invalid) && invalid.Contains("same zone"), "finite self-deadlock rejected");
                goldGoal.useRemovalTarget = true;
                goldGoal.target = 1;
                Check(!definition.IsValid(out invalid) && invalid.Contains("same zone"), "explicit self-deadlock rejected");
                goldGoal.type = LevelObjectiveType.ReachScore;
                goldGoal.target = 10;
                goldGoal.useRemovalTarget = false;

                var run = new LevelRunData();
                Prepare(definition, run, false);
                var grid = root.AddComponent<GridController>();
                grid.Configure(definition);
                Call(grid, "BindRezoneRun", run);
                var towers = new GameObject[3, 5];
                var obstacles = new BoardObstacle[3, 5];
                typeof(GridController).GetField("grid", Instance).SetValue(grid, towers);
                typeof(GridController).GetField("obstacles", Instance).SetValue(grid, obstacles);
                Check(grid.IsAvailable(2, 0) && grid.IsRezoneLocked(2, 0), "lock is independent of structural availability");
                Check(grid.TopPlayableRow(1) == -1 && grid.TopPlayableRow(0) == 3, "locked entry does not skip to a lower row");
                Check(grid.FindLandingRow(0, 3) == 2 && grid.FindLandingRow(0, 1) == 1, "empty barrier stops crossing and its own piece cannot fall");
                var lot = (GameObject)PrefabUtility.InstantiatePrefab(blockPrefab, root.transform);
                var obstacle = lot.GetComponent<BoardObstacle>();
                obstacle.Initialize(BoardObstacleType.Breakable, 2, 0, 1, grid.WorldPosition(2, 0));
                obstacles[2, 0] = obstacle;
                Check(grid.DamageAdjacentBreakables(1, 0).Count == 0 && obstacle.Durability == 1, "ordinary merge damage cannot hit locked lot");
                var stadium = (GameObject)PrefabUtility.InstantiatePrefab(catalog.Resolve("stadium"), root.transform);
                var source = stadium.GetComponent<BoardObstacle>();
                source.Initialize(BoardObstacleType.Stadium, 2, 3, 0, grid.WorldPosition(2, 3));
                obstacles[2, 3] = source;
                grid.ResolveGravity(2);
                Check(!(bool)Call(grid, "HasStadium") && source.Row == 3, "locked Stadium cannot activate or fall");
                int notifications = 0;
                grid.RezoneChanged += () => notifications++;
                Check(!(bool)Call(grid, "OpenCompletedRezones", (Func<LevelObjective, bool>)(goal => goal.target <= 9)), "no premature unlock");
                Check((bool)Call(grid, "OpenCompletedRezones", (Func<LevelObjective, bool>)(goal => goal.target <= 10)), "two eligible zones open in one wave");
                Check(notifications == 1 && !grid.IsRezoneLocked(0, 1) && !grid.IsRezoneLocked(2, 0) && grid.IsRezoneLocked(2, 3), "atomic wave signals once and leaves other locks alone");
                Check(run.unlockedRezoneKeys.Count == 0, "unlock does not mutate old saved snapshot");
                Call(grid, "CaptureRezoneRun", run);
                Check(run.unlockedRezoneKeys.Count == 2, "settled snapshot stores both keys");
                var restored = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run));
                Check(definition.RecolorRezone(blueKey, 0x000000), "opaque black is a valid distinct color");
                Prepare(definition, restored, true);
                grid.Configure(definition);
                Call(grid, "BindRezoneRun", restored);
                Check(!grid.IsRezoneLocked(1, 3) && grid.IsRezoneLocked(2, 3), "resume restores mask; cosmetic recolor stays compatible");
                restored.unlockedRezoneKeys.Add(blueKey);
                Check(RejectsResume(definition, restored), "duplicate saved key rejected");
                Check(RejectsResume(definition, new LevelRunData()), "old attempt cannot acquire a new mask silently");
                definition.PaintRezoneCell(1, 3, null);
                Check(RejectsResume(definition, run), "changed footprint is incompatible");
                definition.PaintRezoneCell(0, 1, null);
                Check(definition.Rezones.Count == 2, "erase final cell removes exactly its goal row");
                return checks + " Rezone assertions passed";
            }
            finally
            {
                UnityEngine.Random.state = random;
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(definition);
            }
        }

        private static object Call(GridController grid, string name, params object[] args) =>
            typeof(GridController).GetMethod(name, Instance).Invoke(grid, args);

        private static void Prepare(LevelDefinition definition, LevelRunData run, bool resume) =>
            typeof(GridController).GetMethod("PrepareRezoneRun", Static).Invoke(null, new object[] { definition, run, resume });

        private static bool RejectsResume(LevelDefinition definition, LevelRunData run)
        {
            try { Prepare(definition, run, true); return false; }
            catch (TargetInvocationException error) { return error.InnerException is InvalidOperationException && error.InnerException.Message.Contains("not changed"); }
        }
    }
}
