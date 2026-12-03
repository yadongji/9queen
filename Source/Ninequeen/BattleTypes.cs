// 9queen 战斗内核 · 数据模型
// 纯 C#，不依赖 UnityEngine —— 这样 tools/Test-9queenCore.ps1 可以直接编译并推演整局。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    /// <summary>9 Kings 的六类卡；9queen 用「公主牌」取代王座，公主被击败即失败。</summary>
    public enum CardType
    {
        Princess,
        Troop,
        Tower,
        Building,
        Enchantment,
        Tome
    }

    public enum BattlePhase
    {
        Build,
        Battle,
        Expand,
        Victory,
        Defeat,
        Reward
    }

    public enum RuleType
    {
        OnlyFaction,
        BanCardType,
        StartGold,
        EnemyScale
    }

    public enum FormationShape { Column, Phalanx, Skirmish }

    public sealed class FactionConfig
    {
        public string id = "";
        public string themeColor = "";
        public string mirrorFallbackColor = "";
        public string[] pool = Array.Empty<string>();
        public string[] startingDeck = Array.Empty<string>();
        public int startingHand;
    }

    public sealed class CardSpec
    {
        public string id = "";
        public string name = "";
        public string faction = "";
        public CardType type;
        public int cost;

        public int health;
        public int[] healthByLevel = Array.Empty<int>();
        public int damage;
        public float range = 1f;
        public float interval = 1f;
        public float splash;

        /// <summary>建筑光环目标：damage / range / health，空串表示无光环。</summary>
        public string aura = "";
        public float auraPower;

        /// <summary>放置后额外解锁的格数（建筑扩张）；0 表示按默认规则解锁邻格。</summary>
        public int expand;

        /// <summary>书/附魔/建筑的额外效果 id：heal / shock / recruit / damage / armor / spawn。</summary>
        public string effect = "";

        /// <summary>效果强度：治疗量、震荡伤害、伤害倍率、减伤值、产兵间隔（秒）。</summary>
        public float effectPower;

        /// <summary>产兵建筑生成的卡 id。</summary>
        public string spawnCardId = "";

        /// <summary>波次预置效果的触发间隔（秒）。</summary>
        public float effectInterval = 3f;

        /// <summary>波次预置效果的最大触发次数。</summary>
        public int effectCount = 3;

        /// <summary>横板站位：Front / Mid / Back / Tower / Princess；留空按费用推断。</summary>
        public string formationBand = "";

        /// <summary>可选：该单位的 Y 轴接敌阈值；0 表示用全局默认。</summary>
        public float engageYThreshold;

        public int baseUnitCount = 1;
        public int initialDeployCount = 20;
        public FormationShape formationShape;
        public float unitSpacing = 0.3f;
        public float speed;
        public int armor;
        public int armorPierce;
        public int level = 1;
        public int maxLevel = 3;
        public int extraHealthPerUpgrade;
        public int extraDamagePerUpgrade;
        public float attackSpeedPerUpgrade;
        public float effectFractionPerUpgrade;
        public float cleaveRadius;
        public int cleaveMaxTargets;
        public float cleaveDamageMultiplier = 1f;
        public int friendlyDeathsPerTrigger;
        public int deathShield;
        public float shieldDuration;
        public int deathAttackBonus;
        public float attackSpeedPerFriendlyDeath;
        public float attackSpeedPerGold;
        public int goldPerExtraUnit;
        public int extraGoldPerKill;
        public int healthPerTome;
        public float attackPerEnchantStack;
        public float attackAuraFraction;
        public float attackAuraRange;
        public bool huntRanged;
        public int healAmount;
        public int chainTargets;
        public int chainDamage;
        public float chainRadius;
        public float effectChance = 1f;
        public float secondaryPower;
        public float explosionRadiusX;
        public float explosionRadiusY;

        // Towers select impact targets globally; these fields control a whole salvo.
        public string towerTargetPriority = "Frontmost";
        public int[] towerProjectilesByLevel = Array.Empty<int>();
        public bool towerSplitDamage;

        // Tower faction: prep-generated cards, permanent inscriptions and combat support.
        public bool isTemporarySpell;
        public int[] generatedSpellsByLevel = Array.Empty<int>();
        public string[] temporarySpellPool = Array.Empty<string>();
        public float inscriptionInterval = 0.25f;
        public int[] libraryRollsByLevel = Array.Empty<int>();
        public int[] bounceTargetsByLevel = Array.Empty<int>();
        public float bounceDamageFraction = 0.6f;
        public float bounceRadius = 2.5f;
        public int pierceTargets;
        public float pierceDamageFraction = 0.6f;
        public float pierceRange = 3f;
        public float pierceWidth = 0.8f;
        public int startingShieldBase;
        public int startingShieldPerSpell;
        public int startingShieldCap;
        public float damageFractionPerSpell;
        public float supportInterval;
        public float supportOpeningDelay = 0.5f;
        public float supportRadius = 3f;
        public int supportTargets = 3;
        public float supportBuffFraction = 0.2f;
        public float supportBuffDuration = 3f;
        public int supportShieldAmount = 8;
        public bool ignoresArmor;
        public int[] damageByLevel = Array.Empty<int>();

        // Greed: level-specific configuration, shared by headless and Unity consumers.
        public int[] upkeepCosts = Array.Empty<int>();
        public float[] permanentStatBonuses = Array.Empty<float>();
        public int[] offeringThresholds = Array.Empty<int>();
        public int[] pawnReturns = Array.Empty<int>();
        public float sweepRadius;
        public float sweepKnockback;
        public int[] sweepGoldByLevel = Array.Empty<int>();
        public int sweepExtraGoldEvery = 5;
        public int sweepGoldMax = 6;
        public int sweepBattleGoldCap = 24;
        public int knockbackEveryAttacks;
        public float attackKnockback;
        public float[] killGoldChanceByLevel = Array.Empty<float>();
        public int[] killGoldCapByLevel = Array.Empty<int>();
        public float[] vulnerabilityByLevel = Array.Empty<float>();
        public int[] markedDeathDamageByLevel = Array.Empty<int>();
        public float markedDeathRadius;
        public float markedDeathGoldChance;
        public int markedDeathGoldCap;
        public float[] intervalByLevel = Array.Empty<float>();
        public float stunDuration;
        public float spentDamageFactor;
        public bool globalTargeting;
        public bool allowPrincessStacking;
        public float[] princessSkillScaleByLevel = Array.Empty<float>();

        public int BaseHealthAtLevel(int currentLevel) =>
            AtTier(healthByLevel, currentLevel, health) + extraHealthPerUpgrade * UpgradeCount(currentLevel);

        public int BaseDamageAtLevel(int currentLevel) =>
            AtTier(damageByLevel, currentLevel, damage) + extraDamagePerUpgrade * UpgradeCount(currentLevel);

        public float SkillScaleAtLevel(int currentLevel) => princessSkillScaleByLevel != null && princessSkillScaleByLevel.Length > 0
            ? princessSkillScaleByLevel[Math.Max(0, Math.Min(princessSkillScaleByLevel.Length - 1, currentLevel - 1))] : 1f;

        private static int AtTier(int[] values, int currentLevel, int fallback) => values != null && values.Length > 0
            ? values[Math.Max(0, Math.Min(values.Length - 1, currentLevel - 1))] : fallback;

        internal int UpgradeCount(int currentLevel) => Math.Max(0, currentLevel - Math.Max(1, level));

        internal float EffectMultiplier(int currentLevel) => 1f + UpgradeCount(currentLevel) * effectFractionPerUpgrade;

        internal CardSpec Copy() { return (CardSpec)MemberwiseClone(); }
    }

    public sealed class EnemySpec
    {
        public string id = "";
        public string name = "";
        public string faction = "";
        public string ability = "none";

        public int health = 10;
        public int damage = 4;
        public float speed = 1.2f;
        public float interval = 1f;
        public float range = 1f;
        public float armor;
        public float scale = 1f;

        /// <summary>是否是敌方女王 Boss（击败即通关）。</summary>
        public bool isBoss;
        public bool ranged;
        public float engageYThreshold;
        public int killGold;
        public float cleaveRadius;
        public int cleaveMaxTargets;
        public float cleaveDamageMultiplier = 1f;

        internal EnemySpec Copy() { return (EnemySpec)MemberwiseClone(); }
    }

    public sealed class WaveEntry
    {
        public string id = "";
        public int count;
    }

    public sealed class WavePulse
    {
        public float delay;
        public float interval;
        public WaveEntry[] roster = new WaveEntry[0];
    }

    public sealed class WaveSpec
    {
        public string name = "";
        public WaveEntry[] roster = new WaveEntry[0];
        public float spawnInterval;
        public float healthScale = 1f;
        public float damageScale = 1f;
        public int clearGold = 6;
        public WavePulse[] pulses = new WavePulse[0];

        internal IEnumerable<WaveEntry> Entries()
        {
            if (pulses.Length == 0)
            {
                foreach (WaveEntry entry in roster) yield return entry;
                yield break;
            }
            foreach (WavePulse pulse in pulses)
                foreach (WaveEntry entry in pulse.roster)
                    yield return entry;
        }
    }

    /// <summary>预置到下一波的持续效果（由布防期的敕令类典籍挂载）。</summary>
    public sealed class WaveModifier
    {
        public string effect = "";
        public float power;
        public float interval = 3f;
        public int maxTriggers = 3;
        public int triggersLeft;
        public float timer;
    }

    /// <summary>关卡特殊规则。text 承载参数，例如 onlyFaction 存阵营 id、banCardType 存 "Tower"。</summary>
    public sealed class StageRule
    {
        public RuleType type;
        public string text = "";

        public StageRule() { }

        public StageRule(RuleType type, string text)
        {
            this.type = type;
            this.text = text;
        }
    }

    public sealed class StageSpec
    {
        public string id = "";
        public string title = "";
        public string brief = "";
        public int startGold = 20;
        /// <summary>Success-year base income; zero preserves older custom scenarios.</summary>
        public int annualGoldIncome;

        /// <summary>每清多少波进入一次扩张回合；0 表示本关不扩张。</summary>
        public int expandEvery = 3;

        /// <summary>抽牌堆（卡 id，按顺序循环抽）；留空则用 pool 里的非公主卡。</summary>
        public List<string> deck = new List<string>();

        /// <summary>开局手牌数（不含公主牌）。</summary>
        public int startingHand = 3;

        /// <summary>每清一波补抽几张。</summary>
        public int drawPerWave = 2;

        /// <summary>重抽手牌的基础价（9 Kings 等差）。</summary>
        public int rerollBaseCost = 10;

        /// <summary>每次重抽的加价。</summary>
        public int rerollStepCost = 10;

        /// <summary>战地整备的固定价。</summary>
        public int refitCost = 10;
        public float refitHealFraction = 0.2f;
        public uint seed = 20261130u;

        /// <summary>本关的敌方女王 Boss（敌军 id）；击败她即通关。</summary>
        public string bossId = "";

        /// <summary>我方阵营 id。</summary>
        public string faction = "void";

        /// <summary>手牌降到这个数量就自动开战。</summary>
        public int handKeepLimit = 2;

        /// <summary>水井卖一张牌给的金币。</summary>
        public int wellSellGold = 10;

        public List<StageRule> rules = new List<StageRule>();
        public List<CardSpec> pool = new List<CardSpec>();
        public List<CardSpec> cardCatalog = new List<CardSpec>();
        public List<FactionConfig> factions = new List<FactionConfig>();
        public Battlefield2DConfig battlefield;
        public StageInitialSetup initialSetup;
        public List<WaveSpec> waves = new List<WaveSpec>();
        public string intro = "";
        public string outro = "";

        public bool HasRule(RuleType type)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].type == type)
                    return true;
            }
            return false;
        }

        public string RuleText(RuleType type)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].type == type)
                    return rules[i].text;
            }
            return "";
        }

        public CardSpec FindCard(string cardId)
        {
            for (int i = 0; i < pool.Count; i++)
            {
                if (string.Equals(pool[i].id, cardId, StringComparison.Ordinal))
                    return pool[i];
            }
            return cardCatalog.Find(card => card.id == cardId);
        }
    }
}
