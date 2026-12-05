using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AccountDeletionUiTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        [MenuItem("Tools/City Blocks/Tests/Account Deletion UI Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run fixtures in Edit Mode.");
            SessionState.SetString("AccountDeletionUiTests.Result", "RUNNING");
            var original = EditorSceneManager.GetActiveScene();
            var fixture = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixture);
            int checks = 0;
            void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var root = UnityEngine.Object.Instantiate(prefab);
                foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)) behaviour.enabled = false;
                root.transform.localScale = Vector3.one;
                var ui = root.GetComponent<global::UI.AccountSettingsPanel>();
                var so = new SerializedObject(ui);
                var delete = (UnityEngine.UI.Button)so.FindProperty("deleteAccountButton").objectReferenceValue;
                var dialog = (GameObject)so.FindProperty("deleteDialog").objectReferenceValue;
                var message = (TMPro.TMP_Text)so.FindProperty("deleteMessage").objectReferenceValue;
                var confirm = (UnityEngine.UI.Button)so.FindProperty("deleteConfirmButton").objectReferenceValue;
                var cancel = (UnityEngine.UI.Button)so.FindProperty("deleteCancelButton").objectReferenceValue;
                var oldDialog = (GameObject)so.FindProperty("confirmDialog").objectReferenceValue;
                var restore = (UnityEngine.UI.Button)so.FindProperty("restorePurchasesButton").objectReferenceValue;
                Check(delete != null && dialog != null && message != null && confirm != null && cancel != null, "Deletion references missing.");
                Check(dialog != oldDialog && confirm != so.FindProperty("confirmButton").objectReferenceValue, "Deletion reused account-switch dialog.");
                Check(restore != null && so.FindProperty("analyticsConsentButton").objectReferenceValue != null &&
                    so.FindProperty("refreshStatusButton").objectReferenceValue != null, "Existing account rows lost.");
                Check(((RectTransform)delete.transform).sizeDelta == ((RectTransform)restore.transform).sizeDelta, "New row changed inherited button shape.");
                Check(root.GetComponent<Canvas>() != null && root.GetComponent<UnityEngine.UI.GraphicRaycaster>() != null, "UI rendering/input Canvas not configured.");
                Check(delete.targetGraphic != null && delete.targetGraphic.raycastTarget, "Delete entry cannot receive input.");
                var type = ui.GetType();
                type.GetField("open", Flags).SetValue(ui, true);
                bool couldMutate = CloudServices.AccountDeletionService.CanMutate;
                type.GetMethod("OnDeleteAccountClicked", Flags).Invoke(ui, null);
                Check(dialog.activeSelf && !oldDialog.activeSelf, "Dedicated confirmation was not opened.");
                var animator = dialog.GetComponent<global::UI.UIPanelAnimator>();
                Check(animator != null, "Dialog animation missing.");
                animator.Advance(animator.EntranceDuration + .1f);
                Canvas.ForceUpdateCanvases();
                message.ForceMeshUpdate(true);
                Check(message.GetPreferredValues(message.text, message.rectTransform.rect.width, float.PositiveInfinity).y <= message.rectTransform.rect.height + 2,
                    "Deletion warning clips in the confirmation.");
                Check(message.text.Contains("not refunded") && message.text.Contains("not available yet"), "Consequences/preparation gate not explained.");
                type.GetMethod("OnConfirmDelete", Flags).Invoke(ui, null);
                var feedback = (TMPro.TMP_Text)so.FindProperty("feedbackLabel").objectReferenceValue;
                Check(feedback.text == CloudServices.AccountDeletionService.UnavailableMessage &&
                    CloudServices.AccountDeletionService.CanMutate == couldMutate, "Programmatic confirm changed deletion state or claimed success.");
                type.GetMethod("HideDeleteDialog", Flags).Invoke(ui, null);
                animator.Advance(animator.ExitDuration + .1f);
                Check(!dialog.activeSelf && type.GetField("deleteOwner", Flags).GetValue(ui) == null, "Cancellation retained a destructive confirmation.");
                type.GetMethod("OnDeleteAccountClicked", Flags).Invoke(ui, null);
                animator.Advance(animator.EntranceDuration + .1f);
                ui.Close(); animator.Advance(animator.ExitDuration + .1f);
                Check(!dialog.activeSelf, "Closing Settings left deletion dialog active.");
                Check(!CloudServices.AccountDeletionService.LiveEnabled, "Live gate unexpectedly enabled.");
                SessionState.SetString("AccountDeletionUiTests.Result", "PASS " + checks + " UI checks; no real account/data mutation.");
                Debug.Log("[Account Deletion UI] " + SessionState.GetString("AccountDeletionUiTests.Result", ""));
            }
            catch (Exception exception)
            {
                SessionState.SetString("AccountDeletionUiTests.Result", "FAIL " + exception.GetBaseException().Message);
                Debug.LogError("[Account Deletion UI] " + exception.GetBaseException().Message);
            }
            finally
            {
                EditorSceneManager.SetActiveScene(original);
                EditorSceneManager.CloseScene(fixture, true);
            }
        }
    }
}
