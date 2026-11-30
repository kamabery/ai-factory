using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.ServiceProcess;
using Factory.Cli.Abstractions;
using Factory.Core;
using Factory.Core.Abstractions;

namespace Factory.Cli;

/// <summary>
/// <see cref="IServiceControl"/> on Windows: <see cref="ServiceController"/> to start, stop and read the state; the
/// service control manager's CreateService, so the password never appears on a command line; LSA for the log-on-as-a-
/// service right; and <c>sc.exe</c> (no secret) for the restart-on-failure actions, the ACL and the delete.
/// </summary>
public sealed class WindowsServiceControl(IProcessRunner processes) : IServiceControl
{
    private const string Sc = "sc.exe";

    public bool Supported => OperatingSystem.IsWindows();

    public bool IsElevated => OperatingSystem.IsWindows() && Elevated();

    public string Account => OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().Name : Environment.UserName;

    public ServiceState State(string name)
    {
        if (!OperatingSystem.IsWindows()) return ServiceState.NotInstalled;
        using var sc = new ServiceController(name);
        try
        {
            return sc.Status switch
            {
                ServiceControllerStatus.Running => ServiceState.Running,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => ServiceState.StartPending,
                ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => ServiceState.StopPending,
                _ => ServiceState.Stopped,
            };
        }
        catch (InvalidOperationException) { return ServiceState.NotInstalled; }
    }

    public void Start(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sc = new ServiceController(name);
        try { sc.Start(); }
        catch (InvalidOperationException e) { throw new FactoryException($"host start refused: {Inner(e)}"); }
    }

    public void Stop(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var sc = new ServiceController(name);
        try { sc.Stop(); }
        catch (InvalidOperationException e) { throw new FactoryException($"host stop refused: {Inner(e)}"); }
    }

    public bool CheckPassword(string account, string password)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var (domain, user) = Split(account);
        if (LogonUser(user, domain, password, LogonNetwork, ProviderDefault, out var token))
        {
            CloseHandle(token);
            return true;
        }
        // Only a wrong user or password is a "no"; anything else (a logon type the policy denies) is left to the service.
        return Marshal.GetLastWin32Error() != ErrorLogonFailure;
    }

    public void Create(string name, string displayName, string command, string account, string password)
    {
        if (!OperatingSystem.IsWindows()) throw new FactoryException("host refused: the factory host is a Windows service; Linux is a follow-up");
        var sid = (SecurityIdentifier)new NTAccount(account).Translate(typeof(SecurityIdentifier));
        GrantLogonAsService(sid);

        var scm = OpenSCManager(null, null, ScManagerCreateService);
        if (scm == IntPtr.Zero) throw Win32("open the service control manager");
        try
        {
            var svc = CreateService(scm, name, displayName, ServiceAllAccess, ServiceWin32OwnProcess, ServiceAutoStart, ServiceErrorNormal,
                command, null, IntPtr.Zero, null, account, password);
            if (svc == IntPtr.Zero) throw Win32($"create the {name} service");
            CloseServiceHandle(svc);
        }
        finally { CloseServiceHandle(scm); }

        Sc_("description", name, "The local AI factory board (factory host; docs/SELF-HOST.md)");
        Sc_("failure", name, "reset=", "86400", "actions=", "restart/60000/restart/60000//");
        var sddl = Sc_("sdshow", name).Trim();
        Sc_("sdset", name, WithStartStop(sddl, sid.Value));
    }

    public void Delete(string name) => Sc_("delete", name);

    /// <summary>The service's DACL plus an ACE letting <paramref name="sid"/> query, start and stop it.</summary>
    public static string WithStartStop(string sddl, string sid)
    {
        var ace = $"(A;;CCLCSWRPWPDTLOCRRC;;;{sid})";
        var at = sddl.IndexOf("S:", StringComparison.Ordinal);
        return at < 0 ? sddl + ace : sddl[..at] + ace + sddl[at..];
    }

    private string Sc_(params string[] args)
    {
        var r = processes.Run(Sc, args, "");
        if (r.ExitCode != 0)
            throw new FactoryException($"host refused: sc {args[0]} failed (exit {r.ExitCode}): {(r.StdOut + r.StdErr).Trim().ReplaceLineEndings(" ")}");
        return r.StdOut;
    }

    private static (string? Domain, string User) Split(string account)
    {
        var at = account.IndexOf('\\');
        return at < 0 ? (".", account) : (account[..at], account[(at + 1)..]);
    }

    private static string Inner(Exception e) => (e.InnerException ?? e).Message;

    private static FactoryException Win32(string what) =>
        new($"host install refused: could not {what}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");

    [SupportedOSPlatform("windows")]
    private static bool Elevated() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    [SupportedOSPlatform("windows")]
    private static void GrantLogonAsService(SecurityIdentifier sid)
    {
        var attributes = new LsaObjectAttributes { Length = Marshal.SizeOf<LsaObjectAttributes>() };
        var status = LsaOpenPolicy(IntPtr.Zero, ref attributes, PolicyCreateAccount | PolicyLookupNames, out var policy);
        if (status != 0) throw new FactoryException($"host install refused: could not open the local security policy: {LsaError(status)}");
        try
        {
            var bytes = new byte[sid.BinaryLength];
            sid.GetBinaryForm(bytes, 0);
            const string right = "SeServiceLogonRight";
            var rights = new[] { new LsaUnicodeString { Length = (ushort)(right.Length * 2), MaximumLength = (ushort)((right.Length + 1) * 2), Buffer = right } };
            status = LsaAddAccountRights(policy, bytes, rights, 1);
            if (status != 0) throw new FactoryException($"host install refused: could not grant {right}: {LsaError(status)}");
        }
        finally { LsaClose(policy); }
    }

    private static string LsaError(uint status) => new Win32Exception((int)LsaNtStatusToWinError(status)).Message;

    private const int LogonNetwork = 3, ProviderDefault = 0, ErrorLogonFailure = 1326;
    private const uint ScManagerCreateService = 0x0002, ServiceAllAccess = 0xF01FF, ServiceWin32OwnProcess = 0x10, ServiceAutoStart = 2, ServiceErrorNormal = 1;
    private const uint PolicyCreateAccount = 0x10, PolicyLookupNames = 0x800;

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LsaUnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        [MarshalAs(UnmanagedType.LPWStr)] public string Buffer;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "LogonUserW")]
    private static extern bool LogonUser(string user, string? domain, string password, int logonType, int provider, out IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "OpenSCManagerW")]
    private static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateServiceW")]
    private static extern IntPtr CreateService(IntPtr scm, string name, string displayName, uint access, uint type, uint start, uint error,
        string binaryPath, string? loadOrderGroup, IntPtr tagId, string? dependencies, string account, string password);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(IntPtr systemName, ref LsaObjectAttributes attributes, uint access, out IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaAddAccountRights(IntPtr policy, byte[] sid, LsaUnicodeString[] rights, uint count);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaNtStatusToWinError(uint status);
}
