using System;
using System.IO;

namespace CoopSkirmish
{
    internal static class Log
    {
        private static string path;

        public static void Init(string modDirectory)
        {
            path = Path.Combine(modDirectory, "CoopSkirmish.log");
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
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
        }
    }
}
