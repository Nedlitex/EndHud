using System.ComponentModel;
using System.Diagnostics;

namespace EndHud;

/// <summary>
/// Starts EndHud again as administrator, only when the player asks for it after Windows refused the border-free
/// copy of the game window (<see cref="PartyMonitor.WindowCopyNeedsAdministrator"/>). EndHud never elevates by itself.
/// </summary>
internal static class AdministratorRestart
{
    /// <summary>Tells the new copy to wait for this one to exit instead of closing as a second copy.</summary>
    public const string Flag = "--restarted-as-administrator";

    /// <returns>True once the new copy has started: this one should exit. False: this one keeps running (the reason is logged).</returns>
    internal static bool Start(Func<ProcessStartInfo, bool> start, string? exe)
    {
        if (exe is null)
        {
            DiagnosticLog.Warn("restart as administrator: EndHud's own path is unknown");
            return false;
        }
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            info.ArgumentList.Add(Flag);
            if (start(info))
            {
                DiagnosticLog.Info("restarting as administrator");
                return true;
            }
            DiagnosticLog.Warn("restart as administrator: no process was started");
        }
        catch (Win32Exception ex)
        {
            // 1223: the player answered no to Windows' prompt.
            DiagnosticLog.Warn($"restart as administrator: not started (error {ex.NativeErrorCode})");
        }
        return false;
    }
}
