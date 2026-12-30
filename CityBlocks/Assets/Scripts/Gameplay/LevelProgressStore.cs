using System;
using System.IO;
using UnityEngine;

namespace Gameplay
{
    public static class LevelProgressStore
    {
        private const string FileName = "level-progress.json";
#if UNITY_EDITOR
        internal static string EditorFixturePath { get; set; }
#endif
        private static string SavePath
        {
            get
            {
#if UNITY_EDITOR
                if (!string.IsNullOrEmpty(EditorFixturePath)) return EditorFixturePath;
#endif
                return Path.Combine(Application.persistentDataPath, FileName);
            }
        }
        private static int cachedHighestUnlockedLevel = -1;

        public static event Action Saved;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            cachedHighestUnlockedLevel = -1;
            Saved = null;
        }

        /// <summary>Highest unlocked level, cached from the last Load/Save so hot paths (analytics) avoid disk reads.</summary>
        public static int HighestUnlockedLevel
        {
            get
            {
                if (cachedHighestUnlockedLevel < 0) Load();
                return Mathf.Max(1, cachedHighestUnlockedLevel);
            }
        }

        public static LevelProgressData Load()
        {
            try
            {
                string path = SavePath;
                if (!File.Exists(path))
                {
                    cachedHighestUnlockedLevel = 1;
                    return new LevelProgressData();
                }
                LevelProgressData data = JsonUtility.FromJson<LevelProgressData>(File.ReadAllText(path));
                if (data == null) return new LevelProgressData();
                data.highestUnlockedLevel = Mathf.Max(1, data.highestUnlockedLevel);
                cachedHighestUnlockedLevel = data.highestUnlockedLevel;
                if (data.completedLevels == null) data.completedLevels = new System.Collections.Generic.List<int>();
                if (data.unavailableRuns == null) data.unavailableRuns = new System.Collections.Generic.List<LevelRunData>();
                if (data.levelAttempts == null) data.levelAttempts = new System.Collections.Generic.List<LevelAttemptCounter>();
                if (data.processedPurchaseIds == null) data.processedPurchaseIds = new System.Collections.Generic.List<string>();
                if (data.activeRun != null && data.activeRun.levelNumber <= 0)
                    data.activeRun = null;
                return data;
            }
            catch (Exception exception)
            {
                Debug.LogError("Could not read level progress: " + exception);
                return new LevelProgressData();
            }
        }

        internal static bool MayContainAttempt(string attempt) => !string.IsNullOrEmpty(attempt) &&
            (!TryReadRun(attempt, out var run) || run != null);

        internal static bool? HasOfflineRewardOperation(string attempt, string operation) =>
            TryReadRun(attempt, out var run) && run != null ? (bool?)(run.offlineRewardOperationId == operation) : null;

        private static bool TryReadRun(string attempt, out LevelRunData run)
        {
            run = null;
            try
            {
                string path = SavePath;
                if (!File.Exists(path)) return true;
                var data = JsonUtility.FromJson<LevelProgressData>(File.ReadAllText(path));
                if (data == null) return false;
                run = data.activeRun?.attemptId == attempt ? data.activeRun :
                    data.unavailableRuns?.Find(candidate => candidate != null && candidate.attemptId == attempt);
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("Could not read the saved campaign attempt: " + exception.Message);
                return false;
            }
        }

        internal static void InvalidateAfterLocalClosure()
        {
            cachedHighestUnlockedLevel = 1;
            try { Saved?.Invoke(); }
            catch (Exception exception) { Debug.LogException(exception); }
        }

        public static void Save(LevelProgressData data) => TrySave(data);

        public static bool TrySave(LevelProgressData data)
        {
            try
            {
                string path = SavePath;
                Directory.CreateDirectory(Application.persistentDataPath);
                string temporaryPath = path + ".tmp";
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(data, true));
                if (File.Exists(path)) File.Replace(temporaryPath, path, null);
                else File.Move(temporaryPath, path);
                if (data != null) cachedHighestUnlockedLevel = Mathf.Max(1, data.highestUnlockedLevel);
                try { Saved?.Invoke(); }
                catch (Exception exception) { Debug.LogException(exception); }
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("Could not save level progress: " + exception);
                return false;
            }
        }
    }
}
