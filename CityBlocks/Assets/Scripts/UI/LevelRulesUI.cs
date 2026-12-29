using Data_Persistence;
using Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace UI
{
    /// <summary>
    /// Manages the in-game UI overlay for both Campaign (LevelSession) and Endless modes.
    /// Controls HUD labels, power-up buttons, menu flow, win/loss popups, and the first-level tutorial.
    /// </summary>
    public class LevelRulesUI : MonoBehaviour
    {
        public static LevelRulesUI Instance { get; private set; }

        [Header("Header / Score HUD")]
        [SerializeField] private GameObject scorePanel;
        [SerializeField] private TMP_Text scoreText;
        [SerializeField] private TMP_Text recordScoreText;
        [SerializeField] private GameObject _movesPanel;
        [SerializeField] private TMP_Text movesLabel;
        [SerializeField] private ScoreFeedbackController _scoreFeedback;
        private int _deferredResult;
        private float _resultDelayRemaining;
        private bool _presentingDeferredResult;
        private const float ResultPresentationDelay = 0.25f;

        [Header("Level Objectives")]
        [SerializeField] private ObjectiveCardUI scoreObjectivesCard;
        [SerializeField] private ObjectiveCardUI startObjectivesCard;
        [SerializeField] private Sprite towerObjectiveIcon;
        [SerializeField] private Sprite scoreObjectiveIcon;
        [SerializeField] private Sprite breakableObjectiveIcon;
        [SerializeField] private Sprite fallingUnbreakableObjectiveIcon;

        [Header("Play HUD")]
        [SerializeField] private GameObject playPanel;
        [SerializeField] private Button pauseButton;
        [SerializeField] private Button deletePowerUpButton;
        [SerializeField] private TMP_Text deletePowerUpLabel;
        [SerializeField] private Button levelUpPowerUpButton;
        [SerializeField] private TMP_Text levelUpPowerUpLabel;
        [SerializeField] private Button lookAheadPowerUpButton;
        [SerializeField] private TMP_Text lookAheadPowerUpLabel;
        [SerializeField] private TMP_Text powerUpStatusLabel;

        [Header("Start / Pause Menu")]
        [SerializeField] private GameObject startPanel;
        [SerializeField] private TMP_Text startLevelLabel;
        [SerializeField] private Button playButton;
        [SerializeField] private TMP_Text playButtonLabel;
        [SerializeField] private Button startBackButton;

        [Header("Power Up Prompts")]
        [SerializeField] private GameObject powerUpPanel_Delete;
        [SerializeField] private GameObject powerUpPanel_LookAhead;
        [SerializeField] private GameObject powerUpPanel_LevelUp;

        [Header("Endless Panels")]
        [SerializeField] private GameObject levelUpPanel;
        [SerializeField] private Button continueLevelUpButton;
        [SerializeField] private GameObject endlessLossPanel;
        [SerializeField] private Button endlessLossBackButton;
        [SerializeField] private Button endlessLossRetryButton;

        [Header("Win / Loss Panels")]
        [SerializeField] private GameObject winPanel;
        [SerializeField] private WinCelebrationController _winCelebration;
        [SerializeField] private Button nextLevelButton;
        [SerializeField] private Button winMenuButton;
        private CloudServices.LevelWinRewardResult _winReward;
        private RectTransform _winRewardGrid;
        private RectTransform _winTitle;
        private (float height, float titleY, float nextY, float menuY) _compactWinLayout;
        private readonly TMP_Text[] _winRewardTiles = new TMP_Text[5];
        [SerializeField] private GameObject lossPanel;
        [SerializeField] private Button retryButton;
        [SerializeField] private Button lossMenuButton;
        [SerializeField] private Button buyExtraMovesButton;
        [SerializeField] private StoreOfferDefinition extraMovesOffer;
        [SerializeField] private StoreScreen continueStorePrefab;
        [SerializeField] private TMP_Text continueStatusLabel;
        private TMP_Text coinContinueLabel;
        private StoreScreen continueStore;
        private int lastContinueDisplay;

        [Header("Tutorial")]
        [SerializeField] private GameObject tutorialPanel;
        [SerializeField] private LevelTutorialController tutorialController;
        [SerializeField] private TMP_Text tutorialLabel;
        [SerializeField] private Button tutorialNextButton;

        private LevelSession session;
        private GameController game;
        private int tutorialStep;
        private bool isBound;
        private bool listenersRegistered;
        private bool _showingEntryObjectives;
        private int _lastMovesRemaining = -1;
        private string _lastDeleteText;
        private string _lastLevelUpText;
        private string _lastLookAheadText;
        private float _movesPulseAge = -1f;
        private float _deletePulseAge = -1f;
        private float _levelUpPulseAge = -1f;
        private float _lookAheadPulseAge = -1f;
        private Color _movesDefaultColor = new Color(0.961f, 0.961f, 0.961f, 1f);
        private bool _hasMovesDefaultColor;
        private const float CounterTickDuration = 0.15f;
        private const float CounterTickScale = 1.35f;

        public bool IsBound => isBound;
        public bool IsLevelMode => session != null || LevelFlow.IsLevelMode;
        public LevelSession Session => session;
        public GameController Game => game;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            EnsureGameControllerReference();
            RegisterListeners();

            if (!LevelFlow.IsLevelMode)
            {
                // Ensure endless save data has been loaded before setting up UI
                if (DataPersistenceController.instance != null && !DataPersistenceController.instance.HasLoaded)
                {
                    DataPersistenceController.instance.LoadGame();
                }
                InitializeEndlessMode();
            }
            else if (session == null && LevelFlow.ActiveSession != null)
            {
                Bind(LevelFlow.ActiveSession, game);
            }
        }

        private void BindScorePresentation()
        {
            _deferredResult = 0;
            if (game == null || _scoreFeedback == null) return;
            _scoreFeedback.onDisplayedScoreChanged -= Refresh;
            game.BindScoreFeedback(_scoreFeedback, game.GameplayCamera);
            _scoreFeedback.onDisplayedScoreChanged += Refresh;
        }

        private GridController _obstacleProgressGrid;

        private void BindObstaclePresentation()
        {
            if (_obstacleProgressGrid != null) _obstacleProgressGrid.onObstacleProgressChanged -= Refresh;
            _obstacleProgressGrid = game != null ? game.grid : null;
            if (_obstacleProgressGrid != null) _obstacleProgressGrid.onObstacleProgressChanged += Refresh;
        }

        private void OnEnable()
        {
            CloudServices.LevelWinRewardQueue.ClaimReported += OnWinRewardReported;
            if (game != null) { BindScorePresentation(); BindObstaclePresentation(); }
        }
        private void OnDisable()
        {
            CloudServices.LevelWinRewardQueue.ClaimReported -= OnWinRewardReported;
            _deferredResult = 0;
            if (_scoreFeedback != null) _scoreFeedback.onDisplayedScoreChanged -= Refresh;
            if (_obstacleProgressGrid != null) _obstacleProgressGrid.onObstacleProgressChanged -= Refresh;
        }

        private void Update()
        {
            AdvanceCounterPulses(Time.unscaledDeltaTime);
            // Continuously update button interactability and remaining booster count labels
            RefreshPowerUps();
            RefreshContinueControls();
            AdvanceResultPresentation(Time.unscaledDeltaTime);
        }

        public void AdvanceResultPresentation(float delta)
        {
            if (_deferredResult == 0 || _showingEntryObjectives) return;
            if (game != null)
            {
                bool valid = _deferredResult == 1 ? game.state == GameController.GameState.win :
                    game.state == GameController.GameState.lose;
                if (!valid) { _deferredResult = 0; return; }
                if (game.HasPendingScoreFeedback) return;
            }
            _resultDelayRemaining -= Mathf.Max(0f, delta);
            if (_resultDelayRemaining > 0f) return;
            int result = _deferredResult;
            _deferredResult = 0;
            _presentingDeferredResult = true;
            try
            {
                if (result == 1) ShowWin();
                else ShowLoss();
            }
            finally { _presentingDeferredResult = false; }
        }

        private void QueueResultPresentation(int result)
        {
            if (_deferredResult != result) _resultDelayRemaining = ResultPresentationDelay;
            _deferredResult = result;
            Refresh();
        }

        public void AdvanceCounterPulses(float delta)
        {
            delta = Mathf.Max(0f, delta);
            StepLabelPulse(movesLabel, ref _movesPulseAge, delta);
            StepLabelPulse(deletePowerUpLabel, ref _deletePulseAge, delta);
            StepLabelPulse(levelUpPowerUpLabel, ref _levelUpPulseAge, delta);
            StepLabelPulse(lookAheadPowerUpLabel, ref _lookAheadPulseAge, delta);
        }

        private static void StepLabelPulse(TMP_Text label, ref float age, float delta)
        {
            if (age < 0f || label == null) return;
            age += delta;
            if (age >= CounterTickDuration)
            {
                age = -1f;
                TextCenteredPulse.Reset(label.rectTransform, Vector3.one);
                return;
            }
            float t = Mathf.Clamp01(age / CounterTickDuration);
            float scale = ScoreFeedbackController.EvaluateCounterPulse(t, 1f, CounterTickScale);
            TextCenteredPulse.Apply(label.rectTransform, label, Vector3.one, scale);
        }

        /// <summary>
        /// Sets up the UI for endless mode gameplay (hiding level-specific elements like move limits).
        /// </summary>
        public void InitializeEndlessMode()
        {
            session = null;
            _showingEntryObjectives = false;
            BindObjectiveCards(null);
            EnsureGameControllerReference();

            if (DataPersistenceController.instance != null && !DataPersistenceController.instance.HasLoaded)
            {
                DataPersistenceController.instance.LoadGame();
            }

            BindScorePresentation();
            if (_scoreFeedback != null) _scoreFeedback.ClearAndSynchronize();
            HideAllOverlayPanels();

            if (_movesPanel != null) _movesPanel.SetActive(false);
            if (movesLabel != null) movesLabel.gameObject.SetActive(false);
            if (scorePanel != null) scorePanel.SetActive(true);

            if (game != null && game.state == GameController.GameState.lose)
            {
                ShowLoss();
            }
            else
            {
                UpdatePlayOrStartPanels();

                if (playButtonLabel != null)
                {
                    playButtonLabel.text = (game != null && game.HasActiveRun) ? "RESUME" : "PLAY";
                }
            }

            isBound = true;
            Refresh();
        }

        /// <summary>
        /// Binds an active Campaign level session and game controller to this UI.
        /// </summary>
        public void Bind(LevelSession levelSession, GameController gameController)
        {
            _winReward = null;
            session = levelSession;
            game = gameController;
            BindScorePresentation();
            BindObstaclePresentation();
            if (_scoreFeedback != null) _scoreFeedback.ClearAndSynchronize();
            BindObjectiveCards(session != null ? session.Definition : null);

            RegisterListeners();
            HideAllOverlayPanels();

            if (_movesPanel != null) _movesPanel.SetActive(session != null);
            if (movesLabel != null) movesLabel.gameObject.SetActive(session != null);
            if (scorePanel != null) scorePanel.SetActive(true);

            // Configure optional IAP button for purchasing additional moves
            if (buyExtraMovesButton != null)
            {
                bool hasOffer = extraMovesOffer != null &&
                                extraMovesOffer.extraMovesOnPurchase > 0 &&
                                !string.IsNullOrWhiteSpace(extraMovesOffer.productId);
                buyExtraMovesButton.gameObject.SetActive(hasOffer);
            }

            _showingEntryObjectives = session != null;
            if (_showingEntryObjectives && game != null) game.state = GameController.GameState.start;
            UpdatePlayOrStartPanels();

            if (playButtonLabel != null) playButtonLabel.text = "PLAY";

            isBound = true;
            Refresh();
        }

        /// <summary>
        /// Registers all button click event listeners once.
        /// </summary>
        private void RegisterListeners()
        {
            if (listenersRegistered) return;
            listenersRegistered = true;

            // Header & Menu buttons
            if (playButton != null) playButton.onClick.AddListener(StartGame);
            if (startBackButton != null) startBackButton.onClick.AddListener(ReturnToMenu);
            if (pauseButton != null) pauseButton.onClick.AddListener(PauseGame);

            // Power-up activation buttons
            if (deletePowerUpButton != null) deletePowerUpButton.onClick.AddListener(() => TryUsePowerUp(GameController.PowerUpType.delete));
            if (levelUpPowerUpButton != null) levelUpPowerUpButton.onClick.AddListener(() => TryUsePowerUp(GameController.PowerUpType.levelUp));
            if (lookAheadPowerUpButton != null) lookAheadPowerUpButton.onClick.AddListener(ActivateLookAhead);

            // Endless mode level up continue
            if (continueLevelUpButton != null) continueLevelUpButton.onClick.AddListener(ContinueFromLevelUp);

            // Win / Loss buttons
            if (nextLevelButton != null) nextLevelButton.onClick.AddListener(NextLevel);
            if (winMenuButton != null) winMenuButton.onClick.AddListener(ReturnToMenu);
            if (retryButton != null) retryButton.onClick.AddListener(Retry);
            if (lossMenuButton != null) lossMenuButton.onClick.AddListener(ReturnToMenu);
            if (buyExtraMovesButton != null)
            {
                coinContinueLabel = buyExtraMovesButton.GetComponentInChildren<TMP_Text>(true);
                buyExtraMovesButton.onClick.AddListener(BuyExtraMoves);
            }
            if (endlessLossBackButton != null) endlessLossBackButton.onClick.AddListener(ReturnToMenu);
            if (endlessLossRetryButton != null) endlessLossRetryButton.onClick.AddListener(Retry);

            // Tutorial
            if (tutorialNextButton != null) tutorialNextButton.onClick.AddListener(AdvanceTutorial);
        }

        /// <summary>
        /// Starts or resumes the game from the pause/start overlay.
        /// </summary>
        public void StartGame()
        {
            bool enteringLevel = _showingEntryObjectives;
            _showingEntryObjectives = false;
            SetPanelActive(startPanel, false);
            // A restored failed run still needs its loss/continue decision after the objectives.
            if (enteringLevel && session != null && session.AwaitingFailureDecision)
                return;

            if (game != null) game.state = GameController.GameState.play;
            SetPanelActive(playPanel, true);
            if (enteringLevel && ShouldShowTutorial()) ShowTutorialStep();
            Refresh();
        }

        /// <summary>
        /// Pauses the game and reveals the start/pause menu with a RESUME label.
        /// </summary>
        public void PauseGame()
        {
            if (game != null && game.IsPowerUpRequestPending) return;
            if (game != null) game.state = GameController.GameState.start;
            SetPanelActive(playPanel, false);
            SetStartButtonLayout(showBack: true);
            SetPanelActive(startPanel, true);
            if (playButtonLabel != null) playButtonLabel.text = "RESUME";

            // In endless mode, save when entering the pause menu
            if (!IsLevelMode && DataPersistenceController.instance != null)
            {
                DataPersistenceController.instance.SaveGame();
            }

            Refresh();
        }

        /// <summary>
        /// Dismisses the endless level up milestone screen and returns to active gameplay.
        /// </summary>
        public void ContinueFromLevelUp()
        {
            SetPanelActive(levelUpPanel, false);
            SetPanelActive(playPanel, true);
            if (game != null) game.state = GameController.GameState.play;
            Refresh();
        }

        /// <summary>
        /// Initiates the selected power-up mode or look-ahead display.
        /// </summary>
        public void TryUsePowerUp(GameController.PowerUpType type)
        {
            if (game == null) return;

            if (type == GameController.PowerUpType.lookAhead)
            {
                ActivateLookAhead();
                return;
            }

            if (game.TryBeginPowerUp(type))
            {
                SetPanelActive(playPanel, false);
                switch (type)
                {
                    case GameController.PowerUpType.delete:
                        SetPanelActive(powerUpPanel_Delete, true);
                        break;
                    case GameController.PowerUpType.levelUp:
                        SetPanelActive(powerUpPanel_LevelUp, true);
                        break;
                }
            }
        }

        /// <summary>
        /// Returns to the main menu scene, notifying the active session or saving/resetting endless values.
        /// </summary>
        public void ReturnToMenu()
        {
            if (_winCelebration != null) _winCelebration.Clear();
            if (session != null)
            {
                session.ReturnToMenu();
            }
            else
            {
                if (game != null && game.state == GameController.GameState.lose)
                {
                    game.ResetValuesOnLoss();
                    if (game.grid != null)
                    {
                        game.grid.ClearBoard();
                    }
                    if (DataPersistenceController.instance != null)
                    {
                        DataPersistenceController.instance.ClearSavedGame();
                    }
                }
                else
                {
                    if (DataPersistenceController.instance != null)
                    {
                        DataPersistenceController.instance.SaveGame();
                    }
                }
                LevelFlow.GoToMenu();
            }
        }

        /// <summary>
        /// Retries the current level or restarts Endless mode.
        /// </summary>
        public void Retry()
        {
            if (session != null)
            {
                session.Retry();
            }
            else
            {
                if (game != null)
                {
                    game.ResetValuesOnLoss();
                    if (game.grid != null)
                    {
                        game.grid.ClearBoard();
                    }
                }
                if (DataPersistenceController.instance != null)
                {
                    DataPersistenceController.instance.ClearSavedGame();
                }
                SceneManager.LoadScene("EndlessMode");
            }
        }

        private void BindObjectiveCards(LevelDefinition definition)
        {
            if (scoreObjectivesCard != null) scoreObjectivesCard.BindWithRemovalObjectives(definition, true, towerObjectiveIcon, scoreObjectiveIcon, breakableObjectiveIcon, fallingUnbreakableObjectiveIcon, session);
            if (startObjectivesCard != null) startObjectivesCard.BindWithRemovalObjectives(definition, false, towerObjectiveIcon, scoreObjectiveIcon, breakableObjectiveIcon, fallingUnbreakableObjectiveIcon, session);
        }

        /// <summary>
        /// Refreshes all HUD texts: scores, moves remaining, and power-up buttons.
        /// </summary>
        public void Refresh()
        {
            EnsureGameControllerReference();
            if (game == null) return;

            if (startLevelLabel != null)
            {
                LevelDefinition definition = session != null ? session.Definition : null;
                string text = "LEVEL " + (session != null ? session.CampaignPosition : Mathf.Max(1, game.level));
                if (definition != null && definition.difficulty == LevelDifficulty.Hard)
                    text += "\nHard";
                else if (definition != null && definition.difficulty == LevelDifficulty.VeryHard)
                    text += "\nVery Hard";
                startLevelLabel.text = text;
            }
            if (scoreText != null) scoreText.text = game.DisplayedScore.ToString();
            if (recordScoreText != null) recordScoreText.text = game.DisplayedRecordScore.ToString();
            if (scoreObjectivesCard != null) scoreObjectivesCard.Refresh(game.level, game.DisplayedScore);
            if (startObjectivesCard != null) startObjectivesCard.Refresh(game.level, game.DisplayedScore);

            if (session != null && movesLabel != null)
            {
                if (!_hasMovesDefaultColor)
                {
                    _movesDefaultColor = movesLabel.color;
                    _hasMovesDefaultColor = true;
                }
                int moves = session.MovesRemaining;
                movesLabel.text = moves.ToString();
                movesLabel.color = (moves > 0 && moves <= 3)
                    ? new Color(1.0f, 0.45f, 0.25f, 1.0f)
                    : _movesDefaultColor;
                if (_lastMovesRemaining >= 0 && _lastMovesRemaining != moves)
                {
                    _movesPulseAge = 0f;
                    StepLabelPulse(movesLabel, ref _movesPulseAge, 0f);
                }
                _lastMovesRemaining = moves;
            }
            else
            {
                _lastMovesRemaining = -1;
            }

            if (lookAheadPowerUpButton != null)
            {
                lookAheadPowerUpButton.gameObject.SetActive(true);
            }

            if (playButtonLabel != null && !IsLevelMode)
            {
                playButtonLabel.text = (game != null && game.HasActiveRun) ? "RESUME" : "PLAY";
            }

            RefreshPowerUps();
        }

        /// <summary>
        /// Updates the state and badge counts on all power-up buttons based on player inventory and current game state.
        /// </summary>
        private void RefreshPowerUps()
        {
            if (game == null) return;
            bool canUse = PowerUpStore.CanUse && game.state == GameController.GameState.play && !game.IsResolvingMove && !game.HasPendingComboCelebration;
            if (pauseButton != null) pauseButton.interactable = !game.IsPowerUpRequestPending;
            if (powerUpStatusLabel != null)
            {
                powerUpStatusLabel.gameObject.SetActive(game.state == GameController.GameState.play || game.state == GameController.GameState.powerUp);
                powerUpStatusLabel.text = !CloudServices.ConnectivityService.IsOnline ? "OFFLINE — connect to use power-ups" : PowerUpStore.Feedback;
            }

            // Delete Power-up
            int deleteUses = PowerUpStore.Uses(GameController.PowerUpType.delete);
            string deleteText = deleteUses.ToString();
            UpdateButtonState(deletePowerUpButton, deletePowerUpLabel, canUse && game.CanRequestPowerUp(GameController.PowerUpType.delete), deleteText);
            if (_lastDeleteText != null && _lastDeleteText != deleteText)
            {
                _deletePulseAge = 0f;
                StepLabelPulse(deletePowerUpLabel, ref _deletePulseAge, 0f);
            }
            _lastDeleteText = deleteText;

            // Level Up Power-up
            int levelUpUses = PowerUpStore.Uses(GameController.PowerUpType.levelUp);
            string levelUpText = levelUpUses.ToString();
            UpdateButtonState(levelUpPowerUpButton, levelUpPowerUpLabel, canUse && game.CanRequestPowerUp(GameController.PowerUpType.levelUp), levelUpText);
            if (_lastLevelUpText != null && _lastLevelUpText != levelUpText)
            {
                _levelUpPulseAge = 0f;
                StepLabelPulse(levelUpPowerUpLabel, ref _levelUpPulseAge, 0f);
            }
            _lastLevelUpText = levelUpText;

            // Look Ahead Power-up
            int lookAheadUses = PowerUpStore.Uses(GameController.PowerUpType.lookAhead);
            bool canUseLookAhead = canUse && game.CanRequestPowerUp(GameController.PowerUpType.lookAhead) && game.LookAheadTurnsRemaining <= 0;
            string lookAheadText = game.LookAheadTurnsRemaining > 0
                ? game.LookAheadTurnsRemaining.ToString()
                : lookAheadUses.ToString();
            UpdateButtonState(lookAheadPowerUpButton, lookAheadPowerUpLabel, canUseLookAhead, lookAheadText);
            if (_lastLookAheadText != null && _lastLookAheadText != lookAheadText)
            {
                _lookAheadPulseAge = 0f;
                StepLabelPulse(lookAheadPowerUpLabel, ref _lookAheadPulseAge, 0f);
            }
            _lastLookAheadText = lookAheadText;
        }

        /// <summary>
        /// Displays the level win popup panel.
        /// </summary>
        public void ShowWin()
        {
            if (!_presentingDeferredResult)
            {
                QueueResultPresentation(1);
                return;
            }
            RefreshWinRewards();
            if (nextLevelButton != null && session != null)
            {
                if (winMenuButton != null) winMenuButton.gameObject.SetActive(false);
                nextLevelButton.interactable = true;
                nextLevelButton.gameObject.SetActive(true);
                var next = (RectTransform)nextLevelButton.transform;
                next.anchoredPosition = new Vector2(0f, next.anchoredPosition.y);
                var label = nextLevelButton.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = "CONTINUE";
            }

            SetPanelActive(winPanel, true);
            if (_winCelebration != null) _winCelebration.Trigger();
            SetPanelActive(playPanel, false);
            Refresh();
        }

        private void OnWinRewardReported(int levelId, CloudServices.LevelWinRewardResult result)
        {
            if (session == null || game == null || game.state != GameController.GameState.win ||
                session.StableId != levelId || result == null || string.IsNullOrEmpty(result.AttemptId) ||
                session.AttemptId != result.AttemptId || _winReward?.Status == "applied") return;
            _winReward = result;
            if (winPanel != null && winPanel.activeSelf) RefreshWinRewards();
        }

        private void RefreshWinRewards()
        {
            int count = 0;
            var grants = _winReward?.Status == "applied" ? _winReward.Granted : null;
#if UNITY_EDITOR
            // Playtesting should show the current level asset, even if the development module is
            // offline or outdated. This is presentation only; wallet grants still come from Cloud Code.
            var definition = game != null && game.state == GameController.GameState.win ? session?.Definition : null;
            if (definition != null)
            {
                var reward = definition.firstWinRewards;
                grants = new System.Collections.Generic.Dictionary<string, long>
                {
                    ["COINS"] = definition.FirstWinCoins,
                    ["PU_DELETE"] = reward?.deleteUses ?? 0,
                    ["PU_LEVELUP"] = reward?.levelUpUses ?? 0,
                    ["PU_LOOKAHEAD"] = reward?.lookAheadUses ?? 0,
                    ["PU_EXTRATURNS"] = reward?.extraTurnsUses ?? 0
                };
            }
#endif
            if (grants != null)
            {
                AddWinGrant(ref count, grants, "COINS", "Coins");
                AddWinGrant(ref count, grants, "PU_DELETE", "Delete");
                AddWinGrant(ref count, grants, "PU_LEVELUP", "Level Up");
                AddWinGrant(ref count, grants, "PU_LOOKAHEAD", "Look Ahead");
                AddWinGrant(ref count, grants, "PU_EXTRATURNS", "Extra Turns");
            }
            if (_winRewardGrid == null) return;

            for (int i = count; i < _winRewardTiles.Length; i++)
                _winRewardTiles[i].transform.parent.gameObject.SetActive(false);

            bool hasRewards = count > 0;
            _winRewardGrid.gameObject.SetActive(hasRewards);
            var card = (RectTransform)_winRewardGrid.parent;
            card.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, hasRewards ? 318f : _compactWinLayout.height);
            SetAnchoredY(_winTitle, hasRewards ? 117f : _compactWinLayout.titleY);
            SetAnchoredY((RectTransform)nextLevelButton.transform, hasRewards ? -114f : _compactWinLayout.nextY);
            SetAnchoredY((RectTransform)winMenuButton.transform, hasRewards ? -114f : _compactWinLayout.menuY);
        }

        private static void SetAnchoredY(RectTransform rect, float y)
        {
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
        }

        private void AddWinGrant(ref int count, System.Collections.Generic.Dictionary<string, long> grants, string key, string label)
        {
            if (!grants.TryGetValue(key, out long amount) || amount <= 0 || !EnsureWinRewardTiles()) return;

            TMP_Text tile = _winRewardTiles[count++];
            tile.text = $"<size=23>+{amount:N0}</size>\n{label}";
            tile.transform.parent.gameObject.SetActive(true);
        }

        private bool EnsureWinRewardTiles()
        {
            if (_winRewardGrid != null) return true;
            if (winPanel == null || nextLevelButton == null || winMenuButton == null ||
                nextLevelButton.transform.parent is not RectTransform card || winMenuButton.transform.parent != card ||
                card.GetComponent<UnityEngine.UI.Image>() is not UnityEngine.UI.Image background ||
                card.GetComponentInChildren<TMP_Text>(true) is not TMP_Text title || title.transform.parent != card) return false;

            _winTitle = title.rectTransform;
            _compactWinLayout = (card.rect.height, _winTitle.anchoredPosition.y,
                ((RectTransform)nextLevelButton.transform).anchoredPosition.y,
                ((RectTransform)winMenuButton.transform).anchoredPosition.y);

            _winRewardGrid = new GameObject("WinRewardTiles", typeof(RectTransform), typeof(UnityEngine.UI.GridLayoutGroup)).GetComponent<RectTransform>();
            _winRewardGrid.gameObject.layer = card.gameObject.layer;
            _winRewardGrid.SetParent(card, false);
            _winRewardGrid.sizeDelta = new Vector2(290f, 130f);
            _winRewardGrid.anchoredPosition = new Vector2(0f, 19f);
            var layout = _winRewardGrid.GetComponent<UnityEngine.UI.GridLayoutGroup>();
            layout.cellSize = new Vector2(90f, 60f);
            layout.spacing = new Vector2(8f, 8f);
            layout.constraint = UnityEngine.UI.GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = 3;
            layout.childAlignment = TextAnchor.UpperCenter;
            for (int i = 0; i < _winRewardTiles.Length; i++)
            {
                var tile = new GameObject("RewardTile", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                tile.layer = card.gameObject.layer;
                tile.transform.SetParent(_winRewardGrid, false);
                var image = tile.GetComponent<UnityEngine.UI.Image>();
                image.sprite = background.sprite;
                image.type = background.type;
                image.pixelsPerUnitMultiplier = 8f;
                image.color = new Color(0.13f, 0.20f, 0.30f, 1f);
                image.raycastTarget = false;
                var text = CreateWinRewardText(tile.transform, title, "Value", 13f);
                text.rectTransform.anchorMin = Vector2.zero;
                text.rectTransform.anchorMax = Vector2.one;
                text.rectTransform.offsetMin = new Vector2(3f, 0f);
                text.rectTransform.offsetMax = new Vector2(-3f, 0f);
                _winRewardTiles[i] = text;
            }
            return true;
        }

        private static TMP_Text CreateWinRewardText(Transform parent, TMP_Text template, string objectName, float fontSize)
        {
            var text = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.gameObject.layer = parent.gameObject.layer;
            text.transform.SetParent(parent, false);
            text.font = template.font;
            text.fontSize = fontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>
        /// Displays the level or endless loss popup panel.
        /// </summary>
        public void ShowLoss()
        {
            if (!_presentingDeferredResult)
            {
                QueueResultPresentation(2);
                return;
            }
            SetPanelActive(playPanel, false);
            SetPanelActive(endlessLossPanel, false);
            SetPanelActive(lossPanel, true);

            if (session != null && session.CanOfferCoinContinue)
                session.NoteContinueOffered(LevelSession.CoinContinueMoves);
            RefreshContinueControls();

            Refresh();
        }

        /// <summary>
        /// Hides loss panels and restores the active play panel (e.g. after purchasing extra moves).
        /// </summary>
        public void HideLoss()
        {
            SetPanelActive(lossPanel, false);
            SetPanelActive(endlessLossPanel, false);
            SetPanelActive(playPanel, true);
        }

        private void RefreshContinueControls()
        {
            if (buyExtraMovesButton == null) return;
            bool visible = session != null && session.CanOfferCoinContinue;
            buyExtraMovesButton.gameObject.SetActive(visible);
            if (continueStatusLabel != null) continueStatusLabel.gameObject.SetActive(visible);
            if (!visible) return;
            session.NoteContinueOffered(LevelSession.CoinContinueMoves);
            bool pending = session.HasPendingCoinContinue;
            int cost = LevelSession.CoinContinueCost(session.ContinuesUsed + 1);
            buyExtraMovesButton.interactable = session.CanRequestCoinContinue;
            int display = session.ContinueBusy ? -1 : pending ? -2 : cost;
            if (coinContinueLabel != null && display != lastContinueDisplay)
            {
                lastContinueDisplay = display;
                coinContinueLabel.text = display == -1 ? "PLEASE WAIT..." : display == -2 ? "CHECK CONTINUE" :
                    "+5 MOVES — " + cost.ToString("N0") + " COINS";
            }
            if (continueStatusLabel != null)
            {
                string status = !CloudServices.ConnectivityService.IsOnline ? "Offline — connect to use coins." : session.ContinueFeedback ?? "";
                if (continueStatusLabel.text != status) continueStatusLabel.text = status;
            }
            bool navigationAllowed = !session.ContinueBusy && !pending;
            if (retryButton != null) retryButton.interactable = navigationAllowed;
            if (lossMenuButton != null) lossMenuButton.interactable = navigationAllowed;
        }

        private async void BuyExtraMoves()
        {
            if (session == null || !session.CanRequestCoinContinue) return;
            if (!session.HasPendingCoinContinue && CloudServices.PlayerWallet.Coins < LevelSession.CoinContinueCost(session.ContinuesUsed + 1))
            {
                LevelAnalytics.InsufficientFunds("coins", LevelSession.CoinContinueCost(session.ContinuesUsed + 1) - CloudServices.PlayerWallet.Coins,
                    "continue", "Level " + session.CampaignPosition);
                OpenContinueStore(); return;
            }
            await session.BuyCoinContinueAsync();
            if (this == null || session == null) return;
            if (session.AwaitingFailureDecision && !session.HasPendingCoinContinue && session.ContinueInsufficient)
            {
                LevelAnalytics.InsufficientFunds("coins", session.ContinueShortfall, "continue", "Level " + session.CampaignPosition);
                OpenContinueStore();
            }
            RefreshContinueControls();
        }

        private void OpenContinueStore()
        {
            if (continueStorePrefab == null || session == null || !session.AwaitingFailureDecision ||
                lossPanel == null || !lossPanel.activeInHierarchy) return;
            if (continueStore == null) continueStore = Instantiate(continueStorePrefab);
            var failedSession = session;
            string failedAttempt = session.AttemptId;
            if (continueStore.TryOpenForContinue(() => RestoreContinuePanel(failedSession, failedAttempt)))
                lossPanel.SetActive(false); // Remove the higher-sorted loss overlay and its raycasts immediately.
        }

        private void RestoreContinuePanel(LevelSession failedSession, string failedAttempt)
        {
            if (this == null || !isActiveAndEnabled || session == null || session != failedSession ||
                session.AttemptId != failedAttempt || !session.AwaitingFailureDecision) return;
            RefreshContinueControls();
            SetPanelActive(lossPanel, true);
        }

        /// <summary>
        /// Activates the Look Ahead preview booster.
        /// </summary>
        public void ActivateLookAhead()
        {
            if (game != null && game.ActivateLookAhead())
            {
                Refresh();
            }
        }

        /// <summary>
        /// Alias for ActivateLookAhead.
        /// </summary>
        public void ActivatePreview() => ActivateLookAhead();

        /// <summary>
        /// Continues from a campaign win to the next level or the main menu.
        /// </summary>
        public void NextLevel()
        {
            if (session == null || session.Definition == null || game == null || game.state != GameController.GameState.win) return;
            if (session.Definition.returnToMainMenuAfterCompletion || LevelCatalog.NextInOrder(session.Definition) == null)
            {
                ReturnToMenu();
                return;
            }

            if (_winCelebration != null) _winCelebration.Clear();
            session.NextLevel();
        }

        /// <summary>
        /// Advances through the step-by-step tutorial cards or finishes it and begins play.
        /// </summary>
        public void AdvanceTutorial()
        {
            if (tutorialController != null && tutorialController.IsTutorialActive)
            {
                tutorialController.AdvanceStep();
                return;
            }

            if (session == null || session.Definition.UsesPrefabDefinition) return;
            tutorialStep++;

            if (tutorialStep < session.Definition.tutorialSteps.Count)
            {
                ShowTutorialStep();
                return;
            }

            SetPanelActive(tutorialPanel, false);
            session.CompleteLevelTutorial();

            if (game != null)
            {
                game.state = GameController.GameState.play;
            }

            SetPanelActive(playPanel, true);
            Refresh();
        }

        internal RectTransform GetTutorialHudTarget(TutorialPlacementSpotlight.HudFocus focus)
        {
            switch (focus)
            {
                case TutorialPlacementSpotlight.HudFocus.Score: return scoreText != null ? scoreText.transform.parent as RectTransform : null;
                case TutorialPlacementSpotlight.HudFocus.LevelUp: return levelUpPowerUpButton != null ? levelUpPowerUpButton.transform as RectTransform : null;
                case TutorialPlacementSpotlight.HudFocus.Delete: return deletePowerUpButton != null ? deletePowerUpButton.transform as RectTransform : null;
                case TutorialPlacementSpotlight.HudFocus.LookAhead: return lookAheadPowerUpButton != null ? lookAheadPowerUpButton.transform as RectTransform : null;
                default: return null;
            }
        }

        public void SetTutorialContentVisible(bool visible)
        {
            SetPanelActive(tutorialPanel, visible);
        }

        public void SetPlayPanelVisible(bool visible)
        {
            SetPanelActive(playPanel, visible);
        }

        public void OnTutorialCompleted()
        {
            SetPanelActive(tutorialPanel, false);
            if (game != null && game.state == GameController.GameState.start)
                game.state = GameController.GameState.play;
            SetPanelActive(playPanel, game != null && game.state == GameController.GameState.play);
            Refresh();
        }

        private bool ShouldShowTutorial()
        {
            if (session == null || session.Definition == null) return false;
            if (session.Definition.UsesPrefabDefinition)
            {
                foreach (PrefabQueueEntry entry in session.Definition.OrderedQueue)
                    if (entry.tutorialSteps != null && entry.tutorialSteps.Count > 0) return true;
                return false;
            }
            return session.Definition.tutorialSteps != null && session.Definition.tutorialSteps.Exists(step => step != null);
        }

        private void ShowTutorialStep()
        {
            if (session == null) return;

            if (tutorialController == null)
            {
                tutorialController = GetComponentInChildren<LevelTutorialController>(true);
                if (tutorialController == null && session.Definition.UsesPrefabDefinition)
                {
                    tutorialController = gameObject.AddComponent<LevelTutorialController>();
                    tutorialController.SetStepContainer(tutorialPanel != null ? tutorialPanel.transform : transform);
                }
            }

            if (tutorialPanel != null)
            {
                tutorialPanel.SetActive(true);
            }

            if (game != null)
            {
                game.state = GameController.GameState.play;
            }
            SetPanelActive(playPanel, true);

            if (tutorialController != null)
            {
                tutorialController.Initialize(this);
                tutorialController.StartTutorial(session, game);
                return;
            }

            // Fallback if tutorialController is not assigned
            if (tutorialPanel == null) return;
            GameObject currentTutorialPanel = Instantiate(session.Definition.tutorialSteps[tutorialStep], tutorialPanel.transform);
            currentTutorialPanel.transform.SetParent(tutorialPanel.transform);
            SetPanelActive(playPanel, true);
        }

        private void EnsureGameControllerReference()
        {
            if (game == null)
            {
                game = GameController.instance ?? FindAnyObjectByType<GameController>();
            }
        }

        private void HideAllOverlayPanels()
        {
            if (winPanel != null) winPanel.SetActive(false);
            if (lossPanel != null) lossPanel.SetActive(false);
            if (endlessLossPanel != null) endlessLossPanel.SetActive(false);
            if (tutorialPanel != null) tutorialPanel.SetActive(false);
            if (levelUpPanel != null) levelUpPanel.SetActive(false);
            if (powerUpPanel_Delete != null) powerUpPanel_Delete.SetActive(false);
            if (powerUpPanel_LookAhead != null) powerUpPanel_LookAhead.SetActive(false);
            if (powerUpPanel_LevelUp != null) powerUpPanel_LevelUp.SetActive(false);
        }

        private float? _playButtonWithBackX;

        private void SetStartButtonLayout(bool showBack)
        {
            if (startBackButton != null) startBackButton.gameObject.SetActive(showBack);
            if (playButton == null) return;

            var rect = (RectTransform)playButton.transform;
            Vector2 position = rect.anchoredPosition;
            _playButtonWithBackX ??= position.x;
            position.x = showBack ? _playButtonWithBackX.Value : 0f;
            rect.anchoredPosition = position;
        }

        private void UpdatePlayOrStartPanels()
        {
            bool isPlaying = game != null && game.state == GameController.GameState.play;
            SetStartButtonLayout(showBack: !_showingEntryObjectives);
            SetPanelActive(startPanel, !isPlaying);
            SetPanelActive(playPanel, isPlaying);
        }

        private static void SetPanelActive(GameObject panel, bool active)
        {
            if (!active && panel != null)
            {
                WinCelebrationController celebration = panel.GetComponent<WinCelebrationController>();
                if (celebration != null) celebration.Clear();
            }
            UIPanelAnimator.SetAnimatedActive(panel, active);
        }

        private static void UpdateButtonState(Button button, TMP_Text label, bool interactable, string labelText)
        {
            if (button != null) button.interactable = interactable;
            if (label != null) label.text = labelText;
        }
    }
}

