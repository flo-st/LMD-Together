using MelonLoader;

namespace LmdTogether.Core;

internal static class Log
{
    private static readonly HashSet<string> ReportedFailures = new();

    private static MelonLogger.Instance? _logger;

    public static void Initialize(MelonLogger.Instance logger) => _logger = logger;

    public static void Info(string message) => _logger?.Msg(message);

    public static void Warning(string message) => _logger?.Warning(message);

    public static void Error(string message) => _logger?.Error(message);

    public static void Failure(string what, Exception error)
    {
        if (ReportedFailures.Add(what)) Warning($"{what} failed ({error.GetBaseException().Message})");
    }
}
