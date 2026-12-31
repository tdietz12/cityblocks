using System;
using System.Collections.Generic;
using UnityEngine;

namespace Gameplay
{
    [Serializable]
    public class LevelRunData
    {
        public int levelNumber;
        public int attemptNumber;
        /// <summary>Unique id for this attempt; joins all of an attempt's analytics events.</summary>
        public string attemptId;
        /// <summary>Extra-move continues used in this attempt (survives relaunch).</summary>
        public int continuesUsed;
        public bool failurePending;
        public string failedObjective;
        public int pendingContinueIndex;
        public string pendingContinueOwner;
        public string pendingContinueEnvironment;
        public string offlineRewardOperationId;
        public int score;
        public int highestTowerLevel;
        public int movesRemaining;
        public int queueIndex;
        public int firstInQueue;
        public int nextInQueue;
        public int thirdInQueue;
        public int lookAheadTurnsRemaining;
        public bool lookAheadUsed;
        public List<Vector3> board = new List<Vector3>();
        public bool obstacleStateInitialized;
        public List<ObstacleSaveData> obstacles = new List<ObstacleSaveData>();
        public int pieceSaveVersion;
        public int rezoneSaveVersion;
        public string rezoneLayoutSignature;
        public List<string> unlockedRezoneKeys = new List<string>();
        public List<QueuePieceSaveData> queuePieces = new List<QueuePieceSaveData>();
        public List<TowerPieceSaveData> towerPieces = new List<TowerPieceSaveData>();
        public int breakablesRemoved;
        public int fallingUnbreakablesRemoved;
        public int requiredBreakables;
        public int requiredFallingUnbreakables;
        public int tutorialEntryIndex = -1;
        public int tutorialStepIndex;
        public bool tutorialEntryDismissed;
        public bool tutorialGuidanceCompleted;
        public List<string> removedRequiredPieceIds = new List<string>();
    }

    [Serializable]
    public class QueuePieceSaveData
    {
        public string prefabId;
        public int orderedEntryIndex = -1;
    }

    [Serializable]
    public class TowerPieceSaveData
    {
        public string prefabId;
        public int towerLevel;
        public int column;
        public int row;
    }

    [Serializable]
    public class ObstacleSaveData
    {
        public BoardObstacleType type;
        public int column;
        public int row;
        public int durability;
        public string prefabId;
        public string requiredPieceId;
    }

    [Serializable]
    public class LevelProgressData
    {
        // Wire-compatible fields: frontier is a position; completions/run/counters are stable IDs.
        public int highestUnlockedLevel = 1;
        public List<int> completedLevels = new List<int>();
        public LevelRunData activeRun;
        public List<LevelRunData> unavailableRuns = new List<LevelRunData>();
        public bool levelTutorialComplete;
        public PowerUpInventory powerUps = new PowerUpInventory();
        public bool adsRemoved;
        public bool hasMadePurchase;
        public List<LevelAttemptCounter> levelAttempts = new List<LevelAttemptCounter>();
        public List<string> processedPurchaseIds = new List<string>();

        public int BeginAttempt(int stableId)
        {
            if (levelAttempts == null) levelAttempts = new List<LevelAttemptCounter>();
            LevelAttemptCounter counter = levelAttempts.Find(item => item.levelNumber == stableId);
            if (counter == null)
            {
                counter = new LevelAttemptCounter { levelNumber = stableId };
                levelAttempts.Add(counter);
            }
            return ++counter.attemptNumber;
        }

        public bool IsUnlocked(int campaignPosition)
        {
            return campaignPosition > 0 && campaignPosition <= highestUnlockedLevel;
        }

        public int GetFrontierPosition(LevelCatalogDefinition catalog)
        {
            return catalog != null && catalog.Count > 0 ? Mathf.Clamp(highestUnlockedLevel, 1, catalog.Count) : 0;
        }

        public int GetContinuePosition(LevelCatalogDefinition catalog)
        {
            if (catalog == null) return 0;
            if (activeRun != null) return catalog.GetPosition(catalog.GetById(activeRun.levelNumber));
            return GetFrontierPosition(catalog);
        }

        public bool CanStartPosition(LevelCatalogDefinition catalog, int position, bool resumeExisting = false)
        {
            LevelDefinition definition = catalog != null ? catalog.GetByPosition(position) : null;
            if (definition == null) return false;
            int id = catalog.GetId(definition);
            if (id <= 0) return false;
            if (activeRun != null && activeRun.pendingContinueIndex > 0 && activeRun.levelNumber != id) return false;
            // Never implicitly replace an unavailable saved run with another puzzle.
            if (activeRun != null && catalog.GetById(activeRun.levelNumber) == null) return false;
            return IsUnlocked(position) || (resumeExisting && activeRun != null && activeRun.levelNumber == id);
        }

        public bool ArchiveUnavailableRun(LevelCatalogDefinition catalog)
        {
            if (catalog == null || activeRun == null || catalog.GetById(activeRun.levelNumber) != null ||
                activeRun.pendingContinueIndex > 0) return false;
            if (unavailableRuns == null) unavailableRuns = new List<LevelRunData>();
            unavailableRuns.Add(activeRun); // Preserve board/attempt/continue data; never map it onto another level.
            activeRun = null;
            return true;
        }

        public void Complete(int stableId, int nextCampaignPosition)
        {
            if (stableId <= 0) throw new ArgumentOutOfRangeException(nameof(stableId));
            if (completedLevels == null) completedLevels = new List<int>();
            if (!completedLevels.Contains(stableId)) completedLevels.Add(stableId);
            if (nextCampaignPosition > 0)
                highestUnlockedLevel = Mathf.Max(highestUnlockedLevel, nextCampaignPosition);
            activeRun = null;
        }
    }

    [Serializable]
    public class LevelAttemptCounter
    {
        public int levelNumber;
        public int attemptNumber;
    }

    [Serializable]
    public class PowerUpInventory
    {
        public int deleteUses;
        public int deleteRowUses;
        public int levelUpUses;
        public int extraTurnsUses;

        public int Get(GameController.PowerUpType type)
        {
            switch (type)
            {
                case GameController.PowerUpType.delete: return deleteUses;
                case GameController.PowerUpType.lookAhead: return deleteRowUses;
                case GameController.PowerUpType.levelUp: return levelUpUses;
                case GameController.PowerUpType.extraTurns: return extraTurnsUses;
                default: return 0;
            }
        }

        public bool TryUse(GameController.PowerUpType type)
        {
            if (Get(type) <= 0) return false;
            switch (type)
            {
                case GameController.PowerUpType.delete: deleteUses--; break;
                case GameController.PowerUpType.lookAhead: deleteRowUses--; break;
                case GameController.PowerUpType.levelUp: levelUpUses--; break;
                case GameController.PowerUpType.extraTurns: extraTurnsUses--; break;
                default: return false;
            }
            return true;
        }

        public void Add(PowerUpInventory amount)
        {
            if (amount == null) return;
            deleteUses += Mathf.Max(0, amount.deleteUses);
            deleteRowUses += Mathf.Max(0, amount.deleteRowUses);
            levelUpUses += Mathf.Max(0, amount.levelUpUses);
            extraTurnsUses += Mathf.Max(0, amount.extraTurnsUses);
        }
    }
}