using System.Runtime.InteropServices;

namespace SessionCore;

/// <summary>
/// When the user signed in to the Windows session this process runs in.
///
/// It answers "is this the same desktop as before?", which the boot time does not: signing
/// out ends every terminal without a reboot, and a shutdown with Fast Startup on ends them
/// without the tick count starting over. Windows records the moment once per sign-in and it
/// does not move when the clock is corrected, so two readings either match exactly or come
/// from different sign-ins.
/// </summary>
public static class SignIn
{
    /// <summary>The sign-in time in UTC, or null when Windows will not say.</summary>
    public static DateTime? TimeUtc()
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, CurrentSession, SessionInfoClass, out var buffer, out var bytes))
            return null;
        try
        {
            if (bytes < Marshal.SizeOf<WtsInfo>()) return null;
            var ticks = Marshal.PtrToStructure<WtsInfo>(buffer).LogonTime;
            return ticks > 0 ? DateTime.FromFileTimeUtc(ticks) : null;
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private const int CurrentSession = -1;
    private const int SessionInfoClass = 24;   // WTSSessionInfo

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WtsInfo
    {
        public int State;
        public int SessionId;
        public int IncomingBytes;
        public int OutgoingBytes;
        public int IncomingFrames;
        public int OutgoingFrames;
        public int IncomingCompressedBytes;
        public int OutgoingCompressedBytes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string WinStationName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 17)] public string Domain;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 21)] public string UserName;
        public long ConnectTime;
        public long DisconnectTime;
        public long LastInputTime;
        public long LogonTime;
        public long CurrentTime;
    }

    [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(
        IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);
}
