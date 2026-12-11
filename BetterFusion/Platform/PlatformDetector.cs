using System.Diagnostics;
using BetterFusion.Core;
using LabFusion.Data;
using LabFusion.Utilities;
using MelonLoader.Utils;
using UnityEngine;

namespace BetterFusion.Platform;

public enum RuntimePlatformProfile
{
    Unknown = 0,
    PcvrSteam = 1,
    PcvrOculusOrEpic = 2,
    QuestStandalone = 3,
    QuestLink = 4
}

public static class PlatformDetector
{
    public static RuntimePlatformProfile Profile { get; private set; } = RuntimePlatformProfile.Unknown;
    public static string DeviceModel { get; private set; } = string.Empty;
    public static string XrDeviceName { get; private set; } = string.Empty;
    public static bool IsQuestDevice { get; private set; }
    public static bool IsSteamRunningOrPresent { get; private set; }
    public static bool IsOculusPcEnvironment { get; private set; }

    public static void DetectEnvironment()
    {
        try
        {
            DeviceModel = SafeGetString(() => SystemInfo.deviceModel);
            XrDeviceName = SafeGetXrDeviceName();

            bool isAndroid = PlatformHelper.IsAndroid || Application.platform == RuntimePlatform.Android;
            var fusionPlatform = PlatformHelper.GetPlatform();
            string exeName = SafeGetString(() => MelonEnvironment.GameExecutableName);
            string[] args = SafeGetCommandLineArgs();

            bool hasQuestStrings =
                ContainsIgnoreCase(DeviceModel, "Quest") ||
                ContainsIgnoreCase(DeviceModel, "Oculus") ||
                ContainsIgnoreCase(XrDeviceName, "Quest") ||
                ContainsIgnoreCase(XrDeviceName, "Oculus");

            IsQuestDevice = isAndroid || hasQuestStrings;
            IsSteamRunningOrPresent = !isAndroid && DetectSteamPresence(fusionPlatform, exeName, args);
            IsOculusPcEnvironment = !isAndroid &&
                                    (fusionPlatform == PlatformHelper.Platform.Rift ||
                                     ContainsIgnoreCase(exeName, "Oculus") ||
                                     HasArg(args, "-oculus") ||
                                     HasArg(args, "-epic") ||
                                     HasArg(args, "-eos"));

            if (isAndroid)
            {
                Profile = RuntimePlatformProfile.QuestStandalone;
            }
            else if (IsQuestDevice && !IsSteamRunningOrPresent)
            {
                Profile = RuntimePlatformProfile.QuestLink;
            }
            else if (IsSteamRunningOrPresent && !HasArg(args, "-eos") && !HasArg(args, "-epic"))
            {
                Profile = RuntimePlatformProfile.PcvrSteam;
            }
            else if (IsOculusPcEnvironment || EOSSDKLoader.HasEOSSDK)
            {
                Profile = RuntimePlatformProfile.PcvrOculusOrEpic;
            }
            else
            {
                Profile = RuntimePlatformProfile.Unknown;
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Environment detection encountered an issue: {ex.Message}");
        }
    }

    public static string GetRecommendedLayerTitle()
    {
        var cfg = BetterFusionConfig.Instance;

        switch (cfg.NetworkOverride)
        {
            case NetworkLayerOverrideMode.SteamVR:
                if (!PlatformHelper.IsAndroid && SteamAPILoader.HasSteamAPI)
                {
                    return "SteamVR";
                }
                return "Epic Online Services";

            case NetworkLayerOverrideMode.Epic:
                return "Epic Online Services";

            case NetworkLayerOverrideMode.Empty:
                return "Empty";
        }

        // Auto detection:
        // - Quest standalone -> always Epic Online Services (cross-platform + Android native)
        // - PCVR with Steam detected & not forced to EOS -> SteamVR
        // - PCVR Oculus/EOS or fallback -> Epic Online Services
        if (PlatformHelper.IsAndroid || Profile == RuntimePlatformProfile.QuestStandalone)
        {
            return "Epic Online Services";
        }

        if (Profile == RuntimePlatformProfile.PcvrSteam && SteamAPILoader.HasSteamAPI)
        {
            return "SteamVR";
        }

        return EOSSDKLoader.HasEOSSDK ? "Epic Online Services" : (SteamAPILoader.HasSteamAPI ? "SteamVR" : "Empty");
    }

    private static bool DetectSteamPresence(PlatformHelper.Platform fusionPlatform, string exeName, string[] args)
    {
        if (HasArg(args, "-steam") || fusionPlatform == PlatformHelper.Platform.Steam || ContainsIgnoreCase(exeName, "Steam"))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamGameId")) ||
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamClientLaunch")))
        {
            return true;
        }

        try
        {
            var gameDir = AppDomain.CurrentDomain.BaseDirectory;
            if (!string.IsNullOrEmpty(gameDir) && ContainsIgnoreCase(gameDir, "steamapps"))
            {
                return true;
            }

            foreach (var proc in Process.GetProcessesByName("steam"))
            {
                proc.Dispose();
                return true;
            }
        }
        catch
        {
            // Process queries may be restricted on some environments
        }

        return SteamAPILoader.HasSteamAPI && !IsOculusPcEnvironment;
    }

    private static string SafeGetXrDeviceName()
    {
        try
        {
            var xrSettingsType = Type.GetType("UnityEngine.XR.XRSettings, UnityEngine.XRModule");
            var prop = xrSettingsType?.GetProperty("loadedDeviceName");
            return prop?.GetValue(null)?.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string[] SafeGetCommandLineArgs()
    {
        try
        {
            return Environment.GetCommandLineArgs();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string SafeGetString(Func<string?> getter)
    {
        try
        {
            return getter() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool ContainsIgnoreCase(string source, string value)
    {
        return !string.IsNullOrEmpty(source) && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool HasArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
