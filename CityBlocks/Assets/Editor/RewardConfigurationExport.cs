using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTools
{
    public static class RewardConfigurationExport
    {
        public const string SchedulePath = "Assets/Gameplay/Rewards/DailyRewardSchedule.asset";
        public const string OutputPath = "CityBlocksCCM/CityBlocks/RewardConfiguration.json";

        [Serializable] public sealed class LevelReward { public int levelNumber; public RewardAmounts rewards; }
        [Serializable] public sealed class Configuration
        {
            public int schemaVersion = 1;
            public bool firstWinOnly = true;
            public LevelReward[] levels;
            public RewardAmounts[] daily;
        }

        private static readonly string[] AmountFields = { "coins", "deleteUses", "levelUpUses", "lookAheadUses", "extraTurnsUses" };

        public static Configuration ReadConfiguration(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException("Existing reward configuration is required; do not discard historical reward identities.");
            var root = Newtonsoft.Json.Linq.JObject.Parse(json, new Newtonsoft.Json.Linq.JsonLoadSettings
            { DuplicatePropertyNameHandling = Newtonsoft.Json.Linq.DuplicatePropertyNameHandling.Error });
            if (root.Properties().Count() != 4 || root["schemaVersion"]?.Type != Newtonsoft.Json.Linq.JTokenType.Integer ||
                (int?)root["schemaVersion"] != 1 || root["firstWinOnly"]?.Type != Newtonsoft.Json.Linq.JTokenType.Boolean ||
                (bool?)root["firstWinOnly"] != true || !(root["levels"] is Newtonsoft.Json.Linq.JArray levels) || levels.Count == 0 ||
                !(root["daily"] is Newtonsoft.Json.Linq.JArray daily) || daily.Count != 7)
                throw new InvalidOperationException("Unsupported or incomplete reward configuration. Previous export left untouched.");
            var ids = new HashSet<int>();
            foreach (var token in levels)
            {
                if (!(token is Newtonsoft.Json.Linq.JObject row) || row.Properties().Count() != 2 || row["levelNumber"]?.Type != Newtonsoft.Json.Linq.JTokenType.Integer)
                    throw new InvalidOperationException("Historical reward row has an invalid identity/schema.");
                long id = (long)row["levelNumber"];
                if (id < 1 || id > int.MaxValue || !ids.Add((int)id)) throw new InvalidOperationException("Duplicate or invalid historical reward identity.");
                ValidateAmounts(row["rewards"]);
            }
            foreach (var token in daily) ValidateAmounts(token);
            return JsonUtility.FromJson<Configuration>(json);
        }

        private static void ValidateAmounts(Newtonsoft.Json.Linq.JToken token)
        {
            if (!(token is Newtonsoft.Json.Linq.JObject amount) || amount.Properties().Count() != AmountFields.Length)
                throw new InvalidOperationException("Reward amounts are missing or have an unsupported schema.");
            foreach (string field in AmountFields)
            {
                if (amount[field]?.Type != Newtonsoft.Json.Linq.JTokenType.Integer) throw new InvalidOperationException("Reward amounts must be non-negative integers: " + field);
                long value = (long)amount[field];
                if (value < 0 || value > int.MaxValue) throw new InvalidOperationException("Reward amount is out of range: " + field);
            }
        }

        private static RewardAmounts Copy(RewardAmounts reward) => new RewardAmounts
        {
            coins = reward.coins, deleteUses = reward.deleteUses, levelUpUses = reward.levelUpUses,
            lookAheadUses = reward.lookAheadUses, extraTurnsUses = reward.extraTurnsUses
        };

        public static string BuildJson(LevelCatalogDefinition catalog, RewardAmounts[] daily, string previousJson)
        {
            if (catalog == null || !catalog.IsValid(out _)) throw new InvalidOperationException("A valid Level Catalog is required for reward export.");
            if (daily == null || daily.Length != 7 || daily.Any(r => r == null || !r.IsValid))
                throw new InvalidOperationException("Daily schedule must contain exactly seven valid rewards.");
            Configuration previous = ReadConfiguration(previousJson);
            var rows = new SortedDictionary<int, RewardAmounts>();
            foreach (LevelReward row in previous.levels)
            {
                if (!catalog.Identities.ContainsId(row.levelNumber))
                    throw new InvalidOperationException("Historical reward identity " + row.levelNumber + " is not reserved. Restore its original catalog mapping before exporting.");
                rows.Add(row.levelNumber, Copy(row.rewards));
            }
            foreach (int exportedId in catalog.Identities.ExportedIds)
                if (!rows.ContainsKey(exportedId)) throw new InvalidOperationException("Historical reward row " + exportedId + " is missing. Restore the previous export; rewards were not invented.");
            foreach (LevelDefinition level in catalog.Levels)
            {
                if (level.firstWinRewards == null || !level.firstWinRewards.IsValid) throw new InvalidOperationException("Invalid first-win rewards on " + level.name);
                rows[catalog.GetId(level)] = Copy(level.ExportFirstWinRewards());
            }
            var configuration = new Configuration
            {
                levels = rows.Select(row => new LevelReward { levelNumber = row.Key, rewards = row.Value }).ToArray(),
                daily = daily.Select(Copy).ToArray()
            };
            return JsonUtility.ToJson(configuration, true) + "\n";
        }

        [MenuItem("Tools/City Blocks/Cloud/Validate Campaign Reward Configuration")]
        public static void ValidateCampaignRewards()
        {
            ValidateCampaignRewards(LevelCatalog.Definition, File.ReadAllText(OutputPath));
            Debug.Log("[Rewards] All active campaign rewards match the Cloud Code artifact. This does not verify a deployed environment.");
        }

        public static void ValidateCampaignRewards(LevelCatalogDefinition catalog, string json)
        {
            // Keep the parsed daily rows intact: this preflight governs campaign rewards only.
            var actual = ReadConfiguration(json);
            var expected = ReadConfiguration(BuildJson(catalog, actual.daily, json));
            var actualById = actual.levels.ToDictionary(row => row.levelNumber, row => row.rewards);
            var expectedById = expected.levels.ToDictionary(row => row.levelNumber, row => row.rewards);
            var differences = new List<string>();
            foreach (LevelDefinition level in catalog.Levels)
            {
                int id = catalog.GetId(level);
                string label = $"{level.name} (stable ID {id})";
                if (!actualById.TryGetValue(id, out var embedded))
                {
                    differences.Add(label + ": missing Cloud Code reward row");
                    continue;
                }
                var authored = expectedById[id];
                Compare(label, "coins", embedded.coins, authored.coins, differences);
                Compare(label, "deleteUses", embedded.deleteUses, authored.deleteUses, differences);
                Compare(label, "levelUpUses", embedded.levelUpUses, authored.levelUpUses, differences);
                Compare(label, "lookAheadUses", embedded.lookAheadUses, authored.lookAheadUses, differences);
                Compare(label, "extraTurnsUses", embedded.extraTurnsUses, authored.extraTurnsUses, differences);
            }
            if (differences.Count > 0)
                throw new InvalidOperationException("Campaign reward configuration is out of date. Run Tools > City Blocks > Cloud > Export Reward Configuration, then validate again.\n" + string.Join("\n", differences));
        }

        private static void Compare(string label, string field, int embedded, int authored, List<string> differences)
        {
            if (embedded != authored) differences.Add($"{label}: {field} is {embedded} in Cloud Code, expected {authored}");
        }

        // Explicit local metadata import only; does not regenerate JSON or deploy/call services.
        public static void ImportExistingExportHistory(LevelCatalogDefinition catalog, string json)
        {
            if (catalog == null || !catalog.IsValid(out _)) throw new InvalidOperationException("A valid Level Catalog is required.");
            Configuration previous = ReadConfiguration(json);
            var ids = previous.levels.Select(row => row.levelNumber).ToArray();
            if (ids.Any(id => !catalog.Identities.ContainsId(id))) throw new InvalidOperationException("Historical configuration contains unmapped stable IDs.");
            foreach (int id in catalog.Identities.ExportedIds)
                if (!ids.Contains(id)) throw new InvalidOperationException("Historical exported identity is missing: " + id);
            catalog.Identities.RecordExportedIds(ids);
            EditorUtility.SetDirty(catalog.Identities);
            AssetDatabase.SaveAssetIfDirty(catalog.Identities);
            LevelCatalog.Invalidate();
        }

        [MenuItem("Tools/City Blocks/Cloud/Export Reward Configuration")]
        public static void Export()
        {
            string json;
            LevelCatalogDefinition catalog = LevelCatalog.Definition;
            try
            {
                var schedule = AssetDatabase.LoadAssetAtPath<DailyRewardSchedule>(SchedulePath);
                if (schedule == null || !schedule.IsValid) throw new InvalidOperationException("Daily schedule must contain exactly seven valid rewards: " + SchedulePath);
                json = BuildJson(catalog, schedule.days, File.Exists(OutputPath) ? File.ReadAllText(OutputPath) : null);
            }
            catch (Exception error) { Debug.LogError("[Rewards] Export refused: " + error.Message + " Previous export left untouched."); return; }
            string path = Path.GetFullPath(OutputPath);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temporary = path + ".tmp";
                File.WriteAllText(temporary, json);
                if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
                catalog.Identities.RecordExportedIds(ReadConfiguration(json).levels.Select(row => row.levelNumber));
                EditorUtility.SetDirty(catalog.Identities);
                AssetDatabase.SaveAssetIfDirty(catalog.Identities);
                Debug.Log("[Rewards] Exported stable-ID rewards including retired history to " + OutputPath + ". Explicit backend deployment is still required; no deployment was performed.");
            }
            catch (Exception error) { Debug.LogError("[Rewards] Export persistence failed; inspect output/history before retrying: " + error.Message); }
        }
    }
}
