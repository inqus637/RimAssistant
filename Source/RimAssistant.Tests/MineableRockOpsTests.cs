using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class MineableRockOpsTests
    {
        [Theory]
        [InlineData("Sandstone")]
        [InlineData("Granite")]
        [InlineData("UglyRock")]
        public void NormalRock_IsNotMineableOre(string defName)
        {
            // Plain natural rocks have mineable=true, category=Building, but isResourceRock=false and non-ore defName
            bool isOre = MineableRockOps.IsMineableOre(
                mineable: true,
                isBuildingCategory: true,
                isResourceRock: false,
                defName: defName);

            Assert.False(isOre);
        }

        [Theory]
        [InlineData("SteelOre")]
        [InlineData("Ore_Copper")]
        [InlineData("MineableComponent")]
        [InlineData("DeepCore")]
        [InlineData("Sandstone")]
        public void TrueResourceRock_IsMineableOre(string defName)
        {
            // If isResourceRock flag is set, it is mineable ore
            bool isOre = MineableRockOps.IsMineableOre(
                mineable: true,
                isBuildingCategory: true,
                isResourceRock: true,
                defName: defName);

            Assert.True(isOre);
        }

        [Theory]
        [InlineData("SteelOre")]
        [InlineData("Ore_Copper")]
        [InlineData("MineableComponent")]
        [InlineData("DeepCore")]
        public void OreDefNamePattern_IsMineableOre(string defName)
        {
            // Even if isResourceRock is false, known ore defNames match
            bool isOre = MineableRockOps.IsMineableOre(
                mineable: true,
                isBuildingCategory: true,
                isResourceRock: false,
                defName: defName);

            Assert.True(isOre);
        }

        [Theory]
        [InlineData("SteelOre", true, true)]
        [InlineData("Sandstone", false, false)]
        [InlineData("DeepCore", true, false)]
        public void MineableFalse_AlwaysReturnsFalse(string defName, bool isResourceRock, bool isBuilding)
        {
            // If mineable is false, it's not mineable ore
            bool isOre = MineableRockOps.IsMineableOre(
                mineable: false,
                isBuildingCategory: isBuilding,
                isResourceRock: isResourceRock,
                defName: defName);

            Assert.False(isOre);
        }

        [Fact]
        public void NonBuildingCategory_ReturnsFalse()
        {
            bool isOre = MineableRockOps.IsMineableOre(
                mineable: true,
                isBuildingCategory: false,
                isResourceRock: true,
                defName: "SteelOre");

            Assert.False(isOre);
        }
    }
}
