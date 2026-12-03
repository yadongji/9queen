using System;
using System.Collections;
using System.Reflection;
using Ninequeen.Battle;

namespace Ninequeen.Tools
{
    public static class NinequeenTowerResonanceBotChecks
    {
        public static int Run(StageSpec towerStage, EnemySpec[] enemies)
        {
            int checks = 0;
            Action<bool, string> require = (ok, reason) =>
            {
                if (!ok) throw new InvalidOperationException("Tower Bot: " + reason);
                checks++;
            };
            StageSpec fixture = Copy(towerStage);
            var build = new BattleSession(fixture, enemies, fixture.battlefield).Build;
            CardSpec djinn = fixture.FindCard("djinn_attendant"), mage = fixture.FindCard("tower_archmage");
            PlaceFixture(build, fixture.FindCard("arcane_library"), new GridPos(3, 2));
            PlaceFixture(build, fixture.FindCard("knowledge_wall"), new GridPos(1, 2));
            require(NinequeenTowerResonanceBotPolicy.ReservePrincessNeighbor(mage, build, new GridPos(2, 3)),
                "reserve the final unlocked princess neighbor for an undeployed Djinn");
            require(!NinequeenTowerResonanceBotPolicy.ReservePrincessNeighbor(djinn, build, new GridPos(2, 3)),
                "Djinn can occupy the reserved slot");
            require(NinequeenTowerResonanceBotPolicy.PlacementBonus(djinn, build, new GridPos(2, 3)) >
                NinequeenTowerResonanceBotPolicy.PlacementBonus(djinn, build, new GridPos(1, 3)),
                "orthogonal adjacency outranks diagonal proximity");
            PlaceFixture(build, djinn, new GridPos(2, 3));
            PlaceFixture(build, fixture.FindCard("titan_thunder_tower"), new GridPos(3, 1));
            require(!NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build).HasValue,
                "never dismantle the only princess/front/tower/library/wall/Djinn");
            GridCell spare = PlaceFixture(build, fixture.FindCard("mithril_golem"), new GridPos(3, 3));
            require(NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build) == spare.Pos,
                "a redundant unenchanted front camp is a legal sacrifice");
            spare.AddEnchantment(fixture.FindCard("holy_prayer"));
            require(!NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build).HasValue,
                "do not throw away an enchanted redundant camp");
            GridCell noncore = PlaceFixture(build, mage, new GridPos(1, 1));
            require(NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build) == noncore.Pos,
                "a non-core camp is preferred over protected core camps");
            noncore.inscribedSpells.Add("temp_thunder_arrow");
            require(!NinequeenTowerResonanceBotPolicy.DeconstructionTarget(build).HasValue,
                "do not throw away an inscription investment");

            // Exercise only public legal actions for the 3 -> 2 ordinary-card boundary.
            fixture = Copy(towerStage);
            fixture.initialSetup = new StageInitialSetup
            {
                placements = towerStage.initialSetup.placements,
                hand = new[] { "tower_archmage", "arcane_deconstruct", "holy_prayer", "knowledge_wall" }
            };
            var session = new BattleSession(fixture, enemies, fixture.battlefield);
            require(session.PlayHand(Index(session.Build, "tower_archmage"), new GridPos(1, 1)) == ActionResult.Ok,
                "deploy a non-core camp through the normal action interface");
            GridPos? sacrifice = NinequeenTowerResonanceBotPolicy.DeconstructionTarget(session.Build);
            require(sacrifice == new GridPos(1, 1), "choose the legal deployed non-core camp");
            int temporaryBefore = session.Build.Hand.Count - session.Build.NonTemporaryHandCount;
            require(session.PlayHand(Index(session.Build, "arcane_deconstruct"), sacrifice) == ActionResult.Ok,
                "deconstruct is played, not indefinitely retained or sold");
            require(session.Build.Phase == BattlePhase.Build && session.Build.NonTemporaryHandCount == 2 &&
                session.Build.Hand.Count - session.Build.NonTemporaryHandCount == temporaryBefore + 3,
                "three generated spells remain playable at the automatic battle threshold");
            int played = 0;
            while (session.Build.Phase == BattlePhase.Build)
            {
                int index = TemporaryIndex(session.Build);
                if (index < 0) break;
                require(++played <= 10 && session.PlayHand(index, session.Build.Grid.PrincessPos) == ActionResult.Ok,
                    "always inscribe generated spells onto the principal princess first");
            }
            require(played == temporaryBefore + 3 && session.InCombat,
                "inscribe all generated cards before automatic combat resumes");
            require(session.Build.Grid.At(session.Build.Grid.PrincessPos).inscribedSpells.Count == played,
                "temporary spells were not lost at the 3 -> 2 boundary");
            require(session.Build.Grid.At(new GridPos(2, 1)).Card?.id == "mithril_golem" &&
                session.Build.Grid.At(session.Build.Grid.PrincessPos).Card?.id == "tower_princess",
                "the deployed baseline front and princess survive the preparation policy");
            return checks;
        }

        private static StageSpec Copy(StageSpec source)
        {
            var clone = new StageSpec();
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
                field.SetValue(clone, value);
            }
            return clone;
        }
        private static GridCell PlaceFixture(BattleSim build, CardSpec card, GridPos pos)
        {
            GridCell cell = build.Grid.Place(pos, card);
            cell.level = 1;
            cell.Health = cell.MaxHealth = card.BaseHealthAtLevel(1);
            if (card.type == CardType.Troop) cell.actualUnitCount = 5;
            return cell;
        }
        private static int Index(BattleSim build, string id)
        { for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].id == id) return i; return -1; }
        private static int TemporaryIndex(BattleSim build)
        { for (int i = 0; i < build.Hand.Count; i++) if (build.Hand[i].isTemporarySpell) return i; return -1; }
    }
}
