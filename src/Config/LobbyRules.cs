namespace LmdTogether.Config;

internal sealed record RuleSteps(int[] Steps, int Max)
{
    public int Next(int value, int step)
    {
        int index = Array.FindIndex(Steps, choice => choice >= value);
        if (index < 0) return step < 0 ? Steps[^1] : Steps[0];

        if (Steps[index] != value && step > 0) index--;

        return Steps[(index + step + Steps.Length) % Steps.Length];
    }

    public int Clamp(int value) => Math.Clamp(value, 0, Max);

    public int Read(string[] parts, int index) =>
        parts.Length > index && int.TryParse(parts[index], out int value) ? Clamp(value) : 0;
}

internal readonly record struct LobbyRules(
    bool KickOffBike,
    int KickCooldownSeconds = 0,
    bool Bananas = false,
    int BananaCooldownSeconds = 0,
    int BananaLimit = LobbyRules.NoLimit)
{
    public const int NoLimit = 0;
    private const char Separator = ':';
    public static readonly RuleSteps Cooldowns = new(new[] { 0, 5, 10, 30, 60 }, 300);
    public static readonly RuleSteps BananaLimits = new(new[] { NoLimit, 1, 3, 5, 10 }, 10);

    public static LobbyRules Decode(string text)
    {
        string[] parts = text.Split(Separator);
        string flags = parts[0];
        return new LobbyRules(
            flags.Length > 0 && flags[0] == '1',
            Cooldowns.Read(parts, 1),
            flags.Length > 1 && flags[1] == '1',
            Cooldowns.Read(parts, 2),
            BananaLimits.Read(parts, 3));
    }

    public static string DescribeBananaLimit(int limit) => limit == NoLimit ? "None" : limit.ToString();

    public static string DescribeSeconds(int seconds) => seconds == 0 ? "None" : $"{seconds} s";

    public string Encode() =>
        $"{Flag(KickOffBike)}{Flag(Bananas)}{Separator}{KickCooldownSeconds}{Separator}{BananaCooldownSeconds}" +
        $"{Separator}{BananaLimit}";

    public string Describe()
    {
        string kicks = KickOffBike ? $"Kicks on{CooldownPart(KickCooldownSeconds)}" : "Kicks off";
        string limit = BananaLimit == NoLimit ? string.Empty : $", limit {BananaLimit}";
        string bananas = Bananas ? $", bananas on{CooldownPart(BananaCooldownSeconds)}{limit}" : string.Empty;
        return $"{kicks}{bananas}";
    }

    public List<string> DescribeChanges(LobbyRules previous)
    {
        var changes = new List<string>();
        if (KickOffBike != previous.KickOffBike) changes.Add(KickOffBike ? "Kicks on" : "Kicks off");

        if (KickCooldownSeconds != previous.KickCooldownSeconds)
        {
            changes.Add(DescribeCooldown("Kick", KickCooldownSeconds));
        }

        if (Bananas != previous.Bananas) changes.Add(Bananas ? "Bananas on" : "Bananas off");

        if (BananaCooldownSeconds != previous.BananaCooldownSeconds)
        {
            changes.Add(DescribeCooldown("Banana", BananaCooldownSeconds));
        }

        if (BananaLimit != previous.BananaLimit)
        {
            changes.Add(BananaLimit == NoLimit ? "No banana limit" : $"Banana limit {BananaLimit}");
        }

        return changes;
    }

    private static string DescribeCooldown(string skill, int seconds) =>
        seconds > 0 ? $"{skill} cooldown {seconds} s" : $"No {skill.ToLowerInvariant()} cooldown";

    private static string CooldownPart(int seconds) => seconds > 0 ? $", cooldown {seconds} s" : string.Empty;

    private static char Flag(bool isOn) => isOn ? '1' : '0';
}
