using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class NoAdsDiagnosticsViewTests
    {
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }

        [MenuItem("Tools/City Blocks/Tests/No Ads Evidence View Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("NoAdsDiagnosticsViewTests.Passed", false);
            checks = 0;
            var diagnostics = typeof(CloudServices.PlayerWallet).Assembly.GetType("CloudServices.NoAdsDiagnostics");
            var saved = diagnostics.GetFields(Static).Where(f => !f.IsLiteral).ToDictionary(f => f, f => f.GetValue(null));
            Func<string, object[], object> call = (name, args) => diagnostics.GetMethod(name, Static).Invoke(null, args);
            Func<string> summary = () => (string)call("Summary", Array.Empty<object>());
            Action<string, object> set = (name, value) => diagnostics.GetField(name, Static).SetValue(null, value);
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool wasDirty = scene.isDirty;
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                call("Reset", Array.Empty<object>());
                Check(summary().Contains("Latest decision: not_observed_this_launch") && summary().Contains("applicable_cloud=not_checked"), "Empty evidence presented as confirmed.");
                Check(summary().Contains("Cache observation: not_observed_this_launch") && summary().Contains("Observed sources: not_observed_this_launch") &&
                    summary().Contains("Disk-load history: not_observed_this_launch") && !summary().Contains("stale; reason="), "Absent observations mislabelled as stale.");
                var cache = new object();
                call("ObserveCache", new object[] { cache, "SENSITIVE_OWNER_SENTINEL", CloudServices.CloudBootstrap.EnvironmentName, false, true, true });
                Check(summary().Contains("Cache observation: loaded_from_disk; value=yes"), "Offline cache observation missing.");
                Check(summary().Contains("applicable_cloud=not_checked"), "Cache loading falsely implies applicability.");
                call("ObserveCloudEvaluation", new object[] { cache, false, true });
                call("ObserveSources", new object[] { false, false, true });
                var placement = Enum.Parse(diagnostics.GetNestedType("Placement", BindingFlags.NonPublic), "Preload");
                var decision = Enum.Parse(diagnostics.GetNestedType("Decision", BindingFlags.NonPublic), "NoAdsSuppressed");
                call("RecordDecision", new[] { placement, decision });
                string text = summary();
                Check(text.Contains("legacy_local=no; legacy_prefs=no") && text.Contains("applicable_cloud=yes") && text.Contains("cloud_origin=LoadedFromDisk"), "Independent observed ownership facts missing.");
                Check(text.Contains("placement=Preload\ndecision=NoAdsSuppressed") && text.Contains("sources=current"), "Actual decision snapshot missing.");
                Check(!text.Contains("SENSITIVE_OWNER_SENTINEL"), "Raw owner leaked to UI.");
                var beforeRead = diagnostics.GetFields(Static).Where(f => !f.IsLiteral).ToDictionary(f => f, f => f.GetValue(null));
                Check(summary() == text, "Summary is not stable.");
                foreach (var entry in beforeRead) Check(Equals(entry.Value, entry.Key.GetValue(null)), "Summary changed observer state: " + entry.Key.Name);
                long session = CloudServices.AccountService.SessionRevision;
                set("sourceSession", session + 1);
                set("decisionSession", session + 1);
                set("cacheSession", session + 1);
                string stale = summary();
                Check(stale.Contains("Cache observation: stale; reason=session_changed") && stale.Contains("Latest decision: stale; reason=session_changed") &&
                    stale.Contains("Observed sources: stale; reason=session_changed") && stale.Contains("applicable_cloud=not_checked"), "Stale-session evidence displayed as current.");
                Check(stale.Contains("HISTORICAL DISK LOAD — NOT CURRENT APPLICABILITY") && stale.Contains("value_at_load=yes; offline_eligible_at_load=yes") &&
                    stale.Contains("observed_session_revision=" + session), "Historical disk load was lost or not labelled historical.");
                Check(!stale.Contains("decision=NoAdsSuppressed") && !stale.Contains("applicable_cloud=yes"), "Superseded decision retained as current.");
                set("cacheEnvironment", "SECRET_ENV_SENTINEL");
                set("sourceEnvironment", "SECRET_ENV_SENTINEL");
                set("decisionEnvironment", "SECRET_ENV_SENTINEL");
                set("diskLoadEnvironment", "SECRET_ENV_SENTINEL");
                Check(!summary().Contains("SECRET_ENV_SENTINEL"), "Unallowlisted environment leaked.");
                Check(summary().Contains("Latest decision: stale; reason=environment_changed") &&
                    summary().Contains("environment_at_load=other_or_unavailable"), "Environment mismatch reason or historical allowlist failed.");
                foreach (var entry in beforeRead) entry.Key.SetValue(null, entry.Value);
                set("sourceOwner", "PRIVATE_OTHER_OWNER");
                set("decisionOwner", "PRIVATE_OTHER_OWNER");
                Check(summary().Contains("Observed sources: stale; reason=owner_changed") &&
                    summary().Contains("Latest decision: stale; reason=owner_changed") && !summary().Contains("PRIVATE_OTHER_OWNER"), "Owner mismatch leaks or claims current evidence.");
                foreach (var entry in beforeRead) entry.Key.SetValue(null, entry.Value);
                call("ObserveCache", new object[] { new object(), "SENSITIVE_OWNER_SENTINEL", CloudServices.CloudBootstrap.EnvironmentName, true, true, true });
                Check(summary().Contains("Cache observation: accepted_refresh") && summary().Contains("loaded_from_disk; value_at_load=yes"), "Accepted refresh overwrote disk-load history.");
                call("Reset", Array.Empty<object>());
                Check(summary().Contains("Disk-load history: not_observed_this_launch") && !summary().Contains("value_at_load="), "Disk history leaked across launches.");
                call("ObserveCache", new object[] { new object(), "SENSITIVE_OWNER_SENTINEL", CloudServices.CloudBootstrap.EnvironmentName, false, false, false });
                Check(summary().Contains("value_at_load=no; offline_eligible_at_load=no") && summary().Contains("applicable_cloud=not_checked"), "Historical false values imply current ownership.");
                foreach (var entry in beforeRead) entry.Key.SetValue(null, entry.Value);
                Check(summary() == text, "Current decision snapshot was not restored for layout verification.");

                var host = new GameObject("EvidenceViewFixture");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, preview);
                var view = host.AddComponent<CloudServices.Debugging.NoAdsDiagnosticsView>();
                var type = view.GetType();
                type.GetMethod("BuildUi", Instance).Invoke(view, null);
                var launcher = (UnityEngine.UI.Button)type.GetField("_launcher", Instance).GetValue(view);
                var dialog = (GameObject)type.GetField("_dialog", Instance).GetValue(view);
                var canvas = (Canvas)type.GetField("_canvas", Instance).GetValue(view);
                var scroll = (UnityEngine.UI.ScrollRect)type.GetField("_scroll", Instance).GetValue(view);
                var label = (TMPro.TMP_Text)type.GetField("_summary", Instance).GetValue(view);
                Check(!dialog.activeSelf && canvas.sortingOrder == 31990, "Evidence modal not initially hidden.");
                Check(canvas.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null, "Evidence Canvas has no raycaster.");
                Check(label.font != null && !label.richText && !label.raycastTarget && label.color == Color.white && !label.enableAutoSizing, "Summary font or interaction safety differs.");
                Check(scroll.viewport != null && scroll.content != null && scroll.vertical && !scroll.horizontal, "Scroll references/axes missing.");
                Check(scroll.viewport.GetComponent<UnityEngine.UI.Mask>() != null && scroll.viewport.GetComponent<UnityEngine.UI.Image>().raycastTarget, "Viewport does not mask or receive scrolling gestures.");
                Check(scroll.content.GetComponent<UnityEngine.UI.ContentSizeFitter>().verticalFit == UnityEngine.UI.ContentSizeFitter.FitMode.PreferredSize, "Content height cannot grow.");
                var launcherRect = (RectTransform)launcher.transform;
                Check(launcherRect.anchorMin == launcherRect.anchorMax && launcherRect.sizeDelta == new Vector2(330, 42) && launcherRect.anchoredPosition.y == -164, "Launcher overlaps existing preflight anchor.");
                launcher.onClick.Invoke();
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)canvas.transform);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
                Check(dialog.activeSelf && !launcher.gameObject.activeSelf && canvas.sortingOrder == 32010, "Open listener/modal ordering failed.");
                Check(label.text.EndsWith(summary(), StringComparison.Ordinal) && label.text.Contains("Explicit cloud cache check: not_run"), "Open did not display passive observations without checking.");
                Check(type.GetField("_cachedCheck", Instance).GetValue(view) == null, "Opening the view ran an implicit cached check.");
                Check(scroll.viewport.rect.width > 0 && scroll.viewport.rect.height > 0 && scroll.content.rect.height > 0, "Evidence layout has zero size.");
                foreach (var rect in new[] { scroll.viewport, (RectTransform)dialog.transform })
                    Check(rect.rect.width > 0 && rect.rect.height > 0, "Panel geometry invalid.");
                Check(scroll.content.rect.height >= label.preferredHeight - 1, "Summary content is clipped rather than scrollable.");
                var close = dialog.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b => b.name == "Close");
                Check(close.targetGraphic.raycastTarget && ((RectTransform)close.transform).rect.height >= 42, "Close interaction geometry invalid.");
                var viewportCorners = new Vector3[4];
                var closeCorners = new Vector3[4];
                scroll.viewport.GetWorldCorners(viewportCorners);
                ((RectTransform)close.transform).GetWorldCorners(closeCorners);
                Check(viewportCorners[0].y > closeCorners[1].y, "Viewport covers the close control.");
                var checkButton = dialog.GetComponentsInChildren<UnityEngine.UI.Button>().Single(b => b.name == "CheckCachedCloud");
                var checkCorners = new Vector3[4];
                ((RectTransform)checkButton.transform).GetWorldCorners(checkCorners);
                Check(checkButton.targetGraphic.raycastTarget && ((RectTransform)checkButton.transform).rect.height >= 42 &&
                    viewportCorners[0].y > checkCorners[1].y && checkCorners[0].y > closeCorners[1].y, "Cached-check button overlaps viewport or close.");
                type.GetField("_cachedCheck", Instance).SetValue(view, "SENSITIVE_STALE_RESULT");
                type.GetField("_checkOwner", Instance).SetValue(view, CloudServices.AccountService.PlayerId);
                type.GetField("_checkEnvironment", Instance).SetValue(view, CloudServices.CloudBootstrap.EnvironmentName);
                type.GetField("_checkSession", Instance).SetValue(view, CloudServices.AccountService.SessionRevision + 1);
                Check(!((string)type.GetMethod("CachedCheckSummary", Instance).Invoke(view, null)).Contains("SENSITIVE_STALE_RESULT"), "Stale explicit-check result displayed.");
                type.GetField("_cachedCheck", Instance).SetValue(view, null);
                scroll.viewport.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 240);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
                Check(scroll.content.rect.height > scroll.viewport.rect.height, "Long evidence cannot overflow into the scroll area.");
                close.onClick.Invoke();
                Check(!dialog.activeSelf && canvas.sortingOrder == 31990, "Close listener did not restore modal order.");
                for (int mask = 0; mask < 8; mask++)
                {
                    bool menu = (mask & 1) != 0, settings = (mask & 2) != 0, open = (mask & 4) != 0;
                    bool actual = (bool)type.GetMethod("ShouldShowLauncher", Static).Invoke(null, new object[] { menu, settings, open });
                    Check(actual == (menu && !settings && !open), "Launcher visibility gate failed.");
                }
                string uiSource = File.ReadAllText("Assets/Scripts/Debug/NoAdsDiagnosticsView.cs");
                foreach (string forbidden in new[] { "PlayerPrefs", "PowerUpStore.", "UnityIapProvider", "RefreshAsync", "GetPlayerInfoAsync", "SignInAsync", "RecoverGameCenterAsync", "AppReceipt", "AccessToken", "Advertisement.", "RecordDecision(" })
                    Check(!uiSource.Contains(forbidden), "View includes an unauthorized operation: " + forbidden);
                Check(uiSource.Split(new[] { "PlayerWallet.InspectCachedNoAds()" }, StringSplitOptions.None).Length == 2,
                    "View does not have exactly one explicit wallet inspection call.");
                Check(!uiSource.Substring(uiSource.IndexOf("private void RefreshSummary()", StringComparison.Ordinal)).Contains("InspectCachedNoAds"),
                    "Passive refresh/update performs a cached inspection.");
                Check(!uiSource.Substring(uiSource.IndexOf("private void Open()", StringComparison.Ordinal),
                    uiSource.IndexOf("private void CheckCachedCloud()", StringComparison.Ordinal) - uiSource.IndexOf("private void Open()", StringComparison.Ordinal)).Contains("InspectCachedNoAds"),
                    "Open/close implicitly performs a cached inspection.");
                Check(uiSource.StartsWith("#if UNITY_EDITOR || DEVELOPMENT_BUILD") && uiSource.Contains("!Application.isEditor && Debug.isDebugBuild") && uiSource.Contains("EnvironmentName == \"development\""), "Device/release gates weakened.");
            }
            finally
            {
                foreach (var entry in saved) entry.Key.SetValue(null, entry.Value);
                EditorSceneManager.ClosePreviewScene(preview);
            }
            Check(scene.isDirty == wasDirty, "Active scene dirty state changed.");
            SessionState.SetBool("NoAdsDiagnosticsViewTests.Passed", true);
            Debug.Log("[No Ads Evidence View] " + checks + " isolated EditMode checks PASSED. Direct listeners/layout verified; rendered touch/raycast and device startup remain unverified.");
        }
    }
}
