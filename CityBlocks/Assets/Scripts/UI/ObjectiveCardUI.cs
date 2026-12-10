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
        }

        [Header("Start Panel Presentation")]
        [SerializeField] private bool _sentenceMode;
        [SerializeField] private Sprite _startBreakableIcon;
        [SerializeField] private Sprite _startFallingIcon;
        [SerializeField] private Sprite _buildingBadgeSprite;
        [SerializeField] private RectTransform _startPanelCard;
        [SerializeField] private List<RectTransform> _startButtons = new List<RectTransform>();
        [SerializeField] private float _sentenceFontSize = 22f;
        [SerializeField] private float _sentenceIconSize = 56f;
        [SerializeField] private float _sentenceSpacing = 12f;
        [SerializeField] private float _sentenceRowHeight = 76f;
        [SerializeField] private float _startCardPadding = 116f;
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
            objectives.Clear();
            _lastValues.Clear();
            _rowPulseAges.Clear();
            _hasBaseline = false;
            showProgress = displayProgress;
            if (definition != null && definition.objectives != null)
            {
                foreach (LevelObjective objective in definition.objectives)
                {
                    if (objective == null) continue;
                    if (!Enum.IsDefined(typeof(LevelObjectiveType), objective.type))
                    {
                        Debug.LogWarning("Unsupported objective type: " + objective.type, this);
                        continue;
                    }
                    objectives.Add(objective);
                    _lastValues.Add(-1);
                    _rowPulseAges.Add(-1f);
                }
            }

            while (rows.Count < objectives.Count)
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
                    icon = clone.GetComponentInChildren<UnityEngine.UI.Image>(true),
                    label = _sentenceMode ? clone.transform.Find("Text").GetComponent<TMPro.TMP_Text>() :
                        clone.GetComponentInChildren<TMPro.TMP_Text>(true),
                    badgeLabel = clone.transform.Find("Icon/BadgeLabel") != null ?
                        clone.transform.Find("Icon/BadgeLabel").GetComponent<TMPro.TMP_Text>() : null
                });
            }

            for (int i = 0; i < rows.Count; i++)
            {
                ObjectiveRow row = rows[i];
                bool active = i < objectives.Count;
                if (row.root != null)
                {
                    row.root.SetActive(active);
                    row.root.transform.localScale = Vector3.one;
                }
                if (!active) continue;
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
            gameObject.SetActive(objectives.Count > 0);
            Refresh(0, 0);
            if (_sentenceMode) LayoutSentences();
        }

        public void Refresh(int highestTowerLevel, int score)
        {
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
                else if (removal)
                {
                    string name = objective.type == LevelObjectiveType.RemoveAllBreakables ? "Breakables" : "Falling";
                    rows[i].label.text = showProgress ? name + ": " + current + " / " + target :
                        objective.useRemovalTarget ? "Remove " + target + " " + name.ToLowerInvariant() : "Remove all " + name.ToLowerInvariant();
                }
                else rows[i].label.text = showProgress ? current + " / " + target : target.ToString();

                while (_lastValues.Count <= i) _lastValues.Add(-1);
                while (_rowPulseAges.Count <= i) _rowPulseAges.Add(-1f);

                if (showProgress && _hasBaseline && _lastValues[i] >= 0 && current > _lastValues[i])
                {
                    _rowPulseAges[i] = 0f;
                    EvaluateRowPulse(i);
                }
                _lastValues[i] = current;
            }
            _hasBaseline = true;
            if (sentenceChanged) LayoutSentences();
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
                    float heightForRow = Mathf.Max(_sentenceRowHeight, preferred.y + _sentenceSpacing);
                    ((RectTransform)row.root.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, heightForRow);
                    height += heightForRow;
                    if (i > 0) height += _sentenceSpacing;
                    if (row.badgeLabel != null && row.badgeLabel.gameObject.activeSelf)
                    {
                        row.badgeLabel.fontSize = _sentenceFontSize + 4f;
                        Vector2 badgeSize = row.badgeLabel.GetPreferredValues(row.badgeLabel.text);
                        row.badgeLabel.fontSize *= Mathf.Min(1f, (_sentenceIconSize - 12f) / Mathf.Max(1f, badgeSize.x));
                    }
                }
                float cardHeight = objectives.Count == 0 ? _emptyCardHeight : Mathf.Max(_emptyCardHeight, height + _startCardPadding);
                _startPanelCard.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, cardHeight);
                cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                cardRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                cardRect.anchoredPosition = new Vector2(0f, 36f);
                foreach (RectTransform button in _startButtons)
                    if (button != null) button.anchoredPosition = new Vector2(button.anchoredPosition.x, -cardHeight * 0.5f + 44f);
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
            }
            finally { _layingOutSentences = false; }
        }

        private int ObjectiveDisplayTarget(LevelObjective objective)
        {
            if (_session != null) return _session.ObjectiveTarget(objective);
            if (objective.type == LevelObjectiveType.ReachTowerLevel && _definition != null && _definition.UsesPrefabDefinition)
                return objective.towerPrefab.GetComponent<BoardPieceDefinition>().TowerLevel;
            if (objective.type == LevelObjectiveType.ReachTowerLevel || objective.type == LevelObjectiveType.ReachScore || objective.useRemovalTarget) return objective.target;
            return _definition == null ? 0 : _definition.RequiredRemovalCount(objective.type == LevelObjectiveType.RemoveAllBreakables ? BoardPieceKind.Breakable : BoardPieceKind.FallingUnbreakable);
        }

        private void Update()
        {
            Advance(Time.unscaledDeltaTime);
        }

        public void Advance(float delta)
        {
            delta = Mathf.Max(0f, delta);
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
