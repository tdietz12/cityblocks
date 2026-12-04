using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class ApplePurchaseRecoveryTests
    {
        private static int checks;
        private static Type Recovery => typeof(Gameplay.UnityIapProvider).Assembly.GetType("CloudServices.ApplePurchaseRecovery");
        private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private static object Call(string method, params object[] args) => Recovery.GetMethod(method, StaticFlags).Invoke(null, args);
        private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
        private static void Reject(Action action, string message)
        {
            bool rejected = false;
            try { action(); } catch (TargetInvocationException) { rejected = true; }
            Check(rejected, message);
        }

        [MenuItem("Tools/City Blocks/Tests/Apple Purchase Recovery Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Run IAP safety checks in Edit Mode."); return; }
            checks = 0;
            SessionState.SetBool("ApplePurchaseRecoveryTests.Passed", false);
            string journal = PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "");
            string spike = PlayerPrefs.GetString("cityblocks_step35_starter_probe_v1", "");
            int ads = PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0);
            var expected = new Dictionary<string, bool>
            {
                { "NoAdsOffer", true }, { "StarterOffer", false }, { "SmallOffer", true }, { "MediumOffer", true },
                { "LargeOffer", true }, { "MegaOffer", true }, { "Coins400Offer", false }, { "Coins1000Offer", false },
                { "Coins3000Offer", false }, { "Coins10000Offer", false }
            };
            foreach (var item in expected)
            {
                var offer = AssetDatabase.LoadAssetAtPath<Gameplay.StoreOfferDefinition>("Assets/Resources/StoreOffers/" + item.Key + ".asset");
                Check(offer != null, item.Key + " missing");
                Check(!offer.CheckoutEnabled, item.Key + " checkout enabled");
                Check((bool)Call("SupportedOffer", offer) == item.Value, item.Key + " backend scope mismatch");
            }
            Check(!(bool)Call("SupportedOffer", new object[] { null }), "Null offer authorized");
            var sample = ScriptableObject.CreateInstance<Gameplay.StoreOfferDefinition>();
            try
            {
                sample.productId = "cityblocks.bundle.small"; sample.appleProductId = sample.productId; sample.economyPurchaseId = "RMP_SMALL";
                Check((bool)Call("SupportedOffer", sample), "Valid Small mapping rejected");
                sample.extraMovesOnPurchase = 5; Check(!(bool)Call("SupportedOffer", sample), "Real-money moves authorized");
                sample.extraMovesOnPurchase = 0; sample.appleProductId = "CityBlocks400Gems";
                Check(!(bool)Call("SupportedOffer", sample), "Legacy ID spoof authorized");
            }
            finally { UnityEngine.Object.DestroyImmediate(sample); }

            string raw = Convert.ToBase64String(new byte[] { 0x30, 0x01, 0x00 });
            const string tx = "test-tx", product = "cityblocks.bundle.small";
            string wrapper = "{\"Store\":\"AppleAppStore\",\"TransactionID\":\"test-tx\",\"Payload\":\"" + raw + "\"}";
            Check((string)Call("AppReceipt", raw, null, tx) == raw, "Raw receipt format rejected");
            Check((string)Call("AppReceipt", null, wrapper, tx) == raw, "Apple envelope payload not extracted");
            foreach (string bad in new[] { "", "eyJ.fake.jws", wrapper, "not base64", Convert.ToBase64String(new byte[] { 0x20, 0x01 }) })
                Reject(() => Call("AppReceipt", bad, null, tx), "Invalid app receipt format accepted");
            foreach (string bad in new[] { wrapper.Replace("AppleAppStore", "GooglePlay"), wrapper.Replace("test-tx", "other-tx"), "{}" })
                Reject(() => Call("AppReceipt", null, bad, tx), "Invalid envelope accepted");
            string receipt = "{\"bundle_id\":\"com.Unity-Technologies.com.unity.template.CityBlocks\",\"in_app\":[{\"product_id\":\"cityblocks.bundle.small\",\"transaction_id\":\"test-tx\",\"quantity\":\"1\"},{\"product_id\":\"cityblocks.bundle.medium\",\"transaction_id\":\"previous-tx\",\"quantity\":\"1\"}]}";
            Check((bool)Call("IdentityMatches", receipt, product, tx), "Unambiguous transaction identity rejected");
            Check(!(bool)Call("IdentityMatches", receipt.Replace("cityblocks.bundle.medium", "cityblocks.bundle.small"), product, tx), "Ambiguous same-product receipt history accepted");
            Check((bool)Call("IdentityMatches", "{\"receipt\":" + receipt + "}", product, tx), "Nested identity rejected");
            foreach (string bad in new[] { "{}", "not-json", raw, receipt.Replace("test-tx", "wrong-tx"),
                receipt.Replace("template.CityBlocks", "template.Other"), receipt.Replace("previous-tx", "test-tx"),
                receipt.Replace("\"quantity\":\"1\"", "\"quantity\":\"2\"") })
                Check(!(bool)Call("IdentityMatches", bad, product, tx), "Unproven receipt/order identity accepted");
            Check(!(bool)Call("IdentityMatches", receipt, "cityblocks.bundle.large", tx), "Wrong product accepted");

            var first = Rewards(Reward("COINS", 2500), Reward("PU_DELETE", 3));
            var reordered = Rewards(Reward("PU_DELETE", 3), Reward("COINS", 2500));
            Check((bool)Call("RewardsMatch", first, reordered), "Reward order mattered");
            Check(!(bool)Call("RewardsMatch", first, Rewards(Reward("COINS", 2500))), "Missing reward accepted");
            Check(!(bool)Call("RewardsMatch", first, Rewards(Reward("COINS", 2501), Reward("PU_DELETE", 3))), "Wrong grant amount accepted");
            Check(!(bool)Call("RewardsMatch", first, Rewards(Reward("COINS", 2500, true), Reward("PU_DELETE", 3))), "Wrong reward kind accepted");
            var duplicates = Rewards(Reward("COINS", 2500), Reward("COINS", 2500));
            Check(!(bool)Call("RewardsMatch", duplicates, duplicates), "Duplicate reward IDs accepted");
            var zero = Rewards(Reward("COINS", 0)); Check(!(bool)Call("RewardsMatch", zero, zero), "Zero grants accepted");
            Check(!(bool)Call("RewardsMatch", Rewards(), Rewards()), "Empty reward proof accepted");
            var noads = Rewards(Reward("NO_ADS", 1, true)); Check((bool)Call("RewardsMatch", noads, noads), "No Ads inventory proof rejected");

            Check(!(bool)Call("SessionMatches", "", CloudServices.AccountService.SessionRevision, "development"), "Empty owner accepted");
            Check(!(bool)Call("NativeSessionMatches", CloudServices.AccountService.PlayerId, CloudServices.AccountService.SessionRevision, "development"), "Editor native redemption enabled");
            Check(Call("AccountToken", null, "development", true) == null, "Missing owner received token");
            Type entryType = Recovery.GetNestedType("Entry", BindingFlags.NonPublic);
            object entry = Activator.CreateInstance(entryType, true);
            entryType.GetField("owner").SetValue(entry, "test-owner");
            entryType.GetField("redemptionStarted").SetValue(entry, true);
            object copied = JsonUtility.FromJson(JsonUtility.ToJson(entry), entryType);
            Check((bool)entryType.GetField("redemptionStarted").GetValue(copied), "Uncertain state lost on serialization");
            Check((string)entryType.GetField("owner").GetValue(copied) == "test-owner", "Owner lost on serialization");
            Check(!(bool)entryType.GetField("validated").GetValue(copied), "Uncertain became validated");
            var task = (System.Threading.Tasks.Task<bool>)Call("RedeemAsync", entry, raw, 0L, new Func<bool>(() => true));
            Check(task.IsCompleted && !task.Result, "Editor recovery made native/cloud request");

            Gameplay.PowerUpStore.ConfirmNoAdsPurchase();
            Gameplay.PowerUpStore.RestoreNoAdsEntitlement();
            Check(!Gameplay.PowerUpStore.FulfillPurchase(null, "test", 1, "USD"), "Local fulfillment claimed success");
            Check(PlayerPrefs.GetInt("cityblocks_no_ads_owned", 0) == ads, "Existing local No Ads changed");
            Check(PlayerPrefs.GetString("cityblocks_iap_recovery_v1", "") == journal, "Real recovery journal changed");
            Check(PlayerPrefs.GetString("cityblocks_step35_starter_probe_v1", "") == spike, "Probe journal changed");
            string provider = File.ReadAllText("Assets/Scripts/Gameplay/UnityIapProvider.cs");
            Check(!provider.Contains("PowerUpStore.FulfillPurchase") && !provider.Contains("RestoreNoAdsEntitlement"), "Provider routes local grants");
            Check(!provider.Contains("offer.priceValue") && !provider.Contains("offer.currencyCode"), "Authored prices substituted for native metadata");
            Check(!provider.Contains("PurchaseCompleted("), "Duplicate custom revenue event");
            string recovery = File.ReadAllText("Assets/Scripts/Services/ApplePurchaseRecovery.cs");
            int normalRedeem = recovery.IndexOf("internal static async Task<bool> RedeemAsync", StringComparison.Ordinal);
            int attempt = recovery.IndexOf("entry.redemptionStarted = true;", normalRedeem, StringComparison.Ordinal);
            int persistAttempt = recovery.IndexOf("RecordDiagnostic(entry, \"redemption_submitted\")", normalRedeem, StringComparison.Ordinal);
            int submit = recovery.IndexOf(".Purchases.RedeemAppleAppStorePurchaseAsync", normalRedeem, StringComparison.Ordinal);
            Check(normalRedeem >= 0 && attempt > normalRedeem && persistAttempt > attempt && submit > persistAttempt, "Normal attempt not persisted before redemption");
            Check(recovery.Contains("if (entry.redemptionStarted) return false;"), "Uncertain redemption blindly retried");
            foreach (string path in new[] { "Assets/Plans/cityblocks-next-step-prompt.md", "Assets/Plans/cloud-accounts-economy-monetization-ui-export-rev2.md" })
            {
                byte[] bytes = File.ReadAllBytes(path);
                Check(bytes.Length > 0 && !bytes.Contains((byte)0), "Plan empty or null-corrupted: " + path);
            }
            SessionState.SetBool("ApplePurchaseRecoveryTests.Passed", true);
            SessionState.SetInt("ApplePurchaseRecoveryTests.Count", checks);
            Debug.Log("[ApplePurchaseRecoveryTests] " + checks + " checks passed. No cloud redemption, native checkout or real journal writes.");
        }

        private static object Reward(string id, int amount, bool inventory = false)
        {
            Type type = Recovery.GetNestedType("Reward", BindingFlags.NonPublic);
            object reward = Activator.CreateInstance(type, true);
            type.GetField("id").SetValue(reward, id);
            type.GetField("amount").SetValue(reward, amount);
            type.GetField("inventory").SetValue(reward, inventory);
            return reward;
        }
        private static IList Rewards(params object[] values)
        {
            Type type = typeof(List<>).MakeGenericType(Recovery.GetNestedType("Reward", BindingFlags.NonPublic));
            var list = (IList)Activator.CreateInstance(type);
            foreach (object value in values) list.Add(value);
            return list;
        }
    }
}
