using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class StorePricePreviewTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly Type Provider = typeof(Gameplay.UnityIapProvider);
        private static int checks;
        private static object Call(object target, string method, params object[] args) => Provider.GetMethod(method, Flags).Invoke(target, args);
        private static T Get<T>(object target, string field) => (T)Provider.GetField(field, Flags).GetValue(target);
        private static void Set(object target, string field, object value) => Provider.GetField(field, Flags).SetValue(target, value);
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static UnityEngine.Purchasing.Product Product(string id, string price = "€9,99", decimal numeric = 9.99m,
            string currency = "EUR", bool available = true, string storeId = null,
            UnityEngine.Purchasing.ProductType type = UnityEngine.Purchasing.ProductType.Consumable)
        {
            var definition = new UnityEngine.Purchasing.ProductDefinition(id, storeId ?? id, type);
            var constructor = typeof(UnityEngine.Purchasing.Product).GetConstructor(Flags, null,
                new[] { typeof(UnityEngine.Purchasing.ProductDefinition), typeof(UnityEngine.Purchasing.ProductMetadata), typeof(bool) }, null);
            return (UnityEngine.Purchasing.Product)constructor.Invoke(new object[] { definition,
                new UnityEngine.Purchasing.ProductMetadata(price, "Bundle", "Fixture", currency, numeric), available });
        }

        [MenuItem("Tools/City Blocks/Tests/Store Price Preview Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run price checks in Edit Mode.");
            SessionState.SetBool("StorePricePreviewTests.Passed", false);
            checks = 0;
            var original = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = original.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            Action observer = null;
            try
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/StoreOffersWindow.prefab");
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, preview);
                var window = new SerializedObject(instance.GetComponent<global::UI.StoreScreen>());
                var offers = new List<Gameplay.StoreOfferDefinition>();
                var array = window.FindProperty("offers");
                for (int i = 0; i < array.arraySize; i++) offers.Add((Gameplay.StoreOfferDefinition)array.GetArrayElementAtIndex(i).objectReferenceValue);
                var definitions = (List<UnityEngine.Purchasing.ProductDefinition>)Call(null, "StorePriceCatalog", offers);
                Check(definitions != null && definitions.Count == 5 && definitions.All(d => d.type == UnityEngine.Purchasing.ProductType.Consumable), "Five consumable definitions required.");
                Check(definitions.All(d => d.id.StartsWith("cityblocks.bundle.") && d.storeSpecificId == d.id), "Wrong product mapping.");
                Check(Call(null, "StorePriceCatalog", offers.Where(o => !o.starterOffer)) == null, "Incomplete catalog accepted.");
                Check(Call(null, "StorePriceCatalog", offers.Concat(new[] { offers[1] })) == null, "Duplicate catalog accepted.");
                var native = definitions.Select(d => Product(d.id)).ToList();
                var prices = (Dictionary<string, string>)Call(null, "ReadStorePriceProducts", definitions, native);
                Check(prices.Count == 5 && prices.Values.All(p => p == "€9,99"), "Apple-localized text reconstructed or missing.");
                string id = definitions[0].id;
                foreach (var invalid in new[] { Product(id, numeric: 0), Product(id, currency: ""), Product(id, price: ""),
                    Product(id, available: false), Product(id, storeId: "wrong"), Product(id, type: UnityEngine.Purchasing.ProductType.NonConsumable) })
                    Check(((Dictionary<string, string>)Call(null, "ReadStorePriceProducts", definitions, new List<UnityEngine.Purchasing.Product> { invalid })).Count == 0, "Invalid product metadata accepted.");
                Check(((Dictionary<string, string>)Call(null, "ReadStorePriceProducts", definitions,
                    new List<UnityEngine.Purchasing.Product> { Product(id), Product(id) })).Count == 0, "Ambiguous duplicate accepted.");
                Check(((Dictionary<string, string>)Call(null, "ReadStorePriceProducts", definitions,
                    new List<UnityEngine.Purchasing.Product> { Product("CityBlocks400Gems") })).Count == 0, "Legacy tile metadata accepted.");
                var partial = (Dictionary<string, string>)Call(null, "ReadStorePriceProducts", definitions, new List<UnityEngine.Purchasing.Product> { Product(id) });
                Check(partial.Count == 1, "Partial response fabricated other prices.");
                Check((bool)Call(null, "StorePriceScopeMatches", "A", 2L, 3L, "development", "A", 2L, 3L, "development"), "Valid scope rejected.");
                foreach (var scope in new[] { new object[] { "B", 2L, 3L, "development" }, new object[] { "A", 4L, 3L, "development" },
                    new object[] { "A", 2L, 5L, "development" }, new object[] { "A", 2L, 3L, "production" } })
                    Check(!(bool)Call(null, "StorePriceScopeMatches", "A", 2L, 3L, "development", scope[0], scope[1], scope[2], scope[3]), "Stale account/session/store/environment accepted.");
                object[] latch = { true, false };
                Check((bool)Call(null, "TryBeginStorePriceFetch", latch) && (bool)latch[1], "Fetch latch did not start.");
                Check(!(bool)Call(null, "TryBeginStorePriceFetch", latch), "Duplicate connection could refetch.");
                object[] invalidLatch = { false, false };
                Check(!(bool)Call(null, "TryBeginStorePriceFetch", invalidLatch) && !(bool)invalidLatch[1], "Invalid scope consumed fetch latch.");

                instance.transform.Find("StoreOfferPanel").gameObject.SetActive(true);
                for (int i = 1; i <= 5; i++)
                {
                    var card = (global::UI.StoreOfferCard)window.FindProperty("offerCards").GetArrayElementAtIndex(i).objectReferenceValue;
                    var cardSo = new SerializedObject(card);
                    var reward = (TMPro.TMP_Text)cardSo.FindProperty("rewardDescription").objectReferenceValue;
                    var status = (TMPro.TMP_Text)cardSo.FindProperty("availabilityLabel").objectReferenceValue;
                    var button = (UnityEngine.UI.Button)cardSo.FindProperty("offerButton").objectReferenceValue;
                    string originalReward = reward.text;
                    card.Bind(offers[i], false, originalReward);
                    card.SetLocalizedPrice("€9,99");
                    Check(status.text == "€9,99" && !button.interactable && reward.text == originalReward, "Native price changed rewards or enabled checkout.");
                    card.RefreshOwnership(true);
                    Check(status.text == "€9,99" && !button.interactable, "Ownership refresh overwrote price or unlocked bundle.");
                    Canvas.ForceUpdateCanvases(); status.ForceMeshUpdate();
                    Check(!status.isTextOverflowing, "Localized price overflows unchanged badge.");
                    card.SetLocalizedPrice(null);
                    Check(status.text == "N/A" && !button.interactable, "Unavailable state retained a stale/static price.");
                    card.SetLocalizedPrice("¥1,200"); status.ForceMeshUpdate();
                    Check(status.text == "¥1,200" && !status.isTextOverflowing, "Second locale not preserved/renderable.");
                }
                var noAds = (global::UI.StoreOfferCard)window.FindProperty("offerCards").GetArrayElementAtIndex(0).objectReferenceValue;
                noAds.Bind(offers[0], true); noAds.SetLocalizedPrice("€9,99");
                Check(((TMPro.TMP_Text)new SerializedObject(noAds).FindProperty("availabilityLabel").objectReferenceValue).text == "Owned", "No Ads display altered.");

                var host = new GameObject("Inactive detached price provider"); host.SetActive(false);
                var provider = host.AddComponent<Gameplay.UnityIapProvider>();
                var start = provider.FetchStorePricesAsync(offers);
                Check(start.IsCompleted && Get<object>(provider, "controller") == null && !Get<bool>(provider, "storePriceSelected"), "Editor test created a native connection.");
                Set(provider, "storePriceSelected", true);
                Set(provider, "connected", true); Set(provider, "productsReady", true);
                var confirming = Get<HashSet<string>>(provider, "confirming"); confirming.Add("detached-sentinel");
                provider.Purchase("cityblocks.bundle.small"); provider.RestorePurchases(); provider.CheckPendingPurchases("resume"); provider.RefreshAppleReceipt();
                Call(provider, "ProcessPendingPurchase", new object[] { null }); Call(provider, "OnPurchaseConfirmed", new object[] { null });
                Call(provider, "ProcessFailedPurchase", new object[] { null }); Call(provider, "OnPurchasesFetched", new object[] { null });
                var orderTask = (System.Threading.Tasks.Task)Call(provider, "ProcessOrderAsync", null, "resume");
                Check(orderTask.IsCompleted && confirming.Contains("detached-sentinel") && Get<HashSet<string>>(provider, "processing").Count == 0 &&
                    !Get<bool>(provider, "purchaseBusy") && !Get<bool>(provider, "restoreBusy") && !Get<bool>(provider, "fetchBusy") &&
                    !Get<bool>(provider, "receiptRefreshBusy") && Get<object>(provider, "controller") == null, "Metadata mode changed transaction state.");
                Check(!(bool)Call(provider, "NativeReady", "A", 1L, 0L), "Metadata mode allowed recovery readiness.");
                var cached = Get<Dictionary<string, string>>(provider, "storePrices"); cached[id] = "€9,99";
                int changed = 0; observer = () => changed++; Gameplay.UnityIapProvider.StorePricesChanged += observer;
                Call(provider, "OnCloudSessionChanged", "B");
                Check(cached.Count == 0 && changed == 1 && confirming.Contains("detached-sentinel") && Get<bool>(provider, "storePriceInvalidated"), "Account change did not safely invalidate price cache.");
                Check(provider.LocalizedStorePrice(id) == null, "Invalid price scope exposed cached price.");
                Call(provider, "StorePriceProductsFetched", native);
                Check(cached.Count == 0, "Late callback revived invalidated prices.");
                Check(provider.FetchStorePricesAsync(offers).IsCompleted && Get<object>(provider, "controller") == null, "Selected mode was converted/retried.");
                SessionState.SetBool("StorePricePreviewTests.Passed", true);
                Debug.Log("[StorePricePreviewTests] PASS: " + checks + " checks. Detached metadata/safety checks; not native Apple verification.");
            }
            finally
            {
                if (observer != null) Gameplay.UnityIapProvider.StorePricesChanged -= observer;
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(preview, true);
                if (original.isDirty != dirty) throw new Exception("Price fixture changed original scene.");
            }
        }
    }
}
