using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using static ThixShot.Tests.UiLoop;

namespace ThixShot.Tests;

/// <summary>
/// What the UI tests stand on: the pump that lets the app go on (<see cref="UiLoop"/>) and the end of a test's app (<see cref="TestProfile"/>), after
/// which the next test finds a sound one.
/// </summary>
public sealed class UiLoopTests
{
    [AvaloniaFact]
    public void A_timer_fires_while_nothing_else_happens_on_the_UI_thread()
    {
        var window = new Window { Width = 300, Height = 200, Content = new TextBlock { Text = "ThixShot" } };
        window.Show();
        Settle(window, waitLonger: true); // drawn; nothing is left to do
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => ticks++;
        timer.Start();

        WaitUntil(window, () => ticks >= 2);

        timer.Stop();
        window.Close();
        Assert.True(ticks >= 2, $"{ticks} ticks");
    }

    [Fact]
    public async Task Work_that_fails_after_a_UI_test_leaves_the_next_one_a_sound_app()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(TestProfile).Assembly);
        await session.Dispatch(() =>
        {
            new Window { Content = new TextBlock { Text = "first" } }.Show();
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("late"), DispatcherPriority.Background);
        }, CancellationToken.None);

        // its fonts are there ("The given key 'fonts:SystemFonts' was not present") …
        await session.Dispatch(() => new Window { Content = new TextBlock { Text = "second" } }.Show(), CancellationToken.None);

        // … and an await comes back to its dispatcher (it waited forever for the one of the first)
        var isBack = session.Dispatch(async () =>
        {
            await Task.Delay(1);
            return Dispatcher.UIThread.CheckAccess();
        }, CancellationToken.None);
        Assert.True(await isBack.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task Work_that_asks_for_the_UI_thread_while_an_app_is_set_up_leaves_it_its_loop()
    {
        var session = HeadlessUnitTestSession.StartNew(typeof(DisturbedApp));
        try
        {
            var (fired, isDrawn) = await session.Dispatch(() =>
            {
                var window = new Window { Width = 300, Height = 200, Content = new TextBlock { Text = "disturbed" } };
                window.Show();
                var ticks = 0;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (_, _) => ticks++;
                timer.Start();
                WaitUntil(window, () => ticks > 0 && window.GetLastRenderedFrame() is not null);
                timer.Stop();
                var picture = window.GetLastRenderedFrame();
                window.Close();
                return (ticks, picture is not null);
            }, CancellationToken.None);
            Assert.True(fired > 0, "no timer fired");
            Assert.True(isDrawn, "nothing was drawn");
        }
        finally
        {
            await Task.Run(session.Dispose); // on its own thread it would wait for itself
        }
    }

    /// <summary>The app of the tests, but something in the background asks for the UI thread before it has a platform.</summary>
    private static class DisturbedApp
    {
        public static AppBuilder BuildAvaloniaApp()
        {
            var builder = TestProfile.BuildAvaloniaApp();
            var skia = builder.RenderingSubsystemInitializer!;
            return builder.UseRenderingSubsystem(() =>
            {
                Task.Run(() => Dispatcher.UIThread.Post(() => { })).Wait();
                skia();
            });
        }
    }
}
