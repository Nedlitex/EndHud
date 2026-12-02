using System.Drawing;
using System.IO;
using EndHud.Vision.Inn;
using Xunit;
using static EndHud.Tests.InnTestKit;

namespace EndHud.Tests;

/// <summary>
/// Windows 10 (issue 8): window capture draws a yellow border round the game there, so the real
/// reading loop copies the game window directly instead (WindowPrint). A stand-in game window
/// showing the inn's menu is read that way, and no window capture is ever started. Shows a window
/// for a few seconds.
/// </summary>
[Trait("Category", "Desktop")] // needs an interactive desktop: runs locally, not on CI runners
[Collection(WpfCollection.Name)]
public class WindowPrintReadingTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "inn", "menu-dishes.jpg");

    [Fact]
    public async Task Where_the_border_cant_be_hidden_the_game_is_read_from_a_direct_copy_with_no_window_capture()
    {
        var text = InnText.TryCreate()
            ?? throw new InvalidOperationException("The inn tests need the Simplified Chinese OCR language (Windows Settings > Language).");
        var screens = new InnScreens(text, await InnPictures.LoadAsync(Folder, Inn), Inn, Library);
        using var window = WindowedGameCaptureTests.BorderedGameWindow.Show(Fixture, new Size(1920, 1080));
        using var monitor = new PartyMonitor(TimeSpan.FromMilliseconds(250))
        {
            InnFrames = new InnFrameReader(screens),
            ReadSquad = false,
            CopyWindowDirectly = true,
        };

        var menuRead = new SemaphoreSlim(0);
        monitor.InnUpdated += r =>
        {
            if (r is { Screen: InnScreenKind.Menu, Fresh: true }) menuRead.Release();
        };
        monitor.SetTarget(window.Handle, true);
        monitor.StartReading();

        Assert.True(await menuRead.WaitAsync(TimeSpan.FromSeconds(20)), $"the menu screen was never read from the direct copy: {monitor.Describe()}");
        Assert.True(monitor.CapturesStarted == 0, $"window captures started: {monitor.CapturesStarted}; {monitor.Describe()}");
        Assert.Matches(@"from window print, .*; window print: picture seen, mean copy \d+ ms$", monitor.Describe());
    }

    /// <summary>The offer to restart as administrator (issue 8): only for a refused copy, only when it would help, once.</summary>
    [Theory]
    [InlineData(5, false, 1)] // the game is elevated and EndHud isn't
    [InlineData(5, true, 0)] // already administrator: restarting wouldn't help
    [InlineData(1400, false, 0)] // refused for another reason
    public async Task Restarting_as_administrator_is_offered_only_when_access_was_denied_to_a_normal_EndHud(int error, bool administrator, int offers)
    {
        using var window = WindowedGameCaptureTests.BorderedGameWindow.Show(Fixture, new Size(1920, 1080));
        using var monitor = new PartyMonitor(TimeSpan.FromMilliseconds(100))
        {
            ReadSquad = false,
            CopyWindowDirectly = true,
            RunsAsAdministrator = administrator,
            CopyWindow = _ => throw new EndHud.Vision.Capture.WindowCopyFailedException(error),
        };
        int offered = 0;
        monitor.WindowCopyNeedsAdministrator += () => Interlocked.Increment(ref offered);
        monitor.SetTarget(window.Handle, true);
        monitor.StartReading();

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (monitor.CapturesStarted < 2 && DateTime.UtcNow < deadline) await Task.Delay(50); // the fallback has run on
        Assert.True(monitor.CapturesStarted > 0, $"window capture never took over: {monitor.Describe()}");
        Assert.Equal(offers, Volatile.Read(ref offered));
    }
}
