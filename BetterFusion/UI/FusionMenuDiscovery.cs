using BetterFusion.Core;
using BetterFusion.Gamemodes;
using BetterFusion.Gameplay;
using BetterFusion.Matchmaking;
using BetterFusion.Optimization;
using BetterFusion.Platform;
using BetterFusion.Security;
using BetterFusion.Social;
using HarmonyLib;
using LabFusion.Marrow.Proxies;
using LabFusion.Menu;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.UI;

public static class FusionMenuDiscovery
{
    private static bool _installed;
    private static bool _dynamicListenersAttached;

    private static GroupElement? _relayListGroup;
    private static GroupElement? _downloaderGroup;
    private static GroupElement? _voteDynamicGroup;
    private static GroupElement? _teleportDynamicGroup;
    private static GroupElement? _voicePolicyGroup;

    public static GameObject? MenuRoot => MenuCreator.MenuGameObject;
    public static MenuPage? RootPage => MenuPageHelper.RootPage;
    public static MenuPopups? Popups => MenuCreator.MenuPopups;
    public static MenuToolbar? Toolbar => MenuCreator.MenuPopups != null ? MenuCreator.MenuPopups.Toolbar : null;
    public static Keyboard? Keyboard => MenuCreator.MenuPopups != null ? MenuCreator.MenuPopups.Keyboard : null;

    public static event Action<GameObject>? OnMenuSpawnedEvent;
    public static event Action<GameObject>? OnToolbarPopulatedEvent;
    public static event Action<GameObject>? OnSettingsPopulatedEvent;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var onMenuSpawned = AccessTools.Method(typeof(MenuCreator), "OnMenuSpawned");
            if (onMenuSpawned != null)
            {
                harmony.Patch(onMenuSpawned, postfix: new HarmonyMethod(typeof(FusionMenuDiscovery), nameof(OnMenuSpawnedPostfix)));
            }

            var populateToolbar = AccessTools.Method(typeof(MenuToolbarHelper), nameof(MenuToolbarHelper.PopulateToolbar));
            if (populateToolbar != null)
            {
                harmony.Patch(populateToolbar, postfix: new HarmonyMethod(typeof(FusionMenuDiscovery), nameof(OnPopulateToolbarPostfix)));
            }

            var populateSettings = AccessTools.Method(typeof(MenuSettings), nameof(MenuSettings.PopulateSettings));
            if (populateSettings != null)
            {
                harmony.Patch(populateSettings, postfix: new HarmonyMethod(typeof(FusionMenuDiscovery), nameof(OnPopulateSettingsPostfix)));
            }

            BetterFusionLogger.Info("FusionMenuDiscovery hooks installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing FusionMenuDiscovery", ex);
        }
    }

    private static void OnMenuSpawnedPostfix()
    {
        try
        {
            var root = MenuCreator.MenuGameObject;
            if (root == null)
            {
                return;
            }

            NavBarDockController.AttachToMenu(root);
            KeyboardGapProtectionPatch.ApplyToKeyboard(Keyboard != null ? Keyboard.gameObject : null);
            ButtonCornerRoundingPatch.ApplyToHierarchy(root);
            BatteryHudIntegrator.AttachToMenu(root);

            OnMenuSpawnedEvent?.Invoke(root);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("OnMenuSpawnedPostfix error", ex);
        }
    }

    private static void OnPopulateToolbarPostfix(GameObject toolbar)
    {
        try
        {
            if (toolbar == null)
            {
                return;
            }

            NavBarDockController.AttachToToolbar(toolbar);
            ButtonCornerRoundingPatch.ApplyToHierarchy(toolbar);
            OnToolbarPopulatedEvent?.Invoke(toolbar);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("OnPopulateToolbarPostfix error", ex);
        }
    }

    private static void OnPopulateSettingsPostfix(GameObject settingsPage)
    {
        try
        {
            if (settingsPage == null)
            {
                return;
            }

            InjectBetterFusionSettings(settingsPage);
            OnSettingsPopulatedEvent?.Invoke(settingsPage);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Could not inject Better Fusion settings category: {ex.Message}");
        }
    }

    private static void InjectBetterFusionSettings(GameObject settingsPage)
    {
        var optionsTransform = settingsPage.transform.Find("scrollRect_Options/Viewport/Content");
        var categoriesTransform = settingsPage.transform.Find("scrollRect_Categories/Viewport/Content");
        if (optionsTransform == null || categoriesTransform == null)
        {
            return;
        }

        var rootPage = optionsTransform.GetComponent<PageElement>();
        var categoriesRoot = categoriesTransform.GetComponent<PageElement>();
        if (rootPage == null || categoriesRoot == null || categoriesRoot.Pages.Count == 0)
        {
            return;
        }

        var bfPage = rootPage.AddPage("Better Fusion");
        var defaultCat = categoriesRoot.Pages[0];
        defaultCat.AddElement<FunctionElement>("Better Fusion").Link(bfPage).WithColor(new Color(0.75f, 0.9f, 1f, 1f));

        // 1. UI, Theme & HUD
        var uiGroup = bfPage.AddElement<GroupElement>("UI, Theme & HUD");

        FunctionElement? themeBtn = null;
        themeBtn = uiGroup.AddElement<FunctionElement>($"Theme: {BetterFusionConfig.Instance.ThemeMode}")
            .Do(() =>
            {
                BetterFusionConfig.CycleThemeMode();
                ThemeEngine.ApplyCurrentTheme(MenuRoot);
                if (themeBtn != null)
                {
                    themeBtn.Title = $"Theme: {BetterFusionConfig.Instance.ThemeMode}";
                }
            });

        FunctionElement? dockBtn = null;
        dockBtn = uiGroup.AddElement<FunctionElement>($"Toolbar Dock: {BetterFusionConfig.Instance.NavBarDock}")
            .Do(() =>
            {
                BetterFusionConfig.CycleNavBarDock();
                NavBarDockController.ApplyCurrentDock();
                if (dockBtn != null)
                {
                    dockBtn.Title = $"Toolbar Dock: {BetterFusionConfig.Instance.NavBarDock}";
                }
            });

        FunctionElement? roundingBtn = null;
        roundingBtn = uiGroup.AddElement<FunctionElement>($"Rounding: {GetRoundingLabel(BetterFusionConfig.Instance.ButtonCornerRadiusPx)}")
            .Do(() =>
            {
                BetterFusionConfig.CycleCornerRounding();
                if (MenuRoot != null)
                {
                    ButtonCornerRoundingPatch.ApplyToHierarchy(MenuRoot);
                }
                if (roundingBtn != null)
                {
                    roundingBtn.Title = $"Rounding: {GetRoundingLabel(BetterFusionConfig.Instance.ButtonCornerRadiusPx)}";
                }
            });

        uiGroup.AddElement<BoolElement>("Wristwatch Smartwatch")
            .WithValue(BetterFusionConfig.Instance.EnableWristwatchHud)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableWristwatchHud = v;
                BetterFusionConfig.Save();
                WristwatchHud.RefreshVisibility();
            };

        uiGroup.AddElement<BoolElement>("VR Battery Readout")
            .WithValue(BetterFusionConfig.Instance.ShowBatteryTelemetry)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.ShowBatteryTelemetry = v;
                BetterFusionConfig.Save();
                BatteryHudIntegrator.RefreshVisibility();
            };

        uiGroup.AddElement<BoolElement>("Keyboard Gap Protection")
            .WithValue(BetterFusionConfig.Instance.EnableKeyboardGapProtection)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableKeyboardGapProtection = v;
                BetterFusionConfig.Save();
                KeyboardGapProtectionPatch.ApplyToKeyboard(Keyboard != null ? Keyboard.gameObject : null);
            };

        // 2. Public Lobby Relay & Auto-Reconnect (#1 & #12)
        var relayGroup = bfPage.AddElement<GroupElement>("Public Relay & Reconnect");

        relayGroup.AddElement<BoolElement>("Public Lobby Relay")
            .WithValue(BetterFusionConfig.Instance.EnablePublicLobbyRelay)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnablePublicLobbyRelay = v;
                BetterFusionConfig.Save();
            };

        var relayUrlElem = relayGroup.AddElement<StringElement>("Relay JSON URL");
        relayUrlElem.EmptyFormat = "Optional HTTPS relay URL";
        relayUrlElem.Value = BetterFusionConfig.Instance.PublicLobbyRelayUrl;
        relayUrlElem.OnValueChanged += (val) =>
        {
            BetterFusionConfig.Instance.PublicLobbyRelayUrl = val?.Trim() ?? string.Empty;
            BetterFusionConfig.Save();
        };

        relayGroup.AddElement<FunctionElement>("Refresh Relay Servers")
            .WithColor(Color.cyan)
            .Do(() =>
            {
                PublicLobbyRelay.RefreshRelayServers();
                RebuildRelayList();
            });

        relayGroup.AddElement<BoolElement>("Auto-Reconnect On Drop")
            .WithValue(BetterFusionConfig.Instance.AutoReconnectOnDrop)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.AutoReconnectOnDrop = v;
                BetterFusionConfig.Save();
            };

        relayGroup.AddElement<BoolElement>("Auto-Rejoin After Crash")
            .WithValue(BetterFusionConfig.Instance.AutoRejoinAfterCrash)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.AutoRejoinAfterCrash = v;
                BetterFusionConfig.Save();
            };

        relayGroup.AddElement<FunctionElement>("Rejoin Last Server")
            .WithColor(Color.green)
            .Do(() =>
            {
                if (!ConnectionStabilityMonitor.TryQuickReconnect())
                {
                    Notifier.Send(new Notification
                    {
                        Title = "No Reconnect Target",
                        Message = "No recent server code recorded yet (or not logged in).",
                        Type = NotificationType.WARNING,
                        SaveToMenu = false,
                        ShowPopup = true,
                        PopupLength = 3f
                    });
                }
            });

        relayGroup.AddElement<FunctionElement>("Cancel Auto-Reconnect")
            .WithColor(Color.yellow)
            .Do(() => ConnectionStabilityMonitor.CancelAutoReconnect());

        _relayListGroup = bfPage.AddElement<GroupElement>("Discovered Relay Servers");
        RebuildRelayList();

        // 3. Mod & Avatar Downloader Guard (#2)
        _downloaderGroup = bfPage.AddElement<GroupElement>("Downloader Guard");
        RebuildDownloaderGroup();

        // 4. Host Anti-Griefing & Lag Reducer
        var hostGroup = bfPage.AddElement<GroupElement>("Host & Anti-Griefing");

        hostGroup.AddElement<FunctionElement>("Freeze / Unfreeze Props")
            .WithColor(Color.yellow)
            .Do(() => HostControlSuite.ToggleFreezeAllProps());

        hostGroup.AddElement<FunctionElement>("Purge Loose Props")
            .WithColor(Color.red)
            .Do(() => HostControlSuite.PurgeUnheldProps());

        hostGroup.AddElement<BoolElement>("Lock Dev Tools (Host Only)")
            .WithValue(BetterFusionConfig.Instance.BlacklistDevToolsForGuests)
            .OnValueChanged += (v) => HostControlSuite.ToggleDevToolsGuestBlacklist();

        hostGroup.AddElement<BoolElement>("Avatar Lag Reducer (Quest)")
            .WithValue(BetterFusionConfig.Instance.EnableAvatarLagReducer)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableAvatarLagReducer = v;
                BetterFusionConfig.Save();
            };

        // 5. Host Teleport & Spawn Point Tools (#9)
        _teleportDynamicGroup = bfPage.AddElement<GroupElement>("Host Teleport & Spawn Tools");
        RebuildTeleportGroup();

        // 6. Vote Polls & Server Rules (#7)
        var rulesGroup = bfPage.AddElement<GroupElement>("Server Rules & Voting");

        rulesGroup.AddElement<FunctionElement>("View Server Rules")
            .WithColor(Color.cyan)
            .Do(() => LobbyGovernanceSuite.ShowRulesPopupNow());

        rulesGroup.AddElement<BoolElement>("Show Rules Popup On Join")
            .WithValue(BetterFusionConfig.Instance.ShowServerRulesOnJoin)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.ShowServerRulesOnJoin = v;
                BetterFusionConfig.Save();
            };

        var rulesElem = rulesGroup.AddElement<StringElement>("Host Rules Text");
        rulesElem.EmptyFormat = "Enter server rules text...";
        rulesElem.Value = BetterFusionConfig.Instance.ServerRulesText;
        rulesElem.OnValueChanged += (val) =>
        {
            BetterFusionConfig.Instance.ServerRulesText = val ?? string.Empty;
            BetterFusionConfig.Save();
        };

        rulesGroup.AddElement<FunctionElement>("Broadcast Rules (Host)")
            .WithColor(Color.green)
            .Do(() => LobbyGovernanceSuite.BroadcastServerRulesNow());

        rulesGroup.AddElement<BoolElement>("Allow Player Vote Polls (Host)")
            .WithValue(BetterFusionConfig.Instance.AllowPlayerVotes)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.AllowPlayerVotes = v;
                BetterFusionConfig.Save();
            };

        _voteDynamicGroup = bfPage.AddElement<GroupElement>("Active Polls, Vote-Kick & Vote-Map");
        RebuildVoteGroup();

        // 7. Host-Only Proximity Voice Policy (#11 Host Only)
        _voicePolicyGroup = bfPage.AddElement<GroupElement>("Server Voice Policy (Host Only)");
        RebuildVoicePolicyGroup();

        // 8. Minigames & Spectator
        var gamesGroup = bfPage.AddElement<GroupElement>("Minigames & Spectator");

        gamesGroup.AddElement<BoolElement>("Spectator Ghost (Noclip)")
            .WithValue(BetterFusionConfig.Instance.EnableGhostSpectator)
            .OnValueChanged += (v) => SpectatorGhostMode.SetGhostMode(v);

        gamesGroup.AddElement<FunctionElement>("Start Infection (Zombie Tag)")
            .WithColor(new Color(0.2f, 0.9f, 0.4f))
            .Do(() => MinigamesSuite.StartInfection());

        gamesGroup.AddElement<FunctionElement>("Start Hide & Seek")
            .WithColor(new Color(0.9f, 0.6f, 0.1f))
            .Do(() => MinigamesSuite.StartHideAndSeek());

        gamesGroup.AddElement<FunctionElement>("Stop Active Minigame")
            .WithColor(Color.red)
            .Do(() => MinigamesSuite.StopCurrentMinigame());

        // 9. Platform & Network
        var netGroup = bfPage.AddElement<GroupElement>("Platform & Network");

        netGroup.AddElement<BoolElement>("Auto Log-In On Startup")
            .WithValue(BetterFusionConfig.Instance.AutoLogInOnStartup)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.AutoLogInOnStartup = v;
                BetterFusionConfig.Save();
                if (v)
                {
                    AutoLoginController.ResetStateAndRetry();
                }
            };

        FunctionElement? layerModeBtn = null;
        layerModeBtn = netGroup.AddElement<FunctionElement>(
                $"Layer Mode: {BetterFusionConfig.Instance.NetworkOverride} ({PlatformDetector.Profile})")
            .Do(() =>
            {
                BetterFusionConfig.CycleNetworkOverride();
                if (layerModeBtn != null)
                {
                    layerModeBtn.Title = $"Layer Mode: {BetterFusionConfig.Instance.NetworkOverride} ({PlatformDetector.Profile})";
                }
            });

        netGroup.AddElement<BoolElement>("Packet & Crash Hardening")
            .WithValue(BetterFusionConfig.Instance.EnableSecurityHardening)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableSecurityHardening = v;
                BetterFusionConfig.Save();
            };

        // 10. Social & FaceTime
        var socialGroup = bfPage.AddElement<GroupElement>("Social & FaceTime");
        socialGroup.AddElement<BoolElement>("Voice Calling")
            .WithValue(BetterFusionConfig.Instance.EnableVoiceCalls)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableVoiceCalls = v;
                BetterFusionConfig.Save();
            };

        socialGroup.AddElement<BoolElement>("FaceTime POV Video")
            .WithValue(BetterFusionConfig.Instance.EnableFaceTimeVideo)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableFaceTimeVideo = v;
                BetterFusionConfig.Save();
            };

        // 11. Favorites & Recent Servers
        var historyGroup = bfPage.AddElement<GroupElement>("Favorites & Recent Servers");
        historyGroup.AddElement<FunctionElement>("Favorite Current Server")
            .WithColor(Color.yellow)
            .Do(() =>
            {
                string code = NetworkHelper.GetServerCode() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(code))
                {
                    var info = LabFusion.Network.LobbyInfoManager.LobbyInfo;
                    ServerHistoryManager.RecordServer(
                        info?.LobbyName ?? "Current Server",
                        info?.LobbyHostName ?? "Host",
                        code,
                        info?.LevelTitle ?? "Current Level",
                        code);

                    var match = ServerHistoryManager.GetRecentHistory(10)
                        .FirstOrDefault(e => e.ServerCode.Equals(code, StringComparison.OrdinalIgnoreCase));
                    if (match != null && !match.IsFavorite)
                    {
                        ServerHistoryManager.ToggleFavorite(match);
                    }
                }
            });

        foreach (var fav in ServerHistoryManager.GetFavorites().Take(4))
        {
            if (string.IsNullOrWhiteSpace(fav.ServerCode))
            {
                continue;
            }

            string capturedCode = fav.ServerCode;
            historyGroup.AddElement<FunctionElement>($"★ {fav.ServerName} ({capturedCode})")
                .WithColor(new Color(1f, 0.88f, 0.45f, 1f))
                .Do(() => ConnectionStabilityMonitor.TryJoinLobbyByCode(capturedCode));
        }

        foreach (var recent in ServerHistoryManager.GetRecentHistory(6))
        {
            if (recent.IsFavorite || string.IsNullOrWhiteSpace(recent.ServerCode))
            {
                continue;
            }

            string capturedCode = recent.ServerCode;
            historyGroup.AddElement<FunctionElement>($"Join {recent.ServerName} ({capturedCode})")
                .Do(() => ConnectionStabilityMonitor.TryJoinLobbyByCode(capturedCode));
        }

        // 12. Story Mode & Campaign Optimizer
        var storyGroup = bfPage.AddElement<GroupElement>("Story Mode & Campaign Optimizer");

        storyGroup.AddElement<BoolElement>("Safe Story Despawn")
            .WithValue(BetterFusionConfig.Instance.StoryModeSafeDespawn)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.StoryModeSafeDespawn = v;
                BetterFusionConfig.Save();
            };

        storyGroup.AddElement<BoolElement>("Campaign Lag Reducer")
            .WithValue(BetterFusionConfig.Instance.EnableStoryModeLagReducer)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableStoryModeLagReducer = v;
                BetterFusionConfig.Save();
            };

        storyGroup.AddElement<FunctionElement>("Safe Despawn Spawn-Gun Props")
            .WithColor(Color.yellow)
            .Do(() => StoryModeOptimizer.ExecuteSafeDespawnNow());

        // 13. Physics & Limbs (Finger Physics & Leg Grabbing)
        var physicsGroup = bfPage.AddElement<GroupElement>("Physics & Limbs");

        physicsGroup.AddElement<BoolElement>("Realistic Physical Fingers")
            .WithValue(BetterFusionConfig.Instance.EnablePhysicalFingers)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnablePhysicalFingers = v;
                BetterFusionConfig.Save();
            };

        physicsGroup.AddElement<BoolElement>("Anatomical Finger Limits")
            .WithValue(BetterFusionConfig.Instance.RealisticFingerLimits)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.RealisticFingerLimits = v;
                BetterFusionConfig.Save();
            };

        physicsGroup.AddElement<BoolElement>("Grabbable Player Legs")
            .WithValue(BetterFusionConfig.Instance.EnableGrabbableLegs)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnableGrabbableLegs = v;
                BetterFusionConfig.Save();
            };

        physicsGroup.AddElement<BoolElement>("Dynamic Leg Physics on Grab")
            .WithValue(BetterFusionConfig.Instance.EnablePhysicalLegInteractions)
            .OnValueChanged += (v) =>
            {
                BetterFusionConfig.Instance.EnablePhysicalLegInteractions = v;
                BetterFusionConfig.Save();
            };

        EnsureDynamicEventListeners();
        ThemeEngine.ApplyCurrentTheme(MenuRoot);
    }

    private static void EnsureDynamicEventListeners()
    {
        if (_dynamicListenersAttached)
        {
            return;
        }

        _dynamicListenersAttached = true;
        PublicLobbyRelay.OnRelayUpdated += RebuildRelayList;
        LobbyGovernanceSuite.OnGovernanceChanged += RebuildVoteGroup;
        HostVoicePolicyManager.OnVoicePolicyChanged += RebuildVoicePolicyGroup;
        MultiplayerHooking.OnStartedServer += RebuildAllDynamicGroups;
        MultiplayerHooking.OnJoinedServer += RebuildAllDynamicGroups;
        MultiplayerHooking.OnPlayerJoined += (_) => RebuildAllDynamicGroups();
        MultiplayerHooking.OnPlayerLeft += (_) => RebuildAllDynamicGroups();
        MultiplayerHooking.OnDisconnected += RebuildAllDynamicGroups;
    }

    private static void RebuildAllDynamicGroups()
    {
        RebuildRelayList();
        RebuildTeleportGroup();
        RebuildVoteGroup();
        RebuildVoicePolicyGroup();
        RebuildDownloaderGroup();
    }

    private static void RebuildRelayList()
    {
        if (_relayListGroup == null)
        {
            return;
        }

        try
        {
            _relayListGroup.RemoveElements();
            var lobbies = PublicLobbyRelay.GetDiscoveredLobbies();
            if (lobbies.Count == 0)
            {
                _relayListGroup.AddElement<FunctionElement>("No relay servers found yet (Tap Refresh)")
                    .Do(() => PublicLobbyRelay.RefreshRelayServers());
            }
            else
            {
                foreach (var entry in lobbies.Take(6))
                {
                    string code = entry.ServerCode;
                    _relayListGroup.AddElement<FunctionElement>($"[{entry.Source}] {entry.ServerName} ({code})")
                        .WithColor(Color.cyan)
                        .Do(() => ConnectionStabilityMonitor.TryJoinLobbyByCode(code));
                }
            }

            ApplyUiPolishToGroup(_relayListGroup);
        }
        catch
        {
            // Ignore UI rebuild during scene teardown
        }
    }

    private static void RebuildDownloaderGroup()
    {
        if (_downloaderGroup == null)
        {
            return;
        }

        try
        {
            _downloaderGroup.RemoveElements();

            FunctionElement? statusBtn = null;
            statusBtn = _downloaderGroup.AddElement<FunctionElement>($"Status: {DownloaderGuard.GetStatusSummary()}")
                .Do(() =>
                {
                    if (statusBtn != null)
                    {
                        statusBtn.Title = $"Status: {DownloaderGuard.GetStatusSummary()}";
                    }
                });

            _downloaderGroup.AddElement<BoolElement>("Enable Downloader Guard")
                .WithValue(BetterFusionConfig.Instance.EnableDownloadGuard)
                .OnValueChanged += (v) =>
                {
                    BetterFusionConfig.Instance.EnableDownloadGuard = v;
                    BetterFusionConfig.Save();
                };

            FunctionElement? limitBtn = null;
            limitBtn = _downloaderGroup.AddElement<FunctionElement>($"Size Limit: {DownloaderGuard.GetLimitLabel()}")
                .Do(() =>
                {
                    DownloaderGuard.CycleDownloadLimitMb();
                    if (limitBtn != null)
                    {
                        limitBtn.Title = $"Size Limit: {DownloaderGuard.GetLimitLabel()}";
                    }
                });

            _downloaderGroup.AddElement<BoolElement>("Block All Auto-Downloads")
                .WithValue(BetterFusionConfig.Instance.BlockAutoModDownloads)
                .OnValueChanged += (v) =>
                {
                    BetterFusionConfig.Instance.BlockAutoModDownloads = v;
                    BetterFusionConfig.Save();
                };

            _downloaderGroup.AddElement<FunctionElement>("Cancel Active & Queued Downloads")
                .WithColor(Color.red)
                .Do(() =>
                {
                    DownloaderGuard.CancelAllDownloads();
                    RebuildDownloaderGroup();
                });

            ApplyUiPolishToGroup(_downloaderGroup);
        }
        catch
        {
            // Ignore UI rebuild during scene teardown
        }
    }

    private static void RebuildTeleportGroup()
    {
        if (_teleportDynamicGroup == null)
        {
            return;
        }

        try
        {
            _teleportDynamicGroup.RemoveElements();

            if (!NetworkInfo.HasServer || !NetworkInfo.IsHost)
            {
                _teleportDynamicGroup.AddElement<FunctionElement>(
                    NetworkInfo.HasServer ? "Host Only: Available while hosting" : "Host a lobby to use Teleport & Spawn Tools");
                ApplyUiPolishToGroup(_teleportDynamicGroup);
                return;
            }

            _teleportDynamicGroup.AddElement<FunctionElement>("Bring All Players To Me")
                .WithColor(Color.cyan)
                .Do(() => HostTeleportSuite.BringAllPlayersToHost());

            _teleportDynamicGroup.AddElement<FunctionElement>(
                    HostTeleportSuite.IsSpawnLocked ? "Unlock Safe Spawn Point" : "Set & Lock Safe Spawn Here")
                .WithColor(HostTeleportSuite.IsSpawnLocked ? Color.yellow : Color.green)
                .Do(() =>
                {
                    HostTeleportSuite.ToggleSpawnLock();
                    RebuildTeleportGroup();
                });

            foreach (var pid in PlayerIDManager.PlayerIDs.Where(p => p != null && p.IsValid && !p.IsMe).Take(5))
            {
                pid.TryGetDisplayName(out var name);
                string cleanName = NetworkSecurityValidator.SanitizeDisplayText(name ?? pid.PlatformID, 20);
                var captured = pid;

                _teleportDynamicGroup.AddElement<FunctionElement>($"TP To {cleanName}")
                    .Do(() => HostTeleportSuite.TeleportToPlayer(captured));

                _teleportDynamicGroup.AddElement<FunctionElement>($"Bring {cleanName}")
                    .Do(() => HostTeleportSuite.BringPlayerToHost(captured));
            }

            ApplyUiPolishToGroup(_teleportDynamicGroup);
        }
        catch
        {
            // Ignore UI rebuild during scene teardown
        }
    }

    private static void RebuildVoteGroup()
    {
        if (_voteDynamicGroup == null)
        {
            return;
        }

        try
        {
            _voteDynamicGroup.RemoveElements();

            if (!NetworkInfo.HasServer)
            {
                _voteDynamicGroup.AddElement<FunctionElement>("Join or host a lobby to start Vote Polls");
                ApplyUiPolishToGroup(_voteDynamicGroup);
                return;
            }

            var poll = LobbyGovernanceSuite.CurrentPoll;
            if (poll.IsActive)
            {
                _voteDynamicGroup.AddElement<FunctionElement>(
                    $"Poll: {poll.Kind} {poll.TargetLabel} ({poll.YesVotes}/{poll.NeededVotes} Yes, {poll.NoVotes} No)");

                _voteDynamicGroup.AddElement<FunctionElement>("Vote YES")
                    .WithColor(Color.green)
                    .Do(() => LobbyGovernanceSuite.CastVote(true));

                _voteDynamicGroup.AddElement<FunctionElement>("Vote NO")
                    .WithColor(Color.red)
                    .Do(() => LobbyGovernanceSuite.CastVote(false));

                if (NetworkInfo.IsHost)
                {
                    _voteDynamicGroup.AddElement<FunctionElement>("Host: Force Pass Poll")
                        .WithColor(Color.yellow)
                        .Do(() => LobbyGovernanceSuite.HostPassPoll());

                    _voteDynamicGroup.AddElement<FunctionElement>("Host: Cancel Poll")
                        .WithColor(Color.red)
                        .Do(() => LobbyGovernanceSuite.HostCancelPoll());
                }
            }
            else
            {
                foreach (var pid in PlayerIDManager.PlayerIDs.Where(p => p != null && p.IsValid && !p.IsMe && !p.IsHost).Take(4))
                {
                    pid.TryGetDisplayName(out var name);
                    string cleanName = NetworkSecurityValidator.SanitizeDisplayText(name ?? pid.PlatformID, 22);
                    var captured = pid;

                    _voteDynamicGroup.AddElement<FunctionElement>($"Vote-Kick: {cleanName}")
                        .WithColor(new Color(1f, 0.65f, 0.4f, 1f))
                        .Do(() => LobbyGovernanceSuite.StartVoteKick(captured));
                }

                foreach (var lvl in LobbyGovernanceSuite.GetInstalledLevels(4))
                {
                    string barcode = lvl.Barcode;
                    string title = lvl.Title;
                    _voteDynamicGroup.AddElement<FunctionElement>($"Vote-Map: {title}")
                        .WithColor(Color.cyan)
                        .Do(() => LobbyGovernanceSuite.StartVoteMap(barcode, title));
                }
            }

            ApplyUiPolishToGroup(_voteDynamicGroup);
        }
        catch
        {
            // Ignore UI rebuild during scene teardown
        }
    }

    private static void RebuildVoicePolicyGroup()
    {
        if (_voicePolicyGroup == null)
        {
            return;
        }

        try
        {
            _voicePolicyGroup.RemoveElements();

            bool canEdit = HostVoicePolicyManager.CanLocalControlVoice;

            _voicePolicyGroup.AddElement<FunctionElement>(HostVoicePolicyManager.GetStatusLabel())
                .WithColor(canEdit ? Color.cyan : Color.gray)
                .Do(() => HostVoicePolicyManager.TryToggleVoiceMode());

            _voicePolicyGroup.AddElement<FunctionElement>(
                    HostVoicePolicyManager.ActiveVoiceMode == ServerVoiceMode.GlobalRadio
                        ? "Voice Range: Lobby-Wide (Global Radio)"
                        : $"Proximity Range: {HostVoicePolicyManager.ActiveRangeMeters:0}m")
                .WithColor(canEdit ? Color.white : Color.gray)
                .Do(() => HostVoicePolicyManager.TryCycleProximityRange());

            ApplyUiPolishToGroup(_voicePolicyGroup);
        }
        catch
        {
            // Ignore UI rebuild during scene teardown
        }
    }

    private static void ApplyUiPolishToGroup(GroupElement group)
    {
        ButtonCornerRoundingPatch.ApplyToHierarchy(group.gameObject);
        ThemeEngine.ApplyCurrentTheme(group.gameObject);
    }

    private static string GetRoundingLabel(float radius)
    {
        return radius switch
        {
            <= 0.5f => "Off (0px)",
            <= 10f => "Subtle (8px)",
            <= 16f => "Sleek (14px)",
            <= 22f => "Extra (20px)",
            _ => "Pill (26px)"
        };
    }
}
