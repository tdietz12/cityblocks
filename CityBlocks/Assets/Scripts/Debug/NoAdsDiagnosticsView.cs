#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;

namespace CloudServices.Debugging
{
    /// <summary>Displays retained diagnostic observations only. Does not own an entitlement or store provider.</summary>
    public sealed class NoAdsDiagnosticsView : MonoBehaviour
    {
        private Canvas _canvas;
        private RectTransform _safeArea;
        private GameObject _dialog;
        private UnityEngine.UI.Button _launcher;
        private TMPro.TMP_Text _summary;
        private RectTransform _content;
        private UnityEngine.UI.ScrollRect _scroll;
        private Rect _lastSafeArea;
        private Vector2Int _lastScreenSize;
        private string _lastSummary;
        private float _nextRefresh;
        private string _cachedCheck;
        private string _checkOwner;
        private string _checkEnvironment;
        private long _checkSession;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            if (!DeviceAllowed()) return;
            var host = new GameObject("No Ads Evidence");
            DontDestroyOnLoad(host);
            host.AddComponent<NoAdsDiagnosticsView>();
        }

        private static bool DeviceAllowed() => !Application.isEditor && Debug.isDebugBuild &&
            Application.platform == RuntimePlatform.IPhonePlayer && CloudBootstrap.EnvironmentName == "development";

        private void Awake()
        {
            if (DeviceAllowed()) BuildUi();
        }

        private void BuildUi()
        {
            var canvasObject = new GameObject("EvidenceCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(UnityEngine.UI.CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            _canvas = canvasObject.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 31990;
            var scaler = canvasObject.GetComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(393, 852);
            scaler.matchWidthOrHeight = 0.5f;
            var safe = new GameObject("SafeArea", typeof(RectTransform));
            safe.transform.SetParent(canvasObject.transform, false);
            _safeArea = (RectTransform)safe.transform;
            ApplySafeArea();

            _launcher = Button(_safeArea, "OpenEvidence", "NO ADS EVIDENCE (READ ONLY)", Open);
            var launcherRect = (RectTransform)_launcher.transform;
            launcherRect.anchorMin = launcherRect.anchorMax = new Vector2(0.5f, 1);
            launcherRect.pivot = new Vector2(0.5f, 1);
            launcherRect.anchoredPosition = new Vector2(0, -164);
            launcherRect.sizeDelta = new Vector2(330, 42);

            _dialog = new GameObject("PassiveEvidenceDialog", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            _dialog.transform.SetParent(_safeArea, false);
            var dialogRect = (RectTransform)_dialog.transform;
            Stretch(dialogRect, new Vector2(12, 12), new Vector2(-12, -12));
            var background = _dialog.GetComponent<UnityEngine.UI.Image>();
            background.pixelsPerUnitMultiplier = 8f;
            background.color = new Color(0.025f, 0.035f, 0.05f, 1);
            background.raycastTarget = true;
            var heading = Label(_dialog.transform, "Heading", 19);
            heading.text = "NO ADS — OBSERVED EVIDENCE";
            heading.alignment = TMPro.TextAlignmentOptions.Center;
            var headingRect = heading.rectTransform;
            headingRect.anchorMin = new Vector2(0, 1);
            headingRect.anchorMax = Vector2.one;
            headingRect.pivot = new Vector2(0.5f, 1);
            headingRect.offsetMin = new Vector2(14, -54);
            headingRect.offsetMax = new Vector2(-14, -14);

            var scrollObject = new GameObject("ScrollView", typeof(RectTransform), typeof(UnityEngine.UI.ScrollRect));
            scrollObject.transform.SetParent(_dialog.transform, false);
            Stretch((RectTransform)scrollObject.transform, new Vector2(14, 142), new Vector2(-14, -66));
            _scroll = scrollObject.GetComponent<UnityEngine.UI.ScrollRect>();
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = UnityEngine.UI.ScrollRect.MovementType.Clamped;
            var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Mask));
            viewport.transform.SetParent(scrollObject.transform, false);
            Stretch((RectTransform)viewport.transform, Vector2.zero, Vector2.zero);
            viewport.GetComponent<UnityEngine.UI.Mask>().showMaskGraphic = false;
            var viewportImage = viewport.GetComponent<UnityEngine.UI.Image>();
            viewportImage.pixelsPerUnitMultiplier = 8f;
            viewportImage.color = Color.white;
            viewportImage.raycastTarget = true;
            var content = new GameObject("Content", typeof(RectTransform), typeof(UnityEngine.UI.VerticalLayoutGroup),
                typeof(UnityEngine.UI.ContentSizeFitter));
            content.transform.SetParent(viewport.transform, false);
            _content = (RectTransform)content.transform;
            _content.anchorMin = new Vector2(0, 1);
            _content.anchorMax = Vector2.one;
            _content.pivot = new Vector2(0.5f, 1);
            _content.sizeDelta = Vector2.zero;
            var layout = content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content.GetComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit = UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize;
            _summary = Label(content.transform, "SanitizedObservations", 16);
            _scroll.viewport = (RectTransform)viewport.transform;
            _scroll.content = _content;

            var check = Button(_dialog.transform, "CheckCachedCloud", "CHECK CACHED CLOUD NO ADS", CheckCachedCloud);
            var checkRect = (RectTransform)check.transform;
            checkRect.anchorMin = new Vector2(0, 0);
            checkRect.anchorMax = new Vector2(1, 0);
            checkRect.pivot = new Vector2(0.5f, 0);
            checkRect.offsetMin = new Vector2(14, 76);
            checkRect.offsetMax = new Vector2(-14, 128);
            var close = Button(_dialog.transform, "Close", "CLOSE — NO ACTIONS PERFORMED", Close);
            var closeRect = (RectTransform)close.transform;
            closeRect.anchorMin = new Vector2(0, 0);
            closeRect.anchorMax = new Vector2(1, 0);
            closeRect.pivot = new Vector2(0.5f, 0);
            closeRect.offsetMin = new Vector2(14, 14);
            closeRect.offsetMax = new Vector2(-14, 66);
            _dialog.SetActive(false);
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = min;
            rect.offsetMax = max;
        }

        private static TMPro.TextMeshProUGUI Label(Transform parent, string name, float size)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
            host.transform.SetParent(parent, false);
            var label = host.GetComponent<TMPro.TextMeshProUGUI>();
            label.font = TMPro.TMP_Settings.defaultFontAsset;
            label.fontSize = size;
            label.color = Color.white;
            label.richText = false;
            label.raycastTarget = false;
            label.textWrappingMode = TMPro.TextWrappingModes.Normal;
            return label;
        }

        private static UnityEngine.UI.Button Button(Transform parent, string name, string text, UnityEngine.Events.UnityAction action)
        {
            var host = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
            host.transform.SetParent(parent, false);
            var image = host.GetComponent<UnityEngine.UI.Image>();
            image.pixelsPerUnitMultiplier = 8f;
            image.color = new Color(0.18f, 0.24f, 0.30f, 1);
            var button = host.GetComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(action);
            var label = Label(host.transform, "Label", 15);
            label.text = text;
            label.alignment = TMPro.TextAlignmentOptions.Center;
            Stretch(label.rectTransform, new Vector2(6, 4), new Vector2(-6, -4));
            return button;
        }

        private void Open()
        {
            _dialog.SetActive(true);
            _launcher.gameObject.SetActive(false);
            _canvas.sortingOrder = 32010;
            RefreshSummary();
            _scroll.verticalNormalizedPosition = 1;
        }

        private void Close()
        {
            _dialog.SetActive(false);
            _canvas.sortingOrder = 31990;
        }

        private void CheckCachedCloud()
        {
            if (_dialog == null || !_dialog.activeSelf ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "MainMenu" ||
                global::UI.AccountSettingsPanel.IsVisible || !NoAdsDiagnostics.Enabled ||
                CloudBootstrap.EnvironmentName != "development") return;
            _checkOwner = AccountService.PlayerId;
            _checkEnvironment = CloudBootstrap.EnvironmentName;
            _checkSession = AccountService.SessionRevision;
            _cachedCheck = PlayerWallet.InspectCachedNoAds();
            RefreshSummary();
            _scroll.verticalNormalizedPosition = 1;
        }

        private string CachedCheckSummary()
        {
            if (_cachedCheck == null) return "Explicit cloud cache check: not_run — use CHECK CACHED CLOUD NO ADS below.";
            bool current = NoAdsDiagnostics.ScopeMatches(_checkOwner, _checkSession, _checkEnvironment,
                AccountService.PlayerId, AccountService.SessionRevision, CloudBootstrap.EnvironmentName);
            return current ? _cachedCheck : "Explicit cloud cache check: stale — scope changed; result hidden. No automatic recheck.";
        }

        private void RefreshSummary()
        {
            string summary = CachedCheckSummary() + "\n\n" + NoAdsDiagnostics.Summary();
            if (summary == _lastSummary) return;
            _lastSummary = summary;
            _summary.text = summary;
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
        }

        internal static bool ShouldShowLauncher(bool menu, bool settingsVisible, bool dialogVisible) => menu && !settingsVisible && !dialogVisible;

        private void Update()
        {
            if (_dialog == null) return;
            if (_lastSafeArea != Screen.safeArea || _lastScreenSize != new Vector2Int(Screen.width, Screen.height)) ApplySafeArea();
            bool menu = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainMenu";
            bool settings = global::UI.AccountSettingsPanel.IsVisible || global::UI.StoreScreen.IsVisible || global::UI.PurchaseResultModal.IsVisible;
            if (!menu || settings) Close();
            bool launcherVisible = ShouldShowLauncher(menu, settings, _dialog.activeSelf);
            if (_launcher.gameObject.activeSelf != launcherVisible) _launcher.gameObject.SetActive(launcherVisible);
            if (!_dialog.activeSelf || Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + 0.5f;
            RefreshSummary();
        }

        private void ApplySafeArea()
        {
            _lastSafeArea = Screen.safeArea;
            _lastScreenSize = new Vector2Int(Screen.width, Screen.height);
            float width = Mathf.Max(1, Screen.width), height = Mathf.Max(1, Screen.height);
            _safeArea.anchorMin = new Vector2(_lastSafeArea.xMin / width, _lastSafeArea.yMin / height);
            _safeArea.anchorMax = new Vector2(_lastSafeArea.xMax / width, _lastSafeArea.yMax / height);
            _safeArea.offsetMin = _safeArea.offsetMax = Vector2.zero;
        }
    }
}
#endif
