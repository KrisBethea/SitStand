using Avalonia;
using Avalonia.Headless;

namespace SitStand.App.Tests;

/// <summary>Runs test code on an Avalonia UI thread with the app's real theme and fonts, drawing into memory.</summary>
internal static class Headless
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(Entry));

    public static Task Run(Func<Task> test) => Session.Dispatch(async () => { await test(); return true; }, CancellationToken.None);

    public static Task Run(Action test) => Session.Dispatch(test, CancellationToken.None);

    private static class Entry
    {
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
