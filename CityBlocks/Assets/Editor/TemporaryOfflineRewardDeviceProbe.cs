using System;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEditor;

internal static class TemporaryOfflineRewardDeviceProbe
{
    [MenuItem("Tools/City Blocks/Tests/Temporary Check iPhone Availability")]
    private static async void Run()
    {
        const string key = "CityBlocks.OfflineRewardIPhoneAvailability";
        SessionState.SetString(key, "Running");
        try
        {
            var info = new ProcessStartInfo("/usr/bin/xcrun", "devicectl list devices")
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(info);
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            await Task.Run(() => process.WaitForExit());
            int available = 0, unavailable = 0;
            foreach (var row in (await stdout).Split('\n'))
            {
                if (!row.Contains("iPhone")) continue;
                if (row.Contains("unavailable") || row.Contains("disconnected")) unavailable++;
                else if (row.Contains("available") || row.Contains("connected")) available++;
            }
            SessionState.SetString(key, process.ExitCode == 0 ? $"{available} available; {unavailable} unavailable." : "Xcode query failed: " + await stderr);
        }
        catch (Exception error) { SessionState.SetString(key, "Xcode query failed: " + error.GetBaseException().Message); }
    }
}
