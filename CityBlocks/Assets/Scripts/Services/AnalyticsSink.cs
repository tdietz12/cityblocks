using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Analytics;
using Unity.Services.Core;
using UnityEngine;

namespace CloudServices
{
    /// <summary>
    /// Sends gameplay events to Unity Analytics (UGS). Events recorded before services are ready are buffered
    /// and flushed once CloudBootstrap finishes its first sign-in attempt (so events carry the PlayerId).
    /// Events recorded while offline are cached by the Analytics SDK and uploaded later.
    /// Unregistered event names/parameters are rejected by UGS: register them in Dashboard ▸ Analytics ▸ Event Manager.
    /// </summary>
    public static class AnalyticsSink
    {
        private const int MaxBufferedEvents = 200;
        private const string AccountKindKey = "account_kind";

        private struct PendingEvent
        {
            public string Name;
            public Dictionary<string, object> Parameters;
            /// <summary>Set for UGS built-in events (e.g. adImpression); sent as-is, without custom parameters.</summary>
            public Unity.Services.Analytics.Event Standard;
        }

        private static readonly Queue<PendingEvent> Pending = new Queue<PendingEvent>();
        private static bool collectionStarted;
        private const string ConsentKey = "cityblocks_analytics_consent_v1";
        /// <summary>Device preference, independent of account and purchases. Defaults on; saved opt-outs remain off.</summary>
        public static bool AnalyticsEnabled => PlayerPrefs.GetInt(ConsentKey, 1) == 1;
        public static event Action<bool> ConsentChanged;

        public static void SetAnalyticsEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(ConsentKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
            Pending.Clear(); // Never replay events collected while consent was absent/revoked.
            collectionStarted = false;
            ApplyInitialConsent();
#if !ENABLE_UNITY_CONSENT
            if (!enabled && UnityServices.State == ServicesInitializationState.Initialized)
                Unity.Services.Analytics.AnalyticsService.Instance.StopDataCollection();
#endif
            if (enabled) TryStartCollection();
            ConsentChanged?.Invoke(enabled);
        }

        /// <summary>Call before UnityServices.InitializeAsync; never initialize services or change AdsIntent here.</summary>
        internal static void ApplyInitialConsent()
        {
#if ENABLE_UNITY_CONSENT
            var state = UnityEngine.UnityConsent.EndUserConsent.GetConsentState();
            state.AnalyticsIntent = AnalyticsEnabled && AccountDeletionService.CanMutate
                ? UnityEngine.UnityConsent.ConsentStatus.Granted : UnityEngine.UnityConsent.ConsentStatus.Denied;
            UnityEngine.UnityConsent.EndUserConsent.SetConsentState(state);
#endif
        }

        // Session IDs: UGS stamps its standard `sessionID` on every event, so no custom session_id parameter is sent.
        // session_number comes from SessionTracker.

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Pending.Clear();
            collectionStarted = false;
            ConsentChanged = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void HookCloudBootstrap()
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            CloudBootstrap.StateChanged += state => { if (state == CloudState.Online) TryStartCollection(); };
            CloudBootstrap.Ready.ContinueWith(_ => TryStartCollection(), TaskScheduler.FromCurrentSynchronizationContext());
        }

        public static void Record(string eventName, IDictionary<string, object> parameters)
        {
            if (string.IsNullOrEmpty(eventName)) return;
            PendingEvent pendingEvent = new PendingEvent
            {
                Name = eventName,
                Parameters = parameters != null ? new Dictionary<string, object>(parameters) : new Dictionary<string, object>()
            };

            Submit(pendingEvent);
        }

        /// <summary>
        /// Records a UGS built-in event (e.g. AdImpressionEvent). Built-in events have a fixed schema, so the common
        /// custom parameters are not added. Buffered like custom events until services are ready.
        /// </summary>
        public static void RecordStandard(Unity.Services.Analytics.Event standardEvent)
        {
            if (standardEvent == null) return;
            Submit(new PendingEvent { Name = standardEvent.GetType().Name, Standard = standardEvent });
        }

        private static void Submit(PendingEvent pendingEvent)
        {
#if UNITY_EDITOR
            if (CityBlocks.Testing.SyntheticLevelTestIsolation.IsActive) return;
#endif
            if (!AnalyticsEnabled) return;
            if (!collectionStarted) TryStartCollection();
            if (collectionStarted)
            {
                Send(pendingEvent);
                return;
            }

            if (Pending.Count >= MaxBufferedEvents) Pending.Dequeue();
            Pending.Enqueue(pendingEvent);
        }

        private static void TryStartCollection()
        {
            if (collectionStarted || !AnalyticsEnabled) return;
            if (UnityServices.State != ServicesInitializationState.Initialized || !CloudBootstrap.Ready.IsCompleted) return;
            try
            {
#if ENABLE_UNITY_CONSENT
                ApplyInitialConsent();
#else
                AnalyticsService.Instance.StartDataCollection();
#endif
                collectionStarted = true;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[AnalyticsSink] Could not start Unity Analytics data collection: " + exception.Message);
                return;
            }

            for (int remaining = Pending.Count; remaining > 0 && Pending.Count > 0; remaining--) Send(Pending.Dequeue());
        }

        private static void Send(PendingEvent pendingEvent)
        {
            if (!AnalyticsEnabled) return;
            // Services can shut down before late events(e.g. session_end on quit / leaving Play Mode); keep them buffered.
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                if (Pending.Count >= MaxBufferedEvents) Pending.Dequeue();
                Pending.Enqueue(pendingEvent);
                return;
            }

            if (pendingEvent.Standard != null)
            {
                try { AnalyticsService.Instance.RecordEvent(pendingEvent.Standard); }
                catch (Exception exception) { Debug.LogWarning("[AnalyticsSink] RecordEvent(" + pendingEvent.Name + ") failed: " + exception.Message); }
                return;
            }

            // account_kinddescribes the account the event is uploaded under, so it is resolved now rather than when
            // the event was recorded (events buffered before sign-in would otherwise say "signed_out").
            if (pendingEvent.Parameters.ContainsKey(AccountKindKey))
                pendingEvent.Parameters[AccountKindKey] = CloudBootstrap.AccountKind;

            CustomEvent customEvent = new CustomEvent(pendingEvent.Name);
            foreach (KeyValuePair<string, object> parameter in pendingEvent.Parameters)
                AddParameter(customEvent, parameter.Key, parameter.Value);

            try { AnalyticsService.Instance.RecordEvent(customEvent); }
            catch (Exception exception) { Debug.LogWarning("[AnalyticsSink] RecordEvent failed: " + exception.Message); }
        }

        private static void AddParameter(CustomEvent customEvent, string key, object value)
        {
            if (string.IsNullOrEmpty(key) || value == null) return;
            switch (value)
            {
                case string _:
                case int _:
                case long _:
                case float _:
                case double _:
                case bool _:
                    customEvent.Add(key, value);
                    break;
                case short shortValue: customEvent.Add(key, (int)shortValue); break;
                case byte byteValue: customEvent.Add(key, (int)byteValue); break;
                case Enum enumValue: customEvent.Add(key, enumValue.ToString()); break;
                default: customEvent.Add(key, value.ToString()); break;
            }
        }
    }
}
