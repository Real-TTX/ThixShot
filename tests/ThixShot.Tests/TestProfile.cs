using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using SkiaSharp;

[assembly: AvaloniaTestApplication(typeof(ThixShot.Tests.TestProfile))]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace ThixShot.Tests;

public static class TestProfile
{
    /// <summary>
    /// The real app rendered headless with Skia. Avalonia.Headless makes one per test and takes it down after it: the fonts first, then what still waits on the
    /// dispatcher. An error of that late work ended the take-down halfway, and every UI test after it got the disposed fonts ("fonts:SystemFonts") or waited
    /// forever for a dispatcher that runs nothing any more. So such an error ends there; while the test runs it comes out of the pump and fails it, as ever.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).WithLoop()
        .AfterPlatformServicesSetup(_ => SynchronizationContext.SetSynchronizationContext(null)) // never the one of a test before
        .AfterSetup(_ => Dispatcher.UIThread.UnhandledException += (_, args) => args.Handled |= !args.Dispatcher.SupportsRunLoops); // taken down: it has no loop any more

    /// <summary>
    /// What a test before left running in the background may ask for the UI thread just while Avalonia sets up the next app. Until that one has a platform, the
    /// answer is a dispatcher without a loop, and the whole test has it: no timer fires, and what waits fails (PlatformNotSupportedException). So a platform on
    /// such a dispatcher is thrown away, with all that already held on to it, and set up anew.
    /// </summary>
    private static AppBuilder WithLoop(this AppBuilder builder)
    {
        var setUp = builder.WindowingSubsystemInitializer!;
        return builder.UseWindowingSubsystem(() =>
        {
            for (var attempt = 0; attempt < 100; attempt++) // the second one does it, unless something asks without a break
            {
                var scope = EnterScope(null);
                setUp();
                if (Dispatcher.UIThread.SupportsRunLoops)
                {
                    return;
                }

                scope.Dispose();
                ResetBeforeUnitTests(null);
            }

            throw new InvalidOperationException("Something asks for the UI thread without a break while the app of a test is set up");
        }, builder.WindowingSubsystemName!);
    }

    // Avalonia.Headless does the same before every test; there is no public way to it.
    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod)]
    private static extern IDisposable EnterScope(AvaloniaLocator? locator);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod)]
    private static extern void ResetBeforeUnitTests(Dispatcher? dispatcher);

    [ModuleInitializer]
    internal static void IsolateUserData()
    {
        var folder = Directory.CreateTempSubdirectory("ThixShot-tests-");
        AppContext.SetData("ThixShot.MediaDirectory", Path.Combine(folder.FullName, "Media"));
        AppContext.SetData("ThixShot.IntegrationDirectory", Path.Combine(folder.FullName, "Integration"));
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { folder.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        };
    }

    internal static MemoryStream TestImage()
    {
        using var pixels = new SKBitmap(64, 32);
        pixels.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(pixels);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(png.ToArray());
    }
}
