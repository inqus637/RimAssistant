using System;
using RimAssistant.Core;
using Xunit;

namespace RimAssistant.Tests
{
    public class RequestAdmissionTests
    {
        [Fact]
        public void MaxConcurrentRequests_Equals_15()
        {
            Assert.Equal(15, RequestAdmission.MaxConcurrentRequests);
        }

        [Theory]
        [InlineData(0, 15)]
        [InlineData(1, 15)]
        [InlineData(7, 15)]
        [InlineData(14, 15)]
        public void ShouldAdmit_WithinLimit_ReturnsTrue(int inFlight, int maxConcurrent)
        {
            bool admitted = RequestAdmission.ShouldAdmit(inFlight, maxConcurrent);
            Assert.True(admitted);
        }

        [Theory]
        [InlineData(15, 15)]
        [InlineData(16, 15)]
        [InlineData(100, 15)]
        [InlineData(5, 5)]
        public void ShouldAdmit_AtOrAboveLimit_ReturnsFalse(int inFlight, int maxConcurrent)
        {
            bool admitted = RequestAdmission.ShouldAdmit(inFlight, maxConcurrent);
            Assert.False(admitted);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(5, 0)]
        [InlineData(0, -1)]
        [InlineData(5, -10)]
        public void ShouldAdmit_MaxConcurrentZeroOrNegative_ReturnsFalse(int inFlight, int maxConcurrent)
        {
            bool admitted = RequestAdmission.ShouldAdmit(inFlight, maxConcurrent);
            Assert.False(admitted);
        }

        [Theory]
        [InlineData(-1, 15)]
        [InlineData(-5, 15)]
        public void ShouldAdmit_NegativeInFlight_ReturnsFalse(int inFlight, int maxConcurrent)
        {
            bool admitted = RequestAdmission.ShouldAdmit(inFlight, maxConcurrent);
            Assert.False(admitted);
        }
    }
}
