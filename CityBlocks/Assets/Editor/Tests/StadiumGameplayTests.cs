using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using UnityEditor;
using UnityEngine;

namespace CityBlocks.LevelSimulation
{
    public static class StadiumGameplayTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static int _checks;
        private static void Check(bool pass, string message)
        {
            if (!pass) throw new InvalidOperationException("Stadium: " + message);
            _checks++;
        }

        private static void Set(object target, string name, object value) => target.GetType().GetField(name, Flags).SetValue(target, value);
        private static T Get<T>(object target, string name) => (T)target.GetType().GetField(name, Flags).GetValue(target);
        private static T Call<T>(object target, string method, params object[] args) => (T)target.GetType().GetMethod(method, Flags).Invoke(target, args);

        private static void VerifyStrike(BoardPieceCatalog catalog)
        {
            Material material = null;
            foreach (string id in new[] { "stadium", "stadium-col", "stadium-adj" })
            {
                var prefab = catalog.Resolve(id);
                material = Get<Material>(prefab.GetComponent<BoardObstacle>(), "_stadiumBadgeOverlayMaterial");
                Check(material != null && material.shader.isSupported, id + " has a supported strike material");
            }

            Vector3 origin = new Vector3(1f, 0.6f, 2f);
            Vector3 target = new Vector3(4f, 0.2f, 4f);
            var effectType = typeof(BoardObstacle).Assembly.GetType("Gameplay.StadiumPulseEffect", true);
            var spawn = effectType.GetMethod("Spawn", BindingFlags.Static | BindingFlags.NonPublic);
            var effect = (Component)spawn.Invoke(null, new object[] { origin, target, 1f, material });
            try
            {
                var line = effect.GetComponent<LineRenderer>();
                int tip = line.positionCount - 1;
                Check(line.sharedMaterial == material && line.useWorldSpace && effect.transform.parent == null &&
                    !line.enabled && effect.transform.childCount == 8, "detached strike starts with one core and eight delayed streaks");
                Call<object>(effect, "DrawAt", 0.001f);
                Check(line.enabled && (line.GetPosition(0) - origin).sqrMagnitude < 0.000001f &&
                    !effect.transform.GetChild(0).GetComponent<LineRenderer>().enabled, "core starts at the Stadium before the delayed streaks");
                Call<object>(effect, "DrawAt", 0.08f);
                Vector3 midpoint = line.GetPosition(tip);
                Check(Mathf.Approximately(midpoint.x, (origin.x + target.x) * 0.5f) && midpoint.y > (origin.y + target.y) * 0.5f,
                    "streak travels toward the target above the board");
                Call<object>(effect, "DrawAt", 0.16f);
                Check((line.GetPosition(tip) - target).sqrMagnitude < 0.000001f && Mathf.Approximately(line.endColor.a, 1f),
                    "streak reaches the exact hit point at full opacity");
                float contactLength = (line.GetPosition(0) - target).sqrMagnitude;
                Call<object>(effect, "DrawAt", 0.22f);
                Check((line.GetPosition(tip) - target).sqrMagnitude < 0.000001f && Mathf.Abs(line.endColor.a - 0.5f) <= 1f / 255f &&
                    (line.GetPosition(0) - target).sqrMagnitude < contactLength,
                    "streak contracts and fades at the hit point; midpoint alpha was " + line.endColor.a);
}
            finally { UnityEngine.Object.DestroyImmediate(effect.gameObject); }
        }

        public static string Run()
        {
            _checks = 0;
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            var stadium = catalog.Resolve("stadium");
            Check(catalog.IsValid(out _) && stadium != null, "Stadium prefab resolves by stable ID");
            VerifyStrike(catalog);
Check(stadium.GetComponent<BoardPieceDefinition>().CanEnterQueue && stadium.GetComponent<TowerController>() == null, "Stadium queues but cannot merge");
            Check((int)BoardPieceKind.FallingUnbreakable == 3 && (int)BoardObstacleType.FallingUnbreakable == 2, "legacy enum values are unchanged");
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            var root = new GameObject("Stadium isolation fixture");
            root.SetActive(false);
            var oldRandom = UnityEngine.Random.state;
            var oldSession = LevelFlow.ActiveSession;
            var sessionProperty = typeof(LevelFlow).GetProperty("ActiveSession");
            try
            {
                var rows = new List<PrefabGridRow>();
                for (int i = 0; i < 4; i++) rows.Add(new PrefabGridRow(5));
                var towerPrefab = catalog.FindTower(1);
                var ordered = new List<PrefabQueueEntry>();
                var weights = new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = towerPrefab, weight = 1 } };
                definition.columns = 5;
                definition.rows = 4;
                definition.moveLimit = 4;
                var reachTower = new LevelObjective { type = LevelObjectiveType.ReachTowerLevel, towerPrefab = catalog.FindTower(4) };
                definition.ConfigurePrefabData(catalog, rows, ordered, weights,
                    new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 50 }, reachTower });
                rows[1].cells[2] = stadium;
               Check(definition.IsValid(out _),"starting Stadium passes actual authoring validation");
               Check(LevelSimulationDefinition.CaptureSynthetic(definition).StartingAt(2, 1)?.StadiumPattern == stadium.GetComponent<BoardObstacle>().TargetPattern,
                   "starting Stadium captures the prefab footprint");
               rows[1].cells[2] = null;
               ordered.Add(new PrefabQueueEntry { prefab = stadium });
               Check(LevelSimulationDefinition.CaptureSynthetic(definition).Ordered[0].Id == "stadium", "ordered Stadium captures stable identity");
               ordered.Clear();
               weights.Add(new WeightedPrefabEntry { prefab = stadium, weight = 1 });
               Check(LevelSimulationDefinition.CaptureSynthetic(definition).SelectWeighted(0.75).Id == "stadium",
                   "simulator can draw a Stadium with positive weight");
               Check(definition.SelectWeightedPrefab(0.75) == stadium, "weighted selection can draw an authored Stadium");
                weights[1].weight = 0;
                Check(LevelSimulationDefinition.CaptureSynthetic(definition).SelectWeighted(0.75).Id == "tower-1", "disabled Stadium source permits simulation");
                rows[1].cells[2] = stadium;
                ordered.Add(new PrefabQueueEntry { prefab = stadium });
                var run = new LevelRunData();
                PrefabRunPersistence.InitializeStartingBoard(definition, run);
                run.queuePieces.Add(new QueuePieceSaveData { prefabId = "stadium", orderedEntryIndex = 0 });
                run = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run));
                Check(run.obstacles.Count == 1 && run.obstacles[0].prefabId == "stadium" && run.obstacles[0].type == BoardObstacleType.Stadium && run.obstacles[0].durability == 0, "starting Stadium survives typed save round trip");
                Check(PrefabRunPersistence.ResolveQueuePiece(definition, run.queuePieces[0]) == stadium, "queued Stadium retains prefab and ordered provenance");

                var game = root.AddComponent<GameController>();
                var grid = root.AddComponent<GridController>();
                var queue = root.AddComponent<QueueController>();
                var session = root.AddComponent<LevelSession>();
                Set(session, "game", game);
                typeof(LevelSession).GetProperty("Definition").SetValue(session, definition);
                typeof(LevelSession).GetProperty("MovesRemaining").SetValue(session, 1);
                sessionProperty.SetValue(null, session);
                game.grid = grid;
                game.queue = queue;
                grid.game = game;
                game.state = GameController.GameState.play;
                Set(game, "levelDefinition", definition);
                Set(game, "queueIndex", 11);
                Set(game, "lookAheadTurnsRemaining", 1);
                queue.visibleCount = 3;
                var towers = new GameObject[5, 5];
                var obstacles = new BoardObstacle[5, 5];
                Set(grid, "totalColumns", 5);
                Set(grid, "totalRows", 5);
                Set(grid, "grid", towers);
                Set(grid, "obstacles", obstacles);
                grid.BindObstacleProgress(run);
                var rngBefore = UnityEngine.Random.state;
                BoardObstacle source = Place(stadium, BoardObstacleType.Stadium, 2, 1, 0);
                Check(rngBefore.Equals(UnityEngine.Random.state), "choosing Stadium art does not advance gameplay RNG");
                var art = Get<GameObject>(source, "_stadiumArt");
                var sourceBadge = Get<RectTransform>(source, "_stadiumPatternBadge");
                Check(art != null && art.transform.parent == source.transform && art.GetComponentInChildren<Renderer>(true) != null &&
                    sourceBadge != null && sourceBadge.parent == source.transform, "Stadium art and pattern badge instantiated");
                source.Initialize(BoardObstacleType.Stadium, 2, 1, 0, grid.WorldPosition(2, 1));
                Check(Get<GameObject>(source, "_stadiumArt") == art && Get<RectTransform>(source, "_stadiumPatternBadge") == sourceBadge,
                    "same art and pattern badge survive reinitialization at placement");
                foreach (Collider collider in art.GetComponentsInChildren<Collider>(true)) Check(!collider.enabled, "art cannot steal tap ray");
                Check(source.GetComponent<BoxCollider>() != null && !source.GetComponent<BoxCollider>().enabled, "inactive preview has no active board hitbox");
                var fixedBlock = Place(null, BoardObstacleType.FixedUnbreakable, 2, 2, 0);
                BoardObstacle other = Place(stadium, BoardObstacleType.Stadium, 2, 3, 0);
                var survivingLot = Place(null, BoardObstacleType.Breakable, 1, 1, 3);
                survivingLot.SetSaveIdentity("breakable-3", "start:1:1");
                BoardObstacle falling = Place(null, BoardObstacleType.FallingUnbreakable, 4, 1, 0);
                GameObject upgraded = Tower(0, 1, 3);
                GameObject diagonal = Tower(3, 2);
                Tower(1, 0);
                GameObject columnTower = Tower(2, 0);
                GameObject outside = Tower(0, 0);
                var lot = Place(null, BoardObstacleType.Breakable, 3, 1, 1);
                lot.SetSaveIdentity("breakable-1", "queue:7");
                var head = new GameObject("Sentinel queue head");
                head.transform.SetParent(root.transform);
                var queueItems = Get<List<GameObject>>(queue, "towerQueue");
                queueItems.Add(head);
                int notifications = 0;
                grid.onObstacleProgressChanged += () => notifications++;
                var awards = new List<BoardPieceKind>();
                var lotPosition = lot.transform.position;
                game.onStadiumScoreAwarded += (kind, points, position) =>
                {
                    Check(points == 50 && position == lotPosition, "one 50-point award at the destroyed lot's position");
                    awards.Add(kind);
                };
                game.TutorialPlacementAllowed = () => false;
                game.GetCellHit(2, 1); // Blocked tap must not fall through to a column placement.
                Check(game.TotalMoves == 0 && obstacles[2, 1] == source && queueItems[0] == head, "input-blocking tutorial leaves both board and queue intact");
                game.TutorialPlacementAllowed = () => true;
                for (int col = 0; col < 5; col++) if (col != 2) Place(null, BoardObstacleType.FixedUnbreakable, col, 3, 0);
                Check(!Call<bool>(game, "CheckLoseCondition_FullGrid"), "all columns blocked, but a Stadium remains a legal action");
                obstacles[2, 1] = null;
                Place(null, BoardObstacleType.FixedUnbreakable, 2, 3, 0);
                Check(Call<bool>(game, "CheckLoseCondition_FullGrid"), "same blocked board without Stadiums is a full-grid loss");
                obstacles[2, 1] = source;
                obstacles[2, 3] = other;
                for (int col = 0; col < 5; col++) if (col != 2) obstacles[col, 3] = null;
                Check(Call<bool>(game, "CommitStadiumMove", 2, 1), "settled Stadium commits on the final available move");
                Check(!Call<bool>(game, "CommitStadiumMove", 2, 1) && !Call<bool>(game, "CommitStadiumMove", 2, 3), "repeat taps cannot double-spend or chain-activate");
                Check(game.TotalMoves == 0 && session.MovesRemaining == 1 && game.IsResolvingMove, "tap is free and settlement locks input");
                Check(game.QueueIndex == 11 && queueItems.Count == 1 && queueItems[0] == head && queue.visibleCount == 3 && game.LookAheadTurnsRemaining == 1,
                    "tap preserves the queue and Look Ahead duration");
                Check(game.score == 50 && game.recordScore == 50 && awards.Count == 1 && awards[0] == BoardPieceKind.Breakable, "only the lot scores; no upgrade points or duplicate lot award");
                Check(towers[0, 1] == upgraded && TowerLevel(upgraded) == 4 && Get<bool>(upgraded.GetComponent<TowerController>(), "merge") &&
                    !Get<bool>(upgraded.GetComponent<TowerController>(), "drop"), "stationary tower gains exactly one tier and requests a normal merge check");
                Check(game.level == 4 && game.recordLevel == 4 && Call<bool>(session, "ObjectivesMet"), "direct score and tower tier count toward objectives on the final move");
                Check(lot == null && obstacles[3, 1] == null && run.breakablesRemoved == 1 && run.removedRequiredPieceIds.Contains("queue:7") && notifications == 1,
                    $"finishing hit records objective/provenance once (destroyed: {lot == null}, cell empty: {obstacles[3, 1] == null}, " +
                    $"removed: {run.breakablesRemoved}, IDs: {string.Join(", ", run.removedRequiredPieceIds)}, notifications: {notifications})");
                Check(obstacles[1, 1] == survivingLot && survivingLot.Durability == 2 && !run.removedRequiredPieceIds.Contains("start:1:1") &&
                    grid.CaptureObstacles().Exists(o => o.column == 1 && o.row == 1 && o.durability == 2 && o.requiredPieceId == "start:1:1"),
                    "nonlethal hit removes exactly one durability and the breakable remains on the board and in the save");
                Check(obstacles[2, 1] == null && obstacles[2, 3] == other && obstacles[2, 2] == fixedBlock &&
                    obstacles[4, 1] == falling && towers[0, 0] == outside && towers[2, 0] == columnTower && towers[3, 2] == diagonal &&
                    TowerLevel(outside) == 1 && TowerLevel(columnTower) == 1 && TowerLevel(diagonal) == 1,
                    "row blast spares off-row, diagonal, unbreakable and other Stadium cells");
                var fallingTower = diagonal.GetComponent<TowerController>();
                var towerDrop = Call<System.Collections.IEnumerator>(fallingTower, "Drop");
                Check(towerDrop.MoveNext() && !towerDrop.MoveNext() && fallingTower.row == 0 && Get<bool>(fallingTower, "merge"),
                    "untouched tower drops during Stadium settlement and requests a normal merge check");
                Check(!grid.IsSettled(), "the board waits for the new merge check before resolving the turn");
                Check(!grid.CaptureObstacles().Exists(o => o.column == 2 && o.row == 1), "consumed Stadium absent from save snapshot");
                Set(game, "moveResolving", false);
                typeof(LevelSession).GetProperty("MovesRemaining").SetValue(session, 0);
                Check(!Call<bool>(game, "CommitStadiumMove", 2, 3), "out of moves blocks a fresh Stadium");
                var preview = UnityEngine.Object.Instantiate(stadium, root.transform).GetComponent<BoardObstacle>();
                preview.Initialize(BoardObstacleType.Stadium, 0, 0, 0, Vector3.zero);
                Transform previewArt = preview.transform.GetChild(0);
                grid.PlaceQueuedObstacle(preview, 0, run.queuePieces[0]);
                Check(preview.PrefabId == "stadium" && preview.RequiredPieceId == "queue:0" && preview.Row == 2 &&
                    obstacles[0, 2] == preview && preview.transform.GetChild(0) == previewArt, "queued Stadium lands without merging or rerolling its art");
                Check(!preview.Damage() && preview.Durability == 0, "Stadium immune to ordinary obstacle damage");

                var emptyBoard = new GameObject[5, 5];
                var emptyObstacles = new BoardObstacle[5, 5];
                Set(grid, "grid", emptyBoard);
                Set(grid, "obstacles", emptyObstacles);
                other.Initialize(BoardObstacleType.Stadium, 2, 3, 0, grid.WorldPosition(2, 3));
                emptyObstacles[2, 3] = other;
                Check(!grid.IsSettled(), "unsupported Stadium blocks a settled action before gravity starts");
                Vector3 start = other.transform.position;
                Vector3 end = grid.WorldPosition(2, 0);
                grid.ResolveGravity(2);
                float duration = Get<float>(other, "_stadiumSlideDuration");
                var towerWrapper = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Tower.prefab").GetComponent<TowerController>();
                float towerDuration = Get<float>(towerWrapper, "_slideDuration") * Mathf.Clamp(Vector3.Distance(start, end), 0.8f, 1.2f);
                Check(Mathf.Approximately(duration, towerDuration) && emptyObstacles[2, 3] == null && emptyObstacles[2, 0] == other,
                    "unsupported Stadium reserves the bottom cell with matching tower timing");
                Call<object>(other, "AdvanceMovement", duration * 0.25f);
                Check(other.IsMoving && (other.transform.position - Vector3.Lerp(start, end, 0.15625f)).sqrMagnitude < 0.000001f,
                    "Stadium uses the tower easing curve during the slide");
                Call<object>(other, "AdvanceMovement", duration);
                Check(grid.IsSettled() && other.transform.position == end, "Stadium finishes moving at the bottom without exiting");
                typeof(LevelSession).GetProperty("MovesRemaining").SetValue(session, 1);
                Check(Call<bool>(game, "CommitStadiumMove", 2, 0) && game.TotalMoves == 0 && game.score == 50 &&
                    session.MovesRemaining == 1 && emptyObstacles[2, 0] == null, "empty blast removes the Stadium for free and gives no score");

                var breakablePrefab = catalog.FindObstacle(BoardPieceKind.Breakable, 1);
                var breakableImages = breakablePrefab.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                var breakablePanel = Array.Find(breakableImages, image => image.name == "Panel").rectTransform;
                var breakableInset = Array.Find(breakableImages, image => image.name == "ColorPanel").rectTransform;
                Vector2 WorldSize(RectTransform rect) => new Vector2(
                    rect.TransformVector(Vector3.right * rect.rect.width).magnitude,
                    rect.TransformVector(Vector3.up * rect.rect.height).magnitude);

                foreach (StadiumTargetPattern pattern in Enum.GetValues(typeof(StadiumTargetPattern)))
                {
                    Set(grid, "grid", towers = new GameObject[5, 5]);
                    Set(grid, "obstacles", obstacles = new BoardObstacle[5, 5]);
                    var corner = Place(stadium, BoardObstacleType.Stadium, 0, 0, 0, pattern);
                    var badge = corner.GetComponentInChildren<Canvas>(true);
                    var background = badge.GetComponent<UnityEngine.UI.Image>();
                    var inset = badge.transform.GetChild(0).GetComponent<UnityEngine.UI.Image>();
                    var marks = badge.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                    bool neighbors = pattern == StadiumTargetPattern.Neighbors;
                    var positions = new HashSet<Vector2>();
                    string punchYellow = ColorUtility.ToHtmlStringRGBA(Array.Find(breakableImages, image => image.name == "DurabilityBar1").color);
                    Check(badge.renderMode == RenderMode.WorldSpace && background != null && background.sprite != null && !background.raycastTarget &&
                        (WorldSize(background.rectTransform) - WorldSize(breakablePanel)).sqrMagnitude < 0.00000001f &&
                        background.type == UnityEngine.UI.Image.Type.Sliced && Mathf.Approximately(background.pixelsPerUnitMultiplier, 10f / 0.75f) &&
                        ColorUtility.ToHtmlStringRGBA(background.color) == punchYellow && background.material.name == "TowerBadgeImageOverlay" &&
                        marks.Length == (neighbors ? 10 : 5), "square matches the Breakable badge size and punch yellow");
                    Check(inset != null && inset.sprite == background.sprite && inset.material == background.material && !inset.raycastTarget &&
                        (WorldSize(inset.rectTransform) - WorldSize(breakableInset)).sqrMagnitude < 0.00000001f && inset.type == UnityEngine.UI.Image.Type.Sliced &&
                        inset.pixelsPerUnitMultiplier == 16f && ColorUtility.ToHtmlStringRGBA(inset.color) == punchYellow,
                        "badge retains the Breakable inset geometry in the same punch yellow");
foreach (var mark in marks)
                    {
                        if (mark == background || mark == inset) continue;
                        var rect = mark.rectTransform;
                        Vector2 position = rect.anchoredPosition;
                        Check(!mark.raycastTarget && mark.material == background.material && mark.color == (Color)new Color32(15, 21, 28, 255),
                            "the dark Stadium marks do not intercept input");
                        bool matchesPattern = neighbors ? position != Vector2.zero : pattern == StadiumTargetPattern.Row ? position.y == 0f : position.x == 0f;
                        Check(mark.sprite != null && rect.sizeDelta == Vector2.one * 5.5f && matchesPattern &&
                            Mathf.Abs(position.x) <= 7f && Mathf.Abs(position.y) <= 7f &&
position.x % 7f == 0f && position.y % 7f == 0f && positions.Add(position),
                            "round dots occupy distinct positions along the configured line or around the empty center");
                    }
                    var distantRow = Tower(4, 0);
                    var distantColumn = Tower(0, 3);
var closeDiagonal = Tower(1, 1);
                    var farDiagonal = Tower(2, 2);
                    typeof(LevelSession).GetProperty("MovesRemaining").SetValue(session, 1);
                    Set(game, "moveResolving", false);
                    Check(Call<bool>(game, "CommitStadiumMove", 0, 0) && game.score == 50 && awards.Count == 1,
                        "a tower-only blast produces no direct score or popup");
                    Check(towers[4, 0] == distantRow && TowerLevel(distantRow) == (pattern == StadiumTargetPattern.Row ? 2 : 1) &&
                        towers[0, 3] == distantColumn && TowerLevel(distantColumn) == (pattern == StadiumTargetPattern.Column ? 2 : 1) &&
                        towers[1, 1] == closeDiagonal && TowerLevel(closeDiagonal) == (pattern == StadiumTargetPattern.Neighbors ? 2 : 1) &&
                        TowerLevel(farDiagonal) == 1, "corner blast upgrades only towers inside its selected footprint");
                }

                Set(grid, "grid", towers = new GameObject[5, 5]);
                Set(grid, "obstacles", obstacles = new BoardObstacle[5, 5]);
                Place(stadium, BoardObstacleType.Stadium, 2, 0, 0, StadiumTargetPattern.Column);
                var baseTower = Tower(2, 1, 3).GetComponent<TowerController>();
                var topTower = Tower(2, 2, 3).GetComponent<TowerController>();
                var passiveTower = Tower(1, 1, 4).GetComponent<TowerController>();
                Place(null, BoardObstacleType.FixedUnbreakable, 1, 0, 0);
                var collateralLot = Place(null, BoardObstacleType.Breakable, 0, 1, 2);
                var directAwards = Call<List<(BoardPieceKind, Vector3)>>(grid, "ClearStadium", 2, 0);
                Check(directAwards.Count == 0 && baseTower.level == 4 && topTower.level == 4 && passiveTower.level == 4 &&
                    collateralLot.Durability == 2, "both targeted towers upgrade atomically; an adjacent off-footprint lot takes no direct damage");
                Check(Get<bool>(baseTower, "drop") && !Call<bool>(grid, "TryBeginOrdinaryMerge", topTower),
                    "a tower scheduled to drop takes its drop branch first and blocks other ordinary merge requests");

                Set(grid, "grid", towers = new GameObject[5, 5]);
                Set(grid, "obstacles", obstacles = new BoardObstacle[5, 5]);
                Place(stadium, BoardObstacleType.Stadium, 2, 0, 0, StadiumTargetPattern.Neighbors);
                var stationaryUpgrade = Tower(1, 1, 3).GetComponent<TowerController>();
                var stationaryMatch = Tower(0, 1, 4).GetComponent<TowerController>();
                Place(null, BoardObstacleType.FixedUnbreakable, 0, 0, 0);
                Place(null, BoardObstacleType.FixedUnbreakable, 1, 0, 0);
                Call<List<(BoardPieceKind, Vector3)>>(grid, "ClearStadium", 2, 0);
                Check(stationaryUpgrade.level == 4 && stationaryMatch.level == 4 &&
                    Call<bool>(grid, "TryBeginOrdinaryMerge", stationaryUpgrade), "a stationary upgrade can acquire normal merge ownership");
                var matches = new List<TowerController>();
                stationaryMatch.transform.SetParent(null, true);
                try
                {
                    Call<object>(stationaryUpgrade, "AddMatchingNeighbour", matches, 0, 1);
                    Check(matches.Count == 1 && matches[0] == stationaryMatch, "the standard matcher finds a passive off-footprint tower after upgrade");
                }
                finally
                {
                    stationaryMatch.transform.SetParent(root.transform, true);
                }
                var captured = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(new LevelRunData { board = grid.CaptureBoardState() }));
                Check(captured.board.Contains(new Vector3(1, 1, 4)), "existing board serialization captures the retained tower's upgraded tier");

                var popupPrefab= AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/MergeScorePopup.prefab");
                var popup = UnityEngine.Object.Instantiate(popupPrefab, root.transform).GetComponent<global::UI.MergeScorePopup>();
                Sprite towerIcon = Call<Sprite>(popup, "StadiumIconFor", BoardPieceKind.Tower);
                Sprite lotIcon = Call<Sprite>(popup, "StadiumIconFor", BoardPieceKind.Breakable);
                Check(towerIcon != null && lotIcon != null && towerIcon != lotIcon, "shared popup has distinct authored icons");
                popup.Begin(50, Vector2.zero, 0.3f, 0.2f, 45f);
                Call<object>(popup, "SetStadiumIcon", lotIcon);
                var image = popup.GetComponentInChildren<UnityEngine.UI.Image>(true);
                Check(image != null && image.sprite == lotIcon && image.gameObject.activeSelf && !image.raycastTarget, "icon adjacent to score has no raycast target");
                popup.Begin(80, Vector2.zero, 0.3f, 0.2f, 45f);
                Check(!image.gameObject.activeSelf && popup.GetComponent<TMPro.TMP_Text>().margin.x == 0f, "pool reuse restores regular merge popup");

                BoardObstacle Place(GameObject prefab, BoardObstacleType type, int c, int r, int hits, StadiumTargetPattern pattern = StadiumTargetPattern.Row)
                {
                    GameObject obj = prefab != null ? UnityEngine.Object.Instantiate(prefab, root.transform) : new GameObject(type.ToString());
                    obj.transform.SetParent(root.transform, false);
                    var obstacle = obj.GetComponent<BoardObstacle>() ?? obj.AddComponent<BoardObstacle>();
                    if (type == BoardObstacleType.Stadium) Set(obstacle, "_stadiumTargetPattern", pattern);
                    obstacle.Initialize(type, c, r, hits, grid.WorldPosition(c, r));
                    return obstacles[c, r] = obstacle;
                }
                int TowerLevel(GameObject obj) => obj.GetComponent<TowerController>().level;

                GameObject Tower(int c, int r, int level = 1)
                {
                    var obj = new GameObject("Tower fixture");
                    obj.transform.SetParent(root.transform, false);
                    obj.transform.position = grid.WorldPosition(c, r);
                    var tower = obj.AddComponent<TowerController>();
                    Set(tower, "grid", grid);
                    tower.col = c;
                    tower.row = r;
                    tower.level = level;
                    Set(tower, "drop", false);
                    Set(tower, "merge", false);
                    return towers[c, r] = obj;
                }
            }
            finally
            {
                sessionProperty.SetValue(null, oldSession);
                UnityEngine.Random.state = oldRandom;
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(definition);
            }
            return _checks + " Stadium checks passed.";
        }

        public static string RunParkingStructure()
        {
            _checks = 0;
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            var parking = catalog.Resolve("parking-structure");
            Check(parking != null && parking.GetComponent<BoardPieceDefinition>().Kind == BoardPieceKind.ParkingStructure &&
                !parking.GetComponent<BoardPieceDefinition>().CanEnterQueue,
                "Parking Structure is catalogued and board-only");
            foreach (var renderer in parking.GetComponentsInChildren<MeshRenderer>(true))
                Check(renderer.bounds.size.x < 1 && renderer.bounds.size.z < 1 && renderer.sharedMaterial != null, "garage mesh fits the board cell and uses a project material");

            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            var root = new GameObject("Parking Structure isolation fixture");
            root.SetActive(false);
            try
            {
                VerifyParkingStructureTiers(catalog, root.transform);
                definition.columns = definition.rows = 4;
                var rows = new List<PrefabGridRow>();
                for (int row = 0; row < 4; row++) rows.Add(new PrefabGridRow(4));
                var ordered = new List<PrefabQueueEntry>();
                var weights = new List<WeightedPrefabEntry> { new WeightedPrefabEntry { prefab = catalog.FindTower(1), weight = 1 } };
                var finite = new LevelObjective { type = LevelObjectiveType.RemoveAllBreakables };
                rows[0].cells[0] = catalog.Resolve("stadium");
                rows[0].cells[1] = rows[0].cells[2] = rows[1].cells[2] = parking;
                rows[0].cells[3] = catalog.FindObstacle(BoardPieceKind.Breakable, 2);
                definition.ConfigurePrefabData(catalog, rows, ordered, weights, new List<LevelObjective> { finite });
                Check(definition.IsValid(out _) && definition.RequiredRemovalCount(BoardPieceKind.Breakable) == 4, "starting Structures and durable lots share the objective total");
                ordered.Add(new PrefabQueueEntry { prefab = parking });
                Check(!definition.IsValid(out string orderedError) && orderedError.Contains("Parking Structure"), "ordered queue rejects a Structure");
                ordered.Clear();
                weights.Add(new WeightedPrefabEntry { prefab = parking, weight = 0 });
                Check(!definition.IsValid(out string weightedError) && weightedError.Contains("Parking Structure"), "zero-weight queue rejects a Structure");
                weights.RemoveAt(1);
                bool rejected = false;
                try { PrefabRunPersistence.ResolveQueuePiece(definition, new QueuePieceSaveData { prefabId = "parking-structure", orderedEntryIndex = -1 }); }
                catch (InvalidOperationException) { rejected = true; }
                Check(rejected, "saved queue rejects a Structure");
                var run = new LevelRunData();
                PrefabRunPersistence.InitializeStartingBoard(definition, run);
                run = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run));
                Check(run.obstacles.FindAll(o => o.type == BoardObstacleType.ParkingStructure && o.prefabId == "parking-structure").Count == 3,
                    "unbroken structures survive a save record round trip");

                var grid = root.AddComponent<GridController>();
                var game = root.AddComponent<GameController>();
                var session = root.AddComponent<LevelSession>();
                Set(session, "game", game);
                typeof(LevelSession).GetProperty("Definition").SetValue(session, definition);
                game.grid = grid;
                grid.game = game;
                var obstacles = new BoardObstacle[4, 5];
                Set(grid, "totalColumns", 4);
                Set(grid, "totalRows", 5);
                Set(grid, "grid", new GameObject[4, 5]);
                Set(grid, "obstacles", obstacles);
                grid.BindObstacleProgress(run);
                foreach (var record in run.obstacles)
                {
                    var instance = UnityEngine.Object.Instantiate(catalog.Resolve(record.prefabId), root.transform).GetComponent<BoardObstacle>();
                    instance.SetSaveIdentity(record.prefabId, record.requiredPieceId);
                    instance.Initialize(record.type, record.column, record.row, record.durability, grid.WorldPosition(record.column, record.row));
                    obstacles[record.column, record.row] = instance;
                }
                var offFootprint = obstacles[2, 1];
                var position = offFootprint.transform.position;
                grid.DamageAdjacentBreakables(1, 1);
                Check(offFootprint.transform.position == position && !offFootprint.Damage() && run.breakablesRemoved == 0,
                    "adjacent merge damage cannot remove a Structure");
                var awards = Call<List<(BoardPieceKind, Vector3)>>(grid, "ClearStadium", 0, 0);
                Call<object>(game, "AwardStadiumBreakableScore", awards);
                Check(awards.Count == 2 && game.score == 100 && run.breakablesRemoved == 2 && obstacles[3, 0].Durability == 1,
                    "two direct hits earn 50 each and a durable lot takes only one hit");
                Check(obstacles[2, 1] == offFootprint && offFootprint.transform.position == position &&
                    grid.RemainingObstacles(BoardObstacleType.ParkingStructure) == 1 && !session.IsObjectiveMet(finite),
                    "off-footprint Structure stays fixed even after support is destroyed and keeps the finite objective pending");
                Check(session.IsObjectiveMet(new LevelObjective { type = finite.type, useRemovalTarget = true, target = 2 }) &&
                    Call<List<(BoardPieceKind, Vector3)>>(grid, "ClearStadium", 0, 0).Count == 0,
                    "target objective counts both removals and consumed Stadium cannot score again");
                run.obstacles = grid.CaptureObstacles();
                run = JsonUtility.FromJson<LevelRunData>(JsonUtility.ToJson(run));
                PrefabRunPersistence.RestoreMissingFixedStartingPieces(definition, run);
                Check(run.obstacles.FindAll(o => o.type == BoardObstacleType.ParkingStructure).Count == 1 && run.breakablesRemoved == 2 &&
                    run.removedRequiredPieceIds.Contains("board:1:0") && run.removedRequiredPieceIds.Contains("board:2:0"), "resume keeps removals and does not resurrect hit Structures");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(definition);
            }
            return _checks + " Parking Structure prefab and controller checks passed.";
        }

        private static void VerifyParkingStructureTiers(BoardPieceCatalog catalog, Transform parent)
        {
            var lot = catalog.FindObstacle(BoardPieceKind.Breakable, 1).GetComponent<BoardObstacle>();
            var lotCanvas = Get<GameObject>(lot, "_durabilityBadge").GetComponentInParent<Canvas>(true);
            var sourceImages = lotCanvas.GetComponentsInChildren<UnityEngine.UI.Image>(true);
            var initialRandom = UnityEngine.Random.state;
            for (int tier = 1; tier <= 3; tier++)
            {
                var prefab = catalog.FindObstacle(BoardPieceKind.ParkingStructure, tier);
                Check(prefab != null && !prefab.GetComponent<BoardPieceDefinition>().CanEnterQueue, "tier resolves and remains board-only: " + tier);
                var piece = UnityEngine.Object.Instantiate(prefab, parent).GetComponent<BoardObstacle>();
                piece.Initialize(BoardObstacleType.ParkingStructure, 0, 0, tier, Vector3.zero);
                var badge = Get<GameObject>(piece, "_durabilityBadge");
                var pips = Get<GameObject[]>(piece, "durabilityPips");
                var canvas = badge.GetComponentInParent<Canvas>(true);
                var images = canvas.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                Check(canvas.renderMode == lotCanvas.renderMode && canvas.sortingOrder == lotCanvas.sortingOrder &&
                    canvas.transform.localPosition == lotCanvas.transform.localPosition && canvas.transform.localRotation == lotCanvas.transform.localRotation &&
                    canvas.transform.localScale == lotCanvas.transform.localScale && sourceImages.Length == images.Length, "Canvas matches the lot");
                for (int i = 0; i < images.Length; i++)
                {
                    Color32 expected = images[i].name == "Panel" || images[i].name == "ColorPanel"
                        ? new Color32(255, 209, 56, 255) : new Color32(15, 21, 28, 255);
                    Check(images[i].sprite == sourceImages[i].sprite && images[i].material == sourceImages[i].material &&
                        ((Color32)images[i].color).Equals(expected) && images[i].rectTransform.rect == sourceImages[i].rectTransform.rect &&
                        images[i].pixelsPerUnitMultiplier == sourceImages[i].pixelsPerUnitMultiplier && !images[i].raycastTarget,
                        "Image retains lot geometry and styling with the Stadium palette");
                }
                var decks = Get<Transform>(piece, "_parkingDecks");
                var cars = Get<GameObject[][]>(piece, "_structureCars");
                var originals = new GameObject[cars.Length][];
                Check(decks.childCount == 3, "still has three decks");
                for (int deck = 0; deck < cars.Length; deck++) originals[deck] = (GameObject[])cars[deck].Clone();
                for (int hits = tier; hits >= 0; hits--)
                {
                    Check(piece.Durability == hits && badge.activeSelf == (hits > 0) && !piece.Damage(), "badge and durability follow only direct Stadium hits");
                    for (int pip = 0; pip < pips.Length; pip++) Check(pips[pip].activeSelf == (pip < hits), "correct visible durability bar");
                    for (int deck = 0; deck < cars.Length; deck++)
                    {
                        var parked = cars[deck];
                        int expected = BoardObstacle.ParkingCarCount(hits, parked.Length);
                        if (hits < tier) Check(expected < BoardObstacle.ParkingCarCount(hits + 1, parked.Length), "every authored deck loses cars at each hit");
                        for (int bay = 0; bay < parked.Length; bay++)
                            Check(bay < expected ? parked[bay] != null && parked[bay] == originals[deck][bay] : parked[bay] == null, "only surplus cars are removed");
                    }
                    if (hits > 0) Check(Call<bool>(piece, "ApplyDirectStadiumHit") == (hits == 1), "only final Stadium hit destroys tier " + tier);
                }
            }
            Check(initialRandom.Equals(UnityEngine.Random.state), "structure art does not consume gameplay RNG");
        }

        public static string RunSimulatorCapture()
        {
            _checks = 0;
            var catalog = AssetDatabase.LoadAssetAtPath<BoardPieceCatalog>("Assets/Resources/BoardPieceCatalog.asset");
            var definition = ScriptableObject.CreateInstance<LevelDefinition>();
            try
            {
                definition.columns = definition.rows = 3;
                var rows = new List<PrefabGridRow> { new PrefabGridRow(3), new PrefabGridRow(3), new PrefabGridRow(3) };
                var ordered = new List<PrefabQueueEntry>();
                var weighted = new List<WeightedPrefabEntry>();
                foreach (var prefab in catalog.Prefabs)
                {
                    if (!BoardPieceDefinition.TryGet(prefab, out var piece, out _) || piece.Kind != BoardPieceKind.Stadium) continue;
                    int i = ordered.Count;
                    rows[0].cells[i] = prefab;
                    ordered.Add(new PrefabQueueEntry { prefab = prefab });
                    weighted.Add(new WeightedPrefabEntry { prefab = prefab, weight = 1 });
                }
                Check(ordered.Count == 3, "catalog contains all three Stadium variants");
                definition.ConfigurePrefabData(catalog, rows, ordered, weighted,
                    new List<LevelObjective> { new LevelObjective { type = LevelObjectiveType.ReachScore, target = 50 } });
                var numeric = LevelSimulationDefinition.CaptureSynthetic(definition);
                var patterns = new HashSet<StadiumTargetPattern>();
                for (int i = 0; i < ordered.Count; i++)
                {
                    var source = ordered[i].prefab.GetComponent<BoardObstacle>();
                    var expectedId = ordered[i].prefab.GetComponent<BoardPieceDefinition>().SaveId;
                    var draw = numeric.SelectWeighted((i + 0.5) / ordered.Count);
                    Check(numeric.StartingAt(i, 0)?.StadiumPattern == source.TargetPattern && numeric.Ordered[i].StadiumPattern == source.TargetPattern &&
                        draw.Id == expectedId && draw.StadiumPattern == source.TargetPattern && patterns.Add(source.TargetPattern),
                        "board, ordered, and weighted preserve distinct prefab pattern and ID");
                }
                weighted[0].weight = 0;
                numeric = LevelSimulationDefinition.CaptureSynthetic(definition);
                Check(numeric.Weighted[0].Weight == 0 && numeric.SelectWeighted(0).Id != numeric.Weighted[0].Piece.Id,
                    "zero-weight Stadium is retained as metadata but never drawn");
                var fallback = numeric.Ordered[2];
                var falling = new SimulationPiece("falling-fixture", BoardPieceKind.FallingUnbreakable);
                var onlyFalling = new LevelSimulationDefinition(0, 0, new SimulationPiece[3, 3], Array.Empty<SimulationPiece>(),
                    new[] { new SimulationWeight(falling, 1) }, numeric.Objectives,
                    nonFallingQueueFallback: fallback);
                Check(onlyFalling.SelectWeighted(0.5).Kind == BoardPieceKind.FallingUnbreakable &&
                    onlyFalling.SelectWeighted(0.5, excludeFalling: true) == fallback, "Stadium fallback is used only when needed and keeps its pattern");
                return _checks + " authored/synthetic Stadium capture checks passed.";
            }
            finally { UnityEngine.Object.DestroyImmediate(definition); }
        }
    }
}
