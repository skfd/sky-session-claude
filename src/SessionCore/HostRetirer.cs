namespace SessionCore;

/// <summary>
/// Takes a standby host down for good, and the tab it was in with it.
///
/// The first half of <see cref="HostRestarter"/>, then the tab's <c>exit 0</c> instead of a
/// relaunch: the shell is read before anything else, because the walk up the tree runs
/// through the host's own process; the host gets the exit gesture, never a kill; and the
/// shell is told to leave only when it is one standby opened to run a host — a hand-opened
/// terminal somebody typed <c>claude rc</c> into is theirs, and keeps its prompt.
///
/// Safety is the caller's to decide (see <see cref="HostRetirePolicy"/>), with one exception
/// it does here because only here is it current: <paramref name="stillSafe"/> is asked again
/// immediately before the gesture, since the phone can start a conversation on the host in
/// the minutes between the look that chose it and this.
/// </summary>
public static class HostRetirer
{
    public static async Task<CloseResult> RetireAsync(RemoteControlHost host, Func<bool> stillSafe)
    {
        if (RemoteControlHosts.NameOf(host.Pid) is null)
            return CloseResult.Fail("it has already gone");

        if (!await Task.Run(stillSafe))
            return CloseResult.Fail("it picked up a conversation since the last look");

        var shell = LiveSessions.ShellFor(host.Pid);
        var ours = shell is { } pid && HostShells.HostCommandIn(ProcessCommandLine.Of(pid)) is not null;

        if (await SessionCloser.QuitAsync(host.Pid) is { } why) return CloseResult.Fail(why);

        if (!ours) return CloseResult.Done("retired; its terminal was not standby's, so it stays open");

        await Task.Delay(600);   // let the shell finish repainting its prompt

        // `exit 0`, as StandbyLauncher closes a dead tab: Windows Terminal closes a tab on its
        // own only when the shell leaves cleanly.
        return await Task.Run(() => ConsoleInput.SendLine(shell!.Value, "exit 0"))
            ? CloseResult.Done("retired, and its tab closed")
            : CloseResult.Done("retired; its tab would not close, and the keeper will try again");
    }
}
