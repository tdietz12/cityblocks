using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class StoreDiagnosticVisibilityTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static object Call(object target, string name, params object[] args) => target.GetType().GetMethod(name, Flags).Invoke(target, args);
        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Flags).GetValue(target);

        [MenuItem("Tools/City Blocks/Tests/Store Diagnostic Visibility Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Use idle Edit Mode.");
            SessionState.SetBool("StoreDiagnosticVisibilityTests.Passed", false);
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            var original = EditorSceneManager.GetActiveScene(); bool dirty = original.isDirty;
            Type[] owners = { typeof(global::UI.StoreScreen), typeof(global::UI.AccountSettingsPanel), typeof(global::UI.PurchaseResultModal) };
            var fields = owners.Select(t => t.GetField("visiblePanel", Flags)).ToArray();
            var saved = fields.Select(f => f.GetValue(null)).ToArray();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            fixture.name = "MainMenu";
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            try
            {
                foreach (var field in fields) field.SetValue(null, null);
                var preHost = new GameObject("Detached preflight"); preHost.SetActive(false);
                var preflight = preHost.AddComponent<CloudServices.Debugging.NoAdsNativePreflight>(); Call(preflight, "BuildUi");
                var evidenceHost = new GameObject("Detached evidence"); evidenceHost.SetActive(false);
                var evidence = evidenceHost.AddComponent<CloudServices.Debugging.NoAdsDiagnosticsView>(); Call(evidence, "BuildUi");
                var button = Get<UnityEngine.UI.Button>(preflight, "_openButton");
                var launcher = Get<UnityEngine.UI.Button>(evidence, "_launcher");
                var dialog = Get<GameObject>(preflight, "_dialog");
                var evidenceDialog = Get<GameObject>(evidence, "_dialog");
                for (int i = 0; i < owners.Length; i++)
                {
                    var panel = new GameObject("Visible panel " + i);
                    fields[i].SetValue(null, panel);
                    Check((bool)owners[i].GetProperty("IsVisible", Flags).GetValue(null), "Panel visibility not reported.");
                    dialog.SetActive(true); evidenceDialog.SetActive(true);
                    Set(preflight, "_sandboxAcknowledged", true); Set(preflight, "_bundlePurchaseAcknowledged", true);
                    Call(preflight, "RefreshLauncher", true); Call(evidence, "Update");
                    Check(!button.gameObject.activeSelf && !launcher.gameObject.activeSelf, "Diagnostic launcher obscures UI.");
                    Check(!dialog.activeSelf && !evidenceDialog.activeSelf, "Diagnostic dialog obscures UI.");
                    Check(Get<bool>(preflight, "_sandboxAcknowledged") && Get<bool>(preflight, "_bundlePurchaseAcknowledged"), "Hiding UI reset acknowledgements.");
                    panel.SetActive(false);
                    Check(!(bool)owners[i].GetProperty("IsVisible", Flags).GetValue(null), "Hidden panel remains visible.");
                    Call(preflight, "RefreshLauncher", true); Call(evidence, "Update");
                    Check(button.gameObject.activeSelf && launcher.gameObject.activeSelf, "Launchers did not return after close.");
                    // Inactive ancestors must not suppress launchers even if child activeSelf remains true.
                    var parent = new GameObject("Hidden ancestor"); panel.transform.SetParent(parent.transform); panel.SetActive(true); parent.SetActive(false);
                    Check(!(bool)owners[i].GetProperty("IsVisible", Flags).GetValue(null), "Inactive ancestor treated as visible.");
                    fields[i].SetValue(null, null);
                }
                Call(preflight, "RefreshLauncher", false); Check(!button.gameObject.activeSelf, "Preflight launcher exposed outside menu.");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PurchaseResultModal.prefab");
                var root = UnityEngine.Object.Instantiate(prefab); root.SetActive(false); root.transform.localScale = Vector3.one;
                var modal = root.GetComponent<global::UI.PurchaseResultModal>();
                var panelObject = Get<GameObject>(modal, "panel");
                var animator = panelObject.GetComponent<global::UI.UIPanelAnimator>(); animator.enabled = false;
                Call(modal, "Awake"); modal.enabled = false; root.SetActive(true);
                var ctor = typeof(Gameplay.PurchaseFeedback).GetConstructors(Flags).Single(c => c.GetParameters().Length == 6);
                foreach (var state in new[] { Gameplay.PurchaseFeedbackState.Cancelled, Gameplay.PurchaseFeedbackState.Failed, Gameplay.PurchaseFeedbackState.Pending })
                {
                    var feedback = (Gameplay.PurchaseFeedback)ctor.Invoke(new object[] { 1L, 1L, state, "cityblocks.noads", null, true });
                    Check(feedback.Title != "NOTHING RESTORED", "Restore implies account owns nothing.");
                    if (state == Gameplay.PurchaseFeedbackState.Cancelled) Check(feedback.Title == "RESTORE CANCELLED" && feedback.Message.Contains("ownership are unchanged"), "Cancellation wording wrong.");
                    if (state == Gameplay.PurchaseFeedbackState.Failed) Check(feedback.Title == "RESTORE STOPPED" && feedback.Message.Contains("does not mean you have no purchases"), "Native failure/cancellation wording misleading.");
                    Call(modal, "RenderFeedback", feedback); animator.Advance(animator.EntranceDuration + .2f);
                    Canvas.ForceUpdateCanvases(); UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(animator.CardTransform);
                    Check(!Get<TMPro.TMP_Text>(modal, "rewardLabel").gameObject.activeSelf, "Unconfirmed restore exposes reward row.");
                    foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>(true))
                    {
                        if (!text.gameObject.activeInHierarchy) continue;
                        text.ForceMeshUpdate();
                        Check(text.preferredHeight <= text.rectTransform.rect.height + 2, "Restore text clipped: " + text.name + " / " + state);
                    }
                    modal.Close();
                }
                Check(root.GetComponentsInChildren<UnityEngine.UI.Button>(true).Length == 1, "Result gained transaction actions.");
            }
            finally
            {
                EditorSceneManager.SetActiveScene(original); EditorSceneManager.CloseScene(fixture, true);
                for (int i = 0; i < fields.Length; i++) fields[i].SetValue(null, saved[i]);
            }
            Check(original.isDirty == dirty && !EditorApplication.isPlaying, "Test changed original scene.");
            SessionState.SetBool("StoreDiagnosticVisibilityTests.Passed", true);
            Debug.Log("[Store Diagnostic Visibility] " + checks + " checks passed; no purchases, restores or service calls.");
        }
    }
}
