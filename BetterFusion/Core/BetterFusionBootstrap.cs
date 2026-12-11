using System.Runtime.CompilerServices;
using HarmonyLib;
using LabFusion;
using BetterFusion.Gamemodes;
using BetterFusion.Gameplay;
using BetterFusion.Matchmaking;
using BetterFusion.Network;
using BetterFusion.Optimization;
using BetterFusion.Platform;
using BetterFusion.Security;
using BetterFusion.Social;
using BetterFusion.UI;

namespace BetterFusion.Core;

public static class BetterFusionBootstrap
{
    private static HarmonyLib.Harmony? _harmony;
    private static bool _bootstrapHooked;
    private static bool _coreInitialized;

    public static HarmonyLib.Harmony HarmonyInstance =>
        _harmony ??= new HarmonyLib.Harmony("com.betterfusion.overlay");

    [ModuleInitializer]
    internal static void ModuleInit()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            if (args?.Name != null &&
                args.Name.StartsWith("LabFusion,", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(FusionMod).Assembly;
            }

            return null;
        };

        EnsureHooked();
    }

    public static void EnsureHooked()
    {
        if (_bootstrapHooked)
        {
            return;
        }

        _bootstrapHooked = true;

        try
        {
            BetterFusionConfig.Load();

            var fusionModType = typeof(FusionMod);
            var earlyInit = AccessTools.Method(fusionModType, nameof(FusionMod.OnEarlyInitializeMelon));
            var init = AccessTools.Method(fusionModType, nameof(FusionMod.OnInitializeMelon));
            var update = AccessTools.Method(fusionModType, nameof(FusionMod.OnUpdate));
            var deinit = AccessTools.Method(fusionModType, nameof(FusionMod.OnDeinitializeMelon));

            if (earlyInit != null)
            {
                HarmonyInstance.Patch(earlyInit, postfix: new HarmonyMethod(typeof(BetterFusionBootstrap), nameof(OnFusionEarlyInitPostfix)));
            }

            if (init != null)
            {
                HarmonyInstance.Patch(init, postfix: new HarmonyMethod(typeof(BetterFusionBootstrap), nameof(OnFusionInitPostfix)));
            }

            if (update != null)
            {
                HarmonyInstance.Patch(update, postfix: new HarmonyMethod(typeof(BetterFusionBootstrap), nameof(OnFusionUpdatePostfix)));
            }

            if (deinit != null)
            {
                HarmonyInstance.Patch(deinit, prefix: new HarmonyMethod(typeof(BetterFusionBootstrap), nameof(OnFusionDeinitPrefix)));
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed hooking FusionMod lifecycle", ex);
        }
    }

    private static void OnFusionEarlyInitPostfix()
    {
        try
        {
            BetterFusionConfig.Load();
            PlatformDetector.DetectEnvironment();
            NetworkLayerAutoSelectorPatch.Install(HarmonyInstance);
            EosLoginRecoveryPatch.Install(HarmonyInstance);
            BetterFusionLogger.Info(
                $"Early init complete | Runtime={PlatformDetector.Profile} | TargetLayer={PlatformDetector.GetRecommendedLayerTitle()}");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Error during OnFusionEarlyInitPostfix", ex);
        }
    }

    private static void OnFusionInitPostfix()
    {
        if (_coreInitialized)
        {
            return;
        }

        _coreInitialized = true;

        try
        {
            // Re-run detection after SteamAPILoader / EOSSDKLoader have loaded native libs inside FusionMod.OnInitializeMelon
            PlatformDetector.DetectEnvironment();

            FusionNetworkGuardPatches.Install(HarmonyInstance);
            ConnectionStabilityMonitor.Initialize(HarmonyInstance);
            PublicLobbyRelay.Initialize(HarmonyInstance);
            DownloaderGuard.Install(HarmonyInstance);
            LobbyGovernanceSuite.Initialize();
            HostTeleportSuite.Initialize();
            HostVoicePolicyManager.Install(HarmonyInstance);

            ThemeEngine.Install(HarmonyInstance);
            FusionMenuDiscovery.Install(HarmonyInstance);
            NavBarDockController.Initialize();
            ButtonCornerRoundingPatch.Install(HarmonyInstance);
            KeyboardGapProtectionPatch.Install(HarmonyInstance);
            AutoLoginController.Install(HarmonyInstance);
            BatteryHudIntegrator.Initialize();
            WristwatchHud.Initialize();

            PingMonitor.Install(HarmonyInstance);
            AvatarLagReducer.Install(HarmonyInstance);
            SpectatorGhostMode.Initialize();
            ServerHistoryManager.Initialize();

            FriendsStorage.LoadAll();
            SocialNetworkTransport.Initialize();
            VoiceAndFaceTimeController.Initialize();
            FriendsTabIntegrator.Initialize();

            StoryModeOptimizer.Install(HarmonyInstance);
            PhysicalFingersSuite.Initialize(HarmonyInstance);
            PlayerLegGripSuite.Initialize();

            BetterFusionLogger.Info(
                $"Better Fusion {BetterFusionBuildInfo.Version} initialized on Fusion {FusionMod.Version} ({PlatformDetector.Profile}).");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Error during OnFusionInitPostfix", ex);
        }
    }

    private static void OnFusionUpdatePostfix()
    {
        if (!_coreInitialized)
        {
            return;
        }

        try
        {
            VrBatteryTelemetry.Tick();
            BatteryHudIntegrator.Tick();
            WristwatchHud.Tick();
            NavBarDockController.Tick();
            KeyboardGapProtectionPatch.Tick();
            PingMonitor.Tick();
            ConnectionStabilityMonitor.Tick();
            PublicLobbyRelay.Tick();
            LobbyGovernanceSuite.Tick();
            HostTeleportSuite.Tick();
            SpectatorGhostMode.Tick();
            MinigamesSuite.Tick();
            VoiceAndFaceTimeController.Tick();
            FriendsTabIntegrator.Tick();
            SocialNetworkTransport.Tick();
            StoryModeOptimizer.Tick();
        }
        catch
        {
            // Keep game loop frame-safe
        }
    }

    private static void OnFusionDeinitPrefix()
    {
        try
        {
            ConnectionStabilityMonitor.MarkCleanShutdown();
            VoiceAndFaceTimeController.Shutdown();
            FriendsStorage.SaveAll();
            BetterFusionConfig.Save();
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
