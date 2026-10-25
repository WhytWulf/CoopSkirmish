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
        Console.WriteLine(File.ReadAllText(Path.Combine(dir, "CoopSkirmish.log")));
        return 0;
    }
}
