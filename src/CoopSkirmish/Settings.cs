using Newtonsoft.Json;

namespace CoopSkirmish
{
    internal class Settings
    {
        public static Settings Current { get; private set; } = new Settings();

        public static void Load(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return;
            }
            Current = JsonConvert.DeserializeObject<Settings>(json) ?? new Settings();
        }
    }
}
