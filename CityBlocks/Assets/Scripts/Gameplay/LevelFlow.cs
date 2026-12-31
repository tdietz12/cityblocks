using Data_Persistence;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Gameplay
{
    public static class LevelFlow
    {
        private static int requestedLevel;
        public static bool IsLevelMode => requestedLevel > 0;
        public static LevelSession ActiveSession { get; private set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            requestedLevel = 0;
            ActiveSession = null;
            LastError = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public static string LastError { get; private set; }

        public static bool TryResolveStart(LevelCatalogDefinition catalog, LevelProgressData progress, int position,
            bool resumeExisting, out LevelDefinition definition, out string error)
        {
            definition = null;
            if (catalog == null) { error = "Level Catalog is missing."; return false; }
            if (!catalog.IsValid(out error)) return false;
            if (progress == null) { error = "Player progress is unavailable."; return false; }
            if (!progress.CanStartPosition(catalog, position, resumeExisting))
            {
                error = progress.activeRun != null && catalog.GetById(progress.activeRun.levelNumber) == null
                    ? "Your saved level is not in this campaign. Choose an explicit fresh start; its saved data will be retained."
                    : "This campaign position is unavailable or locked.";
                return false;
            }
            definition = catalog.GetByPosition(position);
            LevelRunData run = progress.activeRun;
            if (run != null && run.levelNumber == catalog.GetId(definition))
            {
                try { GridController.PrepareRezoneRun(definition, run, true); }
                catch (System.InvalidOperationException exception)
                {
                    definition = null;
                    error = exception.Message;
                    return false;
                }
            }
            error = null;
            return true;
        }

        public static bool StartAtPosition(int position, bool resumeExisting = false)
        {
            if (!TryResolveStart(LevelCatalog.Definition, LevelProgressStore.Load(), position, resumeExisting,
                out LevelDefinition definition, out string error)) { LastError = error; return false; }
            return LoadDefinition(definition);
        }

        public static bool StartById(int stableId, bool resumeExisting = false)
        {
            int position = LevelCatalog.GetPosition(LevelCatalog.GetById(stableId));
            return StartAtPosition(position, resumeExisting);
        }

        // Legacy callers pass stable identity. New campaign selection uses StartAtPosition explicitly.
        public static bool StartLevel(int stableId) => StartById(stableId);

        private static bool LoadDefinition(LevelDefinition definition)
        {
            requestedLevel = LevelCatalog.GetId(definition);
            if (requestedLevel <= 0) { LastError = "This asset has no catalog identity."; return false; }
            LastError = null;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.LoadScene("EndlessMode");
            return true;
        }

        public static bool Continue()
        {
            LevelProgressData progress = LevelProgressStore.Load();
            int position = progress.GetContinuePosition(LevelCatalog.Definition);
            if (!TryResolveStart(LevelCatalog.Definition, progress, position, true,
                out LevelDefinition definition, out string error)) { LastError = error; return false; }
            return LoadDefinition(definition);
        }

        // Explicit user-confirmed recovery only. Archive the unavailable run instead of erasing its data.
        public static bool StartFreshAtFrontier()
        {
            if (!LevelCatalog.IsReady(out string error)) { LastError = error; return false; }
            LevelProgressData progress = LevelProgressStore.Load();
            if (progress.activeRun != null && !progress.ArchiveUnavailableRun(LevelCatalog.Definition))
            { LastError = "Finish any pending continue before starting a fresh level."; return false; }
            int position = progress.GetFrontierPosition(LevelCatalog.Definition);
            if (!TryResolveStart(LevelCatalog.Definition, progress, position, false,
                out LevelDefinition definition, out error)) { LastError = error; return false; }
            if (progress.completedLevels.Contains(LevelCatalog.GetId(definition)))
            {
                LastError = "This campaign level is already complete.";
                return false;
            }
            if (!LevelProgressStore.TrySave(progress)) { LastError = "Could not preserve your saved run; fresh start canceled."; return false; }
            return LoadDefinition(definition);
        }

        public static void GoToMenu()
        {
            if (ActiveSession != null)
            {
                if (ActiveSession.ContinueBusy || ActiveSession.HasPendingCoinContinue) return;
                // Discard level progress as requested when exiting back to main menu from a level
                ActiveSession.ExitToMenu();
            }
            else if (SceneManager.GetActiveScene().name == "EndlessMode")
            {
                GameController game = Object.FindAnyObjectByType<GameController>();
                if (game != null && game.state != GameController.GameState.lose && game.state != GameController.GameState.win)
                {
                    LevelAnalytics.EndlessQuit(game.level, game.EndlessAttemptNumber, game.TotalMoves);
                    game.ReportEndlessRecordIfBeaten();
                    if (DataPersistenceController.instance != null)
                    {
                        DataPersistenceController.instance.SaveGame();
                    }
                }
            }
            ActiveSession = null;
            requestedLevel = 0;
            SceneManager.LoadScene("MainMenu");
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "EndlessMode" || requestedLevel == 0) return;
            LevelDefinition definition = LevelCatalog.GetById(requestedLevel);
            if (definition == null)
            {
                Debug.LogError("The requested level identity is no longer available in the catalog.");
                return;
            }
            GameController game = Object.FindAnyObjectByType<GameController>();
            if (game == null)
            {
                Debug.LogError("Level scene has no GameController.");
                return;
            }
            ActiveSession = game.gameObject.AddComponent<LevelSession>();
            ActiveSession.Initialize(definition, game);
        }

        internal static void ClearSession(LevelSession session)
        {
            if (ActiveSession == session) ActiveSession = null;
        }
    }
}
