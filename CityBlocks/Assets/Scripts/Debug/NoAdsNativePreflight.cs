#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace CloudServices.Debugging
{
    /// <summary>Read-only device preflight. Never owns a store controller or initiates purchases.</summary>
    public sealed class NoAdsNativePreflight : MonoBehaviour
    {
        private UnityEngine.UI.Button _openButton;
        private UnityEngine.UI.Button _connectButton;
        private UnityEngine.UI.Button _receiptButton;
        private UnityEngine.UI.Button _inspectButton;
        private UnityEngine.UI.Button _sandboxAcknowledgeButton;
        private UnityEngine.UI.Button _sandboxStartButton;
        private UnityEngine.UI.Button _sandboxBuyButton;
        private UnityEngine.UI.Button _smallSandboxStartButton;
        private UnityEngine.UI.Button _smallSandboxBuyButton;
        private bool _smallPurchaseAcknowledged;
        private UnityEngine.UI.Button _mediumSandboxStartButton;
        private UnityEngine.UI.Button _mediumSandboxBuyButton;
        private bool _mediumPurchaseAcknowledged;
        private UnityEngine.UI.Button _largeSandboxStartButton;
        private UnityEngine.UI.Button _megaSandboxStartButton;
        private UnityEngine.UI.Button _bundleSandboxBuyButton;
        private bool _bundlePurchaseAcknowledged;
        private GameObject _smallMediumRow;
        private GameObject _largeMegaRow;
        private UnityEngine.UI.Button _reconcileButton;
        private UnityEngine.UI.Button _restoreButton;
        private UnityEngine.UI.Button _simulationButton;
        private UnityEngine.UI.Button _adSimulationButton;
        private GameObject _simulationRow;
        private bool _simulationSelected;
        private bool _adSimulationSelected;
        private string _simulationStatus;
        private bool _restoreAcknowledged;
        private bool _reconciliationAcknowledged;
        private bool _sandboxAcknowledged;
        private TMPro.TMP_Text _status;
        private GameObject _dialog;
        private RectTransform _safeArea;
        private Rect _lastSafeArea;
        private Vector2Int _lastScreenSize;
        private string _lastStatus;
        private bool _connecting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (!DeviceAllowed()) return;
            var host = new GameObject("No Ads Native Preflight");
            DontDestroyOnLoad(host);
            host.AddComponent<NoAdsNativePreflight>();
        }

        private static bool DeviceAllowed() => !Application.isEditor && Debug.isDebugBuild &&
            Application.platform == RuntimePlatform.IPhonePlayer && CloudBootstrap.EnvironmentName == "development";

        private void Awake()
        {
            if (!DeviceAllowed()) return;
            BuildUi();
        }

        private void BuildUi()
        {
            var canvasObject = new GameObject("PreflightCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = canvasObject.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(393, 852);
            scaler.matchWidthOrHeight = 0.5f;
            var safe = new GameObject("SafeArea", typeof(RectTransform));
            safe.transform.SetParent(canvasObject.transform, false);
            _safeArea = (RectTransform)safe.transform;
            ApplySafeArea();

            _openButton = Button(_safeArea, "OpenPreflight", "NO ADS DEVICE PREFLIGHT", () => _dialog.SetActive(true));
            var openRect = (RectTransform)_openButton.transform;
            openRect.anchorMin = openRect.anchorMax = new Vector2(0.5f, 1);
            openRect.pivot = new Vector2(0.5f, 1);
            // Keep the development launcher below the account gear, coin balance and badge row.
            openRect.anchoredPosition = new Vector2(0, -112);
            openRect.sizeDelta = new Vector2(330, 42);

            _dialog = new GameObject("ReadOnlyPreflightDialog", typeof(RectTransform), typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.VerticalLayoutGroup));
            _dialog.transform.SetParent(_safeArea, false);
            var dialogRect = (RectTransform)_dialog.transform;
            dialogRect.anchorMin = Vector2.zero;
            dialogRect.anchorMax = Vector2.one;
            dialogRect.offsetMin = new Vector2(12, 12);
            dialogRect.offsetMax = new Vector2(-12, -12);
            var background = _dialog.GetComponent<UnityEngine.UI.Image>();
            background.pixelsPerUnitMultiplier = 8f;
            background.color = new Color(0.025f, 0.035f, 0.05f, 1);
            background.raycastTarget = true;
            var layout = _dialog.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 14, 14);
            layout.spacing = 10;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            var heading = Label(_dialog.transform, "Heading", "NO ADS — DEVICE TESTS\nInspect retained purchases read-only, or choose a native test mode. Relaunch to change modes. Never repeat an uncertain purchase.", 17);
            heading.gameObject.AddComponent<UnityEngine.UI.LayoutElement>().preferredHeight = 112;
            _status = Label(_dialog.transform, "SanitizedStatus", "Open in MainMenu, sign in online, then connect manually.", 16);
            var statusLayout = _status.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
            statusLayout.minHeight = 60;
            statusLayout.flexibleHeight = 1;
            _inspectButton = Button(_dialog.transform, "InspectRetainedPurchase", "INSPECT RETAINED PURCHASE", InspectRetained);
            _connectButton = Button(_dialog.transform, "ConnectReadOnly", "CONNECT READ-ONLY / FETCH NO ADS", Connect);
            _receiptButton = Button(_dialog.transform, "RefreshReceipt", "REFRESH RECEIPT (MAY PROMPT)", () => Gameplay.UnityIapProvider.Instance?.RefreshAppleReceipt());
            _sandboxAcknowledgeButton = Button(_dialog.transform, "AcknowledgeSandbox", "APPLE SANDBOX TESTER: NOT ACKNOWLEDGED", () =>
            {
                _sandboxAcknowledged = !_sandboxAcknowledged;
                _sandboxAcknowledgeButton.GetComponentInChildren<TMPro.TMP_Text>().text = _sandboxAcknowledged ?
                    "APPLE SANDBOX TESTER: ACKNOWLEDGED" : "APPLE SANDBOX TESTER: NOT ACKNOWLEDGED";
            });
            _sandboxStartButton = Button(_dialog.transform, "StartSandboxNoAds", "START NO ADS SANDBOX MODE", StartSandbox);
            _sandboxBuyButton = Button(_dialog.transform, "BuySandboxNoAds", "BUY NO ADS — ONE SANDBOX TEST", BuySandbox);
            _sandboxBuyButton.gameObject.SetActive(false);
            // Selection buttons share rows so the idle dialog keeps its previous height on small screens.
            _smallMediumRow = Row(_dialog.transform, "SmallMediumChoices");
            _smallSandboxStartButton = Button(_smallMediumRow.transform, "StartSandboxSmall", "SELECT SMALL SANDBOX", StartSmallSandbox);
            _mediumSandboxStartButton = Button(_smallMediumRow.transform, "StartSandboxMedium", "SELECT MEDIUM SANDBOX", StartMediumSandbox);
            _largeMegaRow = Row(_dialog.transform, "LargeMegaChoices");
            _largeSandboxStartButton = Button(_largeMegaRow.transform, "StartSandboxLarge", "SELECT LARGE SANDBOX", () => StartBundleSandbox(false));
            _megaSandboxStartButton = Button(_largeMegaRow.transform, "StartSandboxMega", "SELECT MEGA SANDBOX", () => StartBundleSandbox(true));
            _smallSandboxBuyButton = Button(_dialog.transform, "BuySandboxSmall", "BUY SMALL — ACKNOWLEDGE ONE TEST", BuySmallSandbox);
            _smallSandboxBuyButton.gameObject.SetActive(false);
            _mediumSandboxBuyButton = Button(_dialog.transform, "BuySandboxMedium", "BUY MEDIUM — ACKNOWLEDGE ONE TEST", BuyMediumSandbox);
            _mediumSandboxBuyButton.gameObject.SetActive(false);
            _bundleSandboxBuyButton = Button(_dialog.transform, "BuySandboxBundle", "BUY SELECTED BUNDLE — ACKNOWLEDGE ONE TEST", BuyBundleSandbox);
            _bundleSandboxBuyButton.gameObject.SetActive(false);
            _reconcileButton = Button(_dialog.transform, "ReconcileRetainedNoAds", "RECONCILE RETAINED NO ADS", ReconcileRetained);
            _restoreButton = Button(_dialog.transform, "RestoreValidatedNoAds", "RESTORE NO ADS — EXISTING OWNERSHIP", RestoreValidated);
            _simulationRow = new GameObject("SimulationChoices", typeof(RectTransform), typeof(UnityEngine.UI.HorizontalLayoutGroup),
                typeof(UnityEngine.UI.LayoutElement));
            _simulationRow.transform.SetParent(_dialog.transform, false);
            _simulationRow.GetComponent<UnityEngine.UI.LayoutElement>().preferredHeight = 52;
            var simulations = _simulationRow.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            simulations.spacing = 8;
            simulations.childControlWidth = simulations.childControlHeight = true;
            simulations.childForceExpandWidth = true;
            simulations.childForceExpandHeight = false;
            _simulationButton = Button(_simulationRow.transform, "SimulateNoAdsRecovery", "RUN SIMULATED NO ADS RECOVERY", RunRecoverySimulation);
            _adSimulationButton = Button(_simulationRow.transform, "SimulateAdCancellation", "RUN SIMULATED AD CANCELLATION", RunAdCancellationSimulation);
            Button(_dialog.transform, "Close", "CLOSE", () => _dialog.SetActive(false));
            _dialog.SetActive(false);
        }

        private static TMPro.TextMeshProUGUI Label(Transform parent, string name, string text, float size)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
            host.transform.SetParent(parent, false);
            var label = host.GetComponent<TMPro.TextMeshProUGUI>();
            label.font = TMPro.TMP_Settings.defaultFontAsset;
            label.text = text;
            label.fontSize = size;
            label.color = Color.white;
            label.richText = false;
            label.raycastTarget = false;
            label.textWrappingMode = TMPro.TextWrappingModes.Normal;
            return label;
        }

        private UnityEngine.UI.Button Button(Transform parent, string name, string text, UnityEngine.Events.UnityAction action)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.Button), typeof(UnityEngine.UI.LayoutElement));
            host.transform.SetParent(parent, false);
            var image = host.GetComponent<UnityEngine.UI.Image>();
            image.pixelsPerUnitMultiplier = 8f;
            image.color = new Color(0.18f, 0.24f, 0.30f, 1);
            image.raycastTarget = true;
            var button = host.GetComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() =>
            {
                if (!_simulationSelected || name == "Close" || name == "OpenPreflight") action();
            });
            host.GetComponent<UnityEngine.UI.LayoutElement>().preferredHeight = 52;
            var label = Label(host.transform, "Label", text, 15);
            label.alignment = TMPro.TextAlignmentOptions.Center;
            var rect = (RectTransform)label.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(6, 4);
            rect.offsetMax = new Vector2(-6, -4);
            return button;
        }

        private bool BeginSimulation(bool adCancellation)
        {
            if (!DeviceAllowed() || _connecting || _simulationSelected ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return false;
            var provider = Gameplay.UnityIapProvider.Instance;
            if (provider != null && (provider.BundleSandboxStarted || provider.MediumSandboxStarted || provider.SmallSandboxStarted || provider.StorePriceModeSelected || provider.NativePreflightStarted || provider.SandboxNoAdsStarted ||
                provider.RetainedInspectionSelected || provider.ReconciliationSelected || provider.ValidatedRestoreSelected)) return false;
            _simulationSelected = true;
            _adSimulationSelected = adCancellation;
            _simulationButton.interactable = false;
            _adSimulationButton.interactable = false;
            return true;
        }

        private async void RunRecoverySimulation()
        {
            if (!BeginSimulation(false)) return;
            _simulationStatus = "SIMULATION — NOT REINSTALL VERIFICATION\nRunning detached checks...";
            try { _simulationStatus = await Gameplay.UnityIapProvider.RunNoAdsRecoverySimulationAsync(); }
            catch (System.Exception) { _simulationStatus = "SIMULATION — NOT REINSTALL VERIFICATION\nFAILED: fixture could not complete. No real recovery was requested."; }
        }

        private void RunAdCancellationSimulation()
        {
            if (!BeginSimulation(true)) return;
            try { _simulationStatus = Gameplay.NoAdsAdCancellationSimulation.Run(); }
            catch (System.Exception) { _simulationStatus = "SIMULATION — NOT LIVE AD-NETWORK VERIFICATION\nFAILED: detached fixture could not complete. No live ad operation requested."; }
        }

        private bool AcknowledgeValidatedRestore()
        {
            if (_restoreAcknowledged) return true;
            _restoreAcknowledged = true;
            _restoreButton.GetComponentInChildren<TMPro.TMP_Text>().text = "CONFIRM RESTORE — NO NEW PURCHASE";
            return false;
        }

        private async void RestoreValidated()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || provider == null || !DeviceAllowed() || !provider.CanStartValidatedRestore ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            if (!AcknowledgeValidatedRestore()) return;
            _connecting = true;
            try { await provider.RestoreValidatedNoAdsAsync(_restoreAcknowledged); }
            finally { _connecting = false; }
        }

        private async void ReconcileRetained()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            if (!_reconciliationAcknowledged)
            {
                _reconciliationAcknowledged = true;
                _reconcileButton.GetComponentInChildren<TMPro.TMP_Text>().text = "CONFIRM RECONCILE — MAY GRANT NO ADS";
                return;
            }
            _connecting = true;
            try { await provider.ReconcileRetainedNoAdsAsync(_reconciliationAcknowledged); }
            finally { _connecting = false; }
        }

        private async void InspectRetained()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.InspectRetainedPurchaseAsync(); }
            finally { _connecting = false; }
        }

        private async void Connect()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || provider == null || !DeviceAllowed() || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.StartNoAdsPreflightAsync(); }
            finally { _connecting = false; }
        }

        private async void StartSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.StartNoAdsSandboxAsync(_sandboxAcknowledged); }
            finally { _connecting = false; }
        }

        private async void BuySandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.BuySandboxNoAdsAsync(_sandboxAcknowledged); }
            finally { _connecting = false; }
        }

        private async void StartSmallSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.StartSmallSandboxAsync(_sandboxAcknowledged); }
            finally { _connecting = false; }
        }

        private bool AcknowledgeSmallPurchase()
        {
            if (_smallPurchaseAcknowledged) return true;
            _smallPurchaseAcknowledged = true;
            _smallSandboxBuyButton.GetComponentInChildren<TMPro.TMP_Text>().text = "CONFIRM BUY SMALL — ONE SANDBOX TEST";
            return false;
        }

        private async void BuySmallSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                !provider.CanBuySmallSandbox || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            if (!AcknowledgeSmallPurchase()) return;
            _connecting = true;
            try { await provider.BuySmallSandboxAsync(_smallPurchaseAcknowledged); }
            finally { _connecting = false; }
        }

        private async void StartMediumSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await provider.StartMediumSandboxAsync(_sandboxAcknowledged); }
            finally { _connecting = false; }
        }

        private bool AcknowledgeMediumPurchase()
        {
            if (_mediumPurchaseAcknowledged) return true;
            _mediumPurchaseAcknowledged = true;
            _mediumSandboxBuyButton.GetComponentInChildren<TMPro.TMP_Text>().text = "CONFIRM BUY MEDIUM — ONE SANDBOX TEST";
            return false;
        }

        private async void BuyMediumSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                !provider.CanBuyMediumSandbox || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            if (!AcknowledgeMediumPurchase()) return;
            _connecting = true;
            try { await provider.BuyMediumSandboxAsync(_mediumPurchaseAcknowledged); }
            finally { _connecting = false; }
        }

        private static GameObject Row(Transform parent, string name)
        {
            var row = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.HorizontalLayoutGroup), typeof(UnityEngine.UI.LayoutElement));
            row.transform.SetParent(parent, false);
            row.GetComponent<UnityEngine.UI.LayoutElement>().preferredHeight = 52;
            var layout = row.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            layout.spacing = 8;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return row;
        }

        private async void StartBundleSandbox(bool mega)
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            _connecting = true;
            try { await (mega ? provider.StartMegaSandboxAsync(_sandboxAcknowledged) : provider.StartLargeSandboxAsync(_sandboxAcknowledged)); }
            finally { _connecting = false; }
        }

        private bool AcknowledgeBundlePurchase()
        {
            if (_bundlePurchaseAcknowledged) return true;
            _bundlePurchaseAcknowledged = true;
            var provider = Gameplay.UnityIapProvider.Instance;
            string label = provider == null ? "BUNDLE" : provider.BundleSandboxLabel.ToUpperInvariant();
            _bundleSandboxBuyButton.GetComponentInChildren<TMPro.TMP_Text>().text = "CONFIRM BUY " + label + " — ONE SANDBOX TEST";
            return false;
        }

        private async void BuyBundleSandbox()
        {
            var provider = Gameplay.UnityIapProvider.Instance;
            if (_connecting || _simulationSelected || !_sandboxAcknowledged || provider == null || !DeviceAllowed() ||
                !provider.CanBuyBundleSandbox || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu") return;
            if (!AcknowledgeBundlePurchase()) return;
            _connecting = true;
            try { await provider.BuyBundleSandboxAsync(_bundlePurchaseAcknowledged); }
            finally { _connecting = false; }
        }

        private void ApplySafeArea()
        {
            _lastSafeArea = Screen.safeArea;
            _lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            if (Screen.width <= 0 || Screen.height <= 0) return;
            _safeArea.anchorMin = new Vector2(_lastSafeArea.xMin / Screen.width, _lastSafeArea.yMin / Screen.height);
            _safeArea.anchorMax = new Vector2(_lastSafeArea.xMax / Screen.width, _lastSafeArea.yMax / Screen.height);
            _safeArea.offsetMin = _safeArea.offsetMax = Vector2.zero;
        }

        private void RefreshLauncher(bool menu)
        {
            bool blocked = global::UI.AccountSettingsPanel.IsVisible || global::UI.StoreScreen.IsVisible || global::UI.PurchaseResultModal.IsVisible;
            bool showLauncher = menu && !blocked;
            if (_openButton.gameObject.activeSelf != showLauncher) _openButton.gameObject.SetActive(showLauncher);
            if (blocked && _dialog.activeSelf) _dialog.SetActive(false); // UI only; no store operation or attempt flags reset.
        }

        private void Update()
        {
            if (_openButton == null) return;
            bool menu = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu";
            RefreshLauncher(menu);
            if (!menu) _dialog.SetActive(false);
            if (_lastSafeArea != Screen.safeArea || _lastScreenSize.x != Screen.width || _lastScreenSize.y != Screen.height) ApplySafeArea();
            var provider = Gameplay.UnityIapProvider.Instance;
            bool readOnly = provider != null && provider.NativePreflightStarted;
            bool sandbox = provider != null && provider.SandboxNoAdsStarted;
            bool inspection = provider != null && provider.RetainedInspectionSelected;
            bool reconciliation = provider != null && provider.ReconciliationSelected;
            bool restore = provider != null && provider.ValidatedRestoreSelected;
            bool small = provider != null && provider.SmallSandboxStarted;
            bool medium = provider != null && provider.MediumSandboxStarted;
            bool bundle = provider != null && provider.BundleSandboxStarted;
            bool priceOnly = provider != null && provider.StorePriceModeSelected;
            bool idle = !readOnly && !sandbox && !inspection && !reconciliation && !restore && !small && !medium && !bundle && !priceOnly;
            _simulationRow.SetActive(idle || _simulationSelected);
            _simulationButton.gameObject.SetActive(_simulationSelected ? !_adSimulationSelected : idle);
            _adSimulationButton.gameObject.SetActive(_simulationSelected ? _adSimulationSelected : idle);
            _simulationButton.interactable = menu && DeviceAllowed() && !_connecting && idle && !_simulationSelected;
            _adSimulationButton.interactable = _simulationButton.interactable;
            if (_simulationSelected)
            {
                _restoreButton.gameObject.SetActive(false);
                _reconcileButton.gameObject.SetActive(false);
                _inspectButton.gameObject.SetActive(false);
                _connectButton.gameObject.SetActive(false);
                _receiptButton.gameObject.SetActive(false);
                _sandboxAcknowledgeButton.gameObject.SetActive(false);
                _sandboxStartButton.gameObject.SetActive(false);
                _sandboxBuyButton.gameObject.SetActive(false);
                _smallSandboxStartButton.gameObject.SetActive(false);
                _smallSandboxBuyButton.gameObject.SetActive(false);
                _mediumSandboxStartButton.gameObject.SetActive(false);
                _mediumSandboxBuyButton.gameObject.SetActive(false);
                _largeSandboxStartButton.gameObject.SetActive(false);
                _megaSandboxStartButton.gameObject.SetActive(false);
                _bundleSandboxBuyButton.gameObject.SetActive(false);
                _smallMediumRow.SetActive(false);
                _largeMegaRow.SetActive(false);
                if (_status.text != _simulationStatus)_status.text = _simulationStatus;
                return;
            }
            _restoreButton.gameObject.SetActive(idle || restore);
            _restoreButton.interactable = menu && !_connecting && provider != null && provider.CanStartValidatedRestore;
            _reconcileButton.gameObject.SetActive(idle || reconciliation);
            _reconcileButton.interactable = menu && !_connecting && _sandboxAcknowledged && provider != null && provider.CanStartReconciliation;
            _inspectButton.gameObject.SetActive(idle || inspection);
            _inspectButton.interactable = menu && !_connecting && provider != null && provider.CanInspectRetainedPurchase;
            _connectButton.gameObject.SetActive(!sandbox && !inspection && !reconciliation && !restore && !small && !medium && !bundle && !priceOnly);
            _receiptButton.gameObject.SetActive((readOnly || sandbox) && !small && !medium && !bundle && !priceOnly);
            _smallMediumRow.SetActive(idle);
            _largeMegaRow.SetActive(idle);
            _largeSandboxStartButton.gameObject.SetActive(idle);
            _megaSandboxStartButton.gameObject.SetActive(idle);
            _bundleSandboxBuyButton.gameObject.SetActive(bundle);
            _largeSandboxStartButton.interactable = menu && !_connecting && provider != null && idle && _sandboxAcknowledged &&
                CloudBootstrap.IsSignedIn && ConnectivityService.IsOnline;
            _megaSandboxStartButton.interactable = _largeSandboxStartButton.interactable;
            _bundleSandboxBuyButton.interactable = menu && !_connecting && _sandboxAcknowledged && bundle && provider.CanBuyBundleSandbox;
            _sandboxAcknowledgeButton.gameObject.SetActive(idle);
            _sandboxStartButton.gameObject.SetActive(idle);
            _sandboxBuyButton.gameObject.SetActive(sandbox);
            _smallSandboxStartButton.gameObject.SetActive(idle);
            _smallSandboxBuyButton.gameObject.SetActive(small);
            _smallSandboxStartButton.interactable = menu && !_connecting && provider != null && idle && _sandboxAcknowledged &&
                CloudBootstrap.IsSignedIn && ConnectivityService.IsOnline;
            _smallSandboxBuyButton.interactable = menu && !_connecting && _sandboxAcknowledged && small && provider.CanBuySmallSandbox;
            _mediumSandboxStartButton.gameObject.SetActive(idle);
            _mediumSandboxBuyButton.gameObject.SetActive(medium);
            _mediumSandboxStartButton.interactable = menu && !_connecting && provider != null && idle && _sandboxAcknowledged &&
                CloudBootstrap.IsSignedIn && ConnectivityService.IsOnline;
            _mediumSandboxBuyButton.interactable = menu && !_connecting && _sandboxAcknowledged && medium && provider.CanBuyMediumSandbox;
            _connectButton.interactable = menu && !_connecting && provider != null && idle &&
                CloudBootstrap.IsSignedIn && ConnectivityService.IsOnline;
            _sandboxStartButton.interactable = menu && !_connecting && provider != null && idle && _sandboxAcknowledged &&
                CloudBootstrap.IsSignedIn && ConnectivityService.IsOnline;
            _sandboxBuyButton.interactable = menu && !_connecting && _sandboxAcknowledged && sandbox && provider.CanBuySandboxNoAds;
            _receiptButton.interactable = menu && provider != null &&
                (sandbox ? provider.CanRefreshSandboxReceipt : provider.CanRefreshPreflightReceipt);
            string status = provider == null ? "Waiting for the existing IAP provider." : provider.NativePreflightStatus;
            if (priceOnly) status = "PRICE-ONLY MODE SELECTED\nRelaunch, then select Small Sandbox or Medium Sandbox BEFORE opening Store. No purchase or mode conversion permitted in this launch.";
            if (status != _lastStatus) { _lastStatus = status; _status.text = status; }
        }
    }
}
#endif
