namespace Mochi.Core.Tests;

public class CoreSanityTests
{
    [Fact]
    public void CoreAssemblyLoads()
    {
        Assert.NotNull(typeof(CoreMarker).Assembly);
    }
}
