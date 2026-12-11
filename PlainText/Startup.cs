using Microsoft.Win32;

namespace PlainText;

/// <summary>
/// Registration under HKCU\...\Run, so that the app is started when the user signs in.
/// </summary>
internal static class Startup
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string SettingsKeyPath = @"Software\PlainText";
    private const string RunValueName = "PlainText";
    private const string InitializedValueName = "StartupInitialized";

    private static string Command => $"\"{Application.ExecutablePath}\"";

    public static bool IsEnabled
    {
        get
        {
            using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return runKey?.GetValue(RunValueName) is not null;
        }
    }

    public static void SetEnabled(bool enabled)
    {
        using RegistryKey runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled)
        {
            runKey.SetValue(RunValueName, Command);
        }
        else
        {
            runKey.DeleteValue(RunValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// Called once per launch. The first launch turns "Run at startup" on.
    /// Later launches leave the setting as the user set it in the menu.
    /// </summary>
    public static void Initialize()
    {
        using RegistryKey settingsKey = Registry.CurrentUser.CreateSubKey(SettingsKeyPath);
        if (settingsKey.GetValue(InitializedValueName) is null)
        {
            settingsKey.SetValue(InitializedValueName, 1, RegistryValueKind.DWord);
            SetEnabled(true);
        }
        else if (IsEnabled)
        {
            // The registered path may be that of an earlier location of the exe.
            // There is a single value under Run, and it is overwritten with the current path.
            SetEnabled(true);
        }
    }
}
