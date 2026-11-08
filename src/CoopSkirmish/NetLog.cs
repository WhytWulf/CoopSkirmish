using System;
using System.IO;

namespace CoopSkirmish
{
    /// <summary>
    /// Connection history on every machine (spec/18 decision 10). Appended across sessions, never
    /// cleared at start; rolled over to CoopNetwork.old.log at 5 MB.
    /// </summary>
    internal static class NetLog
    {
        public const long MaxBytes = 5L * 1024 * 1024;
        private static string path;
        private static readonly object Gate = new object();

        public static void Init(string modDirectory)
        {
            path = Path.Combine(modDirectory, "CoopNetwork.log");
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    string old = Path.Combine(modDirectory, "CoopNetwork.old.log");
                    File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch (IOException ex)
            {
                Log.Error($"Network log rollover failed: {ex.Message}");
            }
            Raw($"{Environment.NewLine}===== Game started {DateTime.Now:yyyy-MM-dd HH:mm:ss}, CoopSkirmish {ModInfo.Version} =====");
        }

        /// <summary>One event line, also copied to the main mod log.</summary>
        public static void Event(string text)
        {
            Raw($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {text}");
            Log.Info("[net] " + text);
        }

        private static void Raw(string line)
        {
            if (path == null)
            {
                return;
            }
            lock (Gate)
            {
                try
                {
                    File.AppendAllText(path, line + Environment.NewLine);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
