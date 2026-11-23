using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteLaunchRulesTests
{
    [Fact] public void CancelledElevationHasNoMessage() => Assert.Null(PaletteLaunchRules.FailureMessage(1223));
    [Theory] [InlineData(2)] [InlineData(3)]
    public void MissingAppHasItsOwnMessage(int code) => Assert.Equal(PaletteLaunchRules.NotFound, PaletteLaunchRules.FailureMessage(code));
    [Theory] [InlineData(5)] [InlineData(unchecked((int)0x80004005))]
    public void OtherFailuresUseTheGenericMessage(int code) => Assert.Equal(PaletteLaunchRules.Failed, PaletteLaunchRules.FailureMessage(code));
}
