using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsSandboxPurchaseTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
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
        private static IList Rewards(string id = "NO_ADS", int amount = 1, bool inventory = true)
        {
            var type = Provider.Assembly.GetType("CloudServices.ApplePurchaseRecovery+Reward");
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            var reward = Activator.CreateInstance(type, true);
            type.GetField("id").SetValue(reward, id);
            type.GetField("amount").SetValue(reward, amount);
            type.GetField("inventory").SetValue(reward, inventory);
            list.Add(reward);
            return list;
        }
        private static bool Grant(string id, string product, object rewards) => (bool)Call(null, "SandboxGrantMatches", id, product, rewards);

        [MenuItem("Tools/City Blocks/Tests/No Ads Sandbox Purchase Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode for deterministic Sandbox safeguards.");
            SessionState.SetBool("NoAdsSandboxPurchaseTests.Passed", false);
            checks = 0;
            string[] keys = { "cityblocks_iap_recovery_v1", "cityblocks_step35_starter_probe_v1", "cityblocks_wallet_cache",
                "cityblocks_no_ads_cloud_v1_development", "cityblocks_no_ads_cloud_v1_production", "cityblocks_no_ads_owned" };
            var exists = new Dictionary<string, bool>();
            var saved = new Dictionary<string, string>();
            foreach (string key in keys) { exists[key] = PlayerPrefs.HasKey(key); saved[key] = PlayerPrefs.GetString(key, ""); }
            int legacy = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            string progressPath = Path.Combine(Application.persistentDataPath, "level-progress.json");
            byte[] progress = File.Exists(progressPath) ? File.ReadAllBytes(progressPath) : null;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = scene.isDirty;
            object oldInstance = Provider.GetField("instance", Flags).GetValue(null);
            var preview = EditorSceneManager.NewPreviewScene();
            Gameplay.StoreOfferDefinition offer = null;
            try
            {
                Check(Grant("RMP_NOADS", "cityblocks.noads", Rewards()), "Exact No Ads inventory grant rejected.");
                Check(!Grant("RMP_SMALL", "cityblocks.noads", Rewards()), "Wrong Economy mapping accepted.");
                Check(!Grant("RMP_NOADS", "cityblocks.bundle.starter", Rewards()), "Starter mapping accepted.");
                Check(!Grant("RMP_NOADS", "cityblocks.noads", null), "Missing reward list accepted.");
                var empty = Rewards(); empty.Clear();
                Check(!Grant("RMP_NOADS", "cityblocks.noads", empty), "Empty reward list accepted.");
                Check(!Grant("RMP_NOADS", "cityblocks.noads", Rewards("COINS")), "Coin reward accepted for No Ads test.");
                Check(!Grant("RMP_NOADS", "cityblocks.noads", Rewards(amount: 0)), "Zero entitlement amount accepted.");
                Check(!Grant("RMP_NOADS", "cityblocks.noads", Rewards(amount: 2)), "Multiple entitlement amount accepted.");
                Check(!Grant("RMP_NOADS", "cityblocks.noads", Rewards(inventory: false)), "Currency instead of inventory accepted.");
                var duplicate = Rewards(); duplicate.Add(duplicate[0]);
                Check(!Grant("RMP_NOADS", "cityblocks.noads", duplicate), "Duplicate inventory grants accepted.");
                var nullReward = Rewards(); nullReward[0] = null;
                Check(!Grant("RMP_NOADS", "cityblocks.noads", nullReward), "Null reward accepted.");

                offer = ScriptableObject.CreateInstance<Gameplay.StoreOfferDefinition>();
                offer.productId = offer.appleProductId = "cityblocks.noads";
                offer.economyPurchaseId = "RMP_NOADS";
                offer.noAdsOffer = offer.nonConsumable = true;
                Check((bool)Call(null, "SandboxOfferMatches", offer), "Exact No Ads offer rejected.");
                Check(!offer.CheckoutEnabled, "General checkout flag enabled.");
                offer.starterOffer = true;
                Check(!(bool)Call(null, "SandboxOfferMatches", offer), "Starter flag bypassed product guard.");
                offer.starterOffer = false; offer.coinOnlyOffer = true;
                Check(!(bool)Call(null, "SandboxOfferMatches", offer), "Coin-only flag bypassed product guard.");
                offer.coinOnlyOffer = false; offer.extraMovesOnPurchase = 5;
                Check(!(bool)Call(null, "SandboxOfferMatches", offer), "Extra moves offer bypassed guard.");
                offer.extraMovesOnPurchase = 0; offer.appleProductId = "other";
                Check(!(bool)Call(null, "SandboxOfferMatches", offer), "Wrong Apple product accepted.");
                Check(!(bool)Call(null, "SandboxOfferMatches", new object[] { null }), "Null offer accepted.");

                var host = new GameObject("Sandbox purchase safety fixture (inactive)");
                host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                Check(host.GetComponents<Component>().Length == 2, "Unexpected provider fixture components.");
                var notAcknowledged = (System.Threading.Tasks.Task)Call(provider, "StartNoAdsSandboxAsync", false);
                Check(notAcknowledged.IsCompleted && !Get<bool>(provider, "sandboxNoAds"), "Unacknowledged test started.");
                var editorAttempt = (System.Threading.Tasks.Task)Call(provider, "StartNoAdsSandboxAsync", true);
                Check(editorAttempt.IsCompleted && Get<object>(provider, "controller") == null && !Get<bool>(provider, "sandboxNoAds"),
                    "Editor connected a native Sandbox store.");
                Set(provider, "nativePreflight", true);
                var blockedBuy = (System.Threading.Tasks.Task)Call(provider, "BuySandboxNoAdsAsync", true);
                Check(blockedBuy.IsCompleted && !Get<bool>(provider, "sandboxPurchaseAttempted"), "Read-only mode initiated Sandbox purchase.");
                Set(provider, "nativePreflight", false);
                Set(provider, "sandboxNoAds", true);
                Set(provider, "sandboxAcknowledged", true);
                Set(provider, "sandboxOwner", "A");
                Set(provider, "sandboxSession", 5L);
                Set(provider, "sandboxRevision", 0L);
                Set(provider, "connected", true); Set(provider, "productsReady", true);
                Check(!(bool)Call(provider, "SandboxReady"), "Editor/unknown SDK owner bypassed Sandbox routing checks.");
                provider.Purchase("cityblocks.noads");
                provider.Purchase("cityblocks.bundle.small");
                provider.RestorePurchases();
                Check(!Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "restoreBusy"), "General buy/restore entered Sandbox operation.");
                var buyFalse = (System.Threading.Tasks.Task)Call(provider, "BuySandboxNoAdsAsync", false);
                Check(buyFalse.IsCompleted && !Get<bool>(provider, "sandboxPurchaseAttempted"), "Unacknowledged buy consumed an attempt.");
                Set(provider, "sandboxPurchaseAttempted", true);
                Check(!(bool)Provider.GetProperty("CanBuySandboxNoAds", Flags).GetValue(provider), "Consumed attempt reopened buy gate.");
                Call(provider, "OnCloudSessionChanged", "B");
                Check(Get<bool>(provider, "sandboxInvalidated"), "Cloud account switch left Sandbox active.");
                Call(provider, "OnCloudSessionChanged", "A");
                Check(Get<bool>(provider, "sandboxInvalidated") && Get<long>(provider, "storeRevision") == 2, "A-B-A switch revived old Sandbox session.");
                Call(provider, "OnStoreAccountChanged");
                Check(Get<bool>(provider, "sandboxInvalidated"), "Apple account switch left Sandbox active.");
                var confirming = Get<HashSet<string>>(provider, "confirming"); confirming.Add("fixture");
                Call(provider, "OnPurchaseConfirmed", new object[] { null });
                Check(confirming.Contains("fixture"), "Stale Sandbox confirmation modified tracking/journal.");
                Check(Get<object>(provider, "controller") == null, "Safety tests created a native store.");

                Provider.GetField("instance", Flags).SetValue(null, provider);
                var uiHost = new GameObject("Sandbox UI fixture"); uiHost.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(uiHost, preview);
                var ui = uiHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>();
                ui.GetType().GetMethod("BuildUi", Flags).Invoke(ui, null);
                Set(provider, "sandboxNoAds", false); Set(provider, "nativePreflight", true);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                    if (button.name == "BuySandboxNoAds" || button.name == "StartSandboxNoAds" || button.name == "AcknowledgeSandbox")
                        Check(!button.gameObject.activeSelf, "Sandbox control exposed in read-only mode: " + button.name);
                Set(provider, "nativePreflight", false); Set(provider, "sandboxNoAds", true);
                ui.GetType().GetMethod("Update", Flags).Invoke(ui, null);
                foreach (var button in uiHost.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (button.name == "ConnectReadOnly") Check(!button.gameObject.activeSelf, "Read-only mode could replace Sandbox mode.");
                    if (button.name == "BuySandboxNoAds") Check(!button.interactable, "Invalidated Sandbox session exposed enabled buy.");
                    if (button.name.Contains("Restore")) Check(button.name == "RestoreValidatedNoAds" && !button.gameObject.activeSelf && !button.interactable,
                        "Saved-proof restore is not isolated from Sandbox mode.");
                }

                string source = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
                int processStart = source.IndexOf("private async Task ProcessOrderAsync", StringComparison.Ordinal);
                int refresh = source.IndexOf("if (!await CloudServices.PlayerWallet.RefreshAfterPurchaseAsync(owner, session)", processStart, StringComparison.Ordinal);
                int entitlement = source.IndexOf("if (offer.noAdsOffer && !CloudServices.PlayerWallet.AdsRemoved)", processStart, StringComparison.Ordinal);
                int confirm = source.IndexOf("controller.ConfirmPurchase(pending)", processStart, StringComparison.Ordinal);
                Check(refresh > processStart && entitlement > refresh && confirm > entitlement, "No Ads confirmation bypasses fresh cloud entitlement check.");
                int attempt = source.IndexOf("sandboxPurchaseAttempted = true", StringComparison.Ordinal);
                int payment = source.IndexOf("controller.PurchaseProduct(product)", StringComparison.Ordinal);
                Check(attempt > 0 && payment > attempt, "Attempt gate not consumed before native payment sheet.");
                Check(source.Contains("sandboxNoAds && !sandboxAction") && source.Contains("sandboxAction && sandboxNoAds && SandboxOfferMatches(offer)"),
                    "General checkout bypass is not restricted to the explicit No Ads Sandbox action.");
                Check(source.Contains("if (entry.redemptionStarted)"), "Uncertain server outcome recovery guard removed.");
            }
            finally
            {
                Provider.GetField("instance", Flags).SetValue(null, oldInstance);
                EditorSceneManager.ClosePreviewScene(preview);
                if (offer != null) UnityEngine.Object.DestroyImmediate(offer);
            }
            foreach (string key in keys)
                Check(PlayerPrefs.HasKey(key) == exists[key] && PlayerPrefs.GetString(key, "") == saved[key], "Cache/journal changed: " + key);
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == legacy, "Legacy ownership changed.");
            Check(progress == null ? !File.Exists(progressPath) : File.Exists(progressPath) &&
                Convert.ToBase64String(progress) == Convert.ToBase64String(File.ReadAllBytes(progressPath)), "Progress changed.");
            Check(!EditorApplication.isPlaying && scene.isDirty == dirty, "MainMenu/Editor state changed.");
            SessionState.SetBool("NoAdsSandboxPurchaseTests.Passed", true);
            Debug.Log("[No Ads Sandbox Purchase] " + checks + " deterministic safeguards PASSED. No native purchase, cloud redemption or Play Mode performed.");
        }
    }
}
