/// <summary>
/// .NET runs this before a program that was started with DOTNET_STARTUP_HOOKS, and finds it by this exact name.
/// It turns a second copy of the test program into one that only waits, until the test stops it.
/// </summary>
internal static class StartupHook
{
    public const string Ready = "ready";

    public static void Initialize()
    {
        Console.WriteLine(Ready);
        Thread.Sleep(TimeSpan.FromMinutes(1)); // it ends by itself if the test could not stop it
        Environment.Exit(0);
    }
}
