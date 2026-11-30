using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Emberwatch
{
    public sealed class EmberwatchGame : MonoBehaviour
    {
        private static readonly Color Ink = new Color32(12, 22, 27, 247);
        private static readonly Color Field = new Color32(27, 46, 50, 246);
        private static readonly Color Line = new Color32(77, 105, 103, 230);
        private static readonly Color Paper = new Color32(236, 233, 215, 255);
        private static readonly Color Fog = new Color32(159, 185, 181, 255);
        private static readonly Color Amber = new Color32(253, 187, 99, 255);
        private static readonly Color Red = new Color32(233, 111, 89, 255);
        private static readonly Color Mint = new Color32(131, 213, 188, 255);
        private static readonly Color[] UnitColors = { Mint, Amber, Red };

        private sealed class ShotView
        {
            public GameObject body;
            public Vector3 start;
            public Vector3 end;
            public float time;
        }

        private sealed class BurstView
        {
            public GameObject body;
            public float time;
            public float life;
            public Vector3 drift;
        }

        private readonly List<ShotView> shots = new List<ShotView>();
        private readonly List<BurstView> bursts = new List<BurstView>();
        private readonly Dictionary<int, float> hitFlash = new Dictionary<int, float>();
        private CrowdArt crowd;
        private PlacementOverlay placement;
        private float shake;
        private float healGlow;
        private BattlefieldArt art;
        private Balance balance;
        private RunState run;
        private string patchStatus;
        private string runPatchStatus;
        private int selectedCard = -1;
        private int selectedSlot = -1;
        private bool showSelectionError;
        private bool loggedSlots;
        private int draggingCard = -1;
        private Vector2 dragPos;
        private Vector2 dragOrigin;
        private bool dragMoved;
        private Vector2 handScroll;
        private ArmyCard playedCard;
        private Vector2 playedFrom;
        private Vector2 playedTo;
        private float playedAt;
        private float speed = 1;
        private float guiScale;
        private Vector2 guiOffset;
        private Font font;
        private GUIStyle label;
        private GUIStyle button;
        private GUIStyle slotButton;
        private GUIStyle invisibleButton;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Open()
        {
            if (SceneManager.GetActiveScene().name != "Emberwatch") return;
            if (FindAnyObjectByType<EmberwatchGame>() == null)
                new GameObject("Emberwatch").AddComponent<EmberwatchGame>();
        }

        private void Awake()
        {
            Application.targetFrameRate = 60;
            art = new BattlefieldArt(transform);
            crowd = new CrowdArt(transform);
            placement = new PlacementOverlay();
            balance = BalancePatch.ReadBase();
            LoadPatch();
            ApplyUnitLooks();
            crowd.SetRoster(balance);
            ResetRun();
            for (int unit = 0; unit < balance.units.Length; unit++)
                crowd.Portrait(unit);
        }

        private void ApplyUnitLooks()
        {
            var bodies = new string[balance.units.Length];
            var tints = new string[balance.units.Length];
            for (int unit = 0; unit < balance.units.Length; unit++)
            {
                bodies[unit] = UnitRules.BodyFor(balance.units[unit]);
                tints[unit] = balance.units[unit].tint;
            }
            art.SetUnitLooks(bodies, tints);
        }

        private bool LoadPatch()
        {
            if (!BalancePatch.TryLoad(out Balance candidate, out patchStatus))
                return false;
            balance = candidate;
            return true;
        }

        private void ResetRun()
        {
            if (run != null)
            {
                run.Shot -= OnShot;
                run.EnemyShot -= OnEnemyShot;
                run.Slain -= OnSlain;
                run.Healed -= OnHealed;
            }
            run = new RunState(balance);
            run.Shot += OnShot;
            run.EnemyShot += OnEnemyShot;
            run.Slain += OnSlain;
            run.Healed += OnHealed;
            runPatchStatus = patchStatus;
            selectedSlot = -1;
            selectedCard = -1;
            showSelectionError = false;
            handScroll = Vector2.zero;
            playedCard = null;
            speed = 1;
            shake = 0f;
            healGlow = 0f;
            hitFlash.Clear();
            foreach (ShotView shot in shots)
                Destroy(shot.body);
            shots.Clear();
            foreach (BurstView burst in bursts)
                Destroy(burst.body);
            bursts.Clear();
        }

        private void OnDestroy()
        {
            art?.Dispose();
            if (font != null)
                Destroy(font);
            crowd?.Dispose();
            placement?.Dispose();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Application.Quit();
                return;
            }

            run.Tick(Time.deltaTime * speed);
            DrawPlacementPreview();
            DrawRegiments();
            for (int i = shots.Count - 1; i >= 0; i--)
            {
                ShotView shot = shots[i];
                shot.time += Time.deltaTime * speed * 7f;
                shot.body.transform.position = Vector3.Lerp(shot.start, shot.end, shot.time);
                if (shot.time >= 1f)
                {
                    Destroy(shot.body);
                    shots.RemoveAt(i);
                }
            }
            UpdateBursts();
            UpdateFeel();
        }

        /// <summary>
        /// 把每个格位展开成一个兵团、每个敌人展开成一支小队，最后一次性实例化提交。
        /// 这是"百人／千人同屏"的关键：模拟层不变，表现层按编制放大。
        /// </summary>
        /// <summary>
        /// 放置预览：拖拽或选中手牌时，在每个格位铺一块贴地高亮。
        /// 绿色 = 可放置，红色斜纹 = 不可放置，鼠标下的格子更亮。
        /// </summary>
        private void DrawPlacementPreview()
        {
            if (run.Phase != RunPhase.Build)
                return;
            int card = draggingCard >= 0 ? draggingCard : selectedCard;
            if (card < 0 || card >= run.Hand.Count)
                return;

            placement.Animate();
            int hover = SlotAt(GuiMouse());
            for (int i = 0; i < run.Board.Length; i++)
            {
                bool valid = run.CanPlayCard(card, i);
                PlacementOverlay.State state = !valid
                    ? PlacementOverlay.State.Invalid
                    : i == hover
                        ? PlacementOverlay.State.Hover
                        : PlacementOverlay.State.Valid;
                placement.Draw(BattlefieldArt.SlotPoint(i), 1.62f, 1.50f, state);
            }
        }

        /// <summary>把 Input.mousePosition（左下原点）换算成 1440×810 的界面坐标。</summary>
        private Vector2 GuiMouse()
        {
            float scale = Mathf.Min(Screen.width / 1440f, Screen.height / 810f);
            if (scale <= 0f)
                scale = 1f;
            Vector2 offset = new Vector2((Screen.width - 1440f * scale) * 0.5f, (Screen.height - 810f * scale) * 0.5f);
            Vector3 mouse = Input.mousePosition;
            return new Vector2((mouse.x - offset.x) / scale, (Screen.height - mouse.y - offset.y) / scale);
        }

        private void DrawRegiments()
        {
            int squads = 0;
            for (int i = 0; i < run.Board.Length; i++)
            {
                UnitSlot unit = run.Board[i];
                if (unit == null || unit.Health <= 0)
                    continue;
                UnitSpec spec = run.UnitAt(unit);
                Vector3 point = UnitPoint(i);
                crowd.DrawRegiment(CrowdArt.FriendlyKey(unit.UnitIndex, unit.Rank), point,
                    Quaternion.identity, RegimentSize(spec), i * 977 + 13, RegimentSpread(spec));
                squads++;
            }

            foreach (Enemy enemy in run.Enemies)
            {
                Vector3 point = EnemyPoint(enemy);
                crowd.DrawRegiment(CrowdArt.EnemyKey(enemy.Kind), point,
                    Quaternion.LookRotation(Vector3.back), SquadSize(enemy.Kind),
                    enemy.Id * 613 + 7, SquadSpread(enemy.Kind));
                squads++;
            }

            crowd.Flush();

            if (Time.frameCount % 90 == 0)
                Debug.Log($"DrawRegiments: friendly={squads - run.Enemies.Count} enemy={run.Enemies.Count} " +
                          $"phase={run.Phase}");
        }

        private static int RegimentSize(UnitSpec spec)
        {
            switch (UnitRules.BodyFor(spec))
            {
                case UnitRules.BodySiege: return 3;
                case UnitRules.BodyCaster: return 6;
                default: return 10;
            }
        }

        private static float RegimentSpread(UnitSpec spec)
        {
            switch (UnitRules.BodyFor(spec))
            {
                case UnitRules.BodySiege: return 0.86f;
                case UnitRules.BodyCaster: return 0.52f;
                default: return 0.46f;
            }
        }

        private static int SquadSize(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Brute: return 3;
                case EnemyKind.Charger: return 5;
                case EnemyKind.Spitter: return 4;
                case EnemyKind.Splitter: return 4;
                case EnemyKind.Volatile: return 4;
                default: return 6;
            }
        }

        private static float SquadSpread(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Brute: return 0.88f;
                case EnemyKind.Volatile: return 0.56f;
                default: return 0.48f;
            }
        }

        /// <summary>击碎、治疗这类一次性反馈：生成短暂存在的小几何体并逐帧缩小。</summary>
        private void UpdateBursts()
        {
            for (int i = bursts.Count - 1; i >= 0; i--)
            {
                BurstView burst = bursts[i];
                burst.time += Time.deltaTime;
                float t = Mathf.Clamp01(burst.time / Mathf.Max(0.01f, burst.life));
                burst.body.transform.position += burst.drift * Time.deltaTime;
                burst.body.transform.localScale = Vector3.one * Mathf.Lerp(1f, 0.05f, t);
                if (burst.time >= burst.life)
                {
                    Destroy(burst.body);
                    bursts.RemoveAt(i);
                }
            }
        }

        /// <summary>镜头震动、受击闪光与治疗光晕的衰减。</summary>
        private void UpdateFeel()
        {
            shake = Mathf.Max(0f, shake - Time.deltaTime * 2.4f);
            healGlow = Mathf.Max(0f, healGlow - Time.deltaTime * 1.7f);
            if (hitFlash.Count > 0)
            {
                var keys = new List<int>(hitFlash.Keys);
                foreach (int id in keys)
                {
                    float remaining = hitFlash[id] - Time.deltaTime;
                    if (remaining <= 0f)
                        hitFlash.Remove(id);
                    else
                        hitFlash[id] = remaining;
                }
            }

            Camera camera = art.Camera;
            if (camera == null)
                return;
            Vector3 offset = shake > 0f
                ? new Vector3(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-1f, 1f), 0f) * shake * 0.18f
                : Vector3.zero;
            camera.transform.position = art.CameraRestPosition + offset;
        }

        private Vector3 UnitPoint(int index)
        {
            UnitSlot unit = run.Board[index];
            return run.Phase == RunPhase.Battle && unit != null
                ? BattlefieldArt.LanePoint(unit.Lane, unit.Progress)
                : BattlefieldArt.SlotPoint(index);
        }

        private static Vector3 EnemyPoint(Enemy enemy)
        {
            return BattlefieldArt.LanePoint(enemy.PositionLane, enemy.Progress);
        }

        private void OnShot(int index, Enemy enemy)
        {
            UnitSlot slot = run.Board[index];
            GameObject body = art.CreateShot(slot.UnitIndex);
            Vector3 start = UnitPoint(index) + Vector3.up * 0.72f;
            Vector3 end = EnemyPoint(enemy) + Vector3.up * 0.61f;
            AddShot(body, start, end);
            if (UnitRules.BodyFor(run.UnitAt(slot)) == UnitRules.BodySiege)
                shake = Mathf.Min(0.4f, shake + 0.05f);
        }

        private void OnEnemyShot(Enemy enemy, int index)
        {
            Vector3 start = EnemyPoint(enemy) + Vector3.up * 0.68f;
            Vector3 end = UnitPoint(index) + Vector3.up * 0.58f;
            AddShot(art.CreateEnemyStrike(enemy.Kind), start, end);
            shake = Mathf.Min(0.5f, shake + (enemy.Kind == EnemyKind.Brute ? 0.20f : 0.07f));
        }

        private void OnSlain(Enemy enemy)
        {
            Vector3 point = EnemyPoint(enemy) + Vector3.up * 0.5f;
            GameObject burst = art.CreateBurst(enemy.Kind);
            burst.transform.position = point;
            bursts.Add(new BurstView
            {
                body = burst,
                time = 0f,
                life = 0.45f,
                drift = new Vector3(0f, 0.55f, 0f)
            });
            hitFlash[enemy.Id] = 0.12f;
            shake = Mathf.Min(0.6f, shake + (enemy.Kind == EnemyKind.Brute ? 0.26f : 0.08f));
        }

        private void OnHealed(int index)
        {
            GameObject burst = art.CreateHealBurst();
            burst.transform.position = UnitPoint(index) + Vector3.up * 0.6f;
            bursts.Add(new BurstView
            {
                body = burst,
                time = 0f,
                life = 0.5f,
                drift = new Vector3(0f, 0.9f, 0f)
            });
            healGlow = 1f;
        }

        private void AddShot(GameObject body, Vector3 start, Vector3 end)
        {
            Vector3 heading = end - start;
            body.transform.SetPositionAndRotation(start, heading.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(heading) : Quaternion.identity);
            shots.Add(new ShotView { body = body, start = start, end = end });
        }

        private void OnGUI()
        {
            if (run == null)
                return;
            if (label == null)
                CreateStyles();

            guiScale = Mathf.Min(Screen.width / 1440f, Screen.height / 810f);
            guiOffset = new Vector2((Screen.width - 1440f * guiScale) * 0.5f, (Screen.height - 810f * guiScale) * 0.5f);
            if (!loggedSlots)
            {
                loggedSlots = true;
                LogSlotPositions();
            }
            Matrix4x4 matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(guiOffset, Quaternion.identity, Vector3.one * guiScale);

            // 拖拽的松手必须在棋盘之前处理：棋盘上的按钮会先消费 MouseUp，
            // 那样拖到格位上松手就会变成"点了一下格子"。
            HandleDragRelease();

            DrawBoard();
            DrawSidePanel();
            DrawFooter();
            DrawPlayedCard();
            DrawDragGhost();

            if (run.Phase == RunPhase.Reward)
                DrawRewards();
            else if (run.Phase == RunPhase.Victory || run.Phase == RunPhase.Defeat)
                DrawResult();
            GUI.matrix = matrix;
        }

        /// <summary>把 15 个格位的 GUI 屏幕坐标写进日志，供自动化验收脚本精确点击。</summary>
        private void LogSlotPositions()
        {
            var text = new System.Text.StringBuilder("Emberwatch slots:");
            for (int i = 0; i < run.Board.Length; i++)
            {
                Vector2 point = Project(BattlefieldArt.SlotPoint(i) + Vector3.up * 0.12f);
                text.Append(' ').Append(i).Append('=').Append(Mathf.RoundToInt(point.x)).Append(',')
                    .Append(Mathf.RoundToInt(point.y));
            }
            text.Append(" |card0=").Append(Mathf.RoundToInt(440f)).Append(",704");
            text.Append(" |deploy=").Append(Mathf.RoundToInt(180f)).Append(",697");
            Debug.Log(text.ToString());
        }

        private void CreateStyles()
        {
            font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "Microsoft JhengHei", "Microsoft YaHei UI", "Yu Gothic", "Arial" }, 22);
            label = new GUIStyle(GUI.skin.label) { font = font, padding = new RectOffset() };
            button = new GUIStyle(GUIStyle.none) { font = font, fontSize = 16, alignment = TextAnchor.MiddleCenter };
            button.normal.textColor = Paper;
            button.hover.textColor = Amber;
            button.active.textColor = Amber;
            button.focused.textColor = Paper;
            slotButton = new GUIStyle(button) { fontSize = 13 };
            invisibleButton = new GUIStyle(GUIStyle.none);
        }

        private void DrawSidePanel()
        {
            Panel(new Rect(26, 24, 310, 369));
            Text(new Rect(45, 39, 265, 25), "EMBERWATCH", 13, Amber, true);
            Text(new Rect(44, 64, 274, 53), "余烬渡口", 36, Paper, true);
            Box(new Rect(45, 127, 270, 1), Line);
            Text(new Rect(45, 140, 122, 22), "军团士气", 14, Fog);
            Text(new Rect(187, 140, 130, 22), "金币", 14, Fog);
            Text(new Rect(45, 164, 137, 39), run.Health + " / " + run.Config.startingHealth, 25, Mint, true);
            Text(new Rect(187, 164, 120, 39), run.Gold.ToString(), 25, Amber, true);
            Box(new Rect(45, 216, 270, 1), Line);
            WaveSpec wave = run.Config.waves[run.WaveIndex];
            int squads = 0;
            foreach (UnitSlot unit in run.Board)
            {
                if (unit != null && (unit.Health > 0 || run.Phase == RunPhase.Build))
                    squads++;
            }
            Text(new Rect(45, 231, 265, 25), $"第 {run.WaveIndex + 1} / {run.Config.waves.Length} 战", 15, Amber, true);
            Text(new Rect(45, 259, 270, 37), wave.name, 25, Paper, true);
            int enemyCount = run.Phase == RunPhase.Battle ? run.Enemies.Count : run.WaveTotal;
            Text(new Rect(45, 306, 127, 24), $"我军 {squads} 队", 15, Mint, true);
            Text(new Rect(186, 306, 132, 24), $"敌军 {enemyCount} 名", 15, Red, true);
            Text(new Rect(45, 347, 270, 25), runPatchStatus, 13, Fog);
        }

        private void DrawFooter()
        {
            if (run.Phase == RunPhase.Build)
            {
                Panel(new Rect(26, 625, 310, 158));
                Text(new Rect(45, 638, 275, 26), "选牌后点战场部署或强化", 15, Fog);
                if (Action(new Rect(45, 676, 270, 43), "两军出阵", true))
                {
                    if (run.StartWave())
                    {
                        selectedCard = -1;
                        selectedSlot = -1;
                        playedCard = null;
                        showSelectionError = false;
                    }
                    else
                        showSelectionError = true;
                }
                if (Action(new Rect(45, 731, 270, 34), "读取 Lua 补丁", false))
                {
                    if (!LoadPatch())
                        runPatchStatus = patchStatus;
                    else if (run.WaveIndex == 0 && Array.TrueForAll(run.Board, slot => slot == null))
                        ResetRun();
                    else
                        runPatchStatus = patchStatus + " · 下局生效";
                }
                DrawHand();
            }
            else if (run.Phase == RunPhase.Battle)
            {
                Panel(new Rect(26, 678, 310, 105));
                Text(new Rect(45, 685, 270, 32), $"已击溃 {run.WaveKills} / {run.WaveTotal}", 17, Mint, true);
                if (Action(new Rect(45, 729, 270, 37), speed > 1 ? "战斗速度 ×2" : "战斗速度 ×1", false))
                    speed = speed > 1 ? 1 : 2;
            }
        }

        private string SelectionStatus()
        {
            if (showSelectionError)
                return run.Status;
            if (selectedCard >= 0 && selectedCard < run.Hand.Count)
            {
                ArmyCard card = run.Hand[selectedCard];
                return $"{card.Title}  ·  {card.Detail}" + (card.Kind == CardKind.Recruit ? "  ·  同类一阶可融合" : "");
            }
            if (selectedSlot >= 0 && run.Board[selectedSlot] != null)
            {
                UnitSlot slot = run.Board[selectedSlot];
                UnitSpec unit = run.Config.units[slot.UnitIndex];
                return $"{unit.name}  {slot.Rank} 阶    伤害 {run.AttackDamage(slot)}   生命 {slot.Health}/{slot.MaxHealth}";
            }
            return run.Status;
        }

        private void DrawHand()
        {
            Panel(new Rect(358, 596, 1056, 194));
            Text(new Rect(376, 602, 896, 28), SelectionStatus(), 16, Paper, true);
            Text(new Rect(1304, 602, 95, 28), $"手牌  {run.Hand.Count}", 14, Amber, true);
            float contentWidth = Mathf.Max(1020, run.Hand.Count * 143 - 7);
            var view = new Rect(374, 632, 1025, 151);
            handScroll = GUI.BeginScrollView(view, handScroll, new Rect(0, 0, contentWidth, 145));
            for (int i = 0; i < run.Hand.Count; i++)
            {
                ArmyCard card = run.Hand[i];
                Rect hit = new Rect(i * 143, 4, 133, 140);
                bool usable = run.Gold >= card.Cost;
                DrawCard(hit, card, selectedCard == i || draggingCard == i, usable, false);

                // 手牌区在滚动视图内，鼠标坐标是内容坐标；换算成 1440x810 的屏幕坐标，
                // 才能和棋盘格位的投影坐标统一比较。
                Vector2 screen = ContentToScreen(Event.current.mousePosition, view);
                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && hit.Contains(Event.current.mousePosition))
                {
                    selectedSlot = -1;
                    showSelectionError = false;
                    if (card.Kind == CardKind.Supply || card.Kind == CardKind.Rally)
                    {
                        PlayCardAt(i, -1);
                    }
                    else
                    {
                        draggingCard = i;
                        dragOrigin = screen;
                        dragPos = screen;
                        dragMoved = false;
                    }
                    Event.current.Use();
                    break;
                }
            }

            if (draggingCard >= 0 && draggingCard < run.Hand.Count)
            {
                Vector2 screen = ContentToScreen(Event.current.mousePosition, view);
                if (Event.current.type == EventType.MouseDrag)
                {
                    dragPos = screen;
                    if ((screen - dragOrigin).sqrMagnitude > 36f)
                        dragMoved = true;
                    Event.current.Use();
                }
            }

            GUI.EndScrollView();
        }

        /// <summary>在棋盘绘制之前处理松手，避免格位按钮抢走 MouseUp。</summary>
        private void HandleDragRelease()
        {
            if (draggingCard < 0 || draggingCard >= run.Hand.Count)
                return;
            if (Event.current.type != EventType.MouseUp || Event.current.button != 0)
                return;

            Vector2 released = Event.current.mousePosition;
            bool wasDrag = dragMoved;
            int card = draggingCard;
            draggingCard = -1;
            dragMoved = false;
            Event.current.Use();

            if (wasDrag)
                DropCard(card, released);
            else
                selectedCard = selectedCard == card ? -1 : card;
        }

        /// <summary>滚动视图内的内容坐标 → 1440x810 的 GUI 屏幕坐标。</summary>
        private Vector2 ContentToScreen(Vector2 content, Rect view)
        {
            return new Vector2(content.x - handScroll.x + view.x, content.y - handScroll.y + view.y);
        }

        /// <summary>拖拽松手：落在可放置格位上就出牌，否则取消。</summary>
        private void DropCard(int handIndex, Vector2 screen)
        {
            int target = SlotAt(screen);
            if (target >= 0 && run.CanPlayCard(handIndex, target))
            {
                PlayCardAt(handIndex, target, screen);
                return;
            }

            if (target < 0)
            {
                run.ReportStatus("把卡牌拖到战场格位上才能部署。");
                showSelectionError = true;
            }
            else
            {
                ArmyCard card = run.Hand[handIndex];
                run.ReportStatus(card.Kind == CardKind.Drill
                    ? "军令需要拖到已部署的部队上。"
                    : "这里不能放置：需要空位或同类一阶部队。");
                showSelectionError = true;
            }
            dragMoved = false;
        }

        /// <summary>找出屏幕坐标附近的格位，用于拖拽落点判定。</summary>
        private int SlotAt(Vector2 screen)
        {
            int best = -1;
            float bestDistance = 46f * 46f;
            for (int i = 0; i < run.Board.Length; i++)
            {
                Vector2 point = Project(BattlefieldArt.SlotPoint(i));
                float distance = (point - screen).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }
            return best;
        }

        private void DrawCard(Rect rect, ArmyCard card, bool selected, bool usable, bool large)
        {
            Color accent = CardColor(card);
            bool hovered = rect.Contains(Event.current.mousePosition);
            Color frame = usable ? (selected || hovered ? Paper : accent) : Line;
            Box(new Rect(rect.x + 3, rect.y + 4, rect.width, rect.height), new Color32(8, 15, 20, 200));
            Box(rect, frame);
            Box(new Rect(rect.x + 2, rect.y + 2, rect.width - 4, rect.height - 4),
                new Color32(20, 37, 41, 255));
            Rect artRect = new Rect(rect.x + 8, rect.y + 26, rect.width - 16, large ? 91 : 56);
            DrawCardInsignia(artRect, card, accent);
            Text(new Rect(rect.x + 9, rect.y + 3, rect.width - 62, 20), KindLabel(card.Kind), 12, accent, true);
            Text(new Rect(rect.xMax - 55, rect.y + 3, 20, 20), RarityLabel(card.Rarity), 12, RarityColor(card.Rarity), true);
            Text(new Rect(rect.xMax - 37, rect.y + 3, 32, 20), card.Cost > 0 ? $"{card.Cost} 金" : "免费", 12, Amber, true);
            float nameY = artRect.yMax + 4;
            Text(new Rect(rect.x + 9, nameY, rect.width - 15, 26), card.Title, large ? 20 : 17, usable ? Paper : Fog, true);
            Text(new Rect(rect.x + 9, nameY + 26, rect.width - 14, 24), card.Detail, large ? 13 : 12, Fog);
            if (selected)
                Box(new Rect(rect.x + 3, rect.yMax - 4, rect.width - 6, 2), accent);
        }

        private Color CardColor(ArmyCard card)
        {
            if (card.Kind == CardKind.Recruit)
                return TintColor(run.Config.units[card.UnitIndex].tint);
            switch (card.Kind)
            {
                case CardKind.Drill: return new Color32(184, 160, 223, 255);
                case CardKind.Rally: return new Color32(240, 168, 120, 255);
                default: return new Color32(133, 201, 235, 255);
            }
        }

        private static string KindLabel(CardKind kind)
        {
            switch (kind)
            {
                case CardKind.Recruit: return "部队";
                case CardKind.Drill: return "军令";
                case CardKind.Rally: return "誓火";
                default: return "补给";
            }
        }

        private static Color TintColor(string tint)
        {
            switch (tint)
            {
                case "ochre": return new Color32(0xC3, 0x8B, 0x48, 255);
                case "vermilion": return new Color32(0xC8, 0x66, 0x36, 255);
                case "ivory": return new Color32(0xE1, 0xCF, 0x9F, 255);
                case "mint": return new Color32(0x83, 0xD5, 0xBC, 255);
                case "violet": return new Color32(0xB8, 0xA0, 0xDF, 255);
                default: return new Color32(0x35, 0x9D, 0x94, 255);
            }
        }

        private static string RarityLabel(CardRarity rarity)
        {
            switch (rarity)
            {
                case CardRarity.Rare: return "稀";
                case CardRarity.Uncommon: return "良";
                default: return "常";
            }
        }

        private static Color RarityColor(CardRarity rarity)
        {
            switch (rarity)
            {
                case CardRarity.Rare: return new Color32(253, 187, 99, 255);
                case CardRarity.Uncommon: return new Color32(131, 213, 188, 255);
                default: return new Color32(159, 185, 181, 255);
            }
        }

        private void DrawCardInsignia(Rect rect, ArmyCard card, Color accent)
        {
            Color wash = Color.Lerp(new Color32(12, 28, 34, 255), accent, 0.17f);
            Box(rect, wash);
            Box(new Rect(rect.x, rect.yMax - 1, rect.width, 1), Color.Lerp(wash, accent, 0.45f));
            if (card.Kind == CardKind.Recruit && Event.current.type == EventType.Repaint)
            {
                Texture2D portrait = crowd.Portrait(card.UnitIndex);
                if (portrait != null)
                {
                    GUI.DrawTexture(rect, portrait, ScaleMode.ScaleToFit);
                    return;
                }
            }
            Vector2 center = rect.center;
            float scale = Mathf.Min(rect.width, rect.height) * 0.36f;
            Matrix4x4 saved = GUI.matrix;
            GUIUtility.RotateAroundPivot(45, center);
            Box(new Rect(center.x - scale, center.y - scale, scale * 2, scale * 2), Color.Lerp(wash, accent, 0.34f));
            Box(new Rect(center.x - scale + 2, center.y - scale + 2, scale * 2 - 4, scale * 2 - 4), wash);
            GUI.matrix = saved;
            if (card.Kind == CardKind.Drill || (card.Kind == CardKind.Recruit && card.UnitIndex % 3 == 0))
            {
                int marks = card.Kind == CardKind.Drill ? 2 : 1;
                for (int i = 0; i < marks; i++)
                {
                    float y = center.y + i * scale * 0.55f - scale * (marks - 1) * 0.25f;
                    Vector2 pivot = new Vector2(center.x, y);
                    GUIUtility.RotateAroundPivot(-38, pivot);
                    Box(new Rect(center.x - scale * 0.65f, y, scale * 0.7f, scale * 0.17f), accent);
                    GUI.matrix = saved;
                    GUIUtility.RotateAroundPivot(38, pivot);
                    Box(new Rect(center.x, y, scale * 0.7f, scale * 0.17f), accent);
                    GUI.matrix = saved;
                }
            }
            else if (card.Kind == CardKind.Supply)
            {
                Box(new Rect(center.x - 2, center.y - scale * 0.58f, 4, scale * 1.16f), accent);
                Box(new Rect(center.x - scale * 0.6f, center.y - 2, scale * 1.2f, 4), accent);
            }
            else
            {
                float width = card.UnitIndex % 3 == 1 ? scale * 1.5f : scale * 1.1f;
                GUIUtility.RotateAroundPivot(-40, center);
                Box(new Rect(center.x - width / 2f, center.y - 2, width, 4), accent);
                Box(new Rect(center.x + width * 0.32f, center.y - scale * 0.28f, 4, scale * 0.56f), accent);
                GUI.matrix = saved;
            }
        }

        private void PlayCardAt(int index, int target, Vector2? from = null)
        {
            ArmyCard card = run.Hand[index];
            if (!run.PlayCard(index, target))
            {
                showSelectionError = true;
                return;
            }
            Vector2 destination = target >= 0
                ? Project(BattlefieldArt.SlotPoint(target) + Vector3.up * 1.5f)
                : new Vector2(185, 165);
            Vector2 start = from ?? new Vector2(440 + index * 143 - handScroll.x, 704);
            AnimateCard(card, start, destination);
            selectedCard = -1;
            showSelectionError = false;
        }

        private void AnimateCard(ArmyCard card, Vector2 start, Vector2 destination)
        {
            playedCard = card;
            playedFrom = start;
            playedTo = destination;
            playedAt = Time.unscaledTime;
        }

        private void DrawPlayedCard()
        {
            if (playedCard == null || Event.current.type != EventType.Repaint)
                return;
            float t = (Time.unscaledTime - playedAt) / 0.55f;
            if (t >= 1)
            {
                playedCard = null;
                return;
            }
            float rise = Mathf.Sin(Mathf.PI * t) * 46f;
            Vector2 center = Vector2.Lerp(playedFrom, playedTo, Mathf.SmoothStep(0, 1, t)) - Vector2.up * rise;
            float scale = Mathf.Lerp(1, 0.35f, t);
            Rect card = new Rect(center.x - 39 * scale, center.y - 47 * scale, 78 * scale, 94 * scale);
            Color accent = CardColor(playedCard);
            Box(card, accent);
            Rect inner = new Rect(card.x + 2, card.y + 2, card.width - 4, card.height - 4);
            DrawCardInsignia(inner, playedCard, accent);
        }

        private void DrawBoard()
        {
            bool building = run.Phase == RunPhase.Build;
            bool dragging = building && draggingCard >= 0 && draggingCard < run.Hand.Count;
            for (int i = 0; i < run.Board.Length; i++)
            {
                UnitSlot unit = run.Board[i];
                Vector2 screen = Project(UnitPoint(i) + Vector3.up * (unit == null ? 0.12f : 1.04f));
                if (building)
                {
                    bool placing = draggingCard >= 0 || selectedCard >= 0;
                    var marker = new Rect(screen.x - 22, screen.y - 14, 44, 28);
                    bool fusion = CanFuse(i);
                    bool validTarget = selectedCard >= 0 && run.CanPlayCard(selectedCard, i);
                    Color mark = selectedSlot == i ? (Color)new Color32(83, 88, 62, 255) : Ink;
                    // 放置预览期间地面已经有高亮，格位标记只保留点击热区，不再抢画面。
                    if (!placing)
                        Box(marker, validTarget ? (Color)new Color32(19, 72, 60, 255) : mark);
                    if (!placing)
                        Box(new Rect(marker.x, marker.yMax - 2, marker.width, 2), fusion ? Amber : validTarget ? Mint : Line);
                    string title = unit == null ? "+" : fusion ? "升阶" : unit.Rank + " 阶";
                    if (GUI.Button(marker, placing ? GUIContent.none : new GUIContent(title), placing ? invisibleButton : slotButton))
                        Select(i);
                    if (fusion && marker.Contains(Event.current.mousePosition))
                    {
                        int before = run.AttackDamage(unit);
                        int after = run.AttackDamage(unit, unit.Rank + 1);
                        var hint = new Rect(screen.x - 75, screen.y - 48, 150, 27);
                        Box(hint, Ink);
                        Text(new Rect(hint.x + 9, hint.y, hint.width - 9, hint.height), $"伤害 {before}  →  {after}", 13, Amber);
                    }
                }
                else if (run.Phase == RunPhase.Battle && unit != null && unit.Health > 0)
                {
                    Bar(screen, 31, unit.Health / (float)unit.MaxHealth, Mint);
                }
            }
            if (run.Phase == RunPhase.Battle)
            {
                foreach (Enemy enemy in run.Enemies)
                {
                    Vector3 point = EnemyPoint(enemy);
                    Vector2 screen = Project(point + Vector3.up * (enemy.Brute ? 1.85f : 1.19f));
                    Bar(screen, enemy.Brute ? 30 : 22, enemy.Health / (float)enemy.MaxHealth, Red);
                }
            }
        }

        /// <summary>跟随鼠标的卡牌残影。</summary>
        private void DrawDragGhost()
        {
            if (draggingCard < 0 || draggingCard >= run.Hand.Count)
                return;
            if (Event.current.type != EventType.Repaint)
                return;

            ArmyCard card = run.Hand[draggingCard];
            Color accent = CardColor(card);
            var ghost = new Rect(dragPos.x - 78, dragPos.y - 82, 156, 158);
            int target = SlotAt(dragPos);
            bool placeable = target >= 0 && run.CanPlayCard(draggingCard, target);

            Box(new Rect(ghost.x + 5, ghost.y + 8, ghost.width, ghost.height), new Color32(4, 10, 14, 130));
            Box(ghost, placeable ? accent : (Color)new Color32(96, 104, 106, 235));
            Box(new Rect(ghost.x + 2, ghost.y + 2, ghost.width - 4, ghost.height - 4),
                new Color32(20, 37, 41, 238));
            Text(new Rect(ghost.x + 10, ghost.y + 7, ghost.width - 20, 22), card.Title, 16, Paper, true);
            Text(new Rect(ghost.x + 10, ghost.y + 32, ghost.width - 20, 18),
                card.Cost > 0 ? $"{card.Cost} 金" : "免费", 12, Amber);
            Text(new Rect(ghost.x + 10, ghost.y + 54, ghost.width - 20, 24), card.Detail, 12, Fog);
            Box(new Rect(ghost.x + 8, ghost.yMax - 30, ghost.width - 16, 1), new Color32(70, 92, 96, 200));
            Text(new Rect(ghost.x + 10, ghost.yMax - 26, ghost.width - 20, 20),
                placeable ? "松手放置" : "拖到亮起的格位", 12, placeable ? Mint : Fog);
        }

        private bool CanFuse(int target)        {
            UnitSlot unit = run.Board[target];
            if (selectedCard >= 0)
                return unit != null && run.CanPlayCard(selectedCard, target) && run.Hand[selectedCard].Kind == CardKind.Recruit;
            if (selectedSlot < 0 || selectedSlot == target)
                return false;
            UnitSlot source = run.Board[selectedSlot];
            return source != null && unit != null && source.UnitIndex == unit.UnitIndex &&
                   source.Rank == unit.Rank && unit.Rank < RunState.MaxRank;
        }

        private void Select(int index)
        {
            showSelectionError = false;
            if (selectedCard >= 0)
                PlayCardAt(selectedCard, index);
            else if (selectedSlot == index)
                selectedSlot = -1;
            else if (selectedSlot >= 0 && run.Move(selectedSlot, index))
                selectedSlot = index;
            else if (run.Board[index] != null)
                selectedSlot = index;
        }

        private void DrawRewards()
        {
            Box(new Rect(0, 0, 1440, 810), new Color32(7, 15, 19, 175));
            Panel(new Rect(432, 214, 576, 369));
            Text(new Rect(458, 228, 520, 26), run.Status, 14, Fog);
            Text(new Rect(458, 258, 520, 45), "选一张牌加入手牌", 29, Paper, true);
            for (int i = 0; i < RunState.RewardCount; i++)
            {
                Rect card = new Rect(458 + i * 177, 319, 160, 184);
                ArmyCard reward = run.RewardCard(i);
                DrawCard(card, reward, false, true, true);
                if (GUI.Button(card, GUIContent.none, button))
                {
                    if (run.ClaimReward(i))
                    {
                        float targetX = Mathf.Clamp(440 + (run.Hand.Count - 2) * 143 - handScroll.x, 440, 1340);
                        AnimateCard(reward, card.center, new Vector2(targetX, 704));
                    }
                    break;
                }
            }
            Text(new Rect(458, 520, 518, 37), "每场会战结束还会补入一张援军牌。", 15, Fog);
        }

        private void DrawResult()
        {
            bool victory = run.Phase == RunPhase.Victory;
            Box(new Rect(0, 0, 1440, 810), new Color32(7, 15, 19, 175));
            Panel(new Rect(456, 260, 528, 265));
            Text(new Rect(482, 279, 478, 24), victory ? "防守成功" : "渡口失守", 16, victory ? Mint : Red, true);
            Text(new Rect(482, 309, 478, 63), victory ? "渡口的火仍然亮着" : "渡口的灯熄灭了", 36, Paper, true);
            Text(new Rect(483, 384, 476, 29), run.Status, 17, Fog);
            if (Action(new Rect(483, 445, 170, 52), "开始新一局", true))
            {
                LoadPatch();
                ResetRun();
            }
        }

        private Vector2 Project(Vector3 point)
        {
            Vector3 pixel = art.Camera.WorldToScreenPoint(point);
            return (new Vector2(pixel.x, Screen.height - pixel.y) - guiOffset) / guiScale;
        }

        private static void Panel(Rect rect)
        {
            Box(rect, Ink);
            Box(new Rect(rect.x, rect.y, rect.width, 1), Line);
            Box(new Rect(rect.x, rect.y, 2, 28), Amber);
        }

        private static void Bar(Vector2 center, float width, float value, Color color)
        {
            Box(new Rect(center.x - width / 2 - 1, center.y - 1, width + 2, 6), Ink);
            Box(new Rect(center.x - width / 2, center.y, width * Mathf.Clamp01(value), 4), color);
        }

        private bool Action(Rect rect, string title, bool primary)
        {
            bool hovered = rect.Contains(Event.current.mousePosition);
            Box(rect, primary ? (hovered ? (Color)new Color32(127, 87, 47, 255) : (Color)new Color32(93, 65, 41, 255)) : Field);
            Box(new Rect(rect.x, rect.yMax - 2, rect.width, 2), primary ? Amber : Line);
            return GUI.Button(rect, title, button);
        }

        private void Text(Rect rect, string value, int size, Color color, bool bold = false)
        {
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.normal.textColor = color;
            GUI.Label(rect, value, label);
        }

        private static void Box(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}






