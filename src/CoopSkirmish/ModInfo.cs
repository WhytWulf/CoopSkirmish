namespace CoopSkirmish
{
    internal static class ModInfo
    {
        /// <summary>Keep in step with "Version" in mod.json. Players must match exactly.</summary>
        public const string Version = "0.22.2";

        /// <summary>Appended to the multiplayer data hash so mismatched clients are refused.</summary>
        public const string HashToken = "|CoopSkirmish/" + Version;

        public static string WithToken(string hash)
        {
            if (hash == null || hash.EndsWith(HashToken))
            {
                return hash;
            }
            return hash + HashToken;
        }
    }
}
