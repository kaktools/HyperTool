namespace HyperTool.Services;

public static class WorkspaceSeason
{
    public static bool IsChristmas(DateTime localDate) => localDate.Month == 12 || localDate is { Month: 1, Day: <= 13 };
}

public static class SplashTiming
{
    public const int ExitMilliseconds = 1650;

    // The animation must never depend on an unavailable host or update server.
    public static async Task WaitForStartupAsync(Task initialData)
    {
        var limit = Task.Delay(4200);
        await Task.Delay(2300);
        await Task.WhenAny(initialData, limit);
    }
}
