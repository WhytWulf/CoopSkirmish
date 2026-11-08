using System;
using System.IO;

namespace CoopSkirmish
{
    internal static class Log
    {
        private static string path;
        private static readonly object Gate = new object();

        public static void Init(string modDirectory)
        {
            path = Path.Combine(modDirectory, "CoopSkirmish.log");
            // Keep the previous session's log: problems are often reported after a restart.
            try
            {
                if (File.Exists(path))
                {
                    File.Copy(path, Path.Combine(modDirectory, "CoopSkirmish.prev.log"), true);
                }
            }
            catch (IOException)
            {
            }
            File.WriteAllText(path, "");
        }

        public static void Info(string message) => Write("INFO", message);

        public static void Error(string message) => Write("ERROR", message);

        public static void Error(Exception ex) => Write("ERROR", ex.ToString());

        private static void Write(string level, string message)
        {
            if (path == null)
            {
                return;
            }
            lock (Gate)
            {
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
    }
}
