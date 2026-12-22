using Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UI
{
    public class LevelButton_MainMenu : MonoBehaviour
    {
        private Button button;
        private TMP_Text label;

        private void Awake()
        {
            button = GetComponent<Button>();
            label = GetComponentInChildren<TMP_Text>();
        }

        private void Start()
        {
            if (button == null) button = GetComponent<Button>();
            if (label == null) label = GetComponentInChildren<TMP_Text>();
            if (button != null) button.onClick.AddListener(ButtonPress);

            LevelProgressData progress = LevelProgressStore.Load();
            if (!progress.levelTutorialComplete && progress.completedLevels.Count == 0)
            {
                bool started = progress.activeRun != null ? LevelFlow.Continue() : LevelFlow.StartAtPosition(1);
                if (started)
                {
                    int position = progress.activeRun != null ? progress.GetContinuePosition(LevelCatalog.Definition) : 1;
                    LevelAnalytics.LevelSelected(LevelCatalog.GetId(LevelCatalog.GetByPosition(position)), progress.highestUnlockedLevel, "auto_first_launch");
                }
                else RefreshButton();
                return;
            }
            else if (!progress.levelTutorialComplete && progress.completedLevels.Contains(LevelCatalog.GetId(LevelCatalog.GetByPosition(1))))
            {
                progress.levelTutorialComplete = true;
                LevelProgressStore.Save(progress);
            }

            RefreshButton();
        }

        private void OnEnable()
        {
            LevelProgressStore.Saved += RefreshButton;
            if (button == null) button = GetComponent<Button>();
            if (label == null) label = GetComponentInChildren<TMP_Text>();
            RefreshButton();
        }

        private void OnDisable() => LevelProgressStore.Saved -= RefreshButton;

        public void RefreshButton()
        {
            LevelProgressData progress = LevelProgressStore.Load();
            string text = GetButtonLabel(progress, LevelCatalog.Definition, out bool interactable);
            if (_freshStartId > 0 && progress.activeRun != null && progress.activeRun.levelNumber == _freshStartId &&
                progress.activeRun.attemptId == _freshStartAttemptId)
                text = "Start fresh?\nTap again to confirm";
            if (label != null) label.text = text;
            if (button != null) button.interactable = interactable;
        }

        public static string GetButtonLabel(LevelProgressData progress, LevelCatalogDefinition catalog, out bool interactable)
        {
            interactable = false;
            if (catalog == null || !catalog.IsValid(out _) || progress == null) return "Levels unavailable";
            int position = progress.GetContinuePosition(catalog);
            if (position <= 0 && progress.activeRun != null)
            {
                if (progress.activeRun.pendingContinueIndex > 0) return "Saved level unavailable\nPending continue";
                int frontierId = catalog.GetId(catalog.GetByPosition(progress.GetFrontierPosition(catalog)));
                if (progress.completedLevels?.Contains(frontierId) == true) return "Saved level unavailable\nDone";
                interactable = true;
                return "Saved level unavailable\nStart fresh";
            }
            LevelDefinition definition = catalog.GetByPosition(position);
            int id = catalog.GetId(definition);
            bool active = progress.activeRun != null && progress.activeRun.levelNumber == id;
            bool completed = progress.completedLevels != null && progress.completedLevels.Contains(id);
            interactable = (!completed || active) && progress.CanStartPosition(catalog, position, true);
            string text = "Level " + position;
            if (active) text += "\nContinue";
            else if (completed) text += "\nDone";
            else if (definition != null && definition.difficulty == LevelDifficulty.Hard) text += "\nHard";
            else if (definition != null && definition.difficulty == LevelDifficulty.VeryHard) text += "\nVery Hard";
            return text;
        }

        public static int GetLatestUnlockedLevel(LevelProgressData progress)
        {
            return progress != null ? progress.GetContinuePosition(LevelCatalog.Definition) :
                LevelCatalog.Definition != null && LevelCatalog.Definition.Count > 0 ? 1 : 0;
        }

        private int _freshStartId;
        private string _freshStartAttemptId;

        public void ButtonPress()
        {
            LevelProgressData progress = LevelProgressStore.Load();
            GetButtonLabel(progress, LevelCatalog.Definition, out bool interactable);
            if (!interactable) return;
            int position = GetLatestUnlockedLevel(progress);
            if (position <= 0 && progress.activeRun != null)
            {
                if (_freshStartId != progress.activeRun.levelNumber || _freshStartAttemptId != progress.activeRun.attemptId)
                {
                    _freshStartId = progress.activeRun.levelNumber;
                    _freshStartAttemptId = progress.activeRun.attemptId;
                    RefreshButton();
                    return;
                }
                if (!LevelFlow.StartFreshAtFrontier()) Debug.LogWarning(LevelFlow.LastError);
                _freshStartId = 0;
                _freshStartAttemptId = null;
                return;
            }
            if (LevelFlow.Continue())
                LevelAnalytics.LevelSelected(LevelCatalog.GetId(LevelCatalog.GetByPosition(position)), progress.highestUnlockedLevel, "level_button");
            else Debug.LogWarning(LevelFlow.LastError);
        }
    }
}
