using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class PlayerIdCopyTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

        [MenuItem("Tools/City Blocks/Tests/Player ID Copy Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in idle Edit Mode.");
            SessionState.SetBool("PlayerIdCopyTests.Passed", false);
            int checks = 0;
            void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
            Type type = typeof(global::UI.AccountSettingsPanel);
            var copy = type.GetMethod("CopyPlayerId", Flags);
            var originalScene = EditorSceneManager.GetActiveScene();
            bool dirty = originalScene.isDirty;
            string clipboard = GUIUtility.systemCopyBuffer;
            var fixtureScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(fixtureScene);
                GUIUtility.systemCopyBuffer = "clipboard-sentinel";
                foreach (string invalid in new[] { null, "", "  " })
                {
                    Check(!(bool)copy.Invoke(null, new object[] { invalid }), "Empty ID copied.");
                    Check(GUIUtility.systemCopyBuffer == "clipboard-sentinel", "Invalid ID erased clipboard.");
                }
                const string id = "AbC0IlO9-full-synthetic-player-ID";
                Check((bool)copy.Invoke(null, new object[] { id }), "Valid ID was rejected.");
                Check(GUIUtility.systemCopyBuffer == id, "Player ID altered/truncated or label prefix copied.");

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var host = UnityEngine.Object.Instantiate(prefab);
                host.SetActive(false);
                var panel = host.GetComponent<global::UI.AccountSettingsPanel>();
                var serialized = new SerializedObject(panel);
                var label = serialized.FindProperty("playerIdLabel").objectReferenceValue as TMPro.TMP_Text;
                Check(label != null, "Missing Player ID row.");
                var size = label.rectTransform.sizeDelta;
                var position = label.rectTransform.anchoredPosition;
                var font = label.font;
                var fontSize = label.fontSize;
                var color = label.color;
                type.GetMethod("Awake", Flags).Invoke(panel, null);
                var button = label.GetComponent<UnityEngine.UI.Button>();
                Check(button != null && label.GetComponents<UnityEngine.UI.Button>().Length == 1, "Copy button absent/duplicated.");
                Check(label.raycastTarget && button.targetGraphic == label, "Existing row is not a tap target.");
                Check(button.transition == UnityEngine.UI.Selectable.Transition.None, "Copy changed label styling.");
                Check(label.rectTransform.sizeDelta == size && label.rectTransform.anchoredPosition == position,
                    "Copy changed row geometry.");
                Check(label.font == font && label.fontSize == fontSize && label.color == color, "Copy changed typography/color.");
                Check(label.rectTransform.rect.width > 0 && label.rectTransform.rect.height > 0, "Tap target has zero size.");
                Check(!(bool)type.GetField("open", Flags).GetValue(panel), "Fixture unexpectedly opened Settings.");
                GUIUtility.systemCopyBuffer = "closed-panel-sentinel";
                button.onClick.Invoke();
                Check(GUIUtility.systemCopyBuffer == "closed-panel-sentinel", "Closed panel copied an account ID.");
                type.GetMethod("Refresh", Flags).Invoke(panel, null);
                Check(button.interactable == !string.IsNullOrEmpty(CloudServices.AccountService.PlayerId),
                    "Copy availability not tied to current signed-in Player ID.");
                type.GetMethod("OnDestroy", Flags).Invoke(panel, null);
                GUIUtility.systemCopyBuffer = "destroyed-panel-sentinel";
                button.onClick.Invoke();
                Check(GUIUtility.systemCopyBuffer == "destroyed-panel-sentinel", "Copy listener left active after teardown.");
            }
            finally
            {
                GUIUtility.systemCopyBuffer = clipboard;
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(originalScene);
                EditorSceneManager.CloseScene(fixtureScene, true);
            }
            Check(originalScene.isDirty == dirty && !EditorApplication.isPlaying, "Original scene/editor state changed.");
            Check(GUIUtility.systemCopyBuffer == clipboard, "User clipboard not restored.");
            SessionState.SetBool("PlayerIdCopyTests.Passed", true);
            SessionState.SetInt("PlayerIdCopyTests.Count", checks);
            Debug.Log("[PlayerIdCopyTests] PASSED " + checks + " checks. Clipboard restored; no live account/cloud actions. iPhone tap/paste not device-tested.");
        }
    }
}
