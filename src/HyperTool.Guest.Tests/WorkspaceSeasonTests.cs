using HyperTool.Services;
using Xunit;

namespace HyperTool.Guest.Tests;

public sealed class WorkspaceSeasonTests
{
    [Theory]
    [InlineData(2026, 11, 30, 23, false)]
    [InlineData(2026, 12, 1, 0, true)]
    [InlineData(2026, 12, 24, 18, true)]
    [InlineData(2026, 12, 27, 23, true)]
    [InlineData(2026, 12, 28, 0, true)]
    [InlineData(2026, 12, 31, 23, true)]
    [InlineData(2027, 1, 1, 0, true)]
    [InlineData(2027, 1, 13, 23, true)]
    [InlineData(2027, 1, 14, 0, false)]
    [InlineData(2027, 2, 1, 0, false)]
    [InlineData(2028, 1, 13, 23, true)]
    [InlineData(2027, 12, 1, 0, true)]
    [InlineData(2028, 12, 27, 12, true)]
    public void ChristmasFollowsLocalCalendarEveryYear(int year, int month, int day, int hour, bool expected) =>
        Assert.Equal(expected, WorkspaceSeason.IsChristmas(new DateTime(year, month, day, hour, 59, 59, DateTimeKind.Local)));
}
