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

        public int StageCount => stages.Count;
        public IEnumerable<EnemySpec> Enemies => enemies;
        public StageSpec StageAt(int index) => stages[index];

        public NinequeenContent()
        {
            XElement factionData = Load("9queen/factions");
            XElement prologue = Load("9queen/demo_prologue");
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
                StressSquad("ash_squire", "演习盾卫", 63, "Front", FormationShape.Phalanx, 1.15f, 1.05f),
                StressSquad("bone_lancer", "演习枪兵", 63, "Mid", FormationShape.Phalanx, 0.85f, 1.2f),
                StressSquad("ghost_crossbow", "演习弩手", 62, "Back", FormationShape.Skirmish, 0.45f, 2.6f),
                StressSquad("star_mage", "演习法师", 62, "Back", FormationShape.Skirmish, 0.28f, 2.9f)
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
                id = "render-stress", title = "千人演习", startingHand = 10,
                handKeepLimit = 2, drawPerWave = 0, faction = "void", battlefield = battlefield
            };
            stage.pool.Add(princess);
            stage.pool.AddRange(squads);
            stage.factions.AddRange(factions);
            foreach (CardSpec squad in squads)
            {
                stage.deck.Add(squad.id);
                stage.deck.Add(squad.id);
            }
            stage.deck.Add(squads[0].id);
            stage.deck.Add(squads[1].id);
            stage.waves.Add(new WaveSpec
            {
                pulses = new[] { new WavePulse { roster = Array.ConvertAll(opponents,
                    enemy => new WaveEntry { id = enemy.id, count = 125 }) } }
            });
            var session = new BattleSession(stage, opponents);
            if (session.Play(princess.id, new GridPos(2, 2)) != ActionResult.Ok)
                throw new InvalidOperationException("The stress princess did not deploy.");
            int deployed = 0;
            for (int y = 1; y <= 3; y++)
                for (int x = 1; x <= 3; x++)
                {
                    if (x == 2 && y == 2) continue;
                    if (session.Play(squads[deployed++ % squads.Length].id, new GridPos(x, y)) != ActionResult.Ok)
                        throw new InvalidOperationException("A stress squad did not deploy.");
                }
            if (!session.InCombat) throw new InvalidOperationException("The stress wave did not start.");
            return session;
        }

        private static CardSpec StressSquad(string id, string name, int count, string band,
            FormationShape shape, float speed, float range) => new CardSpec
        {
            id = id, name = name, type = CardType.Troop, faction = "void",
            health = 28, damage = 8, range = range, interval = 0.62f, speed = speed,
            baseUnitCount = count, initialDeployCount = count, unitSpacing = 0.13f,
            formationShape = shape, formationBand = band
        };

        private static EnemySpec StressOpponent(string id, float speed, float range) => new EnemySpec
        {
            id = id, name = "演习军", faction = "rebels", health = 22, damage = 6,
            range = range, speed = speed, interval = 0.58f, ranged = id == "deadeye"
        };

        private static XElement Load(string resource)
        {
            TextAsset asset = Resources.Load<TextAsset>(resource);
            if (asset == null) throw new InvalidOperationException("Missing content resource " + resource);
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
