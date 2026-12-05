using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class StarterSafetyTests
    {
        [MenuItem("Tools/City Blocks/Tests/Starter Safety Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            var offers = Resources.LoadAll<Gameplay.StoreOfferDefinition>("StoreOffers");
            Check(offers.Length == 10 && offers.All(o => !o.CheckoutEnabled), "Checkout gates changed.");
            var starter = offers.Single(o => o.productId == "cityblocks.bundle.starter");
            var recovery = typeof(Gameplay.UnityIapProvider).Assembly.GetType("CloudServices.ApplePurchaseRecovery");
            var flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Check(!(bool)recovery.GetMethod("SupportedOffer", flags).Invoke(null, new object[] { starter }), "Starter joined direct Economy redemption.");
            var allowed = typeof(CloudServices.CloudFunctions).GetMethod("StarterCheckoutAllowed", flags);
            foreach (string state in new[] { "eligible", "applied", "pending", "verification_unavailable", "already_claimed", null })
                Check(!(bool)allowed.Invoke(null, new object[] { new CloudServices.CloudFunctions.StarterEligibilityResponse { Status = state } }), "Eligibility enabled payment.");
            Check(!(bool)allowed.Invoke(null, new object[] { null }), "Missing eligibility enabled payment.");
            var blocked = CloudServices.CloudFunctions.GetStarterEligibilityAsync("", -1);
            Check(blocked.IsCompleted && blocked.Result == null, "Invalid session issued eligibility call.");
            var source = File.ReadAllText("CityBlocksCCM/CityBlocks/StarterClaim.cs");
            int existing = source.IndexOf("if (existing != null)", StringComparison.Ordinal);
            int submit = source.IndexOf("await redeemer.RedeemAsync", StringComparison.Ordinal);
            Check(existing > 0 && submit > existing, "Replay guard missing.");
            Check(!source.Contains("read.Journal.Starter = null") && !source.Contains("Status = \"retry\""), "Reservation release/retry permission remains.");
            int reserve = source.IndexOf("await store.WriteAsync(read.Journal, read.WriteLock)", StringComparison.Ordinal);
            Check(reserve > existing && submit > reserve, "Redemption precedes durable reservation.");
            var module = File.ReadAllText("CityBlocksCCM/CityBlocks/PlayerModule.cs");
            int start = module.IndexOf("public Task<StarterClaimResult> RedeemStarterPurchase", StringComparison.Ordinal);
            int end = module.IndexOf("private sealed class StarterRedeemer", start, StringComparison.Ordinal);
            string endpoint = module.Substring(start, end - start);
            Check(endpoint.Contains("verification_unavailable") && !endpoint.Contains("ExecuteAsync") && !endpoint.Contains("RedeemAppleAppStorePurchaseAsync"), "Public endpoint can grant before pre-validation.");
            SessionState.SetBool("StarterSafetyTests.Passed", true);
            Debug.Log("[Starter Safety] " + checks + " checks passed. No service calls, purchases, grants or policy deployment.");
        }
    }
}
