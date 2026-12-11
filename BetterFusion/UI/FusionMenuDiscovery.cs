using BetterFusion.Core;
using BetterFusion.Gamemodes;
using BetterFusion.Gameplay;
using BetterFusion.Matchmaking;
using BetterFusion.Platform;
using BetterFusion.Security;
using HarmonyLib;
using LabFusion.Marrow.Proxies;
using LabFusion.Menu;
using UnityEngine;

namespace BetterFusion.UI;

public static class FusionMenuDiscovery
{
    private static bool _installed;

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

        var historyGroup = bfPage.AddElement<GroupElement>("Favorites & Recent Servers");
        historyGroup.AddElement<FunctionElement>("Favorite Current Server")
            .WithColor(Color.yellow)
            .Do(() =>
            {
                string code = LabFusion.Network.NetworkHelper.GetServerCode() ?? string.Empty;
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

        ThemeEngine.ApplyCurrentTheme(MenuRoot);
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
