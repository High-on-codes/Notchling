using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.ApplicationModel;

namespace WinNotch;

/// <summary>
/// "Open at Login". The Microsoft Store (MSIX) build has a package identity and must use a
/// StartupTask declared in its manifest; the plain .exe uses the classic HKCU Run key.
/// </summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "WinNotch";
    public const string TaskId = "WinNotchStartup";

    private static readonly Lazy<bool> _packaged = new(() =>
    {
        try { return Package.Current?.Id != null; }
        catch { return false; } // no package identity
    });

    /// <summary>True when running from the Microsoft Store / MSIX package.</summary>
    public static bool IsPackaged => _packaged.Value;

    public static async Task<bool> IsEnabledAsync()
    {
        if (!IsPackaged)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            return task.State is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        }
        catch { return false; }
    }

    /// <summary>Turns it on or off. Returns a message for the user when Windows won't allow it.</summary>
    public static async Task<string?> SetEnabledAsync(bool on)
    {
        if (!IsPackaged)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on && Environment.ProcessPath is string exe) key.SetValue(RunValue, $"\"{exe}\"");
            else key.DeleteValue(RunValue, false);
            return null;
        }
        try
        {
            var task = await StartupTask.GetAsync(TaskId);
            if (!on) { task.Disable(); return null; }
            var state = await task.RequestEnableAsync();
            return state switch
            {
                StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => null,
                StartupTaskState.DisabledByUser =>
                    "Windows has WinNotch turned off as a startup app. Turn it on in Settings → Apps → Startup.",
                StartupTaskState.DisabledByPolicy => "Your organization's policy doesn't allow startup apps.",
                _ => "Windows didn't allow WinNotch to start at login.",
            };
        }
        catch (Exception ex)
        {
            return "Couldn't change the startup setting: " + ex.Message;
        }
    }
}
