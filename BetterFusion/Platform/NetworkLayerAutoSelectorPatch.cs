using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Network;
using LabFusion.Preferences.Client;

namespace BetterFusion.Platform;

public static class NetworkLayerAutoSelectorPatch
{
    private static bool _installed;
    private static bool _fallbackInProgress;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var determiner = typeof(NetworkLayerDeterminer);
            var getDefault = AccessTools.Method(determiner, nameof(NetworkLayerDeterminer.GetDefaultLayer));
            var loadLayer = AccessTools.Method(determiner, nameof(NetworkLayerDeterminer.LoadLayer));
            var verifyLayer = AccessTools.Method(determiner, nameof(NetworkLayerDeterminer.VerifyLayer));

            if (getDefault != null)
            {
                harmony.Patch(getDefault, prefix: new HarmonyMethod(typeof(NetworkLayerAutoSelectorPatch), nameof(GetDefaultLayerPrefix)));
            }

            if (loadLayer != null)
            {
                harmony.Patch(loadLayer, prefix: new HarmonyMethod(typeof(NetworkLayerAutoSelectorPatch), nameof(LoadLayerPrefix)));
            }

            if (verifyLayer != null)
            {
                harmony.Patch(verifyLayer, postfix: new HarmonyMethod(typeof(NetworkLayerAutoSelectorPatch), nameof(VerifyLayerPostfix)));
            }

            var logInMethod = AccessTools.Method(typeof(NetworkLayerManager), nameof(NetworkLayerManager.LogIn), new[] { typeof(NetworkLayer) });
            if (logInMethod != null)
            {
                harmony.Patch(
                    logInMethod,
                    finalizer: new HarmonyMethod(typeof(NetworkLayerAutoSelectorPatch), nameof(LogInFinalizer)));
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing NetworkLayerAutoSelectorPatch", ex);
        }
    }

    private static bool GetDefaultLayerPrefix(ref NetworkLayer __result)
    {
        try
        {
            var preferred = ResolvePreferredLayer();
            if (preferred != null)
            {
                __result = preferred;
                return false;
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Auto-default layer selection failed, falling back to Fusion default: {ex.Message}");
        }

        return true;
    }

    private static bool LoadLayerPrefix()
    {
        try
        {
            var cfg = BetterFusionConfig.Instance;
            if (cfg.NetworkOverride == NetworkLayerOverrideMode.Auto)
            {
                // Re-evaluate environment after native DLL loaders complete
                PlatformDetector.DetectEnvironment();
                return true;
            }

            var preferred = ResolvePreferredLayer();
            if (preferred != null && ClientSettings.NetworkLayerTitle != null)
            {
                ClientSettings.NetworkLayerTitle.Value = preferred.Title;
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"LoadLayerPrefix error: {ex.Message}");
        }

        return true;
    }

    private static void VerifyLayerPostfix(ref NetworkLayer __result)
    {
        try
        {
            if (__result != null && __result.CheckSupported() && __result.CheckValidation())
            {
                return;
            }

            if (!BetterFusionConfig.Instance.AutoFallbackOnLayerFailure)
            {
                return;
            }

            // Try Epic Online Services <-> SteamVR <-> Empty safely
            var epic = NetworkLayer.GetLayer<EpicGamesNetworkLayer>();
            if (epic != null && epic.CheckSupported() && epic.CheckValidation())
            {
                BetterFusionLogger.Warn($"Transport '{__result?.Title}' unavailable; safely switching to Epic Online Services.");
                __result = epic;
                return;
            }

            var steam = NetworkLayer.GetLayer<SteamVRNetworkLayer>();
            if (steam != null && steam.CheckSupported() && steam.CheckValidation())
            {
                BetterFusionLogger.Warn($"Transport '{__result?.Title}' unavailable; safely switching to SteamVR.");
                __result = steam;
                return;
            }

            var empty = NetworkLayer.GetLayer<EmptyNetworkLayer>();
            if (empty != null)
            {
                BetterFusionLogger.Warn("No Steam or EOS backend available; falling back to EmptyNetworkLayer (offline safe mode).");
                __result = empty;
            }
        }
        catch
        {
            // Preserve whatever Fusion selected
        }
    }

    private static Exception? LogInFinalizer(NetworkLayer layer, Exception? __exception)
    {
        if (__exception == null)
        {
            return null;
        }

        BetterFusionLogger.Error($"Exception while logging into layer '{layer?.Title}'", __exception);

        if (!_fallbackInProgress && BetterFusionConfig.Instance.AutoFallbackOnLayerFailure)
        {
            _fallbackInProgress = true;
            try
            {
                NetworkLayer? fallback = null;
                if (layer is SteamNetworkLayer)
                {
                    var epic = NetworkLayer.GetLayer<EpicGamesNetworkLayer>();
                    if (epic != null && epic.CheckSupported() && epic.CheckValidation())
                    {
                        fallback = epic;
                    }
                }
                else if (layer is EpicGamesNetworkLayer)
                {
                    var steam = NetworkLayer.GetLayer<SteamVRNetworkLayer>();
                    if (steam != null && steam.CheckSupported() && steam.CheckValidation())
                    {
                        fallback = steam;
                    }
                }

                fallback ??= NetworkLayer.GetLayer<EmptyNetworkLayer>();

                if (fallback != null && fallback != layer)
                {
                    BetterFusionLogger.Warn($"Recovered from login failure by logging into fallback layer '{fallback.Title}'.");
                    NetworkLayerManager.LogIn(fallback);
                }
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Error("Fallback login attempt failed", ex);
            }
            finally
            {
                _fallbackInProgress = false;
            }
        }

        // Prevent unhandled runtime crash
        return null;
    }

    private static NetworkLayer? ResolvePreferredLayer()
    {
        PlatformDetector.DetectEnvironment();
        string recommendedTitle = PlatformDetector.GetRecommendedLayerTitle();

        if (!string.IsNullOrEmpty(recommendedTitle) && NetworkLayer.LayerLookup.TryGetValue(recommendedTitle, out var matched))
        {
            return matched;
        }

        return NetworkLayer.GetLayer<EpicGamesNetworkLayer>()
            ?? (NetworkLayer?)NetworkLayer.GetLayer<SteamVRNetworkLayer>()
            ?? NetworkLayer.GetLayer<EmptyNetworkLayer>();
    }
}
