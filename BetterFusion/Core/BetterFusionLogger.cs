using LabFusion.Utilities;

namespace BetterFusion.Core;

public static class BetterFusionLogger
{
    private const string Prefix = "[BetterFusion] ";

    public static void Info(string message)
    {
        try
        {
            FusionLogger.Log(Prefix + message);
        }
        catch
        {
            Console.WriteLine(Prefix + message);
        }
    }

    public static void Warn(string message)
    {
        try
        {
            FusionLogger.Warn(Prefix + message);
        }
        catch
        {
            Console.WriteLine(Prefix + "WARN: " + message);
        }
    }

    public static void Error(string message, Exception? ex = null)
    {
        var full = ex == null ? message : $"{message}: {ex}";
        try
        {
            FusionLogger.Error(Prefix + full);
        }
        catch
        {
            Console.Error.WriteLine(Prefix + "ERROR: " + full);
        }
    }
}
