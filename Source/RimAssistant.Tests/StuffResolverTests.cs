using RimAssistant.Tools;
using Xunit;

namespace RimAssistant.Tests
{
    public class StuffResolverTests
    {
        [Fact]
        public void MadeFromStuffTrue_ReturnsRequestedStuff_NoWarning()
        {
            var (stuff, warning) = StuffResolver.Resolve("Wall", true, "WoodLog");
            Assert.Equal("WoodLog", stuff);
            Assert.Null(warning);
        }

        [Fact]
        public void MadeFromStuffFalse_ReturnsNullStuff_WithWarning()
        {
            var (stuff, warning) = StuffResolver.Resolve("Bedroll", false, "Cloth");
            Assert.Null(stuff);
            Assert.Equal("stuff_ignored: Bedroll is not madeFromStuff", warning);
        }

        [Fact]
        public void RequestedNull_ReturnsNullStuff_NoWarning()
        {
            var (stuff, warning) = StuffResolver.Resolve("Bedroll", false, null);
            Assert.Null(stuff);
            Assert.Null(warning);
        }

        [Fact]
        public void RequestedWhitespace_ReturnsNullStuff_NoWarning()
        {
            var (stuff, warning) = StuffResolver.Resolve("Bedroll", false, "   ");
            Assert.Null(stuff);
            Assert.Null(warning);
        }
    }
}
