using Gameplay;
using UnityEngine;

namespace UI
{
    public partial class LevelTutorialController
    {
        private bool _queueMonitoring;
        private int _entryIndex = -2;
        private bool _entryDismissed;
        private bool _completionReported;
        private System.Func<bool> _placementGate;
        public int CurrentEntryIndex => _entryIndex;
        public GameObject CurrentStepInstance => currentStepInstance;

        public void SetStepContainer(Transform container) { stepContainer = container; }

        private void StartQueueTutorial(LevelSession levelSession, GameController gameController)
        {
            StopQueueTutorial();
            session = levelSession;
            game = gameController;
            _queueMonitoring = true;
            _entryIndex = -2;
            _completionReported = session.ActiveRun != null && session.ActiveRun.tutorialGuidanceCompleted;
            tutorialStartTime = Time.realtimeSinceStartup;
            _placementGate = CanPlaceDuringTutorial;
            game.TutorialPlacementAllowed = _placementGate;
            game.onTowerPlaced += HandleQueuePlacement;
            RefreshQueueEntry();
        }

        private bool CanPlaceDuringTutorial()
        {
            return !isTutorialActive || currentStepComponent == null || currentStepComponent.advanceOnGameMove;
        }

        private void RefreshQueueEntry()
        {
            int entry = game.ActiveOrderedEntryIndex;
            if (entry == _entryIndex) return;
            ClearQueueStep();
            _entryIndex = entry;
            LevelRunData run = session.ActiveRun;
            _entryDismissed = run != null && run.tutorialEntryIndex == entry && run.tutorialEntryDismissed;
            currentStepIndex = run != null && run.tutorialEntryIndex == entry ? run.tutorialStepIndex : 0;
            if (entry >= 0 && !_entryDismissed && session.Definition.OrderedQueue[entry].tutorialSteps.Count > currentStepIndex)
                ShowQueueStep(currentStepIndex);
            else
            {
                isTutorialActive = false;
                UpdateQueueTutorialVisibility();
                CompleteQueueGuidanceIfExhausted();
            }
        }

        private void ShowQueueStep(int index)
        {
            ClearQueueStep();
            currentStepIndex = index;
            var steps = session.Definition.OrderedQueue[_entryIndex].tutorialSteps;
            if (index >= steps.Count)
            {
                DismissQueueEntry();
                return;
            }
            GameObject prefab = steps[index];
            if (prefab == null) throw new System.InvalidOperationException("Missing tutorial prefab at entry " + _entryIndex + ", step " + index);
            currentStepInstance = Instantiate(prefab, stepContainer != null ? stepContainer : transform);
            currentStepInstance.SetActive(true);
            RectTransform rect = currentStepInstance.GetComponent<RectTransform>();
            if (rect != null) { rect.localScale = Vector3.one; rect.localPosition = Vector3.zero; }
            currentStepComponent = currentStepInstance.GetComponent<TutorialStep>();
            if (currentStepComponent != null) currentStepComponent.ValidateAndApply();
            var spotlight = currentStepInstance.GetComponentInChildren<TutorialPlacementSpotlight>(true);
            if (spotlight != null)
            {
                if (rulesUI != null)
                {
                    spotlight.SetHudTarget(rulesUI.GetTutorialHudTarget(spotlight.Focus));
                    spotlight.SetScoreTarget(rulesUI.GetTutorialHudTarget(TutorialPlacementSpotlight.HudFocus.Score));
                }
                spotlight.Bind(game);
            }
            UnityEngine.UI.Button button = currentStepComponent != null && currentStepComponent.continueButton != null
                ? currentStepComponent.continueButton : currentStepInstance.GetComponentInChildren<UnityEngine.UI.Button>(true);
            if (button != null) button.onClick.AddListener(AdvanceQueueStep);
            isTutorialActive = true;
            _entryDismissed = false;
            session.SetTutorialProgress(_entryIndex, currentStepIndex, false);
            LevelAnalytics.TutorialStepShown(session.StableId, AnalyticsStepIndex(), prefab.name);
            UpdateQueueTutorialVisibility();
        }

        private int AnalyticsStepIndex()
        {
            int count = currentStepIndex;
            for (int entry = 0; entry < _entryIndex; entry++) count += session.Definition.OrderedQueue[entry].tutorialSteps.Count;
            return count;
        }

        private void AdvanceQueueStep()
        {
            if (!isTutorialActive || game.state != GameController.GameState.play) return;
            ShowQueueStep(currentStepIndex + 1);
        }

        private void DismissQueueEntry()
        {
            _entryDismissed = true;
            isTutorialActive = false;
            session.SetTutorialProgress(_entryIndex, currentStepIndex, true);
            ClearQueueStep();
            UpdateQueueTutorialVisibility();
            CompleteQueueGuidanceIfExhausted();
        }

        private void CompleteQueueGuidanceIfExhausted()
        {
            if (_completionReported || isTutorialActive) return;
            int total = 0;
            for (int entry = 0; entry < session.Definition.OrderedQueue.Count; entry++)
            {
                int steps = session.Definition.OrderedQueue[entry].tutorialSteps.Count;
                total += steps;
                if (_entryIndex >= 0 && entry > _entryIndex && steps > 0) return;
            }
            _completionReported = true;
            if (session.ActiveRun != null) session.ActiveRun.tutorialGuidanceCompleted = true;
            LevelAnalytics.TutorialCompleted(session.StableId, total, Mathf.RoundToInt(Time.realtimeSinceStartup - tutorialStartTime));
            session.CompleteLevelTutorial();
            session.SaveRun();
        }

        private void HandleQueuePlacement(int column)
        {
            // Placement already passed the required-button gate; close only the consumed entry.
            if (isTutorialActive) DismissQueueEntry();
            RefreshQueueEntry();
        }

        private void UpdateQueueTutorialVisibility()
        {
            bool visible = isTutorialActive && game != null && game.state == GameController.GameState.play;
            if (currentStepInstance != null) UIPanelAnimator.SetAnimatedActive(currentStepInstance, visible);
            if (rulesUI != null) rulesUI.SetTutorialContentVisible(visible);
        }

        private void ClearQueueStep()
        {
            UIPanelAnimator.DismissAndDestroy(currentStepInstance);
            currentStepInstance = null;
            currentStepComponent = null;
        }

        private void StopQueueTutorial()
        {
            if (game != null)
            {
                game.onTowerPlaced -= HandleQueuePlacement;
                if (game.TutorialPlacementAllowed == _placementGate) game.TutorialPlacementAllowed = null;
            }
            _queueMonitoring = false;
            ClearQueueStep();
        }
    }
}
