using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class StoreOfferCardTests
    {
        private const string PrefabPath = "Assets/Prefabs/UI/StoreOffersWindow.prefab";
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static int checks;

        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
            checks++;
        }

        [MenuItem("Tools/City Blocks/Tests/Store Offer Card Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Run offer-card checks in Edit Mode.");
            SessionState.SetBool("StoreOfferCardTests.Passed", false);
            checks = 0;
            var original = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool originalDirty = original.isDirty;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
            Gameplay.StoreOfferDefinition detachedOffer = null;
            try
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                Check(source != null, "Store prefab missing.");
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
                var window = instance.GetComponent<global::UI.StoreOfferWindow>();
                var serializedWindow = new SerializedObject(window);
                var cards = serializedWindow.FindProperty("offerCards");
                Check(cards.arraySize == 10, "Card array must preserve the ten-offer indexing.");
                Check(instance.GetComponentsInChildren<global::UI.StoreOfferCard>(true).Length == 6, "The six main offers should have cards.");
                var card = cards.GetArrayElementAtIndex(0).objectReferenceValue as global::UI.StoreOfferCard;
                Check(card != null && card.name == "NoAdsOfferRow", "No Ads card binding missing.");
                for (int i = 1; i <= 5; i++)
                    Check(cards.GetArrayElementAtIndex(i).objectReferenceValue != null, "Bundle card missing.");
                for (int i = 6; i < cards.arraySize; i++)
                    Check(cards.GetArrayElementAtIndex(i).objectReferenceValue == null, "Legacy coin tile was converted.");
                var offers = serializedWindow.FindProperty("offers");
                Check(offers.arraySize == 10, "Catalog count changed.");
                for (int i = 0; i < offers.arraySize; i++)
                    Check(!((Gameplay.StoreOfferDefinition)offers.GetArrayElementAtIndex(i).objectReferenceValue).CheckoutEnabled, "Checkout enabled.");
                var offer = (Gameplay.StoreOfferDefinition)offers.GetArrayElementAtIndex(0).objectReferenceValue;
                var serializedCard = new SerializedObject(card);
                var button = (UnityEngine.UI.Button)serializedCard.FindProperty("offerButton").objectReferenceValue;
                var title = (TMPro.TMP_Text)serializedCard.FindProperty("offerTitle").objectReferenceValue;
                var reward = (TMPro.TMP_Text)serializedCard.FindProperty("rewardDescription").objectReferenceValue;
                var status = (TMPro.TMP_Text)serializedCard.FindProperty("availabilityLabel").objectReferenceValue;
                Check(button != null && title != null && reward != null && status != null, "Incomplete card references.");
                Check(button.onClick.GetPersistentEventCount() == 0, "Card has a serialized purchase listener.");
                card.Bind(offer, false);
                Check(title.text == offer.displayName && reward.text == offer.description, "Offer content not bound.");
                Check(status.text == "Checkout unavailable" && !button.interactable, "Unowned card enabled checkout or retained price.");
                card.RefreshOwnership(true);
                Check(status.text == "Owned" && !button.interactable, "Owned card incorrect.");
                button.interactable = true;
                card.RefreshOwnership(true);
                Check(!button.interactable, "Repeated refresh did not enforce disabled checkout.");
                card.RefreshOwnership(false);
                Check(status.text == "Checkout unavailable", "Card retained stale owned state.");
                typeof(global::UI.StoreOfferWindow).GetMethod("RefreshButtons", Flags).Invoke(window, null);
                Check(!button.interactable && status.text == "Checkout unavailable", "Legacy refresh overwrote card state.");
                card.Bind(null, true);
                Check(title.text == string.Empty && reward.text == string.Empty && status.text == "Offer unavailable" && !button.interactable, "Missing offer failed closed.");
                detachedOffer = ScriptableObject.CreateInstance<Gameplay.StoreOfferDefinition>();
                detachedOffer.displayName = "Detached bundle";
                detachedOffer.description = "Display-only reward";
                card.Bind(detachedOffer, true);
                Check(status.text == "Locked", "No Ads ownership incorrectly applied to another product.");
                // No PowerUpStore ownership evaluation, SDK, wallet refresh or native operations are invoked by these fixtures.
                card.Bind(offer, false);
                instance.transform.Find("StoreOfferPanel").gameObject.SetActive(true);
                Canvas.ForceUpdateCanvases();
                status.ForceMeshUpdate();
                Check(status.rectTransform.rect.width > 0 && status.rectTransform.rect.height > 0, "Status has zero size.");
                Check(!status.isTextOverflowing, "Checkout unavailable status overflows.");
                card.RefreshOwnership(true);
                status.ForceMeshUpdate();
                Check(!status.isTextOverflowing, "Owned status overflows.");
                var rewardRect = reward.rectTransform.rect;
                Check(rewardRect.width > 0 && rewardRect.height > 0, "Reward area has zero size.");
                reward.ForceMeshUpdate();
                Check(!reward.isTextOverflowing, "Reward description overflows.");
                for (int i = 1; i <= 5; i++)
                {
                    var bundleCard = (global::UI.StoreOfferCard)cards.GetArrayElementAtIndex(i).objectReferenceValue;
                    var bundleOffer = (Gameplay.StoreOfferDefinition)offers.GetArrayElementAtIndex(i).objectReferenceValue;
                    var cardProperties = new SerializedObject(bundleCard);
                    var bundleButton = (UnityEngine.UI.Button)cardProperties.FindProperty("offerButton").objectReferenceValue;
                    var bundleTitle = (TMPro.TMP_Text)cardProperties.FindProperty("offerTitle").objectReferenceValue;
                    var bundleReward = (TMPro.TMP_Text)cardProperties.FindProperty("rewardDescription").objectReferenceValue;
                    var bundleStatus = (TMPro.TMP_Text)cardProperties.FindProperty("availabilityLabel").objectReferenceValue;
                    Check(bundleButton != null && bundleTitle != null && bundleReward != null && bundleStatus != null, "Bundle binding missing.");
                    string authoredReward = bundleReward.text;
                    string formatted = (string)typeof(global::UI.StoreOfferWindow).GetMethod("FormatOffer", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { bundleOffer });
                    Check(formatted == authoredReward, "Existing bundle reward display changed.");
                    bundleCard.Bind(bundleOffer, false, formatted);
                    Check(bundleReward.text == authoredReward && bundleTitle.text == bundleOffer.displayName, "Bundle display not preserved.");
                    Check(bundleStatus.text == "Locked" && !bundleButton.interactable, "Bundle checkout not locked.");
                    bundleCard.RefreshOwnership(true);
                    Check(bundleStatus.text == "Locked" && !bundleButton.interactable, "No Ads entitlement applied to bundle.");
                    Check(bundleButton.onClick.GetPersistentEventCount() == 0, "Bundle has a serialized checkout listener.");
                    var badge = bundleStatus.rectTransform.parent as RectTransform;
                    Check(badge.sizeDelta == new Vector2(76, 28), "Bundle badge shape changed.");
                    Check(((RectTransform)bundleCard.transform).sizeDelta.y == 112, "Bundle row height changed.");
                    bundleStatus.ForceMeshUpdate();
                    bundleReward.ForceMeshUpdate();
                    Check(!bundleStatus.isTextOverflowing && !bundleReward.isTextOverflowing, "Bundle content overflows existing geometry.");
                    if (bundleOffer.starterOffer) Check(bundleReward.text.Contains("One per account"), "Starter restriction display removed.");
                }
                typeof(global::UI.StoreOfferWindow).GetMethod("RefreshButtons", Flags).Invoke(window, null);
                for (int i = 0; i < 6; i++)
                {
                    var offerButton = (UnityEngine.UI.Button)serializedWindow.FindProperty("offerButtons").GetArrayElementAtIndex(i).objectReferenceValue;
                    Check(!offerButton.interactable, "Legacy refresh enabled a main offer.");
                    // The direct legacy path also remains blocked, without SDK or entitlement calls (CheckoutEnabled is false).
                    typeof(global::UI.StoreOfferWindow).GetMethod("BuyOffer", Flags).Invoke(window, new object[] { i });
                }
                SessionState.SetBool("StoreOfferCardTests.Passed", true);
                Debug.Log("[StoreOfferCardTests] PASS: " + checks + " checks. Detached presentation only; not native/device verification.");
            }
            finally
            {
                if (detachedOffer != null) UnityEngine.Object.DestroyImmediate(detachedOffer);
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(original);
                EditorSceneManager.CloseScene(scene, true);
                if (original.isDirty != originalDirty)
                    throw new Exception("Offer-card fixture changed original scene dirty state.");
            }
        }
    }
}
