using UnityEngine;

namespace CloudServices
{
    /// <summary>Passive development evidence only. Never grants, refreshes, authenticates, or changes ad decisions.</summary>
    internal static class NoAdsDiagnostics
    {
        internal enum Placement { AfterWin, ReturnToMenu, Preload, DelayedLoad }
        internal enum Decision { NoAdsSuppressed, ProviderUnavailable, ProviderNotReady, AdUnavailable, QueuedForLoad, ShowRequested, NoSubscriber, LevelPolicyDisabled, NotWinning }
        internal enum Origin{ Unavailable, LoadedFromDisk, AcceptedRefreshCurrentSession, AcceptedRefreshEarlierSession }

        internal static bool Enabled => IsEnabledForBuild(Application.isEditor, Debug.isDebugBuild);
        internal static bool IsEnabledForBuild(bool editor, bool development) => editor || development;

        private static object cacheReference;
        private static string cacheOwner;
        private static string cacheEnvironment;
        private static long cacheSession;
        private static bool cacheAccepted;
        private static Origin evaluatedOrigin;
        private static bool evaluatedOwnerMatches;
        private static bool evaluatedOfflineEligible;
        private static bool sourcesKnown;
        private static bool legacyLocal;
        private static bool legacyPrefs;
        private static bool applicableCloud;
        private static Origin sourceOrigin;
        private static bool sourceOwnerMatches;
        private static bool sourceOfflineEligible;
        private static string sourceOwner;
        private static string sourceEnvironment;
        private static long sourceSession;
        private static bool cacheKnown;
        private static bool cacheOwned;
        private static bool cacheOfflineEligible;
        private static bool diskLoadKnown;
        private static bool diskLoadOwned;
        private static bool diskLoadOfflineEligible;
        private static string diskLoadEnvironment;
        private static long diskLoadSession;
        private static bool decisionKnown;
        private static Placement lastPlacement;
        private static Decision lastDecision;
        private static string decisionOwner;
        private static string decisionEnvironment;
        private static long decisionSession;
        private static bool decisionSourcesCurrent;
        private static bool decisionLocal;
        private static bool decisionPrefs;
        private static bool decisionCloud;
        private static Origin decisionOrigin;
        private static bool decisionOwnerMatches;
        private static bool decisionOfflineEligible;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            cacheReference = null;
            cacheOwner = cacheEnvironment = sourceOwner = sourceEnvironment = null;
            cacheSession = sourceSession = 0;
            cacheAccepted = sourcesKnown = legacyLocal = legacyPrefs = applicableCloud = false;
            evaluatedOwnerMatches = evaluatedOfflineEligible = sourceOwnerMatches = sourceOfflineEligible = false;
            evaluatedOrigin = sourceOrigin = Origin.Unavailable;
            cacheKnown = cacheOwned = cacheOfflineEligible = decisionKnown = false;
            diskLoadKnown = diskLoadOwned = diskLoadOfflineEligible = false;
            diskLoadEnvironment = null;
            diskLoadSession = 0;
            decisionOwner = decisionEnvironment = null;
            decisionSession = 0;
            lastPlacement = default;
            lastDecision = default;
            decisionSourcesCurrent = decisionLocal = decisionPrefs = decisionCloud = false;
            decisionOrigin = Origin.Unavailable;
            decisionOwnerMatches = decisionOfflineEligible = false;
        }

        internal static void ObserveCache(object record, string owner, string environment, bool accepted, bool owned, bool offlineEligible)
        {
            if (!Enabled) return;
            cacheKnown = true;
            cacheOwned = owned;
            cacheOfflineEligible = offlineEligible;
            if (!accepted)
            {
                diskLoadKnown = true;
                diskLoadOwned = owned;
                diskLoadOfflineEligible = offlineEligible;
                diskLoadEnvironment = environment;
                diskLoadSession = AccountService.SessionRevision;
            }
            cacheReference = record;
            cacheOwner = owner;
            cacheEnvironment = environment;
            cacheSession = AccountService.SessionRevision;
            cacheAccepted = accepted;
            Debug.Log("[NoAdsDiagnostics] cache=" + (accepted ? "accepted_refresh" : "loaded_from_disk") +
                "; value=" + Yes(owned) + "; offline_eligible=" + Yes(offlineEligible) +
                "; environment=" + SafeEnvironment(environment) + "; launch_only=yes; session_revision=" + AccountService.SessionRevision);
        }

        internal static Origin ResolveOrigin(bool sameRecord, bool accepted, bool sameOwner, bool sameEnvironment, bool sameSession)
        {
            if (!sameRecord || !sameEnvironment) return Origin.Unavailable;
            if (!accepted) return Origin.LoadedFromDisk;
            return sameOwner && sameSession ? Origin.AcceptedRefreshCurrentSession : Origin.AcceptedRefreshEarlierSession;
        }

        internal static void ObserveCloudEvaluation(object record, bool ownerMatches, bool offlineEligible)
        {
            if (!Enabled) return;
            evaluatedOrigin = ResolveOrigin(record != null && ReferenceEquals(record, cacheReference), cacheAccepted,
                !string.IsNullOrEmpty(cacheOwner) && cacheOwner == AccountService.PlayerId, cacheEnvironment == CloudBootstrap.EnvironmentName,
                cacheSession == AccountService.SessionRevision);
            evaluatedOwnerMatches = ownerMatches;
            evaluatedOfflineEligible = offlineEligible;
        }

        internal static void ObserveSources(bool local, bool prefs, bool cloud)
        {
            if (!Enabled) return;
            legacyLocal = local;
            legacyPrefs = prefs;
            applicableCloud = cloud;
            sourceOrigin = evaluatedOrigin;
            sourceOwnerMatches = evaluatedOwnerMatches;
            sourceOfflineEligible = evaluatedOfflineEligible;
            sourceOwner = AccountService.PlayerId;
            sourceEnvironment = CloudBootstrap.EnvironmentName;
            sourceSession = AccountService.SessionRevision;
            sourcesKnown = true;
        }

        internal static bool ScopeMatches(string owner, long session, string environment, string currentOwner, long currentSession, string currentEnvironment) =>
            owner == currentOwner && session == currentSession && !string.IsNullOrEmpty(environment) && environment == currentEnvironment;

        internal static string FormatDecision(Placement placement, Decision decision, bool current, bool local, bool prefs, bool cloud,
            Origin origin, bool ownerMatches, bool offlineEligible, string environment)
        {
            return "[NoAdsDiagnostics] placement=" + placement + "; decision=" + decision +
                "; sources=" + (current ? "current" : "stale_or_unavailable") +
                "; legacy_local=" + (current ? Yes(local) : "not_checked") +
                "; legacy_prefs=" + (current ? Yes(prefs) : "not_checked") +
                "; applicable_cloud=" + (current ? Yes(cloud) : "not_checked") +
                "; cloud_origin=" + (current ? origin.ToString() : "Unavailable") +
                "; cloud_owner_matches=" + (current ? Yes(ownerMatches) : "not_checked") +
                "; offline_eligible=" + (current ? Yes(offlineEligible) : "not_checked") +
                "; environment=" + SafeEnvironment(environment) + "; launch_only=yes; session_bound=yes";
        }

        internal static void RecordDecision(Placement placement, Decision decision)
        {
            if (!Enabled) return;
            bool current = sourcesKnown && ScopeMatches(sourceOwner, sourceSession, sourceEnvironment,
                AccountService.PlayerId, AccountService.SessionRevision, CloudBootstrap.EnvironmentName);
            decisionKnown = true;
            lastPlacement = placement;
            lastDecision = decision;
            decisionOwner = AccountService.PlayerId;
            decisionEnvironment = CloudBootstrap.EnvironmentName;
            decisionSession = AccountService.SessionRevision;
            decisionSourcesCurrent = current;
            decisionLocal = legacyLocal;
            decisionPrefs = legacyPrefs;
            decisionCloud = applicableCloud;
            decisionOrigin = sourceOrigin;
            decisionOwnerMatches = sourceOwnerMatches;
            decisionOfflineEligible = sourceOfflineEligible;
            Debug.Log(FormatDecision(placement, decision, current, legacyLocal, legacyPrefs, applicableCloud,
                sourceOrigin, sourceOwnerMatches, sourceOfflineEligible, CloudBootstrap.EnvironmentName) +
                "; session_revision=" + AccountService.SessionRevision);
        }

        /// <summary>Reads observations only; never causes entitlement evaluation or a service request.</summary>
        internal static string Summary()
        {
            if (!Enabled) return "";
            string environment = CloudBootstrap.EnvironmentName;
            string owner = AccountService.PlayerId;
            long session = AccountService.SessionRevision;
            bool cacheCurrent = cacheKnown && cacheEnvironment == environment && cacheSession == session;
            bool sourcesCurrent = sourcesKnown && ScopeMatches(sourceOwner, sourceSession, sourceEnvironment, owner, session, environment);
            bool decisionCurrent = decisionKnown && ScopeMatches(decisionOwner, decisionSession, decisionEnvironment, owner, session, environment);
            string cache = !cacheKnown ? "not_observed_this_launch" : !cacheCurrent ?
                "stale; reason=" + (cacheEnvironment != environment ? "environment_changed" : "session_changed") +
                "; observed_session_revision=" + cacheSession :
                (cacheAccepted ? "accepted_refresh" : "loaded_from_disk") + "; value=" + Yes(cacheOwned) +
                "; offline_eligible=" + Yes(cacheOfflineEligible);
            string history = !diskLoadKnown ? "Disk-load history: not_observed_this_launch" :
                "HISTORICAL DISK LOAD — NOT CURRENT APPLICABILITY\nloaded_from_disk; value_at_load=" + Yes(diskLoadOwned) +
                "; offline_eligible_at_load=" + Yes(diskLoadOfflineEligible) +
                "\nenvironment_at_load=" + SafeEnvironment(diskLoadEnvironment) +
                "; observed_session_revision=" + diskLoadSession;
            string sourceStatus = !sourcesKnown ? "not_observed_this_launch" : sourcesCurrent ? "current" :
                "stale; reason=" + (sourceEnvironment != environment || string.IsNullOrEmpty(environment) ? "environment_changed" :
                    sourceSession != session ? "session_changed" : "owner_changed") +
                "; observed_session_revision=" + sourceSession;
            string sources = "Observed sources: " + sourceStatus +
                "\nlegacy_local=" + (sourcesCurrent ? Yes(legacyLocal) : "not_checked") +
                "; legacy_prefs=" + (sourcesCurrent ? Yes(legacyPrefs) : "not_checked") +
                "\napplicable_cloud=" + (sourcesCurrent ? Yes(applicableCloud) : "not_checked") +
                "; cloud_origin=" + (sourcesCurrent ? sourceOrigin.ToString() : "Unavailable") +
                "\ncloud_owner_matches=" + (sourcesCurrent ? Yes(sourceOwnerMatches) : "not_checked") +
                "; offline_eligible=" + (sourcesCurrent ? Yes(sourceOfflineEligible) : "not_checked");
            string decision = !decisionKnown ? "Latest decision: not_observed_this_launch" : !decisionCurrent ?
                "Latest decision: stale; reason=" + (decisionEnvironment != environment || string.IsNullOrEmpty(environment) ? "environment_changed" :
                    decisionSession != session ? "session_changed" : "owner_changed") +
                "; observed_session_revision=" + decisionSession :
                FormatDecision(lastPlacement, lastDecision, decisionSourcesCurrent, decisionLocal, decisionPrefs, decisionCloud,
                    decisionOrigin, decisionOwnerMatches, decisionOfflineEligible, environment)
                    .Replace("[NoAdsDiagnostics] ", "Latest decision:\n").Replace("; ", "\n");
            return "PASSIVE / THIS LAUNCH ONLY\n" +
                "Effective connectivity=" + (ConnectivityService.IsOnline ? "online" : "offline") +
                "; environment=" + SafeEnvironment(environment) + "; session_revision=" + session +
                "\nCache observation: " + cache + "\n\n" + history + "\n\n" + sources + "\n\n" + decision +
                "\n\nObserved facts, not a new check. Historical disk-load values are not current ownership or eligibility. Cache loading alone does not prove applicability or ad suppression.";
        }

        private static string Yes(bool value) => value ? "yes" : "no";
        private static string SafeEnvironment(string value) => value == "development" || value == "production" ? value : "other_or_unavailable";
    }
}
