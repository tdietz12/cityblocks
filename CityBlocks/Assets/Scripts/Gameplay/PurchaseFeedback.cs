namespace Gameplay
{
    public enum PurchaseFeedbackState { Pending, Success, Cancelled, Failed, Uncertain }

    /// <summary>Presentation only. Never a receipt, grant authority, or retry permission.</summary>
    public sealed class PurchaseFeedback
    {
        public long Attempt { get; }
        public long Sequence { get; }
        public PurchaseFeedbackState State { get; }
        public string ProductId { get; }
        public string RewardSummary { get; }
        /// <summary>True for a Restore Purchases result. Restore never shows a reward flight.</summary>
        public bool IsRestore { get; }
        public string OfferName => IsRestore ? "Restore Purchases" :
            ProductId == "cityblocks.bundle.small" ? "Small Bundle" :
            ProductId == "cityblocks.bundle.medium" ? "Medium Bundle" :
            ProductId == "cityblocks.bundle.large" ? "Large Bundle" :
            ProductId == "cityblocks.bundle.mega" ? "Mega Bundle" : "No Ads";
        public string Title => IsRestore ? (State == PurchaseFeedbackState.Success ? "RESTORE COMPLETE" :
                State == PurchaseFeedbackState.Cancelled ? "RESTORE CANCELLED" :
                State == PurchaseFeedbackState.Failed ? "RESTORE STOPPED" : "RESTORING")
            : State == PurchaseFeedbackState.Success ? "PURCHASE COMPLETE" :
            State == PurchaseFeedbackState.Cancelled ? "PURCHASE CANCELLED" :
            State == PurchaseFeedbackState.Failed ? "PURCHASE FAILED" : "PURCHASE PENDING";
        public string Message => IsRestore ? (State == PurchaseFeedbackState.Success
                ? "Your No Ads purchase was found and your cloud account confirms it."
                : State == PurchaseFeedbackState.Cancelled
                    ? "The restore was cancelled. Existing purchases and ownership are unchanged. Nothing was charged."
                : State == PurchaseFeedbackState.Failed
                    ? "Restore could not be completed. It may have been cancelled or interrupted. This does not mean you have no purchases. Nothing was charged."
                    : "Checking Apple and your cloud account. Nothing will be charged.")
            : State == PurchaseFeedbackState.Success
            ? "Your purchase was validated, your cloud wallet refreshed, and Apple confirmed the transaction."
            : State == PurchaseFeedbackState.Cancelled ? "The purchase was cancelled. No rewards were granted by this action."
            : State == PurchaseFeedbackState.Failed ? "The purchase could not be completed. Do not repeat an uncertain purchase."
            : State == PurchaseFeedbackState.Uncertain ? "The outcome is not yet established. The order and recovery records are retained. Do not buy again or erase purchase records."
            : "Waiting for Apple approval, server validation, or native confirmation. Rewards are not confirmed yet. Do not buy again.";
        public string Footer => IsRestore
            ? "Restore never charges you or grants anything new."
            : State == PurchaseFeedbackState.Success
            ? "Rewards were not spent. No level was resumed."
            : "Closing this message does not cancel or retry the transaction.";

        internal PurchaseFeedback(long attempt, long sequence, PurchaseFeedbackState state, string productId, string rewardSummary)
            : this(attempt, sequence, state, productId, rewardSummary, false) { }

        internal PurchaseFeedback(long attempt, long sequence, PurchaseFeedbackState state, string productId, string rewardSummary, bool isRestore)
        {
            Attempt = attempt;
            Sequence = sequence;
            State = state;
            ProductId = productId;
            IsRestore = isRestore;
            RewardSummary = state == PurchaseFeedbackState.Success ? rewardSummary ?? string.Empty : string.Empty;
        }

        internal static bool ProductAllowed(string product) => product == "cityblocks.bundle.small" ||
            product == "cityblocks.bundle.medium" || product == "cityblocks.bundle.large" ||
            product == "cityblocks.bundle.mega" || product == "cityblocks.noads";

        internal static bool MayTransition(PurchaseFeedback previous, PurchaseFeedbackState next) => previous != null &&
            previous.State != PurchaseFeedbackState.Success && previous.State != PurchaseFeedbackState.Cancelled &&
            previous.State != PurchaseFeedbackState.Failed && previous.State != next &&
            !(previous.State == PurchaseFeedbackState.Uncertain && next == PurchaseFeedbackState.Pending);
    }
}
