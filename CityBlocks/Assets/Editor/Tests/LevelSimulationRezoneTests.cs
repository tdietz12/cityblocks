using System;
using Gameplay;
using UnityEngine;
using CityBlocks.LevelSimulation;

namespace CityBlocks.EditorTests
{
    public static class LevelSimulationRezoneTests
    {
        public static string Run()
        {
            int checks = 0;
            void Check(bool value, string label)
            { if (!value) throw new InvalidOperationException("Rezone simulation: " + label); checks++; }
            void Reject(Action action, string label)
            { try { action(); } catch (ArgumentException) { checks++; return; } throw new InvalidOperationException(label); }
            SimulationPiece Tower(int n) => new SimulationPiece("tower-" + n, BoardPieceKind.Tower, n);
            SimulationZone Zone(int index, LevelObjectiveType type, int target, params Vector2Int[] cells) =>
                new SimulationZone(index.ToString("X32"), index, new SimulationObjective(type, target), cells);
            var board = new SimulationPiece[3, 3];
            board[0, 0] = Tower(1);
            board[1, 0] = Tower(4);
            var zones = new[] {
                Zone(1, LevelObjectiveType.ReachTowerLevel, 4, new Vector2Int(2, 1)),
                Zone(2, LevelObjectiveType.ReachScore, 20, new Vector2Int(1, 0), new Vector2Int(1, 2)),
                Zone(3, LevelObjectiveType.ReachScore, 9999, new Vector2Int(2, 2)) };
            LevelSimulationDefinition Build(int hidden) => new LevelSimulationDefinition(0, 2, board,
                new[] { Tower(1), Tower(4), Tower(hidden) }, new[] { new SimulationWeight(Tower(9), 1) },
                new[] { new SimulationObjective(LevelObjectiveType.ReachTowerLevel, 5) }, zones: zones);
            var d = Build(7);
            var state = LevelSimulationEngine.Create(d, 7);
            Check(state.OpenZones == 1 && state.IsLocked(1, 2), "initial and locked zones captured");
            var observation = new LevelSimulationObservation(state);
            var other = new LevelSimulationObservation(LevelSimulationEngine.Create(Build(8), 311));
            var settings = new BotSearchSettings(2, 256, 4, 2);
            foreach (BotPolicyMode mode in Enum.GetValues(typeof(BotPolicyMode)))
            {
                var a = LevelSearchBot.Choose(observation, mode, settings, 42);
                var b = LevelSearchBot.Choose(other, mode, settings, 42);
                Check(a.Action.ToString() == b.Action.ToString(), "hidden ordered entry and RNG do not change choice: " + mode);
                Check(LevelSimulationEngine.IsLegal(state, a.Action) && a.Action.Column == 0, "search chooses a legal gate-opening move: " + mode);
            }
            var options = new SimulationBatchOptions(2, 42, new[] { BotPolicyMode.None }, new int[4], 2, 0, settings);
            var runner = new LevelSimulationBatchRunner(d, options);
            runner.Start();
            for (int step = 0; step < 100 && !runner.Finished; step++) runner.Step(50);
            Check(runner.Finished && runner.CompletedRuns == 2, "synthetic batch completes two runs");
            var report = LevelSimulationReplay.FromJson(LevelSimulationReplay.ToJson(runner.CaptureReport()));
            foreach (var row in report.runs)
                Check(row.outcome == "won" && row.placements == 2 && row.initialUnlockWaves.Count == 1 && row.actions[0].unlockWaves.Count == 1,
                    "gate-opening line wins within budget and archives waves without charging an extra move");
            var replay = new LevelSimulationReplay(report, 0);
            replay.Seek(1);
            Check(replay.StateSnapshot.OpenZones == 3 && replay.StateSnapshot.LastUnlockWaves[0] == 2, "action unlock round-trips");
            replay.Seek(replay.ActionCount);
            Check(replay.StateSnapshot.Outcome == SimulationOutcome.Won && replay.StateSnapshot.IsLocked(2, 2), "victory can leave an optional gate closed");
            replay.Rewind();
            Check(replay.StateSnapshot.OpenZones == 1 && replay.StateSnapshot.LastUnlockWaves[0] == 1, "rewind restores initialization wave");
            report.runs[0].actions[0].unlockWaves[0] = 1;
            Reject(() => LevelSimulationReplay.ValidateBatch(report), "duplicate unlock rejected");
            report.runs[0].actions[0].unlockWaves[0] = 4;
            Reject(() => new LevelSimulationReplay(report, 0).Step(), "valid-range but wrong unlock rejected by re-simulation");
            report.runs[0].actions[0].unlockWaves[0] = 2;
            report.definition.zones[1].cells.Add(new Vector2Int(2, 2));
            Reject(() => LevelSimulationReplay.RestoreDefinition(report.definition), "overlapping archived zones rejected");
            return checks + " synthetic Rezone AI and replay checks passed";
        }
    }
}
