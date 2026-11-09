using OutOfScale.SceneMerge;
using Xunit;

namespace SceneMerge.Tests
{
    public class DoorNameTests
    {
        [Theory]
        [InlineData("Door")]
        [InlineData("door")]
        [InlineData("Door (2)")]
        [InlineData("Door3")]
        [InlineData("Door_Left")]
        [InlineData("Gate")]
        [InlineData("Gate (1)")]
        [InlineData("HATCH")]
        public void CountsAsDoor(string name)
        {
            Assert.True(DoorName.IsDoor(name));
        }

        [Theory]
        [InlineData("Wardrobe_BlocksDoor")]
        [InlineData("Fake Door")]
        [InlineData("Doorwall")]
        [InlineData("Gateway")]
        [InlineData("Wall")]
        [InlineData("")]
        [InlineData(null)]
        public void DoesNotCountAsDoor(string name)
        {
            Assert.False(DoorName.IsDoor(name));
        }
    }
}
