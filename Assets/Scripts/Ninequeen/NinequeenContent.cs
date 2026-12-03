using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Xml;
using System.Xml.Linq;
using Ninequeen.Battle;
using UnityEngine;

namespace Ninequeen.UnityView
{
    internal sealed class NinequeenContent
    {
        private readonly Dictionary<string, CardSpec> cards = new Dictionary<string, CardSpec>(StringComparer.Ordinal);
        private readonly List<EnemySpec> enemies = new List<EnemySpec>();
        private readonly List<FactionConfig> factions = new List<FactionConfig>();
        private readonly List<StageSpec> stages = new List<StageSpec>();
        private readonly Battlefield2DConfig battlefield;
        private readonly Adventure18Config adventure;

        public int StageCount => stages.Count;
        public IEnumerable<EnemySpec> Enemies => enemies;
        public StageSpec StageAt(int index) => stages[index];
        public bool HasAdventure => adventure != null;

        public StageSpec AdventureStage(string factionId) => Adventure18Factory.CreateStage(
            adventure ?? throw new InvalidOperationException("The Adventure 18Y configuration is not loaded."),
            stages[0], factionId, stages[0].seed);

        public StageSpec StageAt(int index, string factionId)
        {
            StageSpec source = stages[index];
            if (string.IsNullOrEmpty(factionId) || factionId == source.faction) return source;
            FactionConfig profile = factions.Find(faction => faction.id == factionId);
            if (profile == null) throw new ArgumentException("Unknown player faction: " + factionId, nameof(factionId));
            // Stage transitions own their lists. Catalog cards and wave definitions remain read-only shared configuration.
            var stage = new StageSpec();
            foreach (FieldInfo field in typeof(StageSpec).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object value = field.GetValue(source);
                if (value is IList list && field.FieldType.IsGenericType)
                {
                    var copy = (IList)Activator.CreateInstance(field.FieldType);
                    foreach (object item in list) copy.Add(item);
                    value = copy;
                }
                else if (value is Array array) value = array.Clone();
                field.SetValue(stage, value);
            }
            stage.faction = factionId;
            stage.pool.Clear();
            if (profile.pool != null && profile.pool.Length > 0)
            {
                foreach (string id in profile.pool) stage.pool.Add(FindFactionCard(id, factionId));
            }
            else
                foreach (CardSpec card in cards.Values)
                    if (card.faction == factionId && !card.isTemporarySpell) stage.pool.Add(card);
            stage.deck.Clear();
            if (profile.startingDeck != null && profile.startingDeck.Length > 0)
            {
                foreach (string id in profile.startingDeck) stage.deck.Add(FindFactionCard(id, factionId).id);
            }
            else
                foreach (CardSpec card in stage.pool)
                    if (card.type == CardType.Troop || card.type == CardType.Tower || card.type == CardType.Building)
                    {
                        stage.deck.Add(card.id);
                        stage.deck.Add(card.id);
                    }
            if (profile.startingHand > 0) stage.startingHand = profile.startingHand;
            return stage;
        }

        private CardSpec FindFactionCard(string id, string factionId)
        {
            if (!cards.TryGetValue(id, out CardSpec card) || card.faction != factionId)
                throw new InvalidOperationException("Invalid " + factionId + " loadout card: " + id);
            return card;
        }

        public NinequeenContent(TextAsset factionsAsset, TextAsset prologueAsset, TextAsset adventureAsset = null)
        {
            XElement factionData = ReadJson(factionsAsset);
            XElement prologue = ReadJson(prologueAsset);
            if (adventureAsset != null) adventure = Read<Adventure18Config>(ReadJson(adventureAsset));
            battlefield = Read<Battlefield2DConfig>(factionData.Element("battlefield"));
            foreach (XElement record in factionData.Element("cards").Elements()) AddCard(Read<CardSpec>(record));
            foreach (XElement record in prologue.Element("cards").Elements()) AddCard(Read<CardSpec>(record));
            foreach (XElement record in factionData.Element("factions").Elements()) factions.Add(Read<FactionConfig>(record));
            foreach (XElement record in prologue.Element("enemies").Elements())
            {
                var enemy = Read<EnemySpec>(record);
                enemies.Add(enemy);
                RegisterEnemyTheme(enemy.faction);
            }
            foreach (XElement record in prologue.Element("stages").Elements())
            {
                var stage = Read<StageSpec>(factionData.Element("economy"));
                stage.faction = (string)prologue.Element("faction") ?? stage.faction;
                Populate(stage, record, stageFields: true);
                stage.battlefield = battlefield;
                foreach (XElement id in record.Element("pool").Elements()) stage.pool.Add(cards[id.Value]);
                XElement rules = record.Element("rules");
                if (rules != null)
                {
                    foreach (XElement rule in rules.Elements())
                    {
                        var kind = (RuleType)Enum.Parse(typeof(RuleType), rule.Element("type").Value, ignoreCase: true);
                        stage.rules.Add(new StageRule(kind, (string)rule.Element("value") ?? ""));
                    }
                }
                stage.cardCatalog.AddRange(cards.Values);
                stage.factions.AddRange(factions);
                stages.Add(stage);
            }
        }

        private void AddCard(CardSpec card) => cards.Add(card.id, card);

        private void RegisterEnemyTheme(string id)
        {
            if (string.IsNullOrEmpty(id) || factions.Exists(faction => faction.id == id)) return;
            factions.Add(new FactionConfig { id = id, themeColor = "#E79465", mirrorFallbackColor = "#8BCFC0" });
        }

        public BattleSession CreateStress()
        {
            var princess = new CardSpec
            {
                id = "stress_princess", name = "虚无骑士", faction = "void",
                type = CardType.Princess, health = 120, damage = 12, range = 1.3f, interval = 0.7f
            };
            CardSpec[] squads =
            {
                StressSquad("ash_squire", "演习盾卫", "Front", FormationShape.Phalanx, 1.15f, 1.05f),
                StressSquad("bone_lancer", "演习枪兵", "Mid", FormationShape.Column, 0.85f, 1.2f),
                StressSquad("ghost_crossbow", "演习弩手", "Back", FormationShape.Skirmish, 0.45f, 2.6f),
                StressSquad("star_mage", "演习法师", "Back", FormationShape.Skirmish, 0.28f, 2.9f)
            };
            EnemySpec[] opponents =
            {
                StressOpponent("soul", 2.05f, 0.95f),
                StressOpponent("spear", 1.75f, 1.12f),
                StressOpponent("colossus", 1.4f, 1.03f),
                StressOpponent("deadeye", 1.05f, 2.42f)
            };
            var stage = new StageSpec
            {
                id = "render-stress", title = "千人演习", startingHand = 26,
                handKeepLimit = 2, drawPerWave = 0, faction = "void", battlefield = battlefield
            };
            stage.pool.Add(princess);
            stage.pool.AddRange(squads);
            stage.factions.AddRange(factions);
            for (int i = 0; i < 24; i++) stage.deck.Add(squads[i % squads.Length].id);
            stage.deck.Add(squads[0].id);
            stage.deck.Add(squads[1].id);
            stage.waves.Add(new WaveSpec
            {
                pulses = new[] { new WavePulse { roster = Array.ConvertAll(opponents,
                    enemy => new WaveEntry { id = enemy.id, count = 125 }) } }
            });
            var session = new BattleSession(stage, opponents);
            BattleGrid grid = session.Build.Grid;
            while (grid.HasLockedCells)
                foreach (GridCell cell in grid.AllCells()) grid.Unlock(cell.Pos);
            if (session.Play(princess.id, new GridPos(2, 2)) != ActionResult.Ok)
                throw new InvalidOperationException("The stress princess did not deploy.");
            int deployed = 0;
            foreach (GridCell cell in grid.AllCells())
            {
                if (cell.Occupied) continue;
                if (session.Play(squads[deployed++ % squads.Length].id, cell.Pos) != ActionResult.Ok)
                    throw new InvalidOperationException("A stress squad did not deploy.");
            }
            if (!session.InCombat) throw new InvalidOperationException("The stress wave did not start.");

            // The princess occupies the 25th cell. Add a field detachment for the global 500-soldier limit.
            CardSpec detachment = squads[0];
            for (int row = 0; row < BattleGrid.MaxSize; row++)
                for (int lane = 0; lane < 4; lane++)
                {
                    session.Combat.AddUnit(new Unit2D
                    {
                        Card = detachment, CardId = detachment.id, Side = BattleSide.Player,
                        X = battlefield.frontX + 0.7f,
                        Y = BattleCompiler.RowY(grid, row, battlefield) + (lane - 1.5f) * detachment.unitSpacing,
                        Hp = detachment.health, MaxHp = detachment.health, Damage = detachment.damage,
                        Range = detachment.range, Interval = detachment.interval, Speed = detachment.speed
                    });
                }
            return session;
        }

        private static CardSpec StressSquad(string id, string name, string band,
            FormationShape shape, float speed, float range) => new CardSpec
        {
            id = id, name = name, type = CardType.Troop, faction = "void",
            health = 28, damage = 8, range = range, interval = 0.62f, speed = speed,
            baseUnitCount = Battlefield2DConfig.MaxActiveTroopsPerCell, unitSpacing = 0.27f,
            formationShape = shape, formationBand = band
        };

        private static EnemySpec StressOpponent(string id, float speed, float range) => new EnemySpec
        {
            id = id, name = "演习军", faction = "rebels", health = 22, damage = 6,
            range = range, speed = speed, interval = 0.58f, ranged = id == "deadeye"
        };

        private static XElement ReadJson(TextAsset asset)
        {
            if (asset == null) throw new ArgumentNullException(nameof(asset));
            using (XmlDictionaryReader reader = JsonReaderWriterFactory.CreateJsonReader(asset.bytes, XmlDictionaryReaderQuotas.Max))
                return XElement.Load(reader);
        }

        private static T Read<T>(XElement value) where T : new()
        {
            var result = new T();
            Populate(result, value);
            return result;
        }

        private static void Populate(object target, XElement record, bool stageFields = false)
        {
            if (record == null) return;
            Type targetType = target.GetType();
            foreach (XElement property in record.Elements())
            {
                string name = property.Name.LocalName;
                if (stageFields && (name == "pool" || name == "rules")) continue;
                FieldInfo field = targetType.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field != null) field.SetValue(target, ConvertValue(field.FieldType, property));
            }
        }

        private static object ConvertValue(Type type, XElement value)
        {
            if (type == typeof(string)) return value.Value;
            if (type.IsEnum) return Enum.Parse(type, value.Value, ignoreCase: true);
            if (type.IsPrimitive) return Convert.ChangeType(value.Value, type, CultureInfo.InvariantCulture);
            if (type.IsArray)
            {
                Type elementType = type.GetElementType();
                var children = new List<XElement>(value.Elements());
                Array array = Array.CreateInstance(elementType, children.Count);
                for (int i = 0; i < children.Count; i++) array.SetValue(ConvertValue(elementType, children[i]), i);
                return array;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (IList)Activator.CreateInstance(type);
                Type elementType = type.GetGenericArguments()[0];
                foreach (XElement child in value.Elements()) list.Add(ConvertValue(elementType, child));
                return list;
            }
            object instance = Activator.CreateInstance(type);
            Populate(instance, value);
            return instance;
        }
    }
}
