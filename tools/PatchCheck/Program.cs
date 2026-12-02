using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Harmony;

// Run from a directory that also contains the game's managed DLLs.
internal static class Program
{
    private static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "CoopSkirmishPatchCheck");
        Directory.CreateDirectory(dir);
        // The relay checks run the game's network code, which must not run with Harmony 1 patches
        // under .NET Framework (they are made for the game's Mono; executing them crashes the CLR).
        // So they run in a second, unpatched process; the patch logic is called by hand there.
        if (Environment.GetCommandLineArgs().Contains("--relay"))
        {
            CoopSkirmish.Log.Init(dir);
            CoopSkirmish.NetLog.Init(dir);
            CoopSkirmish.ClientNetwork.CaptureGameLogs();
            return RelayChecks.Run() == 0 ? 0 : 1;
        }
        try
        {
            CoopSkirmish.Main.Init(dir, "{}");
        }
        catch (Exception ex)
        {
            Console.WriteLine("PatchAll failed: " + ex);
            return 1;
        }
        var harmony = HarmonyInstance.Create(CoopSkirmish.Main.HarmonyId);
        var patched = harmony.GetPatchedMethods().ToList();
        foreach (var method in patched)
        {
            Console.WriteLine($"patched {method.DeclaringType.FullName}.{method.Name}");
        }
        Console.WriteLine($"{patched.Count} methods patched");
        var launch = HarmonyLib_LaunchContract();
        var info = harmony.GetPatchInfo(launch);
        var getLance = AccessTools.Method(typeof(BattleTech.UI.MultiplayerSkirmishLobby), "GetLance");
        Console.WriteLine("GetLance postfixes in order: " + string.Join(", ", harmony.GetPatchInfo(getLance).Postfixes.OrderBy(p => p).Select(p => p.patch.DeclaringType.Name + "@" + p.priority).ToArray()));
        Console.WriteLine("LaunchContract prefixes in order: " + string.Join(", ", info.Prefixes.OrderBy(p => p).Select(p => p.patch.DeclaringType.Name + "@" + p.priority).ToArray()));
        int failures = LogicChecks.Run();
        failures += RunRelayProcess();
        string log = File.ReadAllText(Path.Combine(dir, "CoopSkirmish.log"));
        Console.WriteLine(log);
        if (log.Contains("[ERROR]"))
        {
            failures++;
        }
        Console.WriteLine(failures == 0 ? "PASS" : $"FAIL ({failures})");
        return failures == 0 ? 0 : 1;
    }

    private static int RunRelayProcess()
    {
        var start = new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--relay")
        {
            UseShellExecute = false,
            WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
        };
        using (var process = System.Diagnostics.Process.Start(start))
        {
            if (!process.WaitForExit(10 * 60 * 1000))
            {
                process.Kill();
                Console.WriteLine("relay checks: timed out");
                return 1;
            }
            Console.WriteLine($"relay checks: {(process.ExitCode == 0 ? "passed" : "FAILED")}");
            return process.ExitCode == 0 ? 0 : 1;
        }
    }

    private static System.Reflection.MethodBase HarmonyLib_LaunchContract() =>
        AccessTools.Method(typeof(BattleTech.Network.Client.GameContractMessageHandler), "LaunchContract");
}
