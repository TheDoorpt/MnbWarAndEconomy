using System;
using System.Linq;
using TaleWorlds.Core;
using WarAndEconomy.Equipment;
using Xunit;
using GameEquipment = TaleWorlds.Core.Equipment;

namespace WarAndEconomy.Tests {
    /// <summary>Checks real managed spawn snapshots without scenes, native agents, or campaign substitutes.</summary>
    public class EquipmentBattleLootPoolTests {
        /// <summary>Visits every valid slot once, ignoring enum aliases and its exclusive terminal value.</summary>
        [Fact]
        public void Build_FullEquipment_ExtractsTwelveSlotsOnce() {
            var equipment = new GameEquipment();
            for (int index = 0; index < (int)EquipmentIndex.NumEquipmentSetSlots; index++) {
                equipment[index] = new EquipmentElement(new ItemObject("item_" + index));
            }
            var pool = new EquipmentBattleLootPool();
            var key = new LootBodyKey(BattleSideEnum.Attacker, 1);
            Assert.True(pool.Capture(key, equipment));
            var result = pool.Build(new[] { new LootBody(key, 1) });
            Assert.Equal(12, result.Count);
            Assert.Equal(12, result.Select(item => item.Element.Item).Distinct().Count());
            Assert.Equal(1, result[0].SoldierSlot);
            Assert.All(result.Skip(1), item => Assert.Equal(-1, item.SoldierSlot));
        }

        /// <summary>Does not collapse multiple dead soldiers of the same troop type into a single template.</summary>
        [Fact]
        public void Build_TwentyDeathsOfSameType_PreservesTwentyEquipmentInstances() {
            var pool = new EquipmentBattleLootPool();
            var equipment = new GameEquipment();
            var sword = new ItemObject("same_sword");
            equipment[EquipmentIndex.Weapon0] = new EquipmentElement(sword);
            LootBody[] bodies = Enumerable.Range(1, 20)
                .Select(seed => new LootBody(new LootBodyKey(BattleSideEnum.Defender, seed))).ToArray();
            foreach (LootBody body in bodies) {
                pool.Capture(body.Key, equipment);
            }
            Assert.Equal(20, pool.Build(bodies).Count);
        }

        /// <summary>Keeps the actual modified sword, not a later edit or another alternative template.</summary>
        [Fact]
        public void Capture_ClonesActualEquipmentAndPreservesModifiers() {
            var key = new LootBodyKey(BattleSideEnum.Attacker, 7);
            var actual = new ItemObject("actual_sword");
            var alternative = new ItemObject("unused_template");
            var modifier = new ItemModifier();
            var equipment = new GameEquipment();
            equipment[EquipmentIndex.Weapon0] = new EquipmentElement(actual, modifier);
            var pool = new EquipmentBattleLootPool();
            pool.Capture(key, equipment);
            equipment[EquipmentIndex.Weapon0] = new EquipmentElement(alternative);
            Assert.False(pool.Capture(key, equipment));
            LootPoolItem item = Assert.Single(pool.Build(new[] { new LootBody(key, 0) }));
            Assert.Same(actual, item.Element.Item);
            Assert.Same(modifier, item.Element.ItemModifier);
        }

        /// <summary>Only explicitly confirmed deaths contribute equipment; wounded or living snapshots do not.</summary>
        [Fact]
        public void Build_OnlyOneOfThreeCapturedParticipantsDied_ExcludesOtherEquipment() {
            var pool = new EquipmentBattleLootPool();
            for (int seed = 1; seed <= 3; seed++) {
                var equipment = new GameEquipment();
                equipment[EquipmentIndex.Body] = new EquipmentElement(new ItemObject("body_" + seed));
                pool.Capture(new LootBodyKey(BattleSideEnum.Defender, seed), equipment);
            }
            LootPoolItem item = Assert.Single(pool.Build(new[] { new LootBody(new(BattleSideEnum.Defender, 2)) }));
            ItemObject? actual = item.Element.Item;
            if (actual == null) {
                throw new InvalidOperationException("The selected corpse must retain its captured item.");
            }
            Assert.Equal("body_2", actual.StringId);
            Assert.Empty(pool.Build(Array.Empty<LootBody>()));
        }

        /// <summary>Party-local descriptors on opposite battle sides do not overwrite each other.</summary>
        [Fact]
        public void Capture_SameSeedOnBothSides_KeepsBoth() {
            var pool = new EquipmentBattleLootPool();
            var equipment = new GameEquipment();
            equipment[EquipmentIndex.Weapon0] = new EquipmentElement(new ItemObject("sword"));
            var first = new LootBodyKey(BattleSideEnum.Attacker, 8);
            var second = new LootBodyKey(BattleSideEnum.Defender, 8);
            Assert.True(pool.Capture(first, equipment));
            Assert.True(pool.Capture(second, equipment));
            Assert.Equal(2, pool.Build(new[] { new LootBody(first), new LootBody(second) }).Count);
        }

        /// <summary>Missing actual equipment is an error, never a request to invent template loot.</summary>
        [Fact]
        public void Build_MissingSnapshot_Rejects() {
            var pool = new EquipmentBattleLootPool();
            Assert.Throws<InvalidOperationException>(() => pool.Build(new[] { new LootBody(new(BattleSideEnum.Attacker, 1)) }));
        }

        /// <summary>A duplicate death cannot generate another equipment copy.</summary>
        [Fact]
        public void Build_DuplicateDeath_Rejects() {
            var pool = new EquipmentBattleLootPool();
            var key = new LootBodyKey(BattleSideEnum.Attacker, 1);
            pool.Capture(key, new GameEquipment());
            Assert.Throws<InvalidOperationException>(() => pool.Build(new[] { new LootBody(key), new LootBody(key) }));
        }

        /// <summary>A new battle cannot reuse the previous scene's snapshots.</summary>
        [Fact]
        public void Clear_PreviousBattle_DropsSnapshots() {
            var pool = new EquipmentBattleLootPool();
            var key = new LootBodyKey(BattleSideEnum.Attacker, 1);
            pool.Capture(key, new GameEquipment());
            pool.Clear();
            Assert.Throws<InvalidOperationException>(() => pool.Build(new[] { new LootBody(key) }));
            Assert.True(pool.Capture(key, new GameEquipment()));
        }
    }
}
