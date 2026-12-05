using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsNativePreflightTests
    {
        private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static int checks;
        private static object Call(object target, string name, params object[] args) => Provider.GetMethod(name, Flags).Invoke(target, args);
        private static void Set(object target, string name, object value) => Provider.GetField(name, Flags).SetValue(target, value);
        private static T Get<T>(object target, string name) => (T)Provider.GetField(name, Flags).GetValue(target);
        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception(message);
            checks++;
        }
        private static UnityEngine.Purchasing.Product Product(string id = "cityblocks.noads",
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.NonConsumable,
            decimal price = 4.99m, string currency = "EUR", string priceText = "€4.99", bool available = true)
        {
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            return (UnityEngine.Purchasing.Product)constructor.Invoke(new object[]
            {
                new UnityEngine.Purchasing.ProductDefinition(id, type),
                new UnityEngine.Purchasing.ProductMetadata(priceText, "No Ads", "Native test metadata", currency, price), available
            });
        }
        private static string Metadata(params UnityEngine.Purchasing.Product[] products) =>
            (string)Call(null, "PreflightMetadataStatus", new List<UnityEngine.Purchasing.Product>(products));

        [MenuItem("Tools/City Blocks/Tests/No Ads Native Preflight Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run native preflight safety checks in Edit Mode.");
            SessionState.SetBool("NoAdsNativePreflightTests.Passed", false);
            checks = 0;
            string[] keys = { "cityblocks_wallet_cache", "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production",
                "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_no_ads_owned", "cityblocks_powerup_legacy_owner" };
            var saved = new Dictionary<string, string>();
            var existed = new Dictionary<string, bool>();
            foreach (string key in keys) { existed[key] = PlayerPrefs.HasKey(key); saved[key] = PlayerPrefs.GetString(key, ""); }
            int legacyAds = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool sceneDirty = activeScene.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            try
            {
                Check((bool)Call(null, "PreflightContextAllowed", false, RuntimePlatform.IPhonePlayer, true, "development"), "Native development context rejected.");
                Check(!(bool)Call(null, "PreflightContextAllowed", true, RuntimePlatform.IPhonePlayer, true, "development"), "Editor native context accepted.");
                Check(!(bool)Call(null, "PreflightContextAllowed", false, RuntimePlatform.IPhonePlayer, false, "development"), "Release build context accepted.");
                Check(!(bool)Call(null, "PreflightContextAllowed", false, RuntimePlatform.Android, true, "development"), "Android preflight accepted.");
                Check(!(bool)Call(null, "PreflightContextAllowed", false, RuntimePlatform.IPhonePlayer, true, "production"), "Production preflight accepted.");
                Check(!(bool)Call(null, "PreflightContextAllowed", false, RuntimePlatform.IPhonePlayer, true, ""), "Missing environment accepted.");
                string raw = Convert.ToBase64String(new byte[] { 0x30, 0x01, 0x00 });
                Check(((string)Call(null, "ReceiptFormatStatus", raw)).Contains("NOT server validation"), "Format was claimed as server validation.");
                Check((string)Call(null, "ReceiptFormatStatus", "") == "Missing", "Missing receipt misclassified.");
                foreach (string bad in new[] { "bad-base64", "eyJ.fake.jws", "{\"Store\":\"AppleAppStore\"}", Convert.ToBase64String(new byte[] { 0x20, 0x01 }) })
                    Check(((string)Call(null, "ReceiptFormatStatus", bad)).StartsWith("Wrong/unsupported"), "Invalid raw receipt accepted.");
                string native = Metadata(Product());
                Check(native.Contains("€4.99 EUR") && native.Contains("native price 4.99"), "Native metadata not displayed correctly.");
                Check(Metadata().StartsWith("Missing/unexpected"), "Empty native product list accepted.");
                Check(Metadata(Product(), Product()).StartsWith("Missing/unexpected"), "Unexpected multi-product list accepted.");
                Check(Metadata((UnityEngine.Purchasing.Product)null).StartsWith("Unexpected"), "Null product accepted.");
                Check(Metadata(Product("CityBlocks400Gems")).StartsWith("Unexpected"), "Legacy product accepted.");
                Check(Metadata(Product(type: UnityEngine.Purchasing.ProductType.Consumable)).StartsWith("Unexpected"), "Wrong product type accepted.");
                Check(Metadata(Product(available: false)).Contains("unavailable"), "Unavailable native product accepted.");
                Check(Metadata(Product(price: 0)).Contains("unavailable"), "Zero native price accepted.");
                Check(Metadata(Product(currency: "")).Contains("unavailable"), "Missing native currency accepted.");
                Check(Metadata(Product(priceText: "")).Contains("unavailable"), "Missing native price text accepted.");

                var host = new GameObject("Read-only preflight test (inactive)");
                host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Check(host.GetComponents<Component>().Length == 2, "Unexpected provider fixture components.");
                var start = (System.Threading.Tasks.Task)Call(provider, "StartNoAdsPreflightAsync");
                Check(start.IsCompleted && Get<object>(provider, "controller") == null, "Editor preflight connected to a store.");
                Check(!Get<bool>(provider, "nativePreflight"), "Editor started diagnostic mode.");
                Set(provider, "nativePreflight", true);
                Set(provider, "productsReady", true);
                Set(provider, "connected", true);
                var confirming = Get<HashSet<string>>(provider, "confirming");
                confirming.Add("fixture-transaction");
                provider.Purchase("cityblocks.noads");
                provider.RestorePurchases();
                provider.CheckPendingPurchases("resume");
                provider.RefreshAppleReceipt();
                Check(!Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "restoreBusy") && !Get<bool>(provider, "fetchBusy") &&
                    !Get<bool>(provider, "receiptRefreshBusy"), "Read-only public route started an operation.");
                Call(provider, "ProcessPendingPurchase", new object[] { null });
                Call(provider, "OnPurchasesFetched", new object[] { null });
                var process = (System.Threading.Tasks.Task)Call(provider, "ProcessOrderAsync", null, "resume");
                Check(process.IsCompleted && Get<HashSet<string>>(provider, "processing").Count == 0, "Read-only order entered processing.");
                Call(provider, "OnPurchaseConfirmed", new object[] { null });
                Call(provider, "ProcessFailedPurchase", new object[] { null });
                Check(confirming.Contains("fixture-transaction"), "Read-only callbacks changed confirmation tracking.");
                Check(Get<object>(provider, "controller") == null, "Read-only callbacks obtained another controller.");
                Call(provider, "OnStoreConnected");
                Check(!Get<bool>(provider, "productsReady"), "Preflight marked products purchase-ready.");
                Call(provider, "OnProductsFetched", new List<UnityEngine.Purchasing.Product> { Product() });
                Check(!Get<bool>(provider, "productsReady"), "Stale metadata callback marked checkout ready.");
                Set(provider, "preflightOwner", "A");
                Call(provider, "OnCloudSessionChanged", "B");
                Check(Get<bool>(provider, "preflightInvalidated") && Get<long>(provider, "storeRevision") == 1, "Account change did not invalidate preflight.");
                Check(!(bool)Call(provider, "PreflightReady"), "Invalidated diagnostic session accepted.");
                Call(provider, "OnStoreAccountChanged");
                Check(Get<bool>(provider, "preflightInvalidated") && Get<long>(provider, "storeRevision") == 2, "Apple account change did not invalidate native results.");

                var uiHost = new GameObject("Preflight UI fixture", typeof(RectTransform));
                uiHost.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(uiHost, preview);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                var uiType = ui.GetType();
                Check(!(bool)uiType.GetMethod("DeviceAllowed", Flags).Invoke(null, null), "Device overlay enabled in Editor.");
                uiType.GetMethod("BuildUi", Flags).Invoke(ui, null);
                uiHost.SetActive(true);
                Canvas.ForceUpdateCanvases();
                foreach (var rect in uiHost.GetComponentsInChildren<RectTransform>(true))
                    if (rect.name == "ReadOnlyPreflightDialog") rect.gameObject.SetActive(true);
                Canvas.ForceUpdateCanvases();
                var canvas = uiHost.GetComponentInChildren<Canvas>(true);
                Check(canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay, "Diagnostic Canvas missing.");
                Check(canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null, "Diagnostic raycaster missing.");
                Check(canvas.GetComponent<UnityEngine.UI.CanvasScaler>().referenceResolution == new Vector2(393, 852), "Diagnostic scaling differs from project.");
                var buttons = uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true);
                Check(buttons.Length == 19, "Unexpected diagnostic controls (existing native/simulation controls plus isolated Small/Medium/Large/Mega selection and buy only).");
                var launcher = Array.Find(buttons, button => button.name == "OpenPreflight");
                var launcherRect = (RectTransform)launcher.transform;
                Check(launcherRect.anchorMin == new Vector2(0.5f, 1) && launcherRect.anchorMax == launcherRect.anchorMin &&
                    launcherRect.pivot == new Vector2(0.5f, 1), "Launcher is no longer safe-area top-centered.");
                Check(launcherRect.anchoredPosition == new Vector2(0, -112) && launcherRect.sizeDelta == new Vector2(330, 42),
                    "Launcher placement or existing touch size changed.");
                // MainMenu gear/balance/badge occupy the header row, ending at 80 reference points below the top.
                Check(-launcherRect.anchoredPosition.y >= 96, "Launcher covers MainMenu account/settings header.");
                foreach (var button in buttons)
                {
                    if (button.name == "BuySandboxNoAds") Check(!button.gameObject.activeSelf, "Sandbox buy exposed before mode selection.");
                    Check(!button.name.Contains("Restore") || (button.name == "RestoreValidatedNoAds" &&
                        button.GetComponentInChildren<TMPro.TMP_Text>().text == "RESTORE NO ADS — EXISTING OWNERSHIP"),
                        "Unapproved or ambiguously labelled restore control exposed.");
                    var image = button.GetComponent<UnityEngine.UI.Image>();
                    var rect = (RectTransform)button.transform;
                    Check(image != null && image.raycastTarget && button.targetGraphic == image, button.name + " is not raycast-ready.");
                    Check(rect.rect.width > 0 && rect.rect.height >= 40, button.name + " has invalid touch bounds.");
                    Check(button.GetComponentInChildren<TMPro.TMP_Text>().font != null, button.name + " has no font.");
                }
                var status = uiHost.GetComponentsInChildren<TMPro.TMP_Text>(true);
                foreach (var text in status)
                    Check(!text.raycastTarget && !text.richText && text.color.a > 0, text.name + " blocks input or permits untrusted rich text.");
                int eventSystems = 0;
                foreach (var root in activeScene.GetRootGameObjects()) eventSystems += root.GetComponentsInChildren<UnityEngine.EventSystems.EventSystem>(true).Length;
                Check(eventSystems == 1, "MainMenu must retain exactly one EventSystem.");
                Check(uiHost.GetComponentsInChildren<UnityEngine.EventSystems.EventSystem>(true).Length == 0, "Diagnostic UI added a duplicate EventSystem.");

                var settingsType = typeof(global::UI.AccountSettingsPanel);
                var visibilityField = settingsType.GetField("visiblePanel", Flags);
                object savedVisibility = visibilityField.GetValue(null);
                var dialog = (GameObject)uiType.GetField("_dialog", Flags).GetValue(ui);
                dialog.SetActive(false);
                var settingsFixture = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab"));
                settingsFixture.SetActive(false);
                var settings = settingsFixture.GetComponent<global::UI.AccountSettingsPanel>();
                settings.enabled = false;
                foreach (var animator in settingsFixture.GetComponentsInChildren<global::UI.UIPanelAnimator>(true)) animator.enabled = false;
                var settingsSo = new SerializedObject(settings);
                var settingsPanel = (GameObject)settingsSo.FindProperty("panel").objectReferenceValue;
                var settingsClose = (UnityEngine.UI.Button)settingsSo.FindProperty("closeButton").objectReferenceValue;
                try
                {
                    // Only the real Settings UI lifecycle is exercised: no account-action buttons are clicked.
                    settingsType.GetMethod("Awake", Flags).Invoke(settings, null);
                    settingsFixture.SetActive(true);
                    // The prefab Canvas has zero serialized scale; CanvasScaler initializes it in runtime Awake.
                    settingsFixture.transform.localScale = Vector3.one;
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { true });
                    Check(launcher.gameObject.activeSelf, "MainMenu launcher missing before Settings opens.");
                    settings.Open();
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { true });
                    Check(global::UI.AccountSettingsPanel.IsVisible && !launcher.gameObject.activeSelf,
                        "Preflight launcher still covers open Settings.");
                    Check(!dialog.activeSelf && !(bool)uiType.GetField("_sandboxAcknowledged", Flags).GetValue(ui) &&
                        !(bool)uiType.GetField("_reconciliationAcknowledged", Flags).GetValue(ui), "Visibility change altered preflight dialog or acknowledgements.");
                    settingsPanel.GetComponent<CanvasGroup>().alpha = 1;
                    settingsPanel.GetComponent<CanvasGroup>().blocksRaycasts = true;
                    Canvas.ForceUpdateCanvases();
                    var eventSystem = Array.Find(activeScene.GetRootGameObjects(), root => root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>(true) != null)
                        .GetComponentInChildren<UnityEngine.EventSystems.EventSystem>(true);
                    var pointer = new UnityEngine.EventSystems.PointerEventData(eventSystem)
                    {
                        position = RectTransformUtility.WorldToScreenPoint(null, ((RectTransform)settingsClose.transform).TransformPoint(((RectTransform)settingsClose.transform).rect.center))
                    };
                    var hits = new List<UnityEngine.EventSystems.RaycastResult>();
                    settingsFixture.GetComponent<UnityEngine.UI.GraphicRaycaster>().Raycast(pointer, hits);
                    var closeGraphic = settingsClose.targetGraphic;
                    if (closeGraphic.depth >= 0)
                        Check(hits.Count > 0 && hits[0].gameObject == settingsClose.gameObject, "Settings close button is not its Canvas's foremost hit.");
                    else
                    {
                        Check(settingsClose.IsInteractable() && closeGraphic.raycastTarget &&
                            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)settingsClose.transform, pointer.position, null) &&
                            closeGraphic.Raycast(pointer.position, null), "Settings close target is not geometrically interactive.");
                        Debug.LogWarning("[No Ads Native Preflight] Edit Mode fixture graphics are unrendered (depth=-1); full rendered close-button raycast remains a device check.");
                    }
                    hits.Clear();
                    canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>().Raycast(pointer, hits);
                    Check(hits.Count == 0, "Hidden preflight launcher still intercepts Settings close taps.");
                    settingsClose.onClick.Invoke();
                    Check(!settingsPanel.activeSelf && !global::UI.AccountSettingsPanel.IsVisible, "Actual Settings close listener failed.");
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { true });
                    Check(launcher.gameObject.activeSelf, "Launcher did not return after Settings closed.");
                    settings.Open();
                    var exit = settingsPanel.GetComponent<global::UI.UIPanelAnimator>();
                    exit.PlayExit();
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { true });
                    Check(global::UI.AccountSettingsPanel.IsVisible && !launcher.gameObject.activeSelf, "Launcher returned during Settings exit animation.");
                    exit.Advance(exit.ExitDuration + 0.01f);
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { true });
                    Check(!global::UI.AccountSettingsPanel.IsVisible && launcher.gameObject.activeSelf, "Launcher did not return after animated exit.");
                    uiType.GetMethod("RefreshLauncher", Flags).Invoke(ui, new object[] { false });
                    Check(!launcher.gameObject.activeSelf && !dialog.activeSelf, "Launcher/dialog escaped the MainMenu gate.");
                }
                finally
                {
                    visibilityField.SetValue(null, savedVisibility);
                    UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
                }
            }
            finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(activeScene);
                EditorSceneManager.CloseScene(preview, true);
            }
            foreach (string key in keys)
                Check(PlayerPrefs.HasKey(key) == existed[key] && PlayerPrefs.GetString(key, "") == saved[key], key + " changed.");
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacyAds, "Legacy No Ads ownership changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(File.ReadAllBytes(progressPath)) == Convert.ToBase64String(progress), "Progress changed.");
            Check(activeScene.isDirty == sceneDirty && !EditorApplication.isPlaying, "MainMenu/editor state changed.");
            SessionState.SetBool("NoAdsNativePreflightTests.Passed", true);
            Debug.Log("[No Ads Native Preflight] " + checks + " deterministic safety/layout checks PASSED. No native store, purchases, redemption or Play Mode run.");
        }
    }
}
