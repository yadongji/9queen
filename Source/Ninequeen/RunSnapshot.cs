// 9queen 战斗内核 · 可序列化的运行快照与操作结果
// 纯 DTO：只有 public 字段，不含引擎类型，可直接 JSON 序列化。

using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public enum ActionResult
    {
        Ok,
        WrongPhase,
        NotEnoughGold,
        InvalidTarget,
        DeckEmpty
    }

    public enum RefitKind
    {
        HealPrincess,
        MoveCard,
        RemoveCard
    }

    public sealed class CellSnapshot
    {
        public int x;
        public int y;
        public string cardId = "";
        public string enchantmentId = "";
        public int health;
        public int maxHealth;
        public Dictionary<string, int> enchantStacks = new Dictionary<string, int>();
        public int actualUnitCount;
        public int level;
        public int permanentAttack;
        public float permanentAttackFraction;
        public float permanentHealthFraction;
        public float permanentStatFraction;
        public float permanentAttackSpeed;
        public float permanentMoveSpeed;
        public List<string> inscribedSpells = new List<string>();
    }

    /// <summary>跨节点持久化的全部状态。深拷贝纯数据，支持 JSON。</summary>
    public sealed class RunSnapshot
    {
        // 第 y * 5 + x 位对应地块 (x, y)，零表示旧版矩形快照。
        public uint unlockMask;
        public bool pendingExpansion;

        // 旧版快照的矩形边界，供迁移时使用。
        public int minX;
        public int maxX;
        public int minY;
        public int maxY;

        public int princessX;
        public int princessY;
        public int princessHealth;

        public int gold;
        public string stageId = "";
        public int waveIndex;
        public bool hasAdventurePhase;
        public BattlePhase adventurePhase;
        public int rerollCount;
        public int nodeIndex;

        public uint rngState;
        public uint seed;
        public ulong rngSteps;
        public int totalGoldEarned;
        public int totalGoldSpent;
        public bool hasUpkeepSettlement;
        public int upkeepSettledWaveIndex;
        public int lastUpkeepPaid;
        public int lastUpkeepSkipped;
        public int totalUpkeepSkipped;
        public int lastAnnualIncome;
        public int yearsStarted;
        public int goldenPrincessUnlockedTotal;
        public int firstGoldenPrincessYear;
        public int secondGoldenPrincessYear;
        public int tomesPlayed;
        public int totalSpellsCast;
        public int spellsCastThisYear;
        public int totalLibraryProcs;
        public int lastLibraryProcs;
        public int temporarySpellsGeneratedThisYear;
        public int totalTemporarySpellsGenerated;
        public bool deconstructionAutoStartDeferred;
        public bool hasTowerPreparation;
        public int towerPreparationWaveIndex;
        public bool hasLibrarySettlement;
        public int librarySettledWaveIndex;

        public List<CellSnapshot> cells = new List<CellSnapshot>();
        public List<string> hand = new List<string>();
        public List<string> drawPile = new List<string>();
        public List<string> discardPile = new List<string>();
        public List<string> rewardChoices = new List<string>();
        public List<CardSpec> cardCatalog = new List<CardSpec>();
    }
}
