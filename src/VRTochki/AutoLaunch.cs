using System.Text;
using System.Text.Json;
using Valve.VR;

namespace VRTochki;

/// <summary>
/// Starting together with SteamVR. SteamVR keeps a list of known programs; to be started by it the
/// program adds a small description file (a manifest) to that list and sets the auto-launch flag.
/// Unticking the box removes both again. VR thread only.
/// </summary>
public static class AutoLaunch
{
    public const string AppKey = "vrtochki.overlay";

    /// <summary>SteamVR passes this when it starts the program, so the program knows to stay out of the way.</summary>
    public const string StartedBySteamVrArgument = "--steamvr";

    private const string ManifestName = "vrtochki.vrmanifest";

    public static string ManifestPath => Path.Combine(AppContext.BaseDirectory, ManifestName);

    public static bool IsEnabled(CVRApplications apps) =>
        apps.IsApplicationInstalled(AppKey) && apps.GetApplicationAutoLaunch(AppKey);

    /// <summary>
    /// Registers or unregisters the program. Returns true when SteamVR ends up in the requested state.
    /// Never throws: a failure here must not disturb the dots.
    /// </summary>
    public static bool Set(CVRApplications apps, bool enabled)
    {
        try
        {
            RemoveRegistrationFromAnotherFolder(apps);
            if (enabled)
            {
                // The manifest names the program file next to it. Started as "dotnet VRTochki.dll" the
                // process is dotnet.exe somewhere else, and the registration would point at nothing.
                string? exe = Environment.ProcessPath;
                if (exe is null || !SamePath(Path.GetDirectoryName(exe), AppContext.BaseDirectory)) return false;
                File.WriteAllText(ManifestPath, ManifestJson(Path.GetFileName(exe)));
                if (apps.AddApplicationManifest(ManifestPath, false) == EVRApplicationError.None)
                    apps.SetApplicationAutoLaunch(AppKey, true);
            }
            else
            {
                apps.SetApplicationAutoLaunch(AppKey, false);
                apps.RemoveApplicationManifest(ManifestPath);
                File.Delete(ManifestPath);   // our own file; nothing of ours should be left behind
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Typically a folder the program may not write to; the caller reports the failure.
        }
        return IsEnabled(apps) == enabled;
    }

    /// <summary>
    /// If the program was registered from a folder it no longer runs from (the folder was moved or
    /// copied), SteamVR still points at the old place. Drop that entry so only one registration exists.
    /// </summary>
    private static void RemoveRegistrationFromAnotherFolder(CVRApplications apps)
    {
        if (!apps.IsApplicationInstalled(AppKey)) return;
        var buffer = new StringBuilder(1024);
        var error = EVRApplicationError.None;
        apps.GetApplicationPropertyString(AppKey, EVRApplicationProperty.BinaryPath_String, buffer, (uint)buffer.Capacity, ref error);
        string? folder = error == EVRApplicationError.None && buffer.Length > 0 ? Path.GetDirectoryName(buffer.ToString()) : null;
        if (folder is null || SamePath(folder, AppContext.BaseDirectory)) return;
        apps.RemoveApplicationManifest(Path.Combine(folder, ManifestName));
    }

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(
            Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>The manifest text. The program path is relative to the manifest, which sits next to the program.</summary>
    internal static string ManifestJson(string exeFileName) => JsonSerializer.Serialize(new
    {
        source = "builtin",
        applications = new[]
        {
            new
            {
                app_key = AppKey,
                launch_type = "binary",
                binary_path_windows = exeFileName,
                arguments = StartedBySteamVrArgument,
                is_dashboard_overlay = true,
                strings = new { en_us = new { name = "VR Tochki", description = "Peripheral dots against VR motion sickness" } },
            },
        },
    }, new JsonSerializerOptions { WriteIndented = true });
}
