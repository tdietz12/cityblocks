#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Text;

namespace Gameplay
{
    internal static class NoAdsAdCancellationSimulation
    {
        internal static string Run()
        {
            var output = new StringBuilder("SIMULATION — NOT LIVE AD-NETWORK VERIFICATION\nDetached ownership, load callbacks and continuation.\n");
            const string placement = "SYNTHETIC_INTERSTITIAL";
            bool loading = true, loaded = false, queued = true, owned = false;
            int completions = 0;
            bool clearedBeforeCallback = false;
            Action continuation = null;
            Action<string> loadedCallback = null;
            loadedCallback = id =>
            {
                if (UnityAdsProvider.AcceptInterstitialLoad(id, placement, ref loading, ref loaded))
                    UnityAdsProvider.CancelOwnedInterstitial(owned, ref continuation, ref queued);
            };
            continuation = () =>
            {
                clearedBeforeCallback = continuation == null && !queued;
                completions++;
                loadedCallback(placement); // Synthetic callback reentry must see cleared state.
            };
            int passed = 0;
            loadedCallback("SYNTHETIC_OTHER_PLACEMENT");
            bool unrelated = loading && !loaded && queued && continuation != null && completions == 0;
            if (unrelated) passed++;
            output.Append(unrelated ? "PASS: " : "FAIL: ").Append("Unrelated callback leaves queue\n");
            owned = true; // Detached input only; no real entitlement is evaluated or changed.
            loadedCallback(placement);
            bool cancelled = !loading && loaded && !queued && continuation == null && completions == 1 && clearedBeforeCallback;
            if (cancelled) passed++;
            output.Append(cancelled ? "PASS: " : "FAIL: ").Append("Ownership arrives: queue cancelled\n");
            loadedCallback(placement); loadedCallback(placement);
            bool repeated = !loading && loaded && !queued && continuation == null && completions == 1 && clearedBeforeCallback;
            if (repeated) passed++;
            output.Append(repeated ? "PASS: " : "FAIL: ").Append("Repeat/reentry: continuation once\n");
            owned = false; loading = true; loaded = false; queued = true; completions = 0;
            continuation = () => completions++;
            loadedCallback(placement);
            bool unowned = !loading && loaded && queued && continuation != null && completions == 0;
            if (unowned) passed++;
            output.Append(unowned ? "PASS: " : "FAIL: ").Append("Unowned state is not cancelled\n");
            output.Append("RESULT: ").Append(passed).Append("/4").Append(passed == 4 ? " PASSED" : " FAILED");
            output.Append("\nNo ad provider instance, SDK calls, diagnostics decisions, cloud reads, or persistent writes.\nReal ads, account, entitlements and progress untouched.");
            return output.ToString();
        }
    }
}
#endif
