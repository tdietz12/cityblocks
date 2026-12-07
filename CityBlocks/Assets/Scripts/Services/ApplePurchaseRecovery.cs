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
    internal static partial class ApplePurchaseRecovery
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
            public string serverOperationId;
            public string signedTransaction;
            public bool validated;
public bool confirmed;
            public bool analyticsRecorded;
            public bool restoreRecorded;
            public bool reconciliationAttempted;
            public string diagnosticStage;
            public int diagnosticErrorCode;
            public string diagnosticVerificationStatus;
            public string diagnosticFailureType;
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
                    (e.confirmed && !e.validated) || (e.reconciliationAttempted && !e.redemptionStarted)) ||
                loaded.accounts.GroupBy(a => a.environment + ":" + a.owner).Any(g => g.Count() != 1) ||
                loaded.entries.GroupBy(e => e.environment + ":" + e.transaction).Any(g => g.Count() != 1))
                throw new InvalidOperationException("Purchase recovery journal is unreadable or inconsistent; preserve it for review.");
            journal = loaded;
            return journal;
        }

        internal static bool ValidatedNoAdsProofMatches(Entry entry, string owner, string environment, string token) =>
            entry != null && !string.IsNullOrEmpty(owner) && environment == "development" &&
            !string.IsNullOrEmpty(token) && entry.owner == owner && entry.environment == environment && entry.accountToken == token &&
            !string.IsNullOrEmpty(entry.transaction) && entry.product == "cityblocks.noads" && entry.economyId == "RMP_NOADS" &&
            entry.redemptionStarted && entry.validated && entry.localCost > 0 && !string.IsNullOrWhiteSpace(entry.currency) &&
            entry.rewards != null && entry.rewards.Count == 1 && entry.rewards[0] != null &&
            entry.rewards[0].id == "NO_ADS" && entry.rewards[0].amount == 1 && entry.rewards[0].inventory;

        internal static bool HasRetainedNoAdsHistory() => Load().entries.Any(e => e.product == "cityblocks.noads");

        internal static bool HasUnfinishedOrder(string owner, string environment) =>
            string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(environment) ||
            Load().entries.Any(e => e.owner == owner && e.environment == environment && !e.confirmed);

        private static bool SmallSandboxHistoryRequiresReview(IEnumerable<Entry> entries) => entries == null || entries.Any(e =>
e == null || ((e.product == "cityblocks.bundle.small" || e.economyId == "RMP_SMALL") &&
                (e.product != "cityblocks.bundle.small" || e.economyId != "RMP_SMALL" || !e.validated || !e.confirmed)));

        internal static bool HasUnfinishedSmallSandboxOrder() => SmallSandboxHistoryRequiresReview(Load().entries);

        private static bool MediumSandboxHistoryRequiresReview(IEnumerable<Entry> entries) => entries == null || entries.Any(e =>
            e == null || ((e.product == "cityblocks.bundle.medium" || e.economyId == "RMP_MEDIUM") &&
                (e.product != "cityblocks.bundle.medium" || e.economyId != "RMP_MEDIUM" || !e.validated || !e.confirmed)));

        internal static bool HasUnfinishedMediumSandboxOrder() => MediumSandboxHistoryRequiresReview(Load().entries);

        private static bool BundleSandboxHistoryRequiresReview(IEnumerable<Entry> entries, string product, string economyId) =>
            string.IsNullOrEmpty(product) || string.IsNullOrEmpty(economyId) || entries == null || entries.Any(e =>
                e == null || ((e.product == product || e.economyId == economyId) &&
                    (e.product != product || e.economyId != economyId || !e.validated || !e.confirmed)));

        internal static bool HasUnfinishedBundleSandboxOrder(string product, string economyId) =>
            BundleSandboxHistoryRequiresReview(Load().entries, product, economyId);

        /// <summary>Exact authored Large/Mega reward tables. Null for other products (handled by their own guards).</summary>
        private static bool ExactBundleDefinitionMismatch(Entry entry, List<Reward> expected)
        {
            int coins, uses; string economy;
            if (entry.product == "cityblocks.bundle.large") { economy = "RMP_LARGE"; coins = 16000; uses = 12; }
            else if (entry.product == "cityblocks.bundle.mega") { economy = "RMP_MEGA"; coins = 35000; uses = 25; }
            else return false;
            return entry.economyId != economy || expected.Count != 5 ||
                expected.Any(r => r.inventory || (r.id == "COINS" ? r.amount != coins : r.amount != uses)) ||
                expected.Select(r => r.id).Distinct().Count() != 5 ||
                !new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" }.All(id => expected.Any(r => r.id == id));
        }

        internal static Entry ValidatedNoAdsRestoreProof(string owner, string environment)
        {
            if (string.IsNullOrEmpty(owner) || environment != "development") return null;
            var entries = Load().entries.Where(e => e.owner == owner && e.environment == environment && e.product == "cityblocks.noads").ToList();
            if (entries.Count != 1) return null;
            return ValidatedNoAdsProofMatches(entries[0], owner, environment, AccountToken(owner, environment, false)) ? entries[0] : null;
        }

        internal static Entry EligibleNoAdsReconciliation(string owner, string environment)
        {
            if (string.IsNullOrEmpty(owner) || environment != "development") return null;
            var data = Load();
            var entries = data.entries.Where(e => e.owner == owner && e.environment == environment && e.product == "cityblocks.noads").ToList();
            if (entries.Count != 1) return null;
            var entry = entries[0];
            return entry.economyId == "RMP_NOADS" && entry.redemptionStarted && !entry.validated && !entry.confirmed &&
                entry.localCost > 0 && !string.IsNullOrWhiteSpace(entry.currency) &&
                !entry.reconciliationAttempted && entry.accountToken == AccountToken(owner, environment, false) ? entry : null;
        }

        private static bool ParsedReceiptMatches(UnityEngine.Purchasing.Security.AppleReceipt receipt, string product, string transaction)
        {
            if (receipt == null || receipt.bundleID != BundleId || product != "cityblocks.noads" || string.IsNullOrEmpty(transaction) ||
                receipt.inAppPurchaseReceipts == null) return false;
            var matchingProduct = receipt.inAppPurchaseReceipts.Where(r => r != null && r.productID == product).ToList();
            return matchingProduct.Count == 1 && matchingProduct[0].transactionID == transaction && matchingProduct[0].quantity == 1 &&
                matchingProduct[0].cancellationDate == DateTime.MinValue;
        }

        internal static bool RefreshedReceiptMatches(string raw, Entry entry)
        {
            if (entry == null) return false;
            try
            {
                raw = AppReceipt(raw, null, null);
                var parsed = new UnityEngine.Purchasing.Security.AppleReceiptParser().Parse(Convert.FromBase64String(raw));
                // Parsing establishes inclusion/ambiguity only. Economy MUST still validate the signed receipt.
                return ParsedReceiptMatches(parsed, entry.product, entry.transaction);
            }
            catch { return false; }
        }

        internal static async Task<bool> ReconcileNoAdsAsync(Entry entry, string receipt, string nativeToken, long session,
            Func<bool> storeSessionMatches, bool acknowledged)
        {
            if (!acknowledged || Application.isEditor || !Debug.isDebugBuild || entry == null ||
                !NativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches() ||
                EligibleNoAdsReconciliation(entry.owner, entry.environment) != entry || nativeToken != entry.accountToken ||
                !RefreshedReceiptMatches(receipt, entry)) return false;
            // Never route an uncertain server operation back through the legacy direct-grant path.
            if (!string.IsNullOrEmpty(entry.serverOperationId) || ServerMutationPreparation.PurchaseWritesEnabled) return false;
            string key = entry.environment + ":" + entry.transaction;
            if (!InFlight.Add(key)) return false;
            try
            {
                await Unity.Services.Economy.EconomyService.Instance.Configuration.SyncConfigurationAsync();
                if (!NativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches()) return false;
                var definition = Unity.Services.Economy.EconomyService.Instance.Configuration.GetRealMoneyPurchase("RMP_NOADS");
                if (definition?.StoreIdentifiers?.AppleAppStore != "cityblocks.noads" || definition.Rewards == null) return false;
                var expected = definition.Rewards.Select(r => new Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                if (expected.Count != 1 || expected[0].id != "NO_ADS" || expected[0].amount != 1 || !expected[0].inventory) return false;
                var inventory = await Unity.Services.Economy.EconomyService.Instance.PlayerInventory.GetInventoryAsync(
                    new Unity.Services.Economy.GetInventoryOptions { InventoryItemIds = new List<string> { "NO_ADS" }, ItemsPerFetch = 100 });
                if (inventory?.PlayersInventoryItems == null || inventory.HasNext ||
                    inventory.PlayersInventoryItems.Any(i => i != null && i.InventoryItemId == "NO_ADS") ||
                    !NativeSessionMatches(entry.owner, session, entry.environment) || !storeSessionMatches() ||
                    EligibleNoAdsReconciliation(entry.owner, entry.environment) != entry) return false;
                // Explicit permission + all independent identity gates, NOT zero inventory alone.
                entry.reconciliationAttempted = true;
                RecordDiagnostic(entry, "reconciliation_submitted"); // Durable BEFORE the one possible server grant. Never reset either attempt flag.
                var result = await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(
                    new Unity.Services.Economy.RedeemAppleAppStorePurchaseArgs(entry.economyId, receipt, entry.localCost, entry.currency));
                string status = result?.Verification?.Status.ToString();
                if (result?.Verification?.Status != Unity.Services.Economy.Model.AppleVerification.StatusOptions.VALID)
                { RecordDiagnostic(entry, "verification_not_valid", status: status); return false; }
                if (!IdentityMatches(result.Verification.Store?.Receipt, entry.product, entry.transaction))
                { RecordDiagnostic(entry, "transaction_identity_mismatch", status: status); return false; }
                var rewards = ResponseRewards(result.Rewards);
                if (!RewardsMatch(expected, rewards)) { RecordDiagnostic(entry, "reward_mismatch", status: status); return false; }
                entry.rewards = rewards;
                entry.validated = true;
                RecordDiagnostic(entry, "validated", status: status); // Save proof to original owner even if UI session became stale.
                return NativeSessionMatches(entry.owner, session, entry.environment) && storeSessionMatches();
            }
            catch (Unity.Services.Economy.EconomyAppleAppStorePurchaseFailedException exception)
            { RecordDiagnostic(entry, "economy_rejected", exception.ErrorCode, exception.Data?.Verification?.Status.ToString()); }
            catch (Unity.Services.Economy.EconomyException exception)
            { RecordDiagnostic(entry, "economy_error", exception.ErrorCode); }
            catch (Exception exception)
            { RecordDiagnostic(entry, "client_error", failureType: exception.GetType().Name); }
            finally { InFlight.Remove(key); }
            return false;
        }

        internal static string InspectRetainedNoAds(string owner, string environment) =>
            RetainedNoAdsSummary(PlayerPrefs.GetString(JournalKey, ""), owner, environment);

        private static string RetainedNoAdsSummary(string saved, string owner, string environment)
        {
            if (string.IsNullOrEmpty(owner) || environment != "development") return "Journal inspection blocked: owner/development environment required.";
            if (string.IsNullOrEmpty(saved)) return "Journal: no saved purchase journal. Nothing created or reset.";
            try
            {
                var schema = Newtonsoft.Json.Linq.JObject.Parse(saved);
                if ((int?)schema["version"] != 1 || !(schema["accounts"] is Newtonsoft.Json.Linq.JArray) ||
                    !(schema["entries"] is Newtonsoft.Json.Linq.JArray)) return "Journal: unreadable/incomplete schema. Preserve it; nothing reset.";
                var data = JsonUtility.FromJson<Journal>(saved);
                if (data?.accounts == null || data.entries == null) return "Journal: unreadable. Preserve it; nothing reset.";
                var entries = data.entries.Where(e => e != null && e.owner == owner && e.environment == environment &&
                    e.product == "cityblocks.noads" && e.economyId == "RMP_NOADS").ToList();
                if (entries.Count == 0) return "Journal: no No Ads orders matching this account/development environment.";
                if (entries.Any(e => string.IsNullOrEmpty(e.transaction) || !Guid.TryParse(e.accountToken, out _) || e.rewards == null ||
                    (e.validated && (!e.redemptionStarted || e.rewards.Count == 0)) || (e.confirmed && !e.validated)) ||
                    entries.GroupBy(e => e.transaction).Any(g => g.Count() != 1))
                    return "Journal: matching No Ads data inconsistent. Preserve it; nothing reset.";
                var accounts = data.accounts.Where(a => a != null && a.owner == owner && a.environment == environment).ToList();
                bool linked = accounts.Count == 1 && Guid.TryParse(accounts[0].token, out _) && entries.All(e => e.accountToken == accounts[0].token);
                return "Journal: this account / development only\nMatching No Ads orders: " + entries.Count +
                    "\nRedemption started: " + entries.Count(e => e.redemptionStarted) +
                    "\nValidation saved: " + entries.Count(e => e.validated) +
                    "\nConfirmation saved: " + entries.Count(e => e.confirmed) +
                    "\nReconciliation submitted: " + entries.Count(e => e.reconciliationAttempted) +
                    "\nAccount token link: " + (linked ? "matches retained record" : "NOT established") +
                    "\n" + string.Join("\n", entries.Take(3).Select(DiagnosticSummary)) +
                    "\nThese are local stages, NOT new server proof.";
            }
            catch { return "Journal: unreadable. Preserve it; no details, receipts or credentials logged."; }
        }

        private static string SafeDiagnosticStage(string stage)
        {
            switch (stage)
            {
                case "receipt_refresh_started": case "receipt_refresh_failed": case "receipt_format_invalid":
                case "receipt_refreshed": case "receipt_session_changed": case "configuration_mismatch":
                case "redemption_submitted": case "reconciliation_submitted": case "verification_not_valid": case "transaction_identity_mismatch":
                case "reward_mismatch": case "validated": case "economy_rejected": case "economy_error": case "client_error":
                    return stage;
                default: return "unknown";
            }
        }

        private static string SafeVerificationStatus(string status) =>
            Enum.GetNames(typeof(Unity.Services.Economy.Model.AppleVerification.StatusOptions)).Contains(status) ? status : "unknown";

        private static string SafeFailureType(string type)
        {
            switch (type)
            {
                case "FormatException": case "InvalidOperationException": case "ArgumentException":
                case "TimeoutException": case "JsonReaderException": case "JsonSerializationException": return type;
                default: return string.IsNullOrEmpty(type) ? "" : "OtherException";
            }
        }

        private static void ApplyDiagnostic(Entry entry, string stage, int errorCode, string status, string failureType)
        {
            entry.diagnosticStage = SafeDiagnosticStage(stage);
            entry.diagnosticErrorCode = errorCode;
            entry.diagnosticVerificationStatus = string.IsNullOrEmpty(status) ? "" : SafeVerificationStatus(status);
            entry.diagnosticFailureType = SafeFailureType(failureType);
        }

        internal static void RecordDiagnostic(Entry entry, string stage, int errorCode = 0, string status = null, string failureType = null)
        {
            if (entry == null || !Load().entries.Contains(entry)) throw new InvalidOperationException("Diagnostic entry must already be owner-bound in the retained journal.");
            ApplyDiagnostic(entry, stage, errorCode, status, failureType);
            Save(); // Diagnostic fields are never grant authority and never change retry eligibility.
        }

        internal static string DiagnosticSummary(Entry entry)
        {
            if (entry == null || string.IsNullOrEmpty(entry.diagnosticStage)) return "Diagnostics: not recorded by the older build; original failure unknown.";
            return "Stage: " + SafeDiagnosticStage(entry.diagnosticStage) +
                (entry.diagnosticErrorCode == 0 ? "" : "; Economy code: " + entry.diagnosticErrorCode) +
                (string.IsNullOrEmpty(entry.diagnosticVerificationStatus) ? "" : "; status: " + SafeVerificationStatus(entry.diagnosticVerificationStatus)) +
                (string.IsNullOrEmpty(entry.diagnosticFailureType) ? "" : "; error type: " + SafeFailureType(entry.diagnosticFailureType));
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
            AccountDeletionService.CanMutate && CloudBootstrap.IsSignedIn && !string.IsNullOrEmpty(owner) && AccountService.PlayerId == owner &&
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

        // This guard is ONLY for the selected read-only release Restore lane, never redemption or confirmation.
        internal static bool ReleaseRestoreRoutingMatches(string environment, string profile, string project, IEnumerable<string> audiences) =>
            environment == "production" && profile == environment && project == ProjectId && audiences != null &&
            audiences.Count(a => a != null && a.StartsWith("envId:", StringComparison.Ordinal)) == 1 &&
            audiences.Contains("envId:1d180f4b-47aa-4b56-b5ce-92ac83466f57");

        internal static bool ReleaseRestoreSessionMatches(string owner, long session, string environment)
        {
            if (Application.isEditor || Debug.isDebugBuild || Application.platform != RuntimePlatform.IPhonePlayer ||
                Application.identifier != BundleId || Application.cloudProjectId != ProjectId ||
                !ConnectivityService.IsOnline || !SessionMatches(owner, session, environment)) return false;
            try
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                string payload = auth.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                var audiences = (claims["aud"] as Newtonsoft.Json.Linq.JArray)?.Select(a => (string)a).ToList();
                return auth.IsAuthorized && ReleaseRestoreRoutingMatches(environment, auth.Profile, (string)claims["project_id"], audiences);
            }
            catch { return false; }
        }

        internal static bool ProductionNativeSessionMatches(string owner, long session, string environment)
        {
            if (Application.isEditor || Debug.isDebugBuild || Application.platform != RuntimePlatform.IPhonePlayer ||
                Application.identifier != BundleId || Application.cloudProjectId != ProjectId || environment != "production" ||
                !ConnectivityService.IsOnline || !SessionMatches(owner, session, environment)) return false;
            try
            {
                var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                string payload = auth.AccessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                var environments = (claims["aud"] as Newtonsoft.Json.Linq.JArray)?.Select(a => (string)a)
                    .Where(a => a != null && a.StartsWith("envId:", StringComparison.Ordinal)).ToList();
                return auth.IsAuthorized && auth.Profile == "production" && (string)claims["project_id"] == ProjectId &&
                    environments != null && environments.Count == 1 && environments[0] == "envId:1d180f4b-47aa-4b56-b5ce-92ac83466f57";
            }
            catch { return false; }
        }

        internal static bool StoreServerAccountToken(string owner, long session, string environment, string token)
        {
            if (!ProductionNativeSessionMatches(owner, session, environment) || !Guid.TryParse(token, out var parsed)) return false;
            var data = Load();
            var account = data.accounts.SingleOrDefault(a => a.owner == owner && a.environment == environment);
            string normalized = parsed.ToString();
            if (account != null) return account.token == normalized; // Never overwrite an existing owner/token binding.
            data.accounts.Add(new Account { owner = owner, environment = environment, token = normalized });
            Save();
            return true;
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
                if (definition?.StoreIdentifiers?.AppleAppStore != entry.product || definition.Rewards == null)
                { RecordDiagnostic(entry, "configuration_mismatch"); return false; }
                var expected = definition.Rewards.Select(r => new Reward
                {
                    id = r.Item.GetReferencedConfigurationItem().Id, amount = r.Amount,
                    inventory = r.Item.GetReferencedConfigurationItem() is Unity.Services.Economy.Model.InventoryItemDefinition
                }).ToList();
                if (expected.Count == 0 || expected.Any(r => r.amount <= 0 || (!r.inventory && r.id != "COINS" && r.id != "PU_DELETE" &&
                    r.id != "PU_LOOKAHEAD" && r.id != "PU_LEVELUP" && r.id != "PU_EXTRATURNS") || (r.inventory && r.id != "NO_ADS")))
                { RecordDiagnostic(entry, "configuration_mismatch"); return false; }
                if (entry.product == "cityblocks.bundle.small" && (entry.economyId != "RMP_SMALL" || expected.Count != 5 ||
                    expected.Any(r => r.inventory || (r.id == "COINS" ? r.amount != 2500 : r.amount != 3)) ||
                    expected.Select(r => r.id).Distinct().Count() != 5 ||
                    !new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" }.All(id => expected.Any(r => r.id == id))))
                { RecordDiagnostic(entry, "configuration_mismatch"); return false; }
                if (entry.product == "cityblocks.bundle.medium" && (entry.economyId != "RMP_MEDIUM" || expected.Count != 5 ||
                    expected.Any(r => r.inventory || (r.id == "COINS" ? r.amount != 6000 : r.amount != 5)) ||
                    expected.Select(r => r.id).Distinct().Count() != 5 ||
                    !new[] { "COINS", "PU_DELETE", "PU_LOOKAHEAD", "PU_LEVELUP", "PU_EXTRATURNS" }.All(id => expected.Any(r => r.id == id))))
                { RecordDiagnostic(entry, "configuration_mismatch"); return false; }
                if (ExactBundleDefinitionMismatch(entry, expected))
                { RecordDiagnostic(entry, "configuration_mismatch"); return false; }
                if (ServerMutationPreparation.PurchaseWritesEnabled)
                {
                    entry.serverOperationId = Guid.NewGuid().ToString("N");
                    entry.redemptionStarted = true;
                    RecordDiagnostic(entry, "server_redemption_submitted");
                    var server = await ServerMutationPreparation.SubmitPurchaseAsync(entry, receipt);
                    var proof = server?.Value;
                    if (server?.Status != "applied" || proof == null || !proof.Verified ||
                        proof.TransactionId != entry.transaction || proof.ProductId != entry.product ||
                        !RewardsMatch(expected, proof.Rewards))
                    { RecordDiagnostic(entry, "server_outcome_pending"); return false; }
                    entry.rewards = proof.Rewards;
                    entry.validated = true;
                    RecordDiagnostic(entry, "server_validated");
                    return NativeSessionMatches(entry.owner, session, entry.environment) && storeSessionMatches();
                }
                entry.redemptionStarted = true;
                RecordDiagnostic(entry, "redemption_submitted"); // Saved BEFORE the request; never clear on error or retry blindly.
                var result = await Unity.Services.Economy.EconomyService.Instance.Purchases.RedeemAppleAppStorePurchaseAsync(
                    new Unity.Services.Economy.RedeemAppleAppStorePurchaseArgs(entry.economyId, receipt, entry.localCost, entry.currency));
                string status = result?.Verification?.Status.ToString();
                if (result?.Verification?.Status != Unity.Services.Economy.Model.AppleVerification.StatusOptions.VALID)
                { RecordDiagnostic(entry, "verification_not_valid", status: status); return false; }
                if (!IdentityMatches(result.Verification.Store?.Receipt, entry.product, entry.transaction))
                { RecordDiagnostic(entry, "transaction_identity_mismatch", status: status); return false; }
                var rewards = ResponseRewards(result.Rewards);
                if (!RewardsMatch(expected, rewards))
                { RecordDiagnostic(entry, "reward_mismatch", status: status); return false; }
                // Save proof to the ORIGINAL owner's entry even if the UI session changed while awaiting the server.
                // Do not apply a wallet response, send analytics or confirm in a stale session.
                entry.rewards = rewards;
                entry.validated = true;
                RecordDiagnostic(entry, "validated", status: status);
                return NativeSessionMatches(entry.owner, session, entry.environment) && storeSessionMatches();
            }
            catch (Unity.Services.Economy.EconomyAppleAppStorePurchaseFailedException exception)
            {
                RecordDiagnostic(entry, "economy_rejected", exception.ErrorCode, exception.Data?.Verification?.Status.ToString());
                Debug.LogWarning("[IAP] Redemption rejected: code=" + exception.ErrorCode + "; status=" + exception.Data?.Verification?.Status + ". Order retained; duplicate alone does not prove ownership or grants.");
            }
            catch (Unity.Services.Economy.EconomyException exception)
            {
                RecordDiagnostic(entry, "economy_error", exception.ErrorCode);
                Debug.LogWarning("[IAP] Economy request failed: code=" + exception.ErrorCode + ". Journal retained for recovery.");
            }
            catch (Exception exception)
            {
                RecordDiagnostic(entry, "client_error", failureType: exception.GetType().Name);
                Debug.LogWarning("[IAP] Recovery blocked: " + SafeFailureType(exception.GetType().Name) + ". Preserve pending order/journal.");
            }
            finally { InFlight.Remove(key); }
            return false;
        }
    }
}
