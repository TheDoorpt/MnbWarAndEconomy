using System;
using System.Collections.Generic;
using WarAndEconomy.Equipment.Individual;
using Xunit;

namespace WarAndEconomy.Tests {
    /// <summary>Checks the pure basket precheck and post-call reconciliation of confirmed recruitment.</summary>
    public class RecruitmentReconciliationTests {
        /// <summary>An empty basket stays on the vanilla path.</summary>
        [Fact]
        public void PrecheckCart_EmptyCart_IsNormal() {
            Assert.Equal(RecruitmentPrecheckResult.Normal, RecruitmentReconciliation.PrecheckCart(
                new List<RecruitmentCartEntry>(), Source, Target));
        }

        /// <summary>A basket of only tracked recruits is observed.</summary>
        [Fact]
        public void PrecheckCart_OnlyRecruits_IsTrack() {
            Assert.Equal(RecruitmentPrecheckResult.Track, RecruitmentReconciliation.PrecheckCart(
                new List<RecruitmentCartEntry> {
                    new RecruitmentCartEntry(Source, 20),
                    new RecruitmentCartEntry(Source, 20),
                }, Source, Target));
        }

        /// <summary>A ready target troop in the basket rejects the whole cart.</summary>
        [Fact]
        public void PrecheckCart_TargetTroopPresent_RejectsWholeCart() {
            Assert.Equal(RecruitmentPrecheckResult.RejectCart, RecruitmentReconciliation.PrecheckCart(
                new List<RecruitmentCartEntry> {
                    new RecruitmentCartEntry(Source, 20),
                    new RecruitmentCartEntry(Target, 40),
                }, Source, Target));
            Assert.Equal(RecruitmentPrecheckResult.RejectCart, RecruitmentReconciliation.PrecheckCart(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry(Target, 40) }, Source, Target));
        }

        /// <summary>Unrelated troop types stay on the vanilla path without records.</summary>
        [Fact]
        public void PrecheckCart_OnlyUnrelatedTypes_IsNormal() {
            Assert.Equal(RecruitmentPrecheckResult.Normal, RecruitmentReconciliation.PrecheckCart(
                new List<RecruitmentCartEntry> { new RecruitmentCartEntry("imperial_archer", 30) }, Source, Target));
        }

        /// <summary>A matching basket commits exactly its recruit count with one payment.</summary>
        [Fact]
        public void TryReconcile_MatchingBasket_CommitsRecruitCount() {
            var cart = new List<RecruitmentCartEntry> {
                new RecruitmentCartEntry(Source, 20),
                new RecruitmentCartEntry(Source, 25),
                new RecruitmentCartEntry("imperial_archer", 30),
            };
            var before = Counts((Source, 3, 0), (Target, 1, 0));
            var after = Counts((Source, 5, 0), (Target, 1, 0));
            Assert.True(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 1000 - 75, out int count, out string mismatch));
            Assert.Equal(2, count);
            Assert.Equal("", mismatch);
        }

        /// <summary>A wrong recruit delta is a mismatch, never a silent partial commit.</summary>
        [Fact]
        public void TryReconcile_WrongRecruitCount_Mismatches() {
            var cart = new List<RecruitmentCartEntry> { new RecruitmentCartEntry(Source, 20) };
            var before = Counts((Source, 3, 0), (Target, 0, 0));
            var after = Counts((Source, 5, 0), (Target, 0, 0));
            Assert.False(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 980, out _, out string mismatch));
            Assert.Contains("RecruitCountMismatch", mismatch);
        }

        /// <summary>A wounded change during the call is a mismatch.</summary>
        [Fact]
        public void TryReconcile_WoundedChanged_Mismatches() {
            var cart = new List<RecruitmentCartEntry> { new RecruitmentCartEntry(Source, 20) };
            var before = Counts((Source, 3, 0), (Target, 0, 0));
            var after = Counts((Source, 4, 1), (Target, 0, 0));
            Assert.False(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 980, out _, out string mismatch));
            Assert.Contains("RecruitWoundedChanged", mismatch);
        }

        /// <summary>A target-troop addition during the call is a mismatch.</summary>
        [Fact]
        public void TryReconcile_TargetTroopAdded_Mismatches() {
            var cart = new List<RecruitmentCartEntry> { new RecruitmentCartEntry(Source, 20) };
            var before = Counts((Source, 3, 0), (Target, 0, 0));
            var after = Counts((Source, 4, 0), (Target, 1, 0));
            Assert.False(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 980, out _, out string mismatch));
            Assert.Contains("TargetTroopChanged", mismatch);
        }

        /// <summary>A payment different from the full basket cost is a mismatch.</summary>
        [Fact]
        public void TryReconcile_GoldDiffers_Mismatches() {
            var cart = new List<RecruitmentCartEntry> {
                new RecruitmentCartEntry(Source, 20),
                new RecruitmentCartEntry("imperial_archer", 30),
            };
            var before = Counts((Source, 3, 0), (Target, 0, 0));
            var after = Counts((Source, 4, 0), (Target, 0, 0));
            Assert.False(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 980, out _, out string mismatch));
            Assert.Contains("GoldMismatch", mismatch);
            Assert.True(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 950, out int count, out _));
            Assert.Equal(1, count);
        }

        /// <summary>An untouched world with a free basket commits zero records.</summary>
        [Fact]
        public void TryReconcile_FreeZeroCostBasket_CommitsZero() {
            var cart = new List<RecruitmentCartEntry> { new RecruitmentCartEntry(Source, 0) };
            var before = Counts((Source, 3, 0), (Target, 0, 0));
            var after = Counts((Source, 4, 0), (Target, 0, 0));
            Assert.True(RecruitmentReconciliation.TryReconcile(cart, Source, Target, before, after,
                1000, 1000, out int count, out _));
            Assert.Equal(1, count);
        }

        /// <summary>A null snapshot is refused instead of inventing a result.</summary>
        [Fact]
        public void TryReconcile_NullSnapshot_Mismatches() {
            Assert.False(RecruitmentReconciliation.TryReconcile(null, Source, Target,
                Counts((Source, 0, 0), (Target, 0, 0)), Counts((Source, 0, 0), (Target, 0, 0)),
                0, 0, out _, out string mismatch));
            Assert.Equal("NullSnapshot", mismatch);
        }

        /// <summary>Builds the per-type count dictionary used by the tests.</summary>
        private static Dictionary<string, RecruitmentRosterCount> Counts(
            (string TroopId, int Total, int Wounded) source, (string TroopId, int Total, int Wounded) target) {
            var counts = new Dictionary<string, RecruitmentRosterCount>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(source.TroopId)) {
                counts[source.TroopId] = new RecruitmentRosterCount(source.Total, source.Wounded);
            }
            if (!string.IsNullOrEmpty(target.TroopId)) {
                counts[target.TroopId] = new RecruitmentRosterCount(target.Total, target.Wounded);
            }
            return counts;
        }

        /// <summary>The tracked source troop ID of the test branch.</summary>
        private const string Source = FirstChainProfile.SourceTroopId;

        /// <summary>The tracked target troop ID of the test branch.</summary>
        private const string Target = FirstChainProfile.TargetTroopId;
    }
}
