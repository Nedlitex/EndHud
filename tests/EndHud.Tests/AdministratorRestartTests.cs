using System.ComponentModel;
using System.Diagnostics;
using Xunit;

namespace EndHud.Tests;

/// <summary>Issue 8: EndHud restarted as administrator, when the player asks; a "no" at Windows' prompt leaves it running.</summary>
public class AdministratorRestartTests
{
    [Fact]
    public void It_asks_Windows_for_administrator_and_tells_the_new_copy_to_wait()
    {
        ProcessStartInfo? started = null;
        Assert.True(AdministratorRestart.Start(info => { started = info; return true; }, @"C:\apps\EndHud.exe"));

        Assert.Equal(@"C:\apps\EndHud.exe", started!.FileName);
        Assert.Equal("runas", started.Verb);
        Assert.True(started.UseShellExecute);
        Assert.Equal([AdministratorRestart.Flag], started.ArgumentList);
    }

    [Fact]
    public void Answering_no_at_the_prompt_keeps_this_copy_running() =>
        Assert.False(AdministratorRestart.Start(_ => throw new Win32Exception(1223), @"C:\apps\EndHud.exe"));

    [Fact]
    public void With_no_path_to_itself_nothing_is_started()
    {
        bool called = false;
        Assert.False(AdministratorRestart.Start(_ => called = true, null));
        Assert.False(called);
    }
}
