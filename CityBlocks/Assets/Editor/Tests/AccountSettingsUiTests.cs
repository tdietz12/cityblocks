using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CityBlocks.EditorTests
{
    internal static class AccountSettingsUiTests
    {
        private static int checks;
        private static void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
            checks++;
        }

        [MenuItem("Tools/City Blocks/Tests/Account Settings UI Checks")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Run in Edit Mode.");
            SessionState.SetBool("AccountSettingsUiTests.Passed", false);
            checks = 0;
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            bool dirty = active.isDirty;
            var preview = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            UnityEngine.SceneManagement.SceneManager.SetActiveScene(preview);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/AccountSettingsPanel.prefab");
                var sourcePanel = active.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UI.SignInPanel>(true)).Single();
                var sourceSo = new SerializedObject(sourcePanel);
                var fixture = UnityEngine.Object.Instantiate(prefab);
                fixture.SetActive(false);
                var ui = fixture.GetComponent<UI.AccountSettingsPanel>();
                ui.enabled = false;
                var so = new SerializedObject(ui);
                foreach (string field in new[] { "panel", "closeButton", "card", "content", "appleButton", "gameCenterButton", "refreshStatusButton", "connectionDiagnosticsLabel", "confirmDialog", "confirmButton", "cancelButton" })
                    Check(so.FindProperty(field).objectReferenceValue != null, "Missing Settings reference: " + field);
                var gameCenter = (UnityEngine.UI.Button)so.FindProperty("gameCenterButton").objectReferenceValue;
                Check(!gameCenter.gameObject.activeSelf, "Styling exposed the gated Game Center switch action.");
                foreach (string field in new[] { "appleButton", "gameCenterButton" })
                {
                    var target = (UnityEngine.UI.Button)so.FindProperty(field).objectReferenceValue;
                    var source = (UnityEngine.UI.Button)sourceSo.FindProperty(field).objectReferenceValue;
                    var text = target.GetComponentInChildren<TMPro.TMP_Text>(true);
                    var sourceText = source.GetComponentInChildren<TMPro.TMP_Text>(true);
                    var image = target.GetComponent<UnityEngine.UI.Image>();
                    Check(((RectTransform)target.transform).sizeDelta == new Vector2(288, 48), field + " dimensions differ.");
                    Check(image.color == source.GetComponent<UnityEngine.UI.Image>().color && text.color == sourceText.color, field + " colors differ.");
                    Check(target.colors.Equals(source.colors) && target.transition == source.transition, field + " button states differ.");
                    Check(text.font == sourceText.font && text.fontSharedMaterial == sourceText.fontSharedMaterial && text.fontSize == sourceText.fontSize,
                        field + " typography differs.");
                    Check(text.fontStyle == sourceText.fontStyle && text.characterSpacing == sourceText.characterSpacing,
                        field + " text styling differs.");
                    Check(text.text == (field == "appleButton" ? "Sign in with Apple" : "Switch to Game Center account"), field + " action wording changed.");
                    Check(text.textWrappingMode == TMPro.TextWrappingModes.Normal && text.overflowMode != TMPro.TextOverflowModes.Overflow,
                        field + " label can bleed outside its button.");
                    Check(text.GetPreferredValues(text.text, 200, float.PositiveInfinity).y <= text.rectTransform.sizeDelta.y,
                        field + " complete action label is clipped.");
                    Check(image.raycastTarget && target.targetGraphic == image && !text.raycastTarget, field + " touch target changed.");
                    var icon = target.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(i => i != image);
                    Check(icon.sprite != null && icon.preserveAspect && !icon.raycastTarget && ((RectTransform)icon.transform).sizeDelta == new Vector2(40, 40),
                        field + " logo is missing, distorted, or blocks taps.");
                    var sourceIcon = source.GetComponentsInChildren<UnityEngine.UI.Image>(true).Single(i => i != source.GetComponent<UnityEngine.UI.Image>());
                    Check(icon.sprite == sourceIcon.sprite, field + " artwork differs from current SignInPanel.");
                    var row = target.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
                    Check(row != null && row.childAlignment == TextAnchor.MiddleCenter && !row.childControlWidth && !row.childControlHeight,
                        field + " icon/text layout differs.");
                }
                fixture.SetActive(true);
                var panel = (GameObject)so.FindProperty("panel").objectReferenceValue;
                panel.SetActive(true);
                panel.GetComponent<CanvasGroup>().alpha = 1;
                foreach (var animator in fixture.GetComponentsInChildren<UI.UIPanelAnimator>(true)) animator.enabled = false;
                var apple = (UnityEngine.UI.Button)so.FindProperty("appleButton").objectReferenceValue;
                var card = (RectTransform)so.FindProperty("card").objectReferenceValue;
                var content = (RectTransform)so.FindProperty("content").objectReferenceValue;
                var fit = typeof(UI.AccountSettingsPanel).GetMethod("FitCard", BindingFlags.Instance | BindingFlags.NonPublic);
                float[] heights = new float[3];
                for (int mode = 0; mode < 3; mode++)
                {
                    apple.gameObject.SetActive(mode != 2);
                    gameCenter.gameObject.SetActive(mode == 1);
                    fit.Invoke(ui, null);
                    heights[mode] = card.sizeDelta.y;
                    Check(heights[mode] > 0 && heights[mode] < 700, "Invalid Settings card size.");
                    foreach (var button in new[] { apple, gameCenter })
                    {
                        if (!button.gameObject.activeSelf) continue;
                        var rect = (RectTransform)button.transform;
                        float top = -content.anchoredPosition.y - rect.anchoredPosition.y - rect.sizeDelta.y / 2;
                        float bottom = top + rect.sizeDelta.y;
                        Check(top >= 0 && bottom <= heights[mode], "Visible account row escapes card.");
                    }
                }
                Check(heights[1] > heights[0] && heights[0] > heights[2], "Hidden account rows leave fixed empty gaps.");
                var confirm = (GameObject)so.FindProperty("confirmDialog").objectReferenceValue;
                Check(!confirm.activeSelf && so.FindProperty("confirmButton").objectReferenceValue != null &&
                    so.FindProperty("cancelButton").objectReferenceValue != null, "Switch confirmation changed.");
            }
            finally
            {
                UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
                EditorSceneManager.CloseScene(preview, true);
            }
            Check(active.isDirty == dirty, "Settings UI tests changed MainMenu.");
            SessionState.SetBool("AccountSettingsUiTests.Passed", true);
            Debug.Log("[AccountSettingsUiTests] PASSED " + checks + " appearance/layout checks. Synthetic UI only; no sign-in, link, switch, purchase or grant calls.");
        }
    }
}
