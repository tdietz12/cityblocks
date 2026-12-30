using Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UI
{
    public class PlayButton_MainMenu : MonoBehaviour
    {
        internal const int DefaultEndlessUnlockLevel = 101; // Campaign position 10.
        [Min(1)] public int endlessUnlockLevel = DefaultEndlessUnlockLevel;

        private Button button;
        private TMP_Text label;

        private void Start()
        {
            button = GetComponent<Button>();
            label = GetComponentInChildren<TMP_Text>();
            if (button != null) button.onClick.AddListener(ButtonPress);
            RefreshUnlockState();
        }

        private void OnEnable()
        {
            LevelProgressStore.Saved += RefreshUnlockState;
            if (button == null) button = GetComponent<Button>();
            if (label == null) label = GetComponentInChildren<TMP_Text>();
            RefreshUnlockState();
        }

        private void OnDisable() => LevelProgressStore.Saved -= RefreshUnlockState;

        private void RefreshUnlockState()
        {
            if (button == null) return;
            bool unlocked = LevelProgressStore.Load().completedLevels.Contains(endlessUnlockLevel);
            button.interactable = unlocked;
            int requiredPosition = LevelCatalog.GetPosition(LevelCatalog.GetById(endlessUnlockLevel));
            if (label != null)
                label.text = unlocked ? "Endless Mode" : requiredPosition > 0
                    ? "Endless Mode\nClear Level " + requiredPosition : "Endless Mode\nRequired level unavailable";
        }

        public void ButtonPress()
        {
            LevelProgressData progress = LevelProgressStore.Load();
            if (!progress.completedLevels.Contains(endlessUnlockLevel)) return;
            LevelAnalytics.LevelSelected(0, progress.highestUnlockedLevel, "endless_button");
            SceneManager.LoadScene("EndlessMode");
        }
    }
}
