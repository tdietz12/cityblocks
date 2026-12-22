using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;
using ResetTool = CityBlocks.EditorTools.PlayerResetTool;

namespace CityBlocks.EditorTests
{
    public static class LevelCatalogProgressTests
    {
        private static int _assertions;
        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition) throw new InvalidOperationException("Catalog progress assertion failed: " + message);
        }

        [MenuItem("Tools/City Blocks/Tests/Level Catalog Progress")]
        public static void Run() { Debug.Log("[LevelCatalogProgressTests] " + Verify() + " assertions passed."); }

        public static int Verify()
        {
            _assertions = 0;
            Check(!EditorApplication.isPlaying && !EditorApplication.isCompiling, "Edit Mode without live services");
            var actual = LevelCatalog.Definition;
            Check(actual != null && actual.IsValid(out _), "Current canonical catalog ready");
            string actualBefore = EditorJsonUtility.ToJson(actual);
            var temporary = new List<UnityEngine.Object>();
            try
            {
                var a = UnityEngine.Object.Instantiate(actual.GetByPosition(1)); a.name = "A"; a.levelNumber = 0; temporary.Add(a);
                var b = UnityEngine.Object.Instantiate(a); b.name = "B"; temporary.Add(b);
                var c = UnityEngine.Object.Instantiate(a); c.name = "C"; temporary.Add(c);
                var registry = ScriptableObject.CreateInstance<LevelIdentityRegistry>(); temporary.Add(registry);
                registry.Reserve(a, "synthetic-a", 41); registry.Reserve(b, "synthetic-b", 7); registry.Reserve(c, "synthetic-c", 20);
                var catalog = ScriptableObject.CreateInstance<LevelCatalogDefinition>(); temporary.Add(catalog);
                catalog.Initialize(registry, new[] { a, b, c });
                var progress = new LevelProgressData { highestUnlockedLevel = 2, completedLevels = new List<int> { 7, 9000 }, levelTutorialComplete = true };
                progress.levelAttempts.Add(new LevelAttemptCounter { levelNumber = 7, attemptNumber = 4 });
                Check(progress.CanStartPosition(catalog, 1) && progress.CanStartPosition(catalog, 2) && !progress.CanStartPosition(catalog, 3), "Frontier unlocks positions, not IDs");
                Check(LevelFlow.TryResolveStart(catalog, progress, 1, false, out LevelDefinition selected, out _) && selected == a, "Pure start route chooses exact asset");
                Check(!LevelFlow.TryResolveStart(catalog, progress, 3, false, out _, out _), "Locked start refused");
                string label = global::UI.LevelButton_MainMenu.GetButtonLabel(progress, catalog, out bool enabled);
                Check(label == "Level 2\nDone" && !enabled, "Completed frontier is not replayable from the Main Menu");
                Check(LevelFlow.TryResolveStart(catalog, progress, 2, false, out selected, out _) && selected == b,
                    "Explicit test start still resolves a completed puzzle");
                var run = new LevelRunData
                {
                    levelNumber = 7, attemptNumber = 4, attemptId = "saved-attempt", movesRemaining = 17, score = 123,
                    continuesUsed = 2, queueIndex = 5, thirdInQueue = 6, tutorialEntryIndex = 2, tutorialStepIndex = 1,
                    board = new List<Vector3> { new Vector3(1, 2, 3) },
                    obstacles = new List<ObstacleSaveData> { new ObstacleSaveData { durability = 2, prefabId = "test-obstacle" } },
                    queuePieces = new List<QueuePieceSaveData> { new QueuePieceSaveData { prefabId = "test-tower", orderedEntryIndex = 2 } }
                };
                progress.activeRun = run;
                string runBefore = JsonUtility.ToJson(run);
                var serialized = new SerializedObject(catalog);
                SerializedProperty levels = serialized.FindProperty("_levels");
                levels.MoveArrayElement(2, 0); serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(catalog.GetByPosition(1) == c && catalog.GetByPosition(2) == a && catalog.GetByPosition(3) == b, "C/A/B reordered positions");
                Check(progress.highestUnlockedLevel == 2 && progress.completedLevels.Contains(7) && progress.completedLevels.Contains(9000), "Reorder preserves frontier and known/unknown completions");
                Check(progress.GetContinuePosition(catalog) == 3, "Saved B resumes at its new position");
                Check(!progress.CanStartPosition(catalog, 3) && progress.CanStartPosition(catalog, 3, true), "Only saved attempt can bypass moved frontier");
                Check(LevelFlow.TryResolveStart(catalog, progress, 3, true, out selected, out _) && selected == b, "Resume route selects B, not old-position A");
                Check(JsonUtility.ToJson(run) == runBefore && progress.highestUnlockedLevel == 2, "Resume decision preserves board/queue/continue state and frontier");
                label = global::UI.LevelButton_MainMenu.GetButtonLabel(progress, catalog, out enabled);
                Check(label == "Level 3\nContinue" && enabled, "Moved saved run remains clickable with correct position");
                Check(catalog.GetPosition(b) == 3 && catalog.GetPosition(c) == 1, "Selected asset resolves from live order with legacy number zero");
                var unlisted = UnityEngine.Object.Instantiate(a); temporary.Add(unlisted);
                Check(catalog.GetPosition(unlisted) <= 0, "Unlisted asset has no campaign position");
                var reset = ResetTool.BuildProgress(catalog, 3);
                Check(reset.highestUnlockedLevel == 3 && reset.completedLevels.Count == 2 && reset.completedLevels[0] == 20 && reset.completedLevels[1] == 41, "Reset completes preceding list IDs, not 1/2");
                Check(reset.activeRun == null && reset.levelTutorialComplete, "Fresh first attempt");
                progress.adsRemoved = true; progress.hasMadePurchase = true; progress.powerUps.deleteUses = 8; progress.processedPurchaseIds.Add("purchase");
                reset = ResetTool.BuildProgress(catalog, 2);
                Check(!reset.adsRemoved && !reset.hasMadePurchase && reset.powerUps.deleteUses == 0 && reset.processedPurchaseIds.Count == 0, "New player starts without old inventory or purchases");
                Check(reset.levelTutorialComplete && reset.completedLevels.Count == 1 && reset.completedLevels[0] == 20, "Only the preceding level is complete");
                var first = ResetTool.BuildProgress(catalog, 1);
                Check(!first.levelTutorialComplete && first.completedLevels.Count == 0, "Level 1 starts before the tutorial");
                Check(LevelFlow.TryResolveStart(catalog, first, 1, false, out selected, out _) && selected == c && catalog.GetId(selected) == 20, "First launch follows first list entry, not stable ID 1");
                var completed = JsonUtility.FromJson<LevelProgressData>(JsonUtility.ToJson(progress));
                completed.Complete(41, catalog.GetPosition(catalog.NextInOrder(a)));
                Check(completed.completedLevels.Contains(41) && completed.completedLevels.Contains(7) && completed.highestUnlockedLevel == 3, "Complete A at position 2 unlocks B at 3, not identity 7");
                completed.Complete(20, 2); Check(completed.highestUnlockedLevel == 3, "Earlier replay never lowers frontier");
                completed.Complete(7, 0); Check(completed.highestUnlockedLevel == 3 && completed.activeRun == null, "Final level completion has no successor");
                completed.highestUnlockedLevel = 50;
                Check(completed.GetFrontierPosition(catalog) == 3 && completed.highestUnlockedLevel == 50, "Shrink clamps selectable target, not permanent frontier");
                completed.highestUnlockedLevel = 0; Check(completed.GetFrontierPosition(catalog) == 1, "Safe first-position bound");
                var legacy = JsonUtility.FromJson<LevelProgressData>("{\"highestUnlockedLevel\":2,\"completedLevels\":[7,9000],\"activeRun\":{\"levelNumber\":7,\"attemptNumber\":4,\"attemptId\":\"legacy\",\"pendingContinueIndex\":2,\"pendingContinueOwner\":\"owner\",\"pendingContinueEnvironment\":\"env\"},\"levelAttempts\":[{\"levelNumber\":7,\"attemptNumber\":4}],\"processedPurchaseIds\":[\"receipt\"]}");
                Check(legacy.GetContinuePosition(catalog) == 3 && legacy.BeginAttempt(7) == 5, "Legacy run and attempt counters retain identity");
                Check(legacy.activeRun.pendingContinueOwner == "owner" && legacy.activeRun.pendingContinueEnvironment == "env" && legacy.processedPurchaseIds[0] == "receipt", "Legacy operation/receipt fields retained");
                Check(!legacy.CanStartPosition(catalog, 1, true) && legacy.CanStartPosition(catalog, 3, true), "Pending continue cannot be overwritten by another puzzle");
                var localCloud = CloudServices.ProgressMerge.Capture(progress, null);
                var remote = new CloudServices.CloudProgressData { highestUnlockedLevel = 3, completedLevels = new List<int> { 20, 8000 }, levelTutorialComplete = true };
                string inputBefore = JsonUtility.ToJson(localCloud);
                var merged = CloudServices.ProgressMerge.Merge(localCloud, remote);
                Check(merged.highestUnlockedLevel == 3 && merged.completedLevels.Contains(7) && merged.completedLevels.Contains(20) && merged.completedLevels.Contains(8000) && merged.completedLevels.Contains(9000), "Cloud merge remains max(position) plus union(stable IDs), including retired IDs");
                Check(merged.levelTutorialComplete && JsonUtility.ToJson(localCloud) == inputBefore, "Cloud merge is pure and preserves tutorial completion");
                Check(!JsonUtility.ToJson(localCloud).Contains("activeRun") && !JsonUtility.ToJson(localCloud).Contains("unavailableRuns"), "Boards and local archives stay outside cloud payload");
                typeof(CloudServices.CloudProgressSync).GetMethod("ApplyLevels", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { progress, merged });
                Check(progress.highestUnlockedLevel == 3 && progress.activeRun == run && JsonUtility.ToJson(run) == runBefore, "Actual cloud apply preserves local run while merging permanent fields");

                levels = serialized.FindProperty("_levels"); levels.arraySize = 2; serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(catalog.GetById(7) == null && registry.GetId(b) == 7 && progress.GetContinuePosition(catalog) == 0, "Removed B never maps onto another asset");
                Check(!LevelFlow.TryResolveStart(catalog, progress, 1, true, out _, out string unavailable) && unavailable.Contains("saved level"), "Unavailable run blocks implicit replacement");
                label = global::UI.LevelButton_MainMenu.GetButtonLabel(progress, catalog, out enabled);
                Check(label == "Saved level unavailable\nStart fresh" && enabled, "Explicit recovery is available");
                run.pendingContinueIndex = 1;
                Check(!progress.ArchiveUnavailableRun(catalog) && progress.activeRun == run, "Unknown pending continue cannot be discarded");
                label = global::UI.LevelButton_MainMenu.GetButtonLabel(progress, catalog, out enabled);
                Check(!enabled && label.Contains("Pending continue"), "Pending-operation recovery is disabled");
                run.pendingContinueIndex = 0;
                Check(progress.ArchiveUnavailableRun(catalog) && progress.activeRun == null && progress.unavailableRuns[0] == run, "Confirmed fresh start archives all saved run data");
                Check(JsonUtility.ToJson(progress.unavailableRuns[0]) == runBefore && progress.completedLevels.Contains(9000) && progress.highestUnlockedLevel == 3, "Archive preserves run and unrelated permanent data");
                var roundtrip = JsonUtility.FromJson<LevelProgressData>(JsonUtility.ToJson(progress));
                Check(roundtrip.unavailableRuns.Count == 1 && roundtrip.unavailableRuns[0].attemptId == "saved-attempt" && roundtrip.unavailableRuns[0].score == 123, "Unavailable history survives local serialization");
                Check(LevelFlow.TryResolveStart(catalog, progress, progress.GetFrontierPosition(catalog), false, out selected, out _) && selected == a, "Explicit fresh route uses current frontier asset");
                Check(!progress.ArchiveUnavailableRun(catalog), "Archive is not a duplicate/reset mechanism");
                var empty = ScriptableObject.CreateInstance<LevelCatalogDefinition>(); temporary.Add(empty); empty.Initialize(registry, new LevelDefinition[0]);
                Check(!LevelFlow.TryResolveStart(empty, progress, 1, false, out _, out _), "Empty campaign refused");
                Check(!LevelFlow.TryResolveStart(null, progress, 1, false, out _, out _), "Missing catalog refused");
                Check(!LevelFlow.TryResolveStart(catalog, null, 1, false, out _, out _), "Missing progress refused");
                Check(!LevelFlow.TryResolveStart(catalog, progress, 0, false, out _, out _) && !LevelFlow.TryResolveStart(catalog, progress, 100, false, out _, out _), "Out-of-bounds positions refused");
                levels.arraySize = 3; levels.GetArrayElementAtIndex(2).objectReferenceValue = b; serialized.ApplyModifiedPropertiesWithoutUndo();
                Check(catalog.GetId(b) == 7, "Re-added original preserves identity");
                Check(catalog.GetPosition(b) == 3, "Fresh membership lookup after re-add");
                Check(JsonUtility.ToJson(progress.unavailableRuns[0]) == runBefore, "Archived runs retained even after membership restoration");
            }
            finally { foreach (UnityEngine.Object item in temporary) if (item != null) UnityEngine.Object.DestroyImmediate(item); }
            Check(EditorJsonUtility.ToJson(actual) == actualBefore, "Real catalog and custom order untouched");
            Check(!EditorApplication.isPlaying, "No live gameplay or services started");
            return _assertions;
        }

        public static string AuditStep2()
        {
            string folder = SessionState.GetString("CityBlocks.LevelCatalog.Step2Evidence", string.Empty);
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("Step 2 baseline missing.");
            var changed = new List<string>(); var unexpected = new List<string>(); var before = new HashSet<string>();
            var allowed = new HashSet<string>
            {
                "Assets/Scripts/Gameplay/LevelFlow.cs", "Assets/Scripts/Gameplay/LevelProgressData.cs", "Assets/Scripts/Gameplay/LevelProgressStore.cs",
                "Assets/Scripts/Gameplay/LevelSession.cs", "Assets/Scripts/Gameplay/LevelSession.CoinContinue.cs", "Assets/Scripts/Gameplay/GameController.cs",
                "Assets/Scripts/Gameplay/PrefabRunPersistence.cs", "Assets/Scripts/UI/LevelButton_MainMenu.cs", "Assets/Scripts/UI/PlayButton_MainMenu.cs",
                "Assets/Scripts/UI/LevelRulesUI.cs", "Assets/Scripts/UI/StoreScreen.cs", "Assets/Scripts/UI/LevelTutorialController.cs",
                "Assets/Scripts/UI/LevelTutorialController.Queue.cs", "Assets/Editor/SaveDataManagerWindow.cs", "Assets/Editor/LevelCatalogEditor.cs"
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
            string summary = "Changed existing: " + changed.Count + "\nUnexpected: " + string.Join(", ", unexpected.ToArray()) +
                "\nCreated: " + string.Join(", ", created.ToArray()) + "\nScene: " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
                "; dirty=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().isDirty + "; playing=" + EditorApplication.isPlaying + "; reload=" + EditorSettings.enterPlayModeOptions;
            File.WriteAllText(folder + "/audit-summary.txt", summary); return summary;
        }
    }
}
