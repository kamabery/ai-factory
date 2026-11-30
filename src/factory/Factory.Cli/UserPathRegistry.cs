using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Factory.Cli.Abstractions;
using Microsoft.Win32;

namespace Factory.Cli;

/// <summary>
/// The user's PATH in <c>HKCU\Environment</c>, kept unexpanded (REG_EXPAND_SZ), then a WM_SETTINGCHANGE broadcast so new
/// terminals started from Explorer see it.
/// </summary>
public sealed class UserPathRegistry : IUserPath
{
    public IReadOnlyList<string> Get()
    {
        if (!OperatingSystem.IsWindows()) return [];
        using var key = Registry.CurrentUser.OpenSubKey("Environment");
        var raw = key?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        return [.. raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    public void Set(IReadOnlyList<string> entries)
    {
        if (!OperatingSystem.IsWindows()) return;
        Write(entries);
    }

    [SupportedOSPlatform("windows")]
    private static void Write(IReadOnlyList<string> entries)
    {
        using (var key = Registry.CurrentUser.CreateSubKey("Environment"))
            key.SetValue("Path", string.Join(';', entries), RegistryValueKind.ExpandString);
        SendMessageTimeout(new IntPtr(0xffff), 0x001A, IntPtr.Zero, "Environment", 0x0002, 5000, out _);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
