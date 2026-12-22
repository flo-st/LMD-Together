namespace LmdTogether.Core;

internal static class Safe
{
    public static T Read<T>(Func<T?> read, T fallback)
    {
        try
        {
            return read() ?? fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }
}
