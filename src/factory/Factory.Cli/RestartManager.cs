using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Factory.Cli;

/// <summary>
/// Which processes hold a folder's top-level <c>.dll</c> and <c>.exe</c> files, from Windows' Restart Manager (contract,
/// "Host", Publishing): <c>host publish</c> names them when the app folder will not move, since <c>host stop</c> does not
/// see a child an old copy left behind. Anywhere else, or when Windows will not say, it names none.
/// </summary>
public static class RestartManager
{
    private const int MoreData = 234;

    public static IReadOnlyList<string> Holders(string folder)
    {
        if (!OperatingSystem.IsWindows() || !Directory.Exists(folder)) return [];
        string[] files = [.. Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))];
        if (files.Length == 0) return [];
        try
        {
            if (RmStartSession(out var session, 0, Guid.NewGuid().ToString("N")) != 0) return [];
            try
            {
                if (RmRegisterResources(session, (uint)files.Length, files, 0, null, 0, null) != 0) return [];
                uint count = 0, reasons = 0;
                var rc = RmGetList(session, out var needed, ref count, null, ref reasons);
                if (rc != MoreData || needed == 0) return [];
                var info = new RmProcessInfo[needed];
                count = needed;
                if (RmGetList(session, out _, ref count, info, ref reasons) != 0) return [];
                return [.. info.Take((int)count).Select(Describe)];
            }
            finally { RmEndSession(session); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return []; }
    }

    private static string Describe(RmProcessInfo p)
    {
        var name = p.AppName;
        try { name = Process.GetProcessById(p.Process.ProcessId).ProcessName + ".exe"; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        var started = DateTime.FromFileTime(p.Process.StartTime).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        return $"PID {p.Process.ProcessId} ({name}, started {started})";
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, string key);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint files, string[] names, uint processes, RmUniqueProcess[]? ids, uint services, string[]? serviceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RmProcessInfo[]? info, ref uint rebootReasons);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
}
