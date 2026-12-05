using System;
using System.Globalization;
using System.Linq;

namespace Gameplay
{
    public sealed partial class UnityIapProvider
    {
        public static event Action<PurchaseFeedback> PurchaseFeedbackChanged;
        private PurchaseFeedback purchaseFeedback;
        private string feedbackOwner;
        private string feedbackEnvironment;
        private string feedbackTransaction;
        private long feedbackSession;
        private long feedbackStoreRevision;
        private long feedbackAttempt;
        private long feedbackSequence;

        public PurchaseFeedback CurrentPurchaseFeedback => PurchaseFeedbackScopeMatches() ? purchaseFeedback : null;

        private bool PurchaseFeedbackScopeMatches() => purchaseFeedback != null && !destroyed &&
            feedbackStoreRevision == storeRevision && feedbackEnvironment == CloudServices.CloudBootstrap.EnvironmentName &&
            CloudServices.ApplePurchaseRecovery.SessionMatches(feedbackOwner, feedbackSession, feedbackEnvironment);

        private void BeginPurchaseFeedback(string product, string owner, long session, long revision)
        {
            if (!PurchaseFeedback.ProductAllowed(product) || !NativeReady(owner, session, revision) ||
                nativePreflight || retainedInspectionSelected || reconciliationSelected || validatedRestoreSelected || storePriceSelected) return;
            feedbackOwner = owner;
            feedbackSession = session;
            feedbackStoreRevision = revision;
            feedbackEnvironment = CloudServices.CloudBootstrap.EnvironmentName;
            feedbackTransaction = null;
            purchaseFeedback = new PurchaseFeedback(++feedbackAttempt, ++feedbackSequence, PurchaseFeedbackState.Pending, product, null);
            RaisePurchaseFeedbackChanged(purchaseFeedback);
        }

        private bool FeedbackOrderMatches(UnityEngine.Purchasing.Order order)
        {
            if (!PurchaseFeedbackScopeMatches() || !NativeReady(feedbackOwner, feedbackSession, feedbackStoreRevision)) return false;
            var items = order?.CartOrdered?.Items()?.ToList();
            if (items == null || items.Count != 1 || items[0].Quantity != 1 || items[0].Product?.definition == null ||
                items[0].Product.definition.id != purchaseFeedback.ProductId || items[0].Product.definition.storeSpecificId != purchaseFeedback.ProductId) return false;
            string transaction = order.Info?.TransactionID;
            return string.IsNullOrEmpty(feedbackTransaction) || (!string.IsNullOrEmpty(transaction) && feedbackTransaction == transaction);
        }

        private bool FeedbackEntryMatches(CloudServices.ApplePurchaseRecovery.Entry entry) => entry != null &&
            PurchaseFeedbackScopeMatches() && NativeReady(feedbackOwner, feedbackSession, feedbackStoreRevision) &&
            entry.owner == feedbackOwner && entry.environment == feedbackEnvironment && entry.product == purchaseFeedback.ProductId &&
            !string.IsNullOrEmpty(entry.transaction) && (feedbackTransaction == null || feedbackTransaction == entry.transaction);

        private void ObserveFeedbackEntry(CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            if (!FeedbackEntryMatches(entry)) return;
            feedbackTransaction = entry.transaction; // Existing Bind has already established the owner/token match.
        }

        private void PublishPurchaseFeedback(PurchaseFeedbackState state, string rewards = null)
        {
            if (!PurchaseFeedbackScopeMatches() || !NativeReady(feedbackOwner, feedbackSession, feedbackStoreRevision) ||
                !PurchaseFeedback.MayTransition(purchaseFeedback, state)) return;
            if (purchaseFeedback.IsRestore) return; // Restore results use PublishRestoreFeedback only.
            if (state == PurchaseFeedbackState.Success && (string.IsNullOrEmpty(feedbackTransaction) || string.IsNullOrEmpty(rewards))) return;
            purchaseFeedback = new PurchaseFeedback(feedbackAttempt, ++feedbackSequence, state, purchaseFeedback.ProductId, rewards);
            RaisePurchaseFeedbackChanged(purchaseFeedback);
        }

        /// <summary>Presentation for the Settings Restore Purchases action. Never a grant or retry authority.</summary>
        private void BeginRestoreFeedback(string owner, long session, long revision)
        {
            if (!NativeReady(owner, session, revision)) return;
            feedbackOwner = owner;
            feedbackSession = session;
            feedbackStoreRevision = revision;
            feedbackEnvironment = CloudServices.CloudBootstrap.EnvironmentName;
            feedbackTransaction = null;
            purchaseFeedback = new PurchaseFeedback(++feedbackAttempt, ++feedbackSequence, PurchaseFeedbackState.Pending, PreflightProductId, null, true);
            RaisePurchaseFeedbackChanged(purchaseFeedback);
        }

        private void PublishRestoreFeedback(PurchaseFeedbackState state)
        {
            if (state != PurchaseFeedbackState.Success && state != PurchaseFeedbackState.Failed) return;
            if (purchaseFeedback == null || !purchaseFeedback.IsRestore || !PurchaseFeedbackScopeMatches() ||
                !PurchaseFeedback.MayTransition(purchaseFeedback, state)) return;
            // Success only after the existing restore flow verified fresh same-account cloud No Ads.
            if (state == PurchaseFeedbackState.Success && !CloudServices.PlayerWallet.AdsRemoved) state = PurchaseFeedbackState.Failed;
            purchaseFeedback = new PurchaseFeedback(feedbackAttempt, ++feedbackSequence, state, PreflightProductId,
                state == PurchaseFeedbackState.Success ? "No Ads restored" : null, true);
            RaisePurchaseFeedbackChanged(purchaseFeedback);
        }

        private void FinishPurchaseFeedbackProcessing(UnityEngine.Purchasing.Order order)
        {
            if (FeedbackOrderMatches(order) && !confirming.Contains(order.Info?.TransactionID ?? ""))
                PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain);
        }

        private void PublishUncertainFeedback(CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            if (FeedbackEntryMatches(entry)) PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain);
        }

        private static string ConfirmedFeedbackRewards(CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            if (entry == null || !entry.validated || !entry.confirmed) return null;
            if (SmallSandboxGrantMatches(entry.economyId, entry.product, entry.rewards) ||
                MediumSandboxGrantMatches(entry.economyId, entry.product, entry.rewards) ||
                AnyBundleSandboxGrantMatches(entry.economyId, entry.product, entry.rewards))
            {
                int coins = entry.rewards.Single(r => r.id == "COINS").amount;
                int uses = entry.rewards.Single(r => r.id == "PU_DELETE").amount;
                return coins.ToString("N0", CultureInfo.InvariantCulture) + " coins\n" +
                    uses.ToString(CultureInfo.InvariantCulture) + " each: Delete, Look Ahead, Level Up, Extra Turns";
            }
            return SandboxGrantMatches(entry.economyId, entry.product, entry.rewards) ? "No Ads entitlement confirmed" : null;
        }

        private void PublishConfirmedFeedback(CloudServices.ApplePurchaseRecovery.Entry entry)
        {
            if (!FeedbackEntryMatches(entry) || entry.transaction != feedbackTransaction) return;
            PublishPurchaseFeedback(PurchaseFeedbackState.Success, ConfirmedFeedbackRewards(entry));
        }

        private void PublishFailedFeedback(UnityEngine.Purchasing.FailedOrder order)
        {
            if (!FeedbackOrderMatches(order)) return;
            // A bound/validated transaction or failed native confirmation is not proof of zero grant.
            if (!string.IsNullOrEmpty(feedbackTransaction) || processing.Count != 0 || confirming.Count != 0)
                PublishPurchaseFeedback(PurchaseFeedbackState.Uncertain);
            else PublishPurchaseFeedback(order.FailureReason == UnityEngine.Purchasing.PurchaseFailureReason.UserCancelled
                ? PurchaseFeedbackState.Cancelled : PurchaseFeedbackState.Failed);
        }

        private void PublishDeferredFeedback(UnityEngine.Purchasing.DeferredOrder order)
        {
            if (FeedbackOrderMatches(order)) PublishPurchaseFeedback(PurchaseFeedbackState.Pending);
        }

        private void ClearPurchaseFeedback()
        {
            bool hadFeedback = purchaseFeedback != null;
            purchaseFeedback = null;
            feedbackTransaction = null;
            feedbackOwner = null;
            if (hadFeedback) RaisePurchaseFeedbackChanged(null);
        }

        private static void RaisePurchaseFeedbackChanged(PurchaseFeedback feedback)
        {
            var observers = PurchaseFeedbackChanged;
            if (observers == null) return;
            foreach (Action<PurchaseFeedback> observer in observers.GetInvocationList())
            {
                try { observer(feedback); }
                catch (Exception) { UnityEngine.Debug.LogWarning("[IAP] Purchase presentation observer failed; validation/recovery is unchanged."); }
            }
        }
    }
}
