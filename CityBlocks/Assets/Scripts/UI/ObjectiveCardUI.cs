using System;
using System.Collections.Generic;
using Gameplay;
using UnityEngine;

namespace UI
{
    public class ObjectiveCardUI : MonoBehaviour
    {
        [Serializable]
        private class ObjectiveRow
        {
            [SerializeField] internal GameObject root;
            [SerializeField] internal UnityEngine.UI.Image icon;
            [SerializeField] internal TMPro.TMP_Text label;
            [SerializeField] internal TMPro.TMP_Text badgeLabel;
            [SerializeField] internal UnityEngine.UI.Image background;
            [SerializeField] internal TMPro.TMP_Text targetLabel;
        }

        [Header("Objective Banners")]
        [SerializeField] private float _bannerCaptionFontSize = 16f;
        [SerializeField] private float _bannerTargetFontSize = 38f;
        [SerializeField] private float _bannerBadgeSize = 44f;
        [SerializeField] private bool _bannerMode;
        [SerializeField] private List<Sprite> _towerBackgrounds = new List<Sprite>();
        [SerializeField] private Sprite _scoreBackground;
        [SerializeField] private List<Sprite> _breakableBackgrounds = new List<Sprite>();
        [SerializeField] private List<Sprite> _fallingBackgrounds = new List<Sprite>();
        [SerializeField] private float _bannerHeight = 100f;
        [SerializeField] private float _bannerTextPadding = 14f;
        [SerializeField] private float _endlessBannerHeight = 152f;
        private bool _endlessBanner;
        private readonly HashSet<int> _missingTowerArt = new HashSet<int>();
        private readonly List<int> _authoredPositions = new List<int>();

        [Header("Start Panel Presentation")]
        [SerializeField] private bool _sentenceMode;
        [SerializeField] private Sprite _startBreakableIcon;
        [SerializeField] private Sprite _startFallingIcon;
        [SerializeField] private Sprite _buildingBadgeSprite;
        [SerializeField] private RectTransform _startPanelCard;
        [SerializeField, Min(0f)] private float _startModalEdgePadding = 16f;
        private RectTransform _startHeader;
        [SerializeField] private List<RectTransform> _startButtons = new List<RectTransform>();
        [SerializeField] private float _sentenceFontSize = 22f;
        [SerializeField] private float _sentenceIconSize = 56f;
        [SerializeField] private float _sentenceSpacing = 12f;
        [SerializeField] private float _sentenceRowHeight = 76f;
        [SerializeField] private float _startCardPadding = 116f;
        [SerializeField] private float _startObjectivesOffsetY = 36f;
        [SerializeField] private float _emptyCardHeight = 220f;
        [SerializeField] private float _startCardMaximumWidth = 330f;
        [SerializeField] private float _screenMargin = 8f;
        [SerializeField] private Color[] _badgeColors =
        {
            new Color32(55, 68, 84, 255), new Color32(117, 87, 22, 255),
            new Color32(139, 51, 47, 255), new Color32(137, 69, 22, 255),
            new Color32(76, 98, 31, 255), new Color32(25, 101, 70, 255),
            new Color32(23, 97, 110, 255), new Color32(38, 73, 132, 255),
            new Color32(91, 56, 133, 255), new Color32(127, 45, 96, 255)
        };

        [Header("Objective Rows")]
        [SerializeField] private List<ObjectiveRow> rows = new List<ObjectiveRow>();
        [SerializeField] private RectTransform cardRect;
        [SerializeField] private float minimumHeight = 72f;
        [SerializeField] private float rowHeight = 18f;
        [SerializeField] private float verticalPadding = 18f;
        [SerializeField, Min(0.05f)] private float _rowPulseDuration = 0.16f;
        [SerializeField, Range(1.05f, 1.6f)] private float _rowPulseScale = 1.25f;

        private sealed class CompletionBurst
        {
            internal GameObject objectiveRoot;
            internal float duration;
            internal float age = -1f;
        }

        private readonly HashSet<int> _completedObjectives = new HashSet<int>();
        private readonly List<CompletionBurst> _completionBursts = new List<CompletionBurst>();
        private readonly List<LevelObjective> objectives = new List<LevelObjective>();
        private readonly List<int> _lastValues = new List<int>();
        private readonly List<float> _rowPulseAges = new List<float>();
        private bool showProgress;
        private bool _hasBaseline;
        private LevelDefinition _definition;
        private LevelSession _session;

        public void Bind(LevelDefinition definition, bool displayProgress, Sprite towerIcon, Sprite scoreIcon)
        {
            BindWithRemovalObjectives(definition, displayProgress, towerIcon, scoreIcon, null, null, null);
        }

        public void BindWithRemovalObjectives(LevelDefinition definition, bool displayProgress, Sprite towerIcon, Sprite scoreIcon,
            Sprite breakableIcon, Sprite fallingIcon, LevelSession session)
        {
            _definition = definition;
            _session = session;
            _endlessBanner = _bannerMode && _sentenceMode && !displayProgress && definition == null;
            objectives.Clear();
            _authoredPositions.Clear();
            _lastValues.Clear();
            _rowPulseAges.Clear();
            _completedObjectives.Clear();
            ClearCompletionBursts();
            _hasBaseline = false;
            showProgress = displayProgress;
            if (definition != null && definition.objectives != null)
            {
                int authoredIndex = -1;
                foreach (LevelObjective objective in definition.objectives)
                {
                    authoredIndex++;
                    if (objective == null) continue;
                    if (!Enum.IsDefined(typeof(LevelObjectiveType), objective.type))
                    {
                        Debug.LogWarning("Unsupported objective type: " + objective.type, this);
                        continue;
                    }
                    int displayIndex = objectives.FindIndex(existing => ObjectiveDisplayOrder(existing.type) > ObjectiveDisplayOrder(objective.type));
                    if (displayIndex < 0) displayIndex = objectives.Count;
                    objectives.Insert(displayIndex, objective);
                    _authoredPositions.Insert(displayIndex, authoredIndex);
                    _lastValues.Insert(displayIndex, -1);
                    _rowPulseAges.Insert(displayIndex, -1f);
                }
            }

            int visibleCount = _endlessBanner ? 1 : objectives.Count;
            while (rows.Count < visibleCount)
            {
                if (rows.Count == 0 || rows[0].root == null)
                {
                    Debug.LogError("Objective card requires a configured row template.", this);
                    break;
                }
                GameObject clone = Instantiate(rows[0].root, rows[0].root.transform.parent);
                clone.name = "Row" + (rows.Count + 1);
                rows.Add(new ObjectiveRow
                {
                    root = clone,
                    icon = _sentenceMode ? clone.transform.Find("Icon").GetComponent<UnityEngine.UI.Image>() :
                        clone.GetComponentInChildren<UnityEngine.UI.Image>(true),
                    label = _sentenceMode ? clone.transform.Find("Text").GetComponent<TMPro.TMP_Text>() :
                        clone.GetComponentInChildren<TMPro.TMP_Text>(true),
                    badgeLabel = clone.transform.Find("Icon/BadgeLabel") != null ?
                        clone.transform.Find("Icon/BadgeLabel").GetComponent<TMPro.TMP_Text>() : null,
                    background = clone.transform.Find("BannerMask/Artwork") != null ?
                        clone.transform.Find("BannerMask/Artwork").GetComponent<UnityEngine.UI.Image>() : null,
                    targetLabel = clone.transform.Find("Target") != null ?
                        clone.transform.Find("Target").GetComponent<TMPro.TMP_Text>() : null
                });
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ObjectiveRow row = rows[i];
                bool active = i < visibleCount;
                if (row.root != null)
                {
                    row.root.SetActive(active);
                    row.root.transform.localScale = Vector3.one;
                }
                if (!active) continue;
                if (_bannerMode && _sentenceMode && !showProgress)
                {
                    if (row.icon != null) row.icon.gameObject.SetActive(false);
                    if (row.badgeLabel != null) row.badgeLabel.gameObject.SetActive(false);
                    if (row.label != null) row.label.raycastTarget = false;
                    continue;
                }
                if (row.icon != null)
                {
                    switch (objectives[i].type)
                    {
                        case LevelObjectiveType.ReachTowerLevel: row.icon.sprite = towerIcon; break;
                        case LevelObjectiveType.ReachScore: row.icon.sprite = scoreIcon; break;
                        case LevelObjectiveType.RemoveAllBreakables: row.icon.sprite = _sentenceMode && _startBreakableIcon != null ? _startBreakableIcon : breakableIcon; break;
                        case LevelObjectiveType.RemoveAllFallingUnbreakables: row.icon.sprite = _sentenceMode && _startFallingIcon != null ? _startFallingIcon : fallingIcon; break;
                    }
                    row.icon.preserveAspect = true;
                    row.icon.raycastTarget = false;
                    if (_sentenceMode)
                    {
                        row.icon.color = Color.white;
                        row.icon.gameObject.SetActive(objectives[i].type != LevelObjectiveType.ReachScore);
                    }
                    if (_sentenceMode && objectives[i].type == LevelObjectiveType.ReachTowerLevel)
                    {
                        row.icon.sprite = _buildingBadgeSprite;
                        row.icon.type = UnityEngine.UI.Image.Type.Sliced;
                        row.icon.pixelsPerUnitMultiplier = 8f;
                        int digit = Mathf.Abs(ObjectiveDisplayTarget(objectives[i]) % 10);
                        if (_badgeColors != null && digit < _badgeColors.Length) row.icon.color = _badgeColors[digit];
                    }
                    else if (_sentenceMode) row.icon.type = UnityEngine.UI.Image.Type.Simple;
                }
                if (row.badgeLabel != null)
                {
                    row.badgeLabel.gameObject.SetActive(_sentenceMode && objectives[i].type == LevelObjectiveType.ReachTowerLevel);
                    row.badgeLabel.text = ObjectiveDisplayTarget(objectives[i]).ToString();
                }
                if (row.label != null) row.label.raycastTarget = false;
            }
            if (cardRect != null && !_sentenceMode)
                cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                    Mathf.Max(minimumHeight, objectives.Count * rowHeight + verticalPadding));
            gameObject.SetActive(visibleCount > 0);
            Refresh(0, 0);
            if (_sentenceMode) LayoutSentences();
        }

        private static int ObjectiveDisplayOrder(LevelObjectiveType type)
        {
            switch (type)
            {
                case LevelObjectiveType.ReachScore: return 0;
                case LevelObjectiveType.ReachTowerLevel: return 1;
                case LevelObjectiveType.RemoveAllBreakables: return 2;
                case LevelObjectiveType.RemoveAllFallingUnbreakables: return 3;
                default: return int.MaxValue;
            }
        }

        internal static string ObjectiveTitle(LevelObjectiveType type)
        {
            switch (type)
            {
                case LevelObjectiveType.ReachTowerLevel: return "Target Building Level";
                case LevelObjectiveType.ReachScore: return "Points";
                case LevelObjectiveType.RemoveAllBreakables: return "Redevelop Parking Lots";
                default: return "Remove the trucks";
            }
        }

        internal static string FormatProgress(int current, int target) => current + " / " + target;

        public void Refresh(int highestTowerLevel, int score)
        {
            if (_bannerMode && _sentenceMode && !showProgress)
            {
                RefreshBanners();
                return;
            }
            bool sentenceChanged = false;
            for (int i = 0; i < objectives.Count && i < rows.Count; i++)
            {
                if (rows[i].label == null) continue;
                LevelObjective objective = objectives[i];
                bool removal = objective.type == LevelObjectiveType.RemoveAllBreakables || objective.type == LevelObjectiveType.RemoveAllFallingUnbreakables;
                int current = removal ? (_session != null ? _session.ObjectiveCurrent(objective) : 0) :
                    objective.type == LevelObjectiveType.ReachTowerLevel ? highestTowerLevel : score;
                int target = ObjectiveDisplayTarget(objective);
                if (_sentenceMode && !showProgress)
                {
                    string sentence;
                    switch (objective.type)
                    {
                        case LevelObjectiveType.ReachTowerLevel: sentence = "Reach Building Level"; break;
                        case LevelObjectiveType.ReachScore: sentence = "Score " + target + " Points"; break;
                        case LevelObjectiveType.RemoveAllBreakables: sentence = "Destroy " + target; break;
                        case LevelObjectiveType.RemoveAllFallingUnbreakables: sentence = "Remove the trucks"; break;
                        default: sentence = "Clear " + target; break;
                    }
                    if (rows[i].label.text != sentence)
                    {
                        rows[i].label.text = sentence;
                        sentenceChanged = true;
                    }
                    if (objective.type == LevelObjectiveType.ReachTowerLevel && rows[i].badgeLabel != null && rows[i].badgeLabel.text != target.ToString())
                    {
                        rows[i].badgeLabel.text = target.ToString();
                        sentenceChanged = true;
                    }
                }
                else if (showProgress && removal)
                {
                    rows[i].label.text = Mathf.Max(0, target - current).ToString();
                }
                else if (removal)
                {
                    string name = objective.type == LevelObjectiveType.RemoveAllBreakables ? "Breakables" : "Falling";
rows[i].label.text = showProgress ? name + ": " + current + " / " + target :
                        objective.useRemovalTarget ? "Remove " + target + " " + name.ToLowerInvariant() : "Remove all " + name.ToLowerInvariant();
                }
                else rows[i].label.text = showProgress ? FormatProgress(current, target) : target.ToString();
 
                while (_lastValues.Count <= i) _lastValues.Add(-1);
                while (_rowPulseAges.Count <= i) _rowPulseAges.Add(-1f);

                if (showProgress && _hasBaseline && _lastValues[i] >= 0 && current > _lastValues[i])
                {
                    _rowPulseAges[i] = 0f;
                    EvaluateRowPulse(i);
                }
                if (showProgress)
                {
                    bool completed = removal && _session != null ? _session.IsObjectiveMet(objective) : current >= target;
                    if (completed && _completedObjectives.Add(i))
                    {
                        if (_hasBaseline) TriggerCompletionBurst(i);
                        else if (rows[i].root != null) rows[i].root.SetActive(false);
                    }
                }
                _lastValues[i] = current;
            }
            _hasBaseline = true;
            if (sentenceChanged) LayoutSentences();
        }

        private void RefreshBanners()
        {
            bool changed = false;
            int count = _endlessBanner ? 1 : objectives.Count;
            for (int i = 0; i < count && i < rows.Count; i++)
            {
                ObjectiveRow row = rows[i];
                string text;
                string targetText = "";
                bool building = false;
                Sprite art;
                if (_endlessBanner)
                {
                    text = "Endless Mode";
                    targetText = "Build your city\n<size=45%>Score as many points as you can.</size>";
                    art = _scoreBackground;
                }
                else
                {
                    LevelObjective objective = objectives[i];
                    int target = ObjectiveDisplayTarget(objective);
                    targetText = target.ToString();
                    text = ObjectiveTitle(objective.type);
                    art = null;
                    switch (objective.type)
                    {
                        case LevelObjectiveType.ReachTowerLevel:
                            building = true;
                            if (target > 0 && target <= _towerBackgrounds.Count) art = _towerBackgrounds[target - 1];
                            if (art == null && _missingTowerArt.Add(target))
                                Debug.LogWarning("No introductory artwork for tower level " + target + "; showing a neutral banner.", this);
                            break;
                        case LevelObjectiveType.ReachScore:
                            art = _scoreBackground;
                            break;
                        case LevelObjectiveType.RemoveAllBreakables:
                            art = Variant(_breakableBackgrounds, objective.type, _authoredPositions[i]);
                            break;
                        default:
                            art = Variant(_fallingBackgrounds, objective.type, _authoredPositions[i]);
                            break;
                    }
                }
                if (row.label != null && row.label.text != text) { row.label.text = text; changed = true; }
                if (row.targetLabel != null)
                {
                    row.targetLabel.gameObject.SetActive(!building);
                    if (row.targetLabel.text != targetText) { row.targetLabel.text = targetText; changed = true; }
                }
                if (row.icon != null)
                {
                    row.icon.gameObject.SetActive(building);
                    if (building)
                    {
                        row.icon.sprite = _buildingBadgeSprite;
                        row.icon.type = UnityEngine.UI.Image.Type.Sliced;
                        row.icon.pixelsPerUnitMultiplier = 8f;
                        row.icon.raycastTarget = false;
                        int digit = Mathf.Abs(ObjectiveDisplayTarget(objectives[i]) % 10);
                        if (_badgeColors != null && digit < _badgeColors.Length) row.icon.color = _badgeColors[digit];
                    }
                }
                if (row.badgeLabel != null)
                {
                    row.badgeLabel.gameObject.SetActive(building);
                    if (row.badgeLabel.text != targetText) { row.badgeLabel.text = targetText; changed = true; }
                }
                if (row.background != null)
                {
                    if (row.background.sprite != art) { row.background.sprite = art; changed = true; }
                    row.background.enabled = art != null;
                    row.background.raycastTarget = false;
                }
            }
            if (changed) LayoutSentences();
        }

        private Sprite Variant(List<Sprite> variants, LevelObjectiveType type, int position)
        {
            if (variants == null || variants.Count == 0) return null;
            string key = _session != null && !string.IsNullOrEmpty(_session.AttemptId) ? _session.AttemptId : "objective-preview";
            return variants[BannerVariantIndex(key, type, position, variants.Count)];
        }

        public static int BannerVariantIndex(string attemptId, LevelObjectiveType type, int position, int variantCount)
        {
            if (variantCount <= 0) return 0;
            unchecked
            {
                uint hash = 2166136261;
                foreach (char character in attemptId ?? "objective-preview") hash = (hash ^ character) * 16777619;
                hash = (hash ^ (uint)type) * 16777619;
                hash = (hash ^ (uint)position) * 16777619;
                hash ^= hash >> 16;
                return (int)(hash % (uint)variantCount);
            }
        }

        private bool _layingOutSentences;

        private void OnRectTransformDimensionsChange()
        {
            if (_sentenceMode && !_layingOutSentences && cardRect != null) LayoutSentences();
        }

        public void LayoutSentences()
        {
            if (!_sentenceMode || cardRect == null || _startPanelCard == null || _layingOutSentences) return;
            _layingOutSentences = true;
            try
            {
                if (_bannerMode && !showProgress)
                {
                    LayoutBanners();
                    return;
                }
                var viewport = _startPanelCard.parent as RectTransform;
                if (viewport != null && viewport.rect.width > _screenMargin * 2f)
                    _startPanelCard.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                        Mathf.Min(_startCardMaximumWidth, (viewport.rect.width - _screenMargin * 2f) / 1.04f));
                float width = Mathf.Max(1f, _startPanelCard.rect.width - 36f);
                float height = 0f;
                for (int i = 0; i < objectives.Count && i < rows.Count; i++)
                {
                    ObjectiveRow row = rows[i];
                    if (row.root == null || row.label == null) continue;
                    bool hasIcon = objectives[i].type != LevelObjectiveType.ReachScore;
                    float textWidth = Mathf.Max(1f, width - (hasIcon ? _sentenceIconSize + _sentenceSpacing : 0f));
                    row.label.fontSize = _sentenceFontSize;
                    row.label.enableAutoSizing = false;
                    row.label.textWrappingMode = TMPro.TextWrappingModes.Normal;
                    Vector2 preferred = row.label.GetPreferredValues(row.label.text, textWidth, float.PositiveInfinity);
                    var textLayout = row.label.GetComponent<UnityEngine.UI.LayoutElement>();
                    if (textLayout != null)
                    {
                        textLayout.preferredWidth = Mathf.Min(textWidth, row.label.GetPreferredValues(row.label.text).x);
                        textLayout.preferredHeight = Mathf.Max(_sentenceIconSize, preferred.y);
                    }
                    float heightForRow = Mathf.Max(_sentenceRowHeight, preferred.y + StartSectionSpacing);
                    ((RectTransform)row.root.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, heightForRow);
                    height += heightForRow;
                    if (i > 0) height += StartSectionSpacing;
                    if (row.badgeLabel != null && row.badgeLabel.gameObject.activeSelf)
                    {
                        row.badgeLabel.fontSize = _sentenceFontSize + 4f;
                        Vector2 badgeSize = row.badgeLabel.GetPreferredValues(row.badgeLabel.text);
                        row.badgeLabel.fontSize *= Mathf.Min(1f, (_sentenceIconSize - 12f) / Mathf.Max(1f, badgeSize.x));
                    }
                }
                LayoutStartSections(height, width);
            }
            finally { _layingOutSentences = false; }
        }

        private float StartSectionSpacing => Mathf.Max(_sentenceSpacing, _startModalEdgePadding);

        private float StartSectionChromeHeight
        {
            get
            {
                if (_startHeader == null && _startPanelCard != null)
                    _startHeader = _startPanelCard.Find("StartLevelTile") as RectTransform;
                float footerHeight = 0f;
                foreach (RectTransform button in _startButtons)
                    if (button != null) footerHeight = Mathf.Max(footerHeight, button.rect.height);
                return (_startHeader != null ? _startHeader.rect.height : 0f) + footerHeight +
                    _startModalEdgePadding * 2f + StartSectionSpacing * 2f;
            }
        }

        private void LayoutStartSections(float contentHeight, float width)
        {
            float chromeHeight = StartSectionChromeHeight;
            float cardHeight = Mathf.Max(_emptyCardHeight, contentHeight + chromeHeight);
            _startPanelCard.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, cardHeight);
            float gap = StartSectionSpacing + (cardHeight - contentHeight - chromeHeight) * 0.5f;
            float top = _startPanelCard.rect.yMax - _startModalEdgePadding;
            float headerHeight = _startHeader != null ? _startHeader.rect.height : 0f;
            if (_startHeader != null)
            {
                _startHeader.anchorMin = _startHeader.anchorMax = new Vector2(0.5f, 1f);
                _startHeader.pivot = new Vector2(0.5f, 1f);
                _startHeader.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                _startHeader.anchoredPosition = new Vector2(0f, -_startModalEdgePadding);
            }
            cardRect.anchorMin = cardRect.anchorMax = cardRect.pivot = new Vector2(0.5f, 0.5f);
            cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
            cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, contentHeight);
            cardRect.anchoredPosition = new Vector2(0f, top - headerHeight - gap - contentHeight * 0.5f);
            foreach (RectTransform button in _startButtons)
            {
                if (button == null) continue;
                // The buttons are siblings of the card. Its pop-in scale must not
                // compress their final positions when the layout is calculated.
                Vector3 cardPosition = new Vector3(0f,
                    _startPanelCard.rect.yMin + _startModalEdgePadding + button.rect.height * button.pivot.y, 0f);
                Vector3 position = _startPanelCard.parent.TransformPoint(
                    _startPanelCard.localPosition + _startPanelCard.localRotation * cardPosition);
                Vector3 local = button.parent.InverseTransformPoint(position);
                Vector3 buttonPosition = button.localPosition;
                buttonPosition.y = local.y;
                button.localPosition = buttonPosition;
            }
            var layout = cardRect.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            if (layout != null)
            {
                layout.spacing = StartSectionSpacing;
                layout.padding.top = layout.padding.bottom = 0;
                layout.childControlHeight = false;
                layout.childForceExpandHeight = false;
            }
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
        }

        private void LayoutBanners()
        {
            var viewport = _startPanelCard.parent as RectTransform;
            if (viewport != null && viewport.rect.width > _screenMargin * 2f)
                _startPanelCard.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                    Mathf.Min(_startCardMaximumWidth, (viewport.rect.width - _screenMargin * 2f) / 1.04f));
            float width = Mathf.Max(1f, _startPanelCard.rect.width - 36f);
            int count = _endlessBanner ? 1 : objectives.Count;
            float available = viewport == null ? float.PositiveInfinity : (viewport.rect.height - 24f) / 1.04f - StartSectionChromeHeight;
            float nominalHeight = _endlessBanner ? _endlessBannerHeight : _bannerHeight;
            if (count > 0) nominalHeight = Mathf.Min(nominalHeight, (available - (count - 1) * StartSectionSpacing) / count);
            float presentationScale = Mathf.Clamp01((nominalHeight - _bannerTextPadding * 2f - 4f) /
                ((_endlessBanner ? _endlessBannerHeight : _bannerHeight) - _bannerTextPadding * 2f - 4f));
            float totalHeight = 0f;
            for (int i = 0; i < count && i < rows.Count; i++)
            {
                ObjectiveRow row = rows[i];
                if (row.root == null || row.label == null) continue;
                float textWidth = Mathf.Max(1f, width - _bannerTextPadding * 2f);
                row.label.fontSize = _bannerCaptionFontSize * presentationScale;
                row.label.enableAutoSizing = false;
                row.label.textWrappingMode = TMPro.TextWrappingModes.Normal;
                row.label.alignment = TMPro.TextAlignmentOptions.TopLeft;
                float captionHeight = row.label.GetPreferredValues(row.label.text, textWidth, float.PositiveInfinity).y;
                float targetHeight = _bannerBadgeSize * presentationScale;
                if (row.targetLabel != null && row.targetLabel.gameObject.activeSelf)
                {
                    row.targetLabel.fontSize = (_endlessBanner ? 24f : _bannerTargetFontSize) * presentationScale;
                    row.targetLabel.enableAutoSizing = false;
                    row.targetLabel.textWrappingMode = TMPro.TextWrappingModes.Normal;
                    targetHeight = Mathf.Max(targetHeight, row.targetLabel.GetPreferredValues(row.targetLabel.text, textWidth, float.PositiveInfinity).y);
                }
                float height = Mathf.Max(nominalHeight, captionHeight + 4f + targetHeight + _bannerTextPadding * 2f);
                var rect = (RectTransform)row.root.transform;
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                var labelRect = row.label.rectTransform;
                labelRect.anchorMin = labelRect.anchorMax = new Vector2(0f, 1f);
                labelRect.pivot = new Vector2(0f, 1f);
                labelRect.anchoredPosition = new Vector2(_bannerTextPadding, -_bannerTextPadding);
                labelRect.sizeDelta = new Vector2(textWidth, captionHeight);
                if (row.targetLabel != null)
                {
                    var targetRect = row.targetLabel.rectTransform;
                    targetRect.anchorMin = targetRect.anchorMax = targetRect.pivot = new Vector2(0f, 1f);
                    targetRect.anchoredPosition = new Vector2(_bannerTextPadding, -_bannerTextPadding - captionHeight - 4f);
                    targetRect.sizeDelta = new Vector2(textWidth, targetHeight);
                    row.targetLabel.alignment = TMPro.TextAlignmentOptions.TopLeft;
                }
                if (row.icon != null && row.icon.gameObject.activeSelf)
                {
                    var iconRect = row.icon.rectTransform;
                    iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0f, 1f);
                    iconRect.anchoredPosition = new Vector2(_bannerTextPadding, -_bannerTextPadding - captionHeight - 4f);
                    iconRect.sizeDelta = Vector2.one * _bannerBadgeSize;
                    if (row.badgeLabel != null)
                    {
                        row.badgeLabel.fontSize = 28f;
                        float badgeWidth = row.badgeLabel.GetPreferredValues(row.badgeLabel.text).x;
                        row.badgeLabel.fontSize *= Mathf.Min(1f, (_bannerBadgeSize - 10f) / Mathf.Max(1f, badgeWidth));
                    }
                }
                var textLayout = row.label.GetComponent<UnityEngine.UI.LayoutElement>();
                if (textLayout != null) textLayout.ignoreLayout = true;
                if (row.background != null && row.background.sprite != null)
                {
                    var parent = (RectTransform)row.background.transform.parent;
                    float cropWidth = width - 4f;
                    float cropHeight = height - 4f;
                    Vector2 imageSize = row.background.sprite.rect.size;
                    float scale = Mathf.Max(cropWidth / imageSize.x, cropHeight / imageSize.y);
                    var imageRect = row.background.rectTransform;
                    imageRect.anchorMin = imageRect.anchorMax = imageRect.pivot = new Vector2(.5f, .5f);
                    imageRect.anchoredPosition = Vector2.zero;
                    imageRect.sizeDelta = imageSize * scale;
                }
                totalHeight += height + (i > 0 ? StartSectionSpacing : 0f);
            }
            LayoutStartSections(totalHeight, width);
        }

        private int ObjectiveDisplayTarget(LevelObjective objective)
        {
            if (_session != null) return _session.ObjectiveTarget(objective);
            if (objective.type == LevelObjectiveType.ReachTowerLevel && _definition != null && _definition.UsesPrefabDefinition)
                return objective.towerPrefab.GetComponent<BoardPieceDefinition>().TowerLevel;
            if (objective.type == LevelObjectiveType.ReachTowerLevel || objective.type == LevelObjectiveType.ReachScore || objective.useRemovalTarget) return objective.target;
            return _definition == null ? 0 : _definition.RequiredRemovalCount(objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable);
        }

        private void TriggerCompletionBurst(int index)
        {
            if (rows[index].root == null) return;
            while (_completionBursts.Count <= index) _completionBursts.Add(new CompletionBurst());
            CompletionBurst burst = _completionBursts[index];
            burst.objectiveRoot = rows[index].root;
            LevelRulesUI owner = GetComponentInParent<LevelRulesUI>();
            ScoreFeedbackController feedback = owner != null ? owner.GetComponentInChildren<ScoreFeedbackController>(true) : null;
            burst.duration = feedback != null ? feedback.PlayObjectiveCompletionBurst((RectTransform)burst.objectiveRoot.transform) : 0f;
            burst.age = 0f;
        }

        private void AdvanceCompletionBursts(float delta)
        {
            foreach (CompletionBurst burst in _completionBursts)
            {
                if (burst.age < 0f) continue;
                burst.age += delta;
                if (burst.age >= burst.duration)
                {
                    burst.age = -1f;
                    if (burst.objectiveRoot != null) burst.objectiveRoot.SetActive(false);
                }
            }
        }

        private void ClearCompletionBursts()
        {
            foreach (CompletionBurst burst in _completionBursts) burst.age = -1f;
        }

        private void OnDisable()
        {
            ClearCompletionBursts();
        }

        private void Update()
        {
            Advance(Time.unscaledDeltaTime);
        }

        public void Advance(float delta)
        {
            delta = Mathf.Max(0f, delta);
            AdvanceCompletionBursts(delta);
            for (int i = 0; i < _rowPulseAges.Count && i < rows.Count; i++)
            {
                if (_rowPulseAges[i] < 0f) continue;
                _rowPulseAges[i] += delta;
                if (_rowPulseAges[i] >= _rowPulseDuration)
                {
                    _rowPulseAges[i] = -1f;
                    if (rows[i].root != null) rows[i].root.transform.localScale = Vector3.one;
                }
                else
                {
                    EvaluateRowPulse(i);
                }
            }
        }

        private void EvaluateRowPulse(int index)
        {
            if (index < 0 || index >= rows.Count || rows[index].root == null) return;
            float t = _rowPulseDuration <= 0f ? 1f : Mathf.Clamp01(_rowPulseAges[index] / _rowPulseDuration);
            float scale = ScoreFeedbackController.EvaluateCounterPulse(t, 1f, _rowPulseScale);
            rows[index].root.transform.localScale = Vector3.one * scale;
        }
    }
}
