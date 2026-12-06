using System;
using System.Collections.Generic;
using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class HuntingReadinessOpsTests
    {
        [Fact]
        public void IsReady_ZeroColonists_ReturnsFalse()
        {
            Assert.False(HuntingReadinessOps.IsReady(colonistCount: 0, withWeapon: 0));
            Assert.False(HuntingReadinessOps.IsReady(colonistCount: 0, withWeapon: 1));
        }

        [Fact]
        public void IsReady_AllWithoutWeapon_ReturnsFalse()
        {
            Assert.False(HuntingReadinessOps.IsReady(colonistCount: 3, withWeapon: 0));
        }

        [Fact]
        public void IsReady_AllWithWeapon_ReturnsTrue()
        {
            Assert.True(HuntingReadinessOps.IsReady(colonistCount: 3, withWeapon: 3));
        }

        [Fact]
        public void IsReady_MixedColonists_ReturnsTrueAndCountsAccurately()
        {
            var weapons = new List<bool> { false, true, false, true, false };
            int withWeapon = HuntingReadinessOps.CountWithWeapon(weapons);
            int colonistCount = weapons.Count;

            Assert.Equal(2, withWeapon);
            Assert.True(HuntingReadinessOps.IsReady(colonistCount, withWeapon));
        }

        [Fact]
        public void CountWithWeapon_Null_ReturnsZero()
        {
            Assert.Equal(0, HuntingReadinessOps.CountWithWeapon(null));
        }

        [Fact]
        public void NotReadyNote_MatchesContractVerbatim()
        {
            Assert.Equal(
                "no colonist has a hunting weapon; hunting designations will not start; consider harvest/growing zones or a butcher bill on existing corpses",
                HuntingReadinessOps.NotReadyNote);
        }

        [Fact]
        public void ReadyNote_ProducesExpectedFormat()
        {
            Assert.Equal("2 colonists can hunt", HuntingReadinessOps.ReadyNote(2));
        }
    }
}
