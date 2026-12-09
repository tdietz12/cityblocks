using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    public static class LevelDefinitionReleaseAudit
    {
        public static void VerifyEditorChecksPreservePlayerData(Action checks)
        {
            var before = PlayerFiles();
            const string ownedKey = "cityblocks_no_ads_owned";
            bool existed = PlayerPrefs.HasKey(ownedKey);
            int owned = PlayerPrefs.GetInt(ownedKey, 0);
            string wallet = PlayerPrefs.GetString("cityblocks_wallet_cache", "");
            string recovery = PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "");
            checks();
            var after = PlayerFiles();
            if (before.Count != after.Count || before.Any(pair => !after.TryGetValue(pair.Key, out string hash) || hash != pair.Value))
                throw new InvalidOperationException("Editor regression changed a player save file. Do not reset progress; inspect the test report.");
            if (PlayerPrefs.HasKey(ownedKey) != existed || PlayerPrefs.GetInt(ownedKey, 0) != owned ||
                PlayerPrefs.GetString("cityblocks_wallet_cache", "") != wallet || PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "") != recovery)
                throw new InvalidOperationException("Editor regression changed an ownership/wallet/recovery cache.");
            UnityEngine.Debug.Log("[Release Audit] Player save files and ownership/wallet/recovery caches remained unchanged.");
        }

        [Serializable] private class FileSnapshot { public string[] paths; public string[] hashes; }

        public static void CaptureRuntimePlayerSnapshot()
        {
            var files = PlayerFiles();
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/step5-player-files-before-runtime.json",
                JsonUtility.ToJson(new FileSnapshot { paths = files.Keys.ToArray(), hashes = files.Values.ToArray() }));
        }

        public static void VerifyRuntimePlayerSnapshot()
        {
            var before = JsonUtility.FromJson<FileSnapshot>(File.ReadAllText("Library/LevelDefinitionPrefabMigration/step5-player-files-before-runtime.json"));
            var after = PlayerFiles();
            if (after.Count != before.paths.Length) throw new InvalidOperationException("Runtime tests changed the player-save file set.");
            for (int index = 0; index < before.paths.Length; index++)
                if (!after.TryGetValue(before.paths[index], out string hash) || hash != before.hashes[index])
                    throw new InvalidOperationException("Runtime tests changed player file: " + before.paths[index]);
        }

        public static void WriteScopeReport()
        {
            string bundle = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.iOS);
            if (bundle != "com.Unity-Technologies.com.unity.template.CityBlocks") throw new InvalidOperationException("Unexpected live iOS bundle identifier: " + bundle);
            string report = "Live iOS bundle ID preserved: " + bundle + "\nNo build, deployment, purchase, reinstall or player reset was requested/performed by this audit.\n";
            try
            {
                var start = new ProcessStartInfo("/usr/bin/git", "status --short") { WorkingDirectory = Directory.GetCurrentDirectory(), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var process = Process.Start(start))
                {
                    string output = process.StandardOutput.ReadToEnd(); string error = process.StandardError.ReadToEnd(); process.WaitForExit();
                    report += "Working-tree status, including new files (also includes pre-existing user work; not all paths are attributable to this feature):\n" + output + "\n" + error;
                }
            }
            catch (Exception error) { report += "Git CLI unavailable: " + error.Message + "\n"; }
            Directory.CreateDirectory("Library/LevelDefinitionPrefabMigration");
            File.WriteAllText("Library/LevelDefinitionPrefabMigration/step5-release-scope.txt", report);
            UnityEngine.Debug.Log("[Release Audit] Scope report saved; live bundle ID checked. No project settings were modified.");
        }

        private static Dictionary<string, string> PlayerFiles()
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!Directory.Exists(Application.persistentDataPath)) return files;
            foreach (string path in Directory.GetFiles(Application.persistentDataPath))
                using (var sha = SHA256.Create()) files[path] = Convert.ToBase64String(sha.ComputeHash(File.ReadAllBytes(path)));
            return files;
        }
    }
}
