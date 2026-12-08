using Microsoft.Win32;
using WTE.Core;

namespace WTE.Tests;

/// <summary>Removing SecureUxTheme 3, against a scratch registry key and folder (never the real ones).</summary>
public class PatcherSetupTests : IDisposable
{
    readonly string keyPath = @"Software\WTE-Tests\" + Guid.NewGuid().ToString("N");
    readonly RegistryKey ifeo;
    readonly string sys = Path.Combine(Path.GetTempPath(), "wte-sys-" + Guid.NewGuid().ToString("N"));

    public PatcherSetupTests()
    {
        ifeo = Registry.CurrentUser.CreateSubKey(keyPath, writable: true);
        Directory.CreateDirectory(sys);
    }

    public void Dispose()
    {
        ifeo.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(keyPath, false);
        Directory.Delete(sys, true);
    }

    void Hook(string exe, int flag, string dll = "SecureUxTheme.dll")
    {
        using var k = ifeo.CreateSubKey(exe);
        k.SetValue("GlobalFlag", flag, RegistryValueKind.DWord);
        k.SetValue("VerifierDlls", dll);
    }

    object? Value(string exe, string name)
    {
        using var k = ifeo.OpenSubKey(exe);
        return k?.GetValue(name);
    }

    [Fact]
    public void RemovesHooksThenTheDll()
    {
        Hook("winlogon.exe", 0x100);
        Hook("explorer.exe", 0x100 | 0x2); // another flag that must stay
        File.WriteAllBytes(Path.Combine(sys, "SecureUxTheme.dll"), [1]);
        Assert.True(PatcherSetup.HasLegacy(ifeo, sys));

        var r = PatcherSetup.RemoveLegacy(ifeo, sys);

        Assert.Null(r.Error);
        Assert.Equal(2, r.HooksRemoved);
        Assert.True(r.DllMoved);
        Assert.Null(Value("winlogon.exe", "GlobalFlag"));
        Assert.Null(Value("winlogon.exe", "VerifierDlls"));
        Assert.Equal(0x2, Value("explorer.exe", "GlobalFlag"));
        Assert.Null(Value("explorer.exe", "VerifierDlls"));
        Assert.False(File.Exists(Path.Combine(sys, "SecureUxTheme.dll"))); // what v4's installer checks
        Assert.False(PatcherSetup.HasLegacy(ifeo, sys));
    }

    [Fact]
    public void LeavesOtherVerifierDllsAlone()
    {
        Hook("winlogon.exe", 0x100, "SecureUxTheme4.dll"); // version 4
        Hook("dwm.exe", 0x100, "SomeoneElse.dll");
        var r = PatcherSetup.RemoveLegacy(ifeo, sys);
        Assert.Equal(0, r.HooksRemoved);
        Assert.Equal("SecureUxTheme4.dll", Value("winlogon.exe", "VerifierDlls"));
        Assert.Equal(0x100, Value("winlogon.exe", "GlobalFlag"));
        Assert.Equal("SomeoneElse.dll", Value("dwm.exe", "VerifierDlls"));
    }

    [Fact]
    public void NothingToDo()
    {
        Assert.False(PatcherSetup.HasLegacy(ifeo, sys));
        var r = PatcherSetup.RemoveLegacy(ifeo, sys);
        Assert.Equal((0, false, (string?)null), (r.HooksRemoved, r.DllMoved, r.Error));
    }
}
