namespace CoopSkirmish
{
    /// <summary>Fixed team GUIDs and HostilityMatrix indices (spec/02 section 0).</summary>
    internal static class TeamGuids
    {
        public const string World = "421027ec-8480-4cc6-bf01-369f84a22012";
        public const string Player1 = "bf40fd39-ccf9-47c4-94a6-061809681140";
        public const string Player1Support = "9ed02e70-beff-4131-952e-49d366e2f7cc";
        public const string Player2 = "757173dd-b4e1-4bb5-9bee-d78e623cc867";
        public const string Player2Support = "ec3652ee-2f77-4a96-a9ee-55309fbf3d8d";
        public const string Target = "be77cadd-e245-4240-a93e-b99cc98902a5";
        public const string TargetsAlly = "31151ed6-cfc2-467e-98c4-9ae5bea784cf";
        public const string Employer = "ecc8d4f2-74b4-465d-adf6-84445e5dfc230";
        public const string EmployersAlly = "70af7e7f-39a8-4e81-87c2-bd01dcb01b5e";

        /// <summary>Teams that hold AI lances in a co-op match, one per AI lance.</summary>
        public static readonly string[] AiLanceTeams = { Target, TargetsAlly };
    }
}
