// 9queen 战斗内核 · 由活动棋盘生成 2D 参战编制。
using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public static class BattleCompiler
    {
        public static Battle2D FromBoard(BattleGrid grid, StageSpec stage, Battlefield2DConfig cfg,
            WaveSpec wave = null, IList<EnemySpec> roster = null)
        {
            return FromBoard(grid, stage, cfg, wave, roster, null);
        }

        internal static Battle2D FromBoard(BattleGrid grid, StageSpec stage, Battlefield2DConfig cfg,
            WaveSpec wave, IList<EnemySpec> roster, BattleSim progress)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            cfg = cfg ?? new Battlefield2DConfig();
            string onlyFaction = stage?.RuleText(RuleType.OnlyFaction) ?? "";
            var battle = new Battle2D(cfg, wave, roster, onlyFaction, progress?.EnemyScale() ?? 1f)
            {
                FriendlyFaction = stage?.faction ?? ""
            };
            if (stage != null)
            {
                foreach (FactionConfig faction in stage.factions)
                {
                    if (faction.id == battle.FriendlyFaction) battle.FriendlyThemeColor = faction.themeColor;
                    if (faction.id != battle.EnemyFaction) continue;
                    battle.EnemyThemeColor = faction.themeColor;
                    battle.EnemyMirrorColor = faction.mirrorFallbackColor;
                }
            }
            if (progress != null)
                battle.ConfigureEconomy(wave != null ? progress.NextBattleSeed() : stage.seed, progress.TotalGoldEarned);

            CardSpec Resolve(string id) { return progress?.ResolveCard(id) ?? stage?.FindCard(id); }
            int troopIndex = 0;
            int towerIndex = 0;
            foreach (GridCell cell in grid.AllCells())
            {
                CardSpec card = cell.Card;
                if (card == null) continue;
                float anchorY = RowY(grid, cell.Pos.Y, cfg);

                if (card.type == CardType.Building)
                {
                    if (wave == null || card.effect != "spawn") continue;
                    CardSpec spawned = Resolve(card.spawnCardId);
                    if (spawned == null || spawned.type != CardType.Troop) continue;
                    UnitState template = CompileUnit(grid, cell, spawned, cfg, progress, Resolve);
                    template.Y = anchorY;
                    battle.AddSpawner(new UnitState
                    {
                        CardId = card.id, Card = card, SourcePos = cell.Pos, Hp = 1, MaxHp = 1,
                        IsSpawner = true, SpawnCardId = spawned.id,
                        SpawnInterval = Math.Max(Battle2D.TickSeconds,
                            card.effectPower / Math.Max(0.1f, card.EffectMultiplier(cell.level)))
                    }, template);
                    continue;
                }

                UnitState unit = CompileUnit(grid, cell, card, cfg, progress, Resolve);
                if (card.type == CardType.Princess)
                {
                    unit.X = cfg.princessStartX;
                    unit.Hp = cell.Health <= 0 ? 0 : Math.Max(1, Math.Min(unit.MaxHp, cell.Health + unit.MaxHp - cell.MaxHealth));
                    battle.AddUnit(unit);
                }
                else if (card.type == CardType.Tower)
                {
                    float y = Math.Max(cfg.yMin, Math.Min(cfg.yMax, anchorY + Jitter(towerIndex++)));
                    unit.X = cfg.towerX;
                    unit.Y = y;
                    battle.AddTowerEmitter(new TowerEmitter
                    {
                        CardId = card.id, X = cfg.towerX, OriginY = y, Damage = unit.Damage,
                        Range = unit.Range, Interval = unit.Interval, SplashX = unit.SplashX,
                        SplashY = unit.SplashY, HealAmount = (int)Math.Round(card.healAmount *
                            card.EffectMultiplier(cell.level) * (1f + cell.permanentStatFraction)),
                    }, unit);
                }
                else if (card.type == CardType.Troop)
                {
                    unit.X = BandX(cfg, card);
                    unit.Y = anchorY;
                    int count = progress?.ActualUnitCount(cell.Pos) ?? Math.Max(1, cell.actualUnitCount);
                    battle.DeploySquad(unit, count, card.initialDeployCount, troopIndex++);
                }
            }
            if (wave != null) battle.PrepareWaveCapacity();
            return battle;
        }

        private static UnitState CompileUnit(BattleGrid grid, GridCell cell, CardSpec card,
            Battlefield2DConfig cfg, BattleSim progress, Func<string, CardSpec> resolve)
        {
            int upgrades = card.UpgradeCount(cell.Card == card ? cell.level : card.level);
            int damage = card.damage + card.extraDamagePerUpgrade * upgrades + cell.permanentAttack;
            float range = card.range;
            int health = card.health + card.extraHealthPerUpgrade * upgrades + card.healthPerTome * (progress?.TomesPlayed ?? 0);
            int stacks = 0;
            foreach (GridPos pos in grid.Neighbors(cell.Pos))
            {
                GridCell neighbor = grid.At(pos);
                CardSpec aura = neighbor.Card;
                if (aura?.type != CardType.Building) continue;
                float power = aura.auraPower * aura.EffectMultiplier(neighbor.level);
                if (aura.aura == "damage") damage += (int)Math.Round(power);
                if (aura.aura == "range") range += power;
                if (aura.aura == "health") health += (int)Math.Round(power);
            }
            float attackFraction = cell.permanentAttackFraction;
            float stats = Math.Max(0f, 1f + cell.permanentStatFraction);
            bool ranged = card.formationBand == "Back" || (card.type == CardType.Princess && card.chainTargets > 0);
            var unit = new UnitState
            {
                Card = card, CardId = card.id, SourcePos = cell.Pos, Side = BattleSide.Player,
                Facing = 1f, State = "Idle", SpawnQueueIndex = -1,
                Range = Math.Max(0f, range * stats), Interval = Math.Max(0.1f, card.interval),
                EngageY = card.engageYThreshold > 0f ? card.engageYThreshold :
                    (ranged || card.type == CardType.Princess ? cfg.rangedEngageY : cfg.meleeEngageY),
                SplashX = card.splash, SplashY = card.splash, ArmorPierce = card.armorPierce,
                DamageReduction = (int)Math.Round(card.armor * stats),
                IsPrincess = card.type == CardType.Princess, IsTower = card.type == CardType.Tower,
                IsRanged = ranged, AttackRate = Math.Max(0.1f, stats + cell.permanentAttackSpeed + card.attackSpeedPerUpgrade * upgrades),
                Speed = (card.speed > 0f ? card.speed : card.type == CardType.Princess ? cfg.princessSpeed : cfg.troopSpeed) *
                    Math.Max(0f, stats + cell.permanentMoveSpeed),
                ChainTargets = card.chainTargets, ChainDamage = (int)Math.Round(card.chainDamage * stats),
                ChainRadius = card.chainRadius
            };

            foreach (var enchant in cell.Enchantments(resolve))
            {
                CardSpec effect = enchant.Key;
                int count = enchant.Value;
                stacks += count;
                switch (effect.effect)
                {
                    case "damage": attackFraction += effect.effectPower * count; break;
                    case "armor": unit.DamageReduction += (int)Math.Round(effect.effectPower * count); break;
                    case "revive": unit.ReviveFraction += effect.effectPower * count; break;
                    case "chain":
                        unit.ChainTargets += effect.effectCount * count;
                        unit.ChainDamage += (int)Math.Round(effect.effectPower * count);
                        unit.ChainRadius = Math.Max(unit.ChainRadius, effect.chainRadius);
                        break;
                    case "explode":
                        unit.ExplosionDamage += (int)Math.Round(effect.effectPower * count);
                        unit.ExplosionRadiusX = Math.Max(unit.ExplosionRadiusX, effect.explosionRadiusX);
                        unit.ExplosionRadiusY = Math.Max(unit.ExplosionRadiusY, effect.explosionRadiusY);
                        break;
                    case "kill_gold":
                        unit.GoldDropChance = 1f - (1f - unit.GoldDropChance) * (float)Math.Pow(1f - effect.effectChance, count);
                        unit.GoldDropAmount += (int)Math.Round(effect.effectPower * count);
                        break;
                }
            }

            attackFraction += card.attackPerEnchantStack * stacks;
            unit.Damage = Math.Max(0, (int)Math.Round(damage * (1f + attackFraction) * stats));
            unit.Hp = unit.MaxHp = Math.Max(1, (int)Math.Round(health * stats));
            return unit;
        }

        public static float RowY(BattleGrid grid, int row, Battlefield2DConfig cfg)
        {
            float t = (float)row / (grid.Height - 1);
            return cfg.yMax * (1f - t) + cfg.yMin * t;
        }

        internal static float Jitter(int index)
        {
            return (float)(((index * 0.618033988749895) % 1.0 - 0.5) * 0.7);
        }

        private static float BandX(Battlefield2DConfig cfg, CardSpec card)
        {
            if (card.formationBand == "Back") return cfg.backX;
            if (card.formationBand == "Mid") return cfg.midX;
            if (card.formationBand == "Front") return cfg.frontX;
            if (card.cost >= 8) return cfg.backX;
            if (card.cost >= 5) return cfg.midX;
            return cfg.frontX;
        }
    }
}
