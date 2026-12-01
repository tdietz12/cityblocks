using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace CloudServices
{
    /// <summary>
    /// Step 37 purchase boundary. Never grants locally. An uncertain server call is retained for reconciliation,
    /// not automatically redeemed again. Native receipt/identity/replay evidence is still a release gate.
    /// </summary>
    internal static class ApplePurchaseRecovery
    {
        private const string JournalKey = "cityblocks_iap_recovery_v1";
        private const string BundleId = "com.Unity-Technologies.com.unity.template.CityBlocks";
        private const string ProjectId = "59df1639-a463-491f-8463-f5c8050ff1a0";

        [Serializable] internal sealed class Reward
        {
            public string id;
            public int amount;
            public bool inventory;
        }

        [Serializable] internal sealed class Entry
        {
            public string owner;
            public string environment;
            public string accountToken;
            public string transaction;
            public string product;
            public string economyId;
            public int localCost;
            public string currency;
            public string trigger;
            public bool redemptionStarted;
            public bool validated;
            public bool confirmed;
            public bool analyticsRecorded;
            public bool restoreRecorded;
            public List<Reward> rewards = new List<Reward>();
        }

        [Serializable] private sealed class Account
        {
            public string owner;
            public string environment;
            public string token;
        }

        [Serializable] private sealed class Journal
        {
            public int version = 1;
            public List<Account> accounts = new List<Account>();
            public List<Entry> entries = new List<Entry>();
        }

        private static Journal journal;
        private static readonly HashSet<string> InFlight = new HashSet<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { journal = null; InFlight.Clear(); }

        private static Journal Load()
        {
            if (journal != null) return journal;
            string saved = PlayerPrefs.GetString(JournalKey, "");
            if (!string.IsNullOrEmpty(saved))
            {
                var schema = Newtonsoft.Json.Linq.JObject.Parse(saved);
                if ((int?)schema["version"] != 1 || !(schema["accounts"] is Newtonsoft.Json.Linq.JArray) ||
                    !(schema["entries"] is Newtonsoft.Json.Linq.JArray))
                    throw new InvalidOperationException("Purchase recovery journal schema is incomplete; preserve it for review.");
            }
            var loaded = string.IsNullOrEmpty(saved) ? new Journal() : JsonUtility.FromJson<Journal>(saved);
            if (loaded == null || loaded.version != 1 || loaded.accounts == null || loaded.entries == null ||
                loaded.accounts.Any(a => a == null || string.IsNullOrEmpty(a.owner) || string.IsNullOrEmpty(a.environment) || !Guid.TryParse(a.token, out _)) ||
                loaded.entries.Any(e => e == null || string.IsNullOrEmpty(e.owner) || string.IsNullOrEmpty(e.environment) ||
                    string.IsNullOrEmpty(e.transaction) || string.IsNullOrEmpty(e.product) || string.IsNullOrEmpty(e.economyId) ||
                    !Guid.TryParse(e.accountToken, out _) || e.rewards == null || (e.validated && (!e.redemptionStarted || e.rewards.Count == 0)) ||
                    (e.confirmed && !e.validated)) ||
                loaded.accounts.GroupBy(a => a.environment + ":" + a.owner).Any(g => g.Count() != 1) ||
                loaded.entries.GroupBy(e => e.environment + ":" + e.transaction).Any(g => g.Count() != 1))
                throw new InvalidOperationException("Purchase recovery journal is unreadable or inconsistent; preserve it for review.");
            journal = loaded;
            return journal;
        }

        internal static void Save()
        {
            PlayerPrefs.SetString(JournalKey, JsonUtility.ToJson(Load()));
            PlayerPrefs.Save();
        }

        internal static string AccountToken(string owner, string environment, bool create)
        {
            if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(environment)) return null;
            var data = Load();
            var account = data.accounts.SingleOrDefault(a => a.owner == owner && a.environment == environment);
            if (account == null && create)
            {
                account = new Account { owner = owner, environment = environment, token = Guid.NewGuid().ToString() };
                data.accounts.Add(account);
                Save(); // Ownership is durable BEFORE Apple's payment sheet opens.
            }
            return account?.token;
        }

        internal static bool SupportedOffer(Gameplay.StoreOfferDefinition offer)
        {
            if (offer == null || offer.coinOnlyOffer || offer.starterOffer || offer.extraMovesOnPurchase != 0 ||
                string.IsNullOrEmpty(offer.productId) || offer.productId != offer.appleProductId) return false;
            // Only the approved new catalog. Legacy coin IDs and Starter are NOT authorized by display metadata.
            switch (offer.economyPurchaseId)
            {
                case "RMP_NOADS": return offer.appleProductId == "cityblocks.noads" && offer.noAdsOffer && offer.nonConsumable;
                case "RMP_SMALL": return offer.appleProductId == "cityblocks.bundle.small" && !offer.noAdsOffer && !offer.nonConsumable;
                case "RMP_MEDIUM": return offer.appleProductId == "cityblocks.bundle.medium" && !offer.noAdsOffer && !offer.nonConsumable;
                case "RMP_LARGE": return offer.appleProductId == "cityblocks.bundle.large" && !offer.noAdsOffer && !offer.nonConsumable;
                case "RMP_MEGA": return offer.appleProductId == "cityblocks.bundle.mega" && !offer.noAdsOffer && !offer.nonConsumable;
                default: return false;
            }
        }

        internal static bool SessionMatches(string owner, long session, string environment) =>
            CloudBootstrap.IsSignedIn && !string.IsNullOrEmpty(owner) && AccountService.PlayerId == owner &&
            AccountService.SessionRevision == session && CloudBootstrap.EnvironmentName == environment;

        internal static bool NativeSessionMatches(string owner, long session, string environment)
        {
            if (Application.isEditor || Application.platform != RuntimePlatform.IPhonePlayer ||
                Application.identifier != BundleId || Application.cloudProjectId != ProjectId ||
                !ConnectivityService.IsOnline || !SessionMatches(owner, session, environment)) return false;
            // Verify routing actually applied by UGS, rather than trusting our desired environment name.
            try
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                string payload = auth.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                var environments = (claims["aud"] as Newtonsoft.Json.Linq.JArray)?.Select(a => (string)a)
                    .Where(a => a != null && a.StartsWith("envId:", StringComparison.Ordinal)).ToList();
                // This preparation is development-only; production configuration/native evidence is a separate gate.
                return environment == "development" && auth.Profile == environment && (string)claims["project_id"] == ProjectId &&
                    environments != null && environments.Count == 1 &&
                    environments[0] == "envId:d2bd855b-8d2a-415c-85cc-ce00b5220dd9";
            }
            catch { return false; }
        }

        internal static Entry Bind(string owner, string environment, string token, string transaction,
            string product, string economyId, int localCost, string currency, string trigger)
        {
            if (string.IsNullOrEmpty(transaction) || string.IsNullOrEmpty(token) ||
                AccountToken(owner, environment, false) != token || localCost <= 0 || string.IsNullOrEmpty(currency)) return null;
            var data = Load();
            var entry = data.entries.SingleOrDefault(e => e.environment == environment && e.transaction == transaction);
            if (entry != null)
                return entry.owner == owner && entry.accountToken == token && entry.product == product && entry.economyId == economyId ? entry : null;
            entry = new Entry { owner = owner, environment = environment, accountToken = token, transaction = transaction,
                product = product, economyId = economyId, localCost = localCost, currency = currency, trigger = trigger };
            data.entries.Add(entry);
            Save();
            return entry;
        }

        internal static string AppReceipt(string raw, string wrapper, string transaction)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                var json = Newtonsoft.Json.Linq.JObject.Parse(wrapper ?? "{}");
                if ((string)json["Store"] != "AppleAppStore" || (string)json["TransactionID"] != transaction)
                    throw new InvalidOperationException("Missing Apple receipt or mismatched Unity envelope.");
                raw = (string)json["Payload"];
            }
            if (string.IsNullOrWhiteSpace(raw) || raw.Contains(".") || raw.TrimStart().StartsWith("{"))
                throw new InvalidOperationException("Missing app receipt; Unity JSON and JWS are not Economy app receipts.");
            byte[] bytes = Convert.FromBase64String(raw);
            if (bytes.Length == 0 || bytes[0] != 0x30) throw new InvalidOperationException("Receipt is not base64 ASN.1 data.");
            return raw; // Format checking is NOT signature validation; Economy is the validator.
        }

        internal static bool IdentityMatches(string receiptJson, string product, string transaction)
        {
            try
            {
                var root = Newtonsoft.Json.Linq.JObject.Parse(receiptJson ?? "{}");
                var receipt = root["receipt"] ?? root;
                var items = receipt["in_app"] as Newtonsoft.Json.Linq.JArray;
                if ((string)receipt["bundle_id"] != BundleId || items == null) return false;
                // Receipt inclusion alone does not establish which same-product transaction Economy redeemed.
                // Until native read-back proves a transaction-specific service identity, ambiguous history fails closed.
                var matches = items.Where(t => (string)t["transaction_id"] == transaction).ToList();
                return items.Count(t => (string)t["product_id"] == product) == 1 && matches.Count == 1 &&
                    (string)matches[0]["product_id"] == product && (string)matches[0]["quantity"] == "1";
            }
            catch { return false; }
        }

        internal static List<Reward> ResponseRewards(Unity.Services.Economy.Model.Rewards rewards)
        {
            var list = new List<Reward>();
            if (rewards?.Currency != null)
                list.AddRange(rewards.Currency.Select(r => new Reward { id = r.Id, amount = r.Amount }));
            if (rewards?.Inventory != null)
                list.AddRange(rewards.Inventory.Select(r => new Reward { id = r.Id, amount = r.Amount, inventory = true }));
            return list;
        }

        internal static bool RewardsMatch(List<Reward> expected, List<Reward> actual) =>
            expected != null && actual != null && expected.Count > 0 && expected.Count == actual.Count &&
            expected.All(r => r != null && !string.IsNullOrEmpty(r.id) && r.amount > 0) &&
            actual.All(r => r != null && !string.IsNullOrEmpty(r.id) && r.amount > 0) &&
            expected.GroupBy(r => r.id).All(g => g.Count() == 1) && actual.GroupBy(r => r.id).All(g => g.Count() == 1) &&
            expected.All(r => actual.Count(a => a.id == r.id && a.amount == r.amount && a.inventory == r.inventory) == 1);

        internal static async Task<bool> RedeemAsync(Entry entry, string receipt, long session, Func<bool> storeSessionMatches)
        {
            if (entry == null || !NativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches()) return false;
            if (entry.validated) return true;
            if (entry.redemptionStarted) return false; // A timeout/crash/duplicate rejection is NOT proof of this owner's grant.
            string key = entry.environment + ":" + entry.transaction;
            if (!InFlight.Add(key)) return false;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!NativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase(entry.economyId);
                if (definition?.StoreIdentifiers?.AppleAppStore != entry.product || definition.Rewards == null) return false;
                var expected = definition.Rewards.Select(r => new Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                if (expected.Count == 0 || expected.Any(r => r.amount <= 0 || (!r.inventory && r.id != "COINS" && r.id != "PU_DELETE" &&
                    r.id != "PU_LOOKAHEAD" && r.id != "PU_LEVELUP" && r.id != "PU_EXTRATURNS") || (r.inventory && r.id != "NO_ADS"))) return false;
                entry.redemptionStarted = true;
                Save(); // Any failure after this point has an UNCERTAIN outcome. No blind retry.
                var result = await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(
                    new Unity.Services.Economy.RedeemAppleAppStorePurchaseArgs(entry.economyId, receipt, entry.localCost, entry.currency));
                var rewards = ResponseRewards(result?.Rewards);
                if (result?.Verification?.Status != Unity.Services.Economy.Model.AppleVerification.StatusOptions.VALID ||
                    !IdentityMatches(result.Verification.Store?.Receipt, entry.product, entry.transaction) || !RewardsMatch(expected, rewards)) return false;
                // Save proof to the ORIGINAL owner's entry even if the UI session changed while awaiting the server.
                // Do not apply a wallet response, send analytics or confirm in a stale session.
                entry.rewards = rewards;
                entry.validated = true;
                Save();
                return NativeSessionMatches(entry.owner, session, entry.environment) && storeSessionMatches();
            }
            catch (Unity.Services.Economy.EconomyAppleAppStorePurchaseFailedException exception)
            {
                Debug.LogWarning("[IAP] Redemption rejected: code=" + exception.ErrorCode + "; status=" + exception.Data?.Verification?.Status + ". Order retained; duplicate alone does not prove ownership or grants.");
            }
            catch (Unity.Services.Economy.EconomyException exception)
            {
                Debug.LogWarning("[IAP] Economy request failed: code=" + exception.ErrorCode + ". Journal retained for recovery.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[IAP] Recovery blocked: " + exception.GetType().Name + ". Preserve pending order/journal.");
            }
            finally { InFlight.Remove(key); }
            return false;
        }
    }
}
