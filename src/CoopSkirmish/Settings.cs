using Newtonsoft.Json;

namespace CoopSkirmish
{
    internal class Settings
    {
        public static Settings Current { get; private set; } = new Settings();

        /// <summary>Show the co-op lobby settings as a native panel (spec/22 step B); false keeps the plain window.</summary>
        public bool NativeLobbyPanel { get; set; } = true;

        /// <summary>Show the company screen natively (spec/22 step C); false keeps the plain window.</summary>
        public bool NativeCompanyScreen { get; set; } = true;

        /// <summary>Size of the mod's native screens and lobby panel (1 = the game's own size).</summary>
        public float UiScale { get; set; } = 0.85f;

        public float NativeScale => UiScale >= 0.5f && UiScale <= 1.5f ? UiScale : 0.85f;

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
