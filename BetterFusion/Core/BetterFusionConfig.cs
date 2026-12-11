using Newtonsoft.Json;

namespace BetterFusion.Core;

public enum NetworkLayerOverrideMode
{
    Auto = 0,
    SteamVR = 1,
    Epic = 2,
    Empty = 3
}

public enum NavBarDockPosition
{
    Top = 0,
    Left = 1,
    Right = 2
}

public enum MenuThemeMode
{
    Dark = 0,
    Light = 1
}

public enum MenuAccentColor
{
    Cyan = 0,
    SLZOrange = 1,
    EmeraldGreen = 2,
    ElectricPurple = 3,
    HotPink = 4
}

public enum ServerVoiceMode
{
    Proximity3D = 0,
    GlobalRadio = 1
}

public sealed class BetterFusionConfigData
{
    // Platform & Transport Auto-Detection
    public NetworkLayerOverrideMode NetworkOverride { get; set; } = NetworkLayerOverrideMode.Auto;
    public bool AutoFallbackOnLayerFailure { get; set; } = true;
    public bool EnableEosSdkLogging { get; set; } = false;
    public bool AutoResetStaleEosDeviceId { get; set; } = true;
    public bool AutoLogInOnStartup { get; set; } = true;
    public string EosProductName { get; set; } = string.Empty;
    public string EosProductVersion { get; set; } = string.Empty;
    public string EosProductId { get; set; } = string.Empty;
    public string EosClientId { get; set; } = string.Empty;
    public string EosClientSecret { get; set; } = string.Empty;
    public string EosSandboxId { get; set; } = string.Empty;
    public string EosDeploymentId { get; set; } = string.Empty;

    // Minimal UI & Theme Enhancements
    public NavBarDockPosition NavBarDock { get; set; } = NavBarDockPosition.Top;
    public MenuThemeMode ThemeMode { get; set; } = MenuThemeMode.Dark;
    public MenuAccentColor AccentColor { get; set; } = MenuAccentColor.Cyan;
    public float ButtonCornerRadiusPx { get; set; } = 14f;
    public bool ExtraRoundedLoginButton { get; set; } = true;
    public float KeyboardHitboxPaddingPx { get; set; } = 6f;
    public bool EnableKeyboardGapProtection { get; set; } = true;

    // Wristwatch Quick Status HUD
    public bool EnableWristwatchHud { get; set; } = true;
    public bool WristwatchOnLeftHand { get; set; } = true;

    // VR Battery HUD Telemetry
    public bool ShowBatteryTelemetry { get; set; } = true;
    public float BatteryPollIntervalSeconds { get; set; } = 3.0f;

    // Host Anti-Griefing & Safety Suite
    public bool EnableHostAntiGriefing { get; set; } = true;
    public bool FreezePropsOnPlayerSpam { get; set; } = true;
    public bool BlacklistDevToolsForGuests { get; set; } = false;

    // Ping & Network Quality
    public bool ShowServerBrowserPing { get; set; } = true;

    // Avatar Lag Reducer & Quest Optimization
    public bool EnableAvatarLagReducer { get; set; } = true;
    public int MaxAvatarSkinnedMeshes { get; set; } = 16;
    public bool StripExcessiveClothAndSpringsOnQuest { get; set; } = true;

    // Spectator & Ghost Mode
    public bool EnableGhostSpectator { get; set; } = false;

    // Networking Security & Anti-Crash Hardening
    public bool EnableSecurityHardening { get; set; } = true;
    public int MaxPacketsPerSecondPerPeer { get; set; } = 240;
    public int MaxPayloadBytes { get; set; } = 131072; // 128 KB max incoming packet
    public int MaxSpawnsPer5Seconds { get; set; } = 12;
    public int MaxAvatarChangesPer10Seconds { get; set; } = 4;
    public int MaxMetadataValueLength { get; set; } = 96;
    public bool SanitizeRichText { get; set; } = true;

    // Friends, Chat, Calling & FaceTime Social Suite
    public bool EnableSocialSuite { get; set; } = true;
    public bool EnableVoiceCalls { get; set; } = true;
    public bool EnableFaceTimeVideo { get; set; } = true;
    public float FaceTimeTargetFps { get; set; } = 6f;
    public int FaceTimeResolution { get; set; } = 128;
    public int MaxChatHistoryPerFriend { get; set; } = 120;

    // Public Lobby Relay & Custom Server Directory (#1)
    public bool EnablePublicLobbyRelay { get; set; } = true;
    public string PublicLobbyRelayUrl { get; set; } = string.Empty;

    // Mod & Avatar Downloader Guard (#2)
    public bool EnableDownloadGuard { get; set; } = true;
    public int MaxModDownloadMb { get; set; } = 250; // 0 = Unlimited
    public bool BlockAutoModDownloads { get; set; } = false;

    // Vote-Kick, Vote-Map & Server Rules (#7)
    public bool AllowPlayerVotes { get; set; } = true;
    public bool ShowServerRulesOnJoin { get; set; } = true;
    public string ServerRulesText { get; set; } = "Play fair, respect the host, and avoid prop or avatar lag spam.";

    // Host-Only Spatial & Proximity Voice (#11)
    public ServerVoiceMode HostVoiceMode { get; set; } = ServerVoiceMode.Proximity3D;
    public float HostVoiceProximityMeters { get; set; } = 30f;

    // Auto-Reconnect & Crash Recovery (#12)
    public bool AutoReconnectOnDrop { get; set; } = true;
    public bool AutoRejoinAfterCrash { get; set; } = false;

    // Story Mode / Campaign Protection & Optimization
    public bool StoryModeSafeDespawn { get; set; } = true;
    public bool EnableStoryModeLagReducer { get; set; } = true;

    // Physical Fingers
    public bool EnablePhysicalFingers { get; set; } = true;
    public bool RealisticFingerLimits { get; set; } = true;

    // Player Leg Physics & Grabbing
    public bool EnableGrabbableLegs { get; set; } = true;
    public bool EnablePhysicalLegInteractions { get; set; } = true;
}

public static class BetterFusionConfig
{
    private static readonly object Sync = new();
    private static BetterFusionConfigData _instance = new();
    private static bool _loaded;

    public static string DataDirectory
    {
        get
        {
            var baseDir = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "UserData");
            }

            return Path.Combine(baseDir, "BetterFusion");
        }
    }

    public static string ConfigFilePath => Path.Combine(DataDirectory, "betterfusion_settings.json");

    public static BetterFusionConfigData Instance
    {
        get
        {
            if (!_loaded)
            {
                Load();
            }

            return _instance;
        }
    }

    public static void Load()
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(DataDirectory);

                if (File.Exists(ConfigFilePath))
                {
                    var json = File.ReadAllText(ConfigFilePath);
                    var parsed = JsonConvert.DeserializeObject<BetterFusionConfigData>(json);
                    if (parsed != null)
                    {
                        _instance = parsed;
                        ClampValues(_instance);
                        _loaded = true;
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"Failed to read config, using defaults: {ex.Message}");
            }

            _instance = new BetterFusionConfigData();
            ClampValues(_instance);
            _loaded = true;
            SaveInternal();
        }
    }

    public static void Save()
    {
        lock (Sync)
        {
            ClampValues(_instance);
            SaveInternal();
        }
    }

    public static void CycleNavBarDock()
    {
        Instance.NavBarDock = Instance.NavBarDock switch
        {
            NavBarDockPosition.Top => NavBarDockPosition.Left,
            NavBarDockPosition.Left => NavBarDockPosition.Right,
            _ => NavBarDockPosition.Top
        };
        Save();
    }

    public static void CycleNetworkOverride()
    {
        Instance.NetworkOverride = Instance.NetworkOverride switch
        {
            NetworkLayerOverrideMode.Auto => NetworkLayerOverrideMode.SteamVR,
            NetworkLayerOverrideMode.SteamVR => NetworkLayerOverrideMode.Epic,
            NetworkLayerOverrideMode.Epic => NetworkLayerOverrideMode.Empty,
            _ => NetworkLayerOverrideMode.Auto
        };
        Save();
    }

    public static void CycleCornerRounding()
    {
        Instance.ButtonCornerRadiusPx = Instance.ButtonCornerRadiusPx switch
        {
            <= 0.5f => 8f,
            <= 10f => 14f,
            <= 16f => 20f,
            <= 22f => 26f,
            _ => 0f
        };
        Save();
    }

    public static void ToggleAutoLogIn()
    {
        Instance.AutoLogInOnStartup = !Instance.AutoLogInOnStartup;
        Save();
    }

    public static void CycleThemeMode()
    {
        Instance.ThemeMode = Instance.ThemeMode == MenuThemeMode.Dark
            ? MenuThemeMode.Light
            : MenuThemeMode.Dark;
        Save();
    }

    public static void CycleAccentColor()
    {
        Instance.AccentColor = Instance.AccentColor switch
        {
            MenuAccentColor.Cyan => MenuAccentColor.SLZOrange,
            MenuAccentColor.SLZOrange => MenuAccentColor.EmeraldGreen,
            MenuAccentColor.EmeraldGreen => MenuAccentColor.ElectricPurple,
            MenuAccentColor.ElectricPurple => MenuAccentColor.HotPink,
            _ => MenuAccentColor.Cyan
        };
        Save();
    }

    private static void SaveInternal()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonConvert.SerializeObject(_instance, Formatting.Indented);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed to save config: {ex.Message}");
        }
    }

    private static void ClampValues(BetterFusionConfigData cfg)
    {
        int rawTheme = (int)cfg.ThemeMode;
        if (rawTheme == 2)
        {
            cfg.ThemeMode = MenuThemeMode.Light;
        }
        else if (rawTheme != 0 && rawTheme != 1)
        {
            cfg.ThemeMode = MenuThemeMode.Dark;
        }

        cfg.ButtonCornerRadiusPx = Math.Clamp(cfg.ButtonCornerRadiusPx, 0f, 28f);
        cfg.KeyboardHitboxPaddingPx = Math.Clamp(cfg.KeyboardHitboxPaddingPx, 0f, 18f);
        cfg.BatteryPollIntervalSeconds = Math.Clamp(cfg.BatteryPollIntervalSeconds, 1f, 30f);
        cfg.MaxPacketsPerSecondPerPeer = Math.Clamp(cfg.MaxPacketsPerSecondPerPeer, 40, 2000);
        cfg.MaxPayloadBytes = Math.Clamp(cfg.MaxPayloadBytes, 8192, 1048576);
        cfg.MaxSpawnsPer5Seconds = Math.Clamp(cfg.MaxSpawnsPer5Seconds, 2, 100);
        cfg.MaxAvatarChangesPer10Seconds = Math.Clamp(cfg.MaxAvatarChangesPer10Seconds, 1, 20);
        cfg.MaxMetadataValueLength = Math.Clamp(cfg.MaxMetadataValueLength, 24, 256);
        cfg.FaceTimeTargetFps = Math.Clamp(cfg.FaceTimeTargetFps, 1f, 15f);
        cfg.FaceTimeResolution = Math.Clamp(cfg.FaceTimeResolution, 64, 256);
        cfg.MaxChatHistoryPerFriend = Math.Clamp(cfg.MaxChatHistoryPerFriend, 20, 500);
        cfg.MaxModDownloadMb = Math.Clamp(cfg.MaxModDownloadMb, 0, 4096);
        cfg.HostVoiceProximityMeters = Math.Clamp(cfg.HostVoiceProximityMeters, 8f, 120f);
        if (cfg.ServerRulesText == null)
        {
            cfg.ServerRulesText = string.Empty;
        }
        if (cfg.PublicLobbyRelayUrl == null)
        {
            cfg.PublicLobbyRelayUrl = string.Empty;
        }
    }
}
