using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using CityBlocks.LevelSimulation;
using UnityEditor;
using UnityEngine;
using RewardExport = CityBlocks.EditorTools.RewardConfigurationExport;

namespace CityBlocks.EditorTests
{
    public static class LevelCatalogFinalTests
    {
        private static int _assertions;
        private static void Check(bool condition, string label)
        { _assertions++; if (!condition) throw new InvalidOperationException("Final catalog assertion failed: " + label); }
        private static void Reject(Action action, string label)
        { bool rejected = false; try { action(); } catch (Exception) { rejected = true; } Check(rejected, label); }
        private static RewardAmounts[] Daily() => Enumerable.Range(1, 7).Select(day => new RewardAmounts { coins = day, deleteUses = day % 2 }).ToArray();
        private static string Previous(params RewardExport.LevelReward[] rows) => JsonUtility.ToJson(new RewardExport.Configuration { levels = rows, daily = Daily() });
        private static RewardExport.LevelReward Reward(int id, int coins) => new RewardExport.LevelReward { levelNumber = id, rewards = new RewardAmounts { coins = coins, extraTurnsUses = 2 } };

        public static int Verify()
        {
            _assertions = 0;
            Check(!EditorApplication.isPlaying && !EditorApplication.isCompiling, "Edit Mode and clean compilation");
            LevelCatalogDefinition actual = LevelCatalog.Definition;
            Check(actual != null && actual.IsValid(out _), "Actual catalog validates");
            string actualBefore = EditorJsonUtility.ToJson(actual);
            string actualRegistryBefore = EditorJsonUtility.ToJson(actual.Identities);
            string realPrevious = File.ReadAllText(RewardExport.OutputPath);
            var schedule = AssetDatabase.LoadAssetAtPath<DailyRewardSchedule>(RewardExport.SchedulePath);
            Check(schedule != null && schedule.IsValid, "Actual daily schedule validates");
            var built = RewardExport.ReadConfiguration(RewardExport.BuildJson(actual, schedule.days, realPrevious));
            var historical = RewardExport.ReadConfiguration(realPrevious);
            Check(built.schemaVersion == 1 && built.firstWinOnly && built.daily.Length == 7, "Wire schema and first-win-only policy unchanged");
            Check(built.levels.Select(row => row.levelNumber).Distinct().Count() == built.levels.Length, "Export keys unique");
            foreach (LevelDefinition level in actual.Levels)
            {
                int id = actual.GetId(level);
                Check(built.levels.Single(row => row.levelNumber == id).rewards.coins == level.FirstWinCoins, "Difficulty coins keyed by identity " + id);
                Check(built.levels.Single(row => row.levelNumber == id).rewards.extraTurnsUses == level.firstWinRewards.extraTurnsUses, "Non-coin rewards keyed by identity " + id);
            }
            Check(JsonUtility.ToJson(new RewardExport.Configuration { levels = historical.levels, daily = schedule.days }) != null, "Actual history is readable without rewriting it");
            var objects = new List<UnityEngine.Object>();
            string folder = "Assets/Editor/Tests/__CatalogFinal_" + Guid.NewGuid().ToString("N");
            try
            {
                var a = UnityEngine.Object.Instantiate(actual.GetByPosition(1)); a.name = "A"; a.levelNumber = 0; a.difficulty = LevelDifficulty.Normal; objects.Add(a);
                var b = UnityEngine.Object.Instantiate(a); b.name = "B"; b.difficulty = LevelDifficulty.VeryHard; objects.Add(b);
                var c = UnityEngine.Object.Instantiate(a); c.name = "C"; objects.Add(c);
                var registry = ScriptableObject.CreateInstance<LevelIdentityRegistry>(); objects.Add(registry);
                registry.Reserve(a, "a", 13); registry.Reserve(b, "b", 41); registry.Reserve(c, "c", 90);
                registry.RecordExportedIds(new[] { 13, 41, 90 });
                var catalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>(); objects.Add(catalog); catalog.Initialize(registry, new[] { a, b, c });
                string old = Previous(Reward(13, 20), Reward(41, 100), Reward(90, 77));
                string before = EditorJsonUtility.ToJson(catalog); string registryBefore = EditorJsonUtility.ToJson(registry);
                string first = RewardExport.BuildJson(catalog, Daily(), old);
                Check(before == EditorJsonUtility.ToJson(catalog) && registryBefore == EditorJsonUtility.ToJson(registry), "Export preparation is pure");
                var serialized = new SerializedObject(catalog); var list = serialized.FindProperty("_levels");
                list.MoveArrayElement(1, 0); serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(catalog.GetPosition(a) == 2 && catalog.GetId(a) == 13 && RewardExport.BuildJson(catalog, Daily(), old) == first, "Reorder never changes stable reward keys/amounts");
                var parsed = RewardExport.ReadConfiguration(first);
                Check(parsed.levels.Single(row => row.levelNumber == 13).rewards.coins == 20 && parsed.levels.Single(row => row.levelNumber == 41).rewards.coins == 100, "Displayed position never becomes a reward ID");
                Check(JsonUtility.ToJson(parsed.daily[6]) == JsonUtility.ToJson(Daily()[6]), "Daily reward policy unchanged");
                list.arraySize = 2; serialized.ApplyModifiedPropertiesWithoutUndo();
                parsed = RewardExport.ReadConfiguration(RewardExport.BuildJson(catalog, Daily(), old));
                Check(parsed.levels.Single(row => row.levelNumber == 90).rewards.coins == 77 && parsed.levels.Single(row => row.levelNumber == 90).rewards.extraTurnsUses == 2, "Removed level retains original historical amounts");
                Reject(() => RewardExport.BuildJson(catalog, Daily(), Previous(Reward(13, 20), Reward(41, 100))), "Missing retired exported history blocks export");
                Reject(() => RewardExport.BuildJson(catalog, Daily(), Previous(Reward(13, 20), Reward(41, 100), Reward(90, 77), Reward(999, 1))), "Unmapped historical ID blocks export");
                Reject(() => RewardExport.BuildJson(catalog, Daily(), Previous(Reward(13, 20), Reward(13, 20))), "Duplicate reward IDs rejected");
                Reject(() => RewardExport.BuildJson(catalog, Daily(), null), "Missing previous configuration never discards history");
                Reject(() => RewardExport.BuildJson(catalog, new RewardAmounts[0], old), "Bad daily schedule rejected");
                Reject(() => RewardExport.ReadConfiguration(old.Replace("\"schemaVersion\":1", "\"schemaVersion\":2")), "Unsupported historical schema rejected");
                Reject(() => RewardExport.ReadConfiguration(old.Replace("\"firstWinOnly\":true", "\"firstWinOnly\":false")), "First-win policy cannot be weakened");
                Reject(() => RewardExport.ReadConfiguration(old.Replace("\"coins\":20", "\"coins\":20.5")), "Fractional historical amounts rejected");
                Reject(() => RewardExport.ReadConfiguration(old.Replace("\"coins\":20", "\"coins\":-1")), "Negative historical amounts rejected");
                Reject(() => RewardExport.ReadConfiguration(old.Replace("\"coins\":20", "\"coins\":20,\"coins\":30")), "Duplicate JSON properties rejected");
                var d = UnityEngine.Object.Instantiate(a); objects.Add(d); int newId = registry.Reserve(d, "d");
                list.arraySize = 3; list.GetArrayElementAtIndex(2).objectReferenceValue = d; serialized.ApplyModifiedPropertiesWithoutUndo();
                parsed = RewardExport.ReadConfiguration(RewardExport.BuildJson(catalog, Daily(), old));
                Check(newId > 90 && parsed.levels.Any(row => row.levelNumber == newId), "New asset gets its own reward identity");
                list.arraySize = 2; serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(!RewardExport.ReadConfiguration(RewardExport.BuildJson(catalog, Daily(), old)).levels.Any(row => row.levelNumber == newId), "Never-exported removed allocation need not invent historical rewards");
                Reject(() => registry.RecordExportedIds(new[] { 999 }), "Export history rejects unknown IDs");

                var captured= LevelSimulationDefinition.CaptureSynthetic(a);
                Check(captured.SourceGuid == "synthetic" && captured.LevelNumber == 0 && captured.CampaignPosition == 0, "In-memory capture explicitly synthetic");
                Reject(() => LevelSimulationDefinition.Capture(a), "In-memory fixtures cannot masquerade as project captures");
                var synthetic = new LevelSimulationDefinition(13, captured.MoveLimit,
                    Board(captured), captured.Ordered, captured.Weighted, captured.Objectives, "synthetic", 2);
                var record = LevelSimulationReplay.CaptureDefinition(synthetic);
                Check(record.number == 13 && record.campaignPosition == 2 && record.catalogMetadataVersion == 1, "Capture identity and versioned position independently");
                Check(LevelSimulationReplay.RestoreDefinition(record).Fingerprint == synthetic.Fingerprint, "New capture round-trip keeps gameplay fingerprint");
                string capturedJson = JsonUtility.ToJson(record);
                var legacyJson = Newtonsoft.Json.Linq.JObject.Parse(capturedJson); legacyJson.Remove("catalogMetadataVersion"); legacyJson.Remove("campaignPosition");
                var legacyRecord = JsonUtility.FromJson<SimulationDefinitionRecord>(legacyJson.ToString());
                var restored = LevelSimulationReplay.RestoreDefinition(legacyRecord);
                Check(restored.LevelNumber == 13 && restored.CampaignPosition == 0 && restored.Fingerprint == synthetic.Fingerprint, "Legacy replay ID kept; no current position invented");
                record.catalogMetadataVersion = 99; Reject(() => LevelSimulationReplay.RestoreDefinition(record), "Unknown catalog metadata version rejected");
                record.catalogMetadataVersion = 1; record.campaignPosition = -1; Reject(() => LevelSimulationReplay.RestoreDefinition(record), "Invalid captured position rejected");
                record.campaignPosition = 2;
                var moved = new LevelSimulationDefinition(13, synthetic.MoveLimit, Board(synthetic), synthetic.Ordered, synthetic.Weighted, synthetic.Objectives, "synthetic", 1);
                Check(moved.Fingerprint == synthetic.Fingerprint && record.campaignPosition == 2, "Reorder cannot mutate a captured report or gameplay fingerprint");
                var options = new SimulationBatchOptions(1, 123, new[] { BotPolicyMode.None }, new int[4], 100, 0, new BotSearchSettings(1, 16, 1, 1));
                var report = new LevelSimulationBatchRunner(synthetic, options).CaptureReport();
                string csv = LevelSimulationReport.SummaryCsv(report);
                Check(csv.Split('\n')[0].EndsWith("campaign_position") && csv.Split('\n')[1].EndsWith(",2"), "CSV preserves stable-ID first column and appends captured position");
                report.definition.catalogMetadataVersion = 0; report.definition.campaignPosition = 0;
                Check(LevelSimulationReport.SummaryCsv(report).Split('\n')[1].EndsWith(",N/A"), "Legacy CSV does not invent position");

                AssetDatabase.CreateFolder("Assets/Editor/Tests", Path.GetFileName(folder));
                var projectA = UnityEngine.Object.Instantiate(a); AssetDatabase.CreateAsset(projectA, folder + "/A.asset");
                var projectB = UnityEngine.Object.Instantiate(b); AssetDatabase.CreateAsset(projectB, folder + "/B.asset");
                var projectRegistry = ScriptableObject.CreateInstance<LevelIdentityRegistry>();
                AssetDatabase.CreateAsset(projectRegistry, folder + "/Ids.asset");
                projectRegistry.Reserve(projectA, AssetDatabase.AssetPathToGUID(folder + "/A.asset"), 13);
                projectRegistry.Reserve(projectB, AssetDatabase.AssetPathToGUID(folder + "/B.asset"), 41);
                var projectCatalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>();
                projectCatalog.Initialize(projectRegistry, new[] { projectA, projectB }); AssetDatabase.CreateAsset(projectCatalog, folder + "/Catalog.asset");
                var field = typeof(LevelCatalog).GetField("_catalog", BindingFlags.NonPublic | BindingFlags.Static);
                try
                {
                    field.SetValue(null, projectCatalog);
                    var projectCapture = LevelSimulationDefinition.Capture(projectA);
                    Check(projectCapture.LevelNumber == 13 && projectCapture.CampaignPosition == 1 && projectCapture.SourceGuid == AssetDatabase.AssetPathToGUID(folder + "/A.asset"), "Project capture resolves catalog identity rather than filename/legacy number");
                    var projectSerialized = new SerializedObject(projectCatalog); projectSerialized.FindProperty("_levels").MoveArrayElement(1, 0); projectSerialized.ApplyModifiedPropertiesWithoutUndo();
                    var projectMoved = LevelSimulationDefinition.Capture(projectA);
                    Check(projectMoved.CampaignPosition == 2 && projectMoved.LevelNumber == 13 && projectMoved.Fingerprint == projectCapture.Fingerprint, "Project reordering changes only position metadata");
                    Check(!global::EditorTools.LevelCalibrationBridge.Running, "No calibration job started");
                }
                finally { LevelCatalog.Invalidate(); }
            }
            finally
            {
                LevelCatalog.Invalidate();
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                foreach (UnityEngine.Object item in objects) if (item != null) UnityEngine.Object.DestroyImmediate(item);
            }
            Check(EditorJsonUtility.ToJson(actual) == actualBefore && EditorJsonUtility.ToJson(actual.Identities) == actualRegistryBefore, "Real catalog/order/history unchanged by tests");
            Check(File.ReadAllText(RewardExport.OutputPath) == realPrevious, "Actual reward JSON was not exported/rewritten");
            return _assertions;
        }

        private static SimulationPiece[,] Board(LevelSimulationDefinition definition)
        {
            var board = new SimulationPiece[definition.Columns, definition.Rows];
            for (int c = 0; c < definition.Columns; c++) for (int r = 0; r < definition.Rows; r++) board[c, r] = definition.StartingAt(c, r);
            return board;
        }
        public static int VerifyRewardPreflight()
        {
            _assertions = 0;
            var catalog = LevelCatalog.Definition;
            string json = File.ReadAllText(RewardExport.OutputPath);
            RewardExport.ValidateCampaignRewards(catalog, json);
            var config = RewardExport.ReadConfiguration(json);
            int id = catalog.GetId(catalog.GetByPosition(5));
            config.levels.Single(row => row.levelNumber == id).rewards.levelUpUses++;
            try
            {
                RewardExport.ValidateCampaignRewards(catalog, JsonUtility.ToJson(config));
                Check(false, "Changed amounts must reject a release");
            }
            catch (InvalidOperationException error)
            {
                Check(error.Message.Contains("stable ID " + id) && error.Message.Contains("levelUpUses"), "Drift error identifies the level and reward field");
            }
            config = RewardExport.ReadConfiguration(json);
            config.levels = config.levels.Where(row => row.levelNumber != id).ToArray();
            Reject(() => RewardExport.ValidateCampaignRewards(catalog, JsonUtility.ToJson(config)), "Missing active row blocks release");
            var active = catalog.Levels.Select(catalog.GetId).ToArray();
            int retired = config.levels.First(row => !active.Contains(row.levelNumber) && catalog.Identities.ExportedIds.Contains(row.levelNumber)).levelNumber;
            config = RewardExport.ReadConfiguration(json);
            config.levels = config.levels.Where(row => row.levelNumber != retired).ToArray();
            Reject(() => RewardExport.ValidateCampaignRewards(catalog, JsonUtility.ToJson(config)), "Missing retired history blocks release");
            Reject(() => RewardExport.ValidateCampaignRewards(catalog, "{}"), "Malformed artifact blocks release");
            Check(File.ReadAllText(RewardExport.OutputPath) == json, "Preflight does not rewrite server configuration");
            return _assertions;
        }

        public static string RewardDrift()
        {
            var catalog = LevelCatalog.Definition;
            var schedule = AssetDatabase.LoadAssetAtPath<DailyRewardSchedule>(RewardExport.SchedulePath);
            var previous = RewardExport.ReadConfiguration(File.ReadAllText(RewardExport.OutputPath));
            var proposed = RewardExport.ReadConfiguration(RewardExport.BuildJson(catalog, schedule.days, File.ReadAllText(RewardExport.OutputPath)));
            var lines = new List<string>();
            foreach (var row in proposed.levels)
            {
                var old = previous.levels.FirstOrDefault(entry => entry.levelNumber == row.levelNumber);
                if (old == null || JsonUtility.ToJson(old.rewards) != JsonUtility.ToJson(row.rewards))
                    lines.Add("Stable ID " + row.levelNumber + ": " + (old == null ? "new" : JsonUtility.ToJson(old.rewards)) + " -> " + JsonUtility.ToJson(row.rewards));
            }
            string folder = SessionState.GetString("CityBlocks.LevelCatalog.Step3Evidence", string.Empty);
            File.WriteAllLines(folder + "/reward-drift.txt", lines);
            return "Reward configuration differences: " + lines.Count + ". Proposed in memory only; actual JSON unchanged.\n" + string.Join("\n", lines.ToArray());
        }

        public static string Audit()
        {
            string folder = SessionState.GetString("CityBlocks.LevelCatalog.Step3Evidence", string.Empty);
            var changed = new List<string>(); var unexpected = new List<string>(); var before = new HashSet<string>();
            var allowed = new HashSet<string>
            {
                "Assets/Scripts/Gameplay/LevelIdentityRegistry.cs", "Assets/Scripts/Gameplay/LevelDefinition.Prefabs.cs", "Assets/Resources/LevelCatalog.asset", "Assets/Editor/RewardConfigurationExport.cs",
                "Assets/Editor/LevelSimulation/LevelSimulationDefinition.cs", "Assets/Editor/LevelSimulation/LevelSimulationReplay.cs",
                "Assets/Editor/LevelSimulation/LevelSimulationReport.cs", "Assets/Editor/LevelDifficultySimulatorWindow.cs", "Assets/Editor/LevelCalibrationBridge.cs",
                "Assets/Editor/LevelGridMigration.Apply.cs", "Assets/Editor/LevelRewardResetAdmin.cs", "Assets/Editor/LevelDefinitionEditor.Prefabs.cs",
                "Assets/Editor/Tests/LevelSimulationRuntimeParityTests.cs", "Assets/Editor/Tests/LevelCatalogTests.cs"
            };
            foreach (string line in File.ReadAllLines(folder + "/baseline-hashes.tsv"))
            {
                int split = line.LastIndexOf('\t'); string path = line.Substring(0, split); before.Add(path); string hash = "MISSING";
                if (File.Exists(path)) using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", string.Empty);
                if (hash == line.Substring(split + 1)) continue;
                changed.Add(path); if (!allowed.Contains(path)) unexpected.Add(path);
            }
            var created = new List<string>();
            foreach (string root in new[] { "Assets/Scripts", "Assets/Editor", "Assets/Resources", "Assets/Prefabs", "Assets/Scenes", "ProjectSettings", "Packages" })
                foreach (string path in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) if (!before.Contains(path)) created.Add(path);
            File.WriteAllLines(folder + "/changed-files.txt", changed); File.WriteAllLines(folder + "/created-files.txt", created); File.WriteAllLines(folder + "/unexpected-differences.txt", unexpected);
            string summary = "Changed existing: " + changed.Count + "\nUnexpected: " + string.Join(", ", unexpected.ToArray()) + "\nCreated: " + string.Join(", ", created.ToArray()) +
                "\nScene: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path + "; dirty=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty +
                "; playing=" + EditorApplication.isPlaying + "; reload=" + EditorSettings.enterPlayModeOptions;
            File.WriteAllText(folder + "/audit-summary.txt", summary); return summary;
        }
    }
}
