using FlowDesk.App.Services;
namespace FlowDesk.App.Tests;
public sealed class AiWindowAccessTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ElevatedOrUnknownTargetsAreAlwaysRefused(bool? elevated, bool allowed) =>
        Assert.Equal(allowed, AiWindowAccess.CanControlElevation(elevated));
}
