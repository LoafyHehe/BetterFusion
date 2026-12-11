using BetterFusion.Core;
using BetterFusion.Platform;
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

        var uiGroup = bfPage.AddElement<GroupElement>("UI & Navigation");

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

        var netGroup = bfPage.AddElement<GroupElement>("Platform & Security");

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
