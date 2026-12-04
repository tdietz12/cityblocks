using System;
using System.Text;
using UnityEngine;

namespace CloudServices
{
    /// <summary>Observes existing operations only. Never stores receipts, tokens, signatures, service messages or journals.</summary>
    public static class AccountConnectionDiagnostics
    {
        public enum Lane { Bootstrap, Startup, BackgroundLink, StatusRead }
        public enum Stage
        {
            None, InitializeServices, WaitForServices, ExistingSession, SignIn, Online,
            CachedSessionRestore, CachedSessionRestored, WaitForGameCenter, NativeUnavailable,
            SignatureRead, GameCenterSignIn, GameCenterSignedIn, AnonymousFallback, AnonymousSignedIn,
            IdentityRead, IdentityReadMatched, IdentityReadMismatch, LinkAlreadyPresent, LinkRequest, Linked,
            Conflict, StaleSession, AuthenticationChanged, RecoveryBusy, TimedOut, ReadVerified, ReadUnavailable
        }
        public enum Outcome { NotObserved, Started, Succeeded, Failed, Skipped }
        public enum ErrorKind { None, Authentication, UnityService, GameKit, Other }
        private sealed class Trace
        {
            internal int Attempt;
            internal Stage Stage;
            internal Outcome Outcome;
            internal Stage FailedStage;
            internal ErrorKind ErrorKind;
            internal long? Code;
        }
        private static Trace[] traces = NewTraces();
        private static string returnedIdMatch = "not checked";
        private static long returnedIdSession = -1;
        private static string returnedIdEnvironment;
        private static int nextAttempt;
        internal static bool IsEnabledForBuild(bool editor, bool development) => editor || development;
        public static bool Enabled => IsEnabledForBuild(Application.isEditor, Debug.isDebugBuild);
        public static event Action Changed;
        private static Trace[] NewTraces() => new[] { new Trace(), new Trace(), new Trace(), new Trace() };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            traces = NewTraces();
            nextAttempt++;
            returnedIdMatch = "not checked";
            Changed = null;
        }
        public static int Begin(Lane lane, Stage stage)
        {
            if (!Enabled || !Enum.IsDefined(typeof(Lane), lane)) return 0;
            var trace = new Trace { Attempt = ++nextAttempt, Stage = SafeStage(stage), Outcome = Outcome.Started };
            traces[(int)lane] = trace;
            if (lane == Lane.StatusRead) returnedIdMatch = "not checked";
            Notify();
            return trace.Attempt;
        }
        public static void Record(Lane lane, int attempt, Stage stage, Outcome outcome)
        {
            if (!TryTrace(lane, attempt, out Trace trace)) return;
            trace.Stage = SafeStage(stage);
            trace.Outcome = Enum.IsDefined(typeof(Outcome), outcome) ? outcome : Outcome.NotObserved;
            Notify();
        }
        public static void Failure(Lane lane, int attempt, Exception exception)
        {
            if (!TryTrace(lane, attempt, out Trace trace)) return;
            trace.FailedStage = trace.Stage;
            trace.Outcome = Outcome.Failed;
            trace.ErrorKind = ErrorKind.Other;
            trace.Code = null;
            try
            {
                if (exception is Unity.Services.Authentication.AuthenticationException auth)
                { trace.ErrorKind = ErrorKind.Authentication; trace.Code = auth.ErrorCode; }
                else if (exception is Unity.Services.Core.RequestFailedException service)
                { trace.ErrorKind = ErrorKind.UnityService; trace.Code = service.ErrorCode; }
                else if (exception is global::Apple.GameKit.GameKitException native)
                { trace.ErrorKind = ErrorKind.GameKit; trace.Code = native.Code; }
            }
            catch (Exception) { trace.ErrorKind = ErrorKind.Other; trace.Code = null; }
            Notify();
        }
        public static void ReturnedId(int attempt, bool hasResponse, bool matches)
        {
            if (!TryTrace(Lane.StatusRead, attempt, out _)) return;
            returnedIdMatch = !hasResponse ? "no response" : matches ? "yes" : "no";
            returnedIdSession = AccountService.SessionRevision;
            returnedIdEnvironment = CloudBootstrap.EnvironmentName;
            Notify();
        }
        private static Stage SafeStage(Stage stage) => Enum.IsDefined(typeof(Stage), stage) ? stage : Stage.None;
        private static bool TryTrace(Lane lane, int attempt, out Trace trace)
        {
            trace = null;
            if (!Enabled || attempt == 0 || !Enum.IsDefined(typeof(Lane), lane)) return false;
            trace = traces[(int)lane];
            return trace.Attempt == attempt;
        }
        private static void Notify()
        {
            // Diagnostics must not change the outcome of the operation being observed.
            try { Changed?.Invoke(); } catch (Exception) { }
        }
        internal static string SafeProfile(string profile) => profile == "development" || profile == "production" || profile == "default" ? profile : "other/unavailable";
        internal static string SafeGuid(string value) => Guid.TryParse(value, out Guid guid) ? guid.ToString() : "unavailable";
        internal static void ReadRoutingClaims(string token, out string project, out string environment)
        {
            project = "unavailable";
            environment = "unavailable";
            try
            {
                if (string.IsNullOrEmpty(token)) return;
                string[] parts = token.Split('.');
                if (parts.Length != 3 || parts[1].Length > 16384) return;
                string payload = parts[1].Replace('-', '+').Replace('_', '/');
                payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
                var claims = Newtonsoft.Json.Linq.JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
                project = SafeGuid((string)claims["project_id"]);
                int count = 0;
                string candidate = null;
                if (claims["aud"] is Newtonsoft.Json.Linq.JArray audiences)
                    foreach (var item in audiences)
                    {
                        if (item.Type != Newtonsoft.Json.Linq.JTokenType.String) continue;
                        string value = (string)item;
                        if (value.StartsWith("envId:", StringComparison.Ordinal)) { count++; candidate = value.Substring(6); }
                    }
                if (count == 1) environment = SafeGuid(candidate);
            }
            catch (Exception) { project = "unavailable"; environment = "unavailable"; }
        }
        public static string Summary()
        {
            if (!Enabled) return "";
            string profile = "unavailable", tokenProject = "unavailable", tokenEnvironment = "unavailable";
            bool signedIn = false, authorized = false;
            try
            {
                if (Unity.Services.Core.UnityServices.State == Unity.Services.Core.ServicesInitializationState.Initialized)
                {
                    var auth = Unity.Services.Authentication.AuthenticationService.Instance;
                    profile = SafeProfile(auth.Profile);
                    signedIn = auth.IsSignedIn;
                    authorized = auth.IsAuthorized;
                    // Decode only routing claims from the existing SDK token. This is not token/signature validation.
                    if (signedIn) ReadRoutingClaims(auth.AccessToken, out tokenProject, out tokenEnvironment);
                }
            }
            catch (Exception) { }
            var text = new StringBuilder(640);
            text.AppendLine("DEVELOPMENT CONNECTION DIAGNOSTICS");
            text.Append("App project: ").AppendLine(SafeGuid(Application.cloudProjectId));
            text.Append("SDK token project: ").AppendLine(tokenProject);
            text.Append("SDK token env ID: ").AppendLine(tokenEnvironment);
            text.Append("Expected environment: ").AppendLine(CloudBootstrap.EnvironmentName);
            text.Append("Auth profile: ").AppendLine(profile);
            text.Append("Signed in / authorized: ").Append(signedIn ? "yes" : "no").Append(" / ").AppendLine(authorized ? "yes" : "no");
            string comparison = returnedIdMatch == "not checked" ? returnedIdMatch :
                returnedIdSession == AccountService.SessionRevision && returnedIdEnvironment == CloudBootstrap.EnvironmentName ? returnedIdMatch : "stale / not current";
            text.Append("Returned ID matches session: ").AppendLine(comparison);
            for (int i = 0; i < traces.Length; i++)
            {
                Trace trace = traces[i];
                text.Append((Lane)i).Append(": ").Append(trace.Stage).Append(" / ").Append(trace.Outcome);
                if (trace.ErrorKind != ErrorKind.None)
                    text.Append("; last=").Append(trace.FailedStage).Append(" ").Append(trace.ErrorKind).Append(":").Append(trace.Code.HasValue ? trace.Code.Value.ToString() : "unavailable");
                if (i < traces.Length - 1) text.AppendLine();
            }
            return text.ToString();
        }
    }
}
