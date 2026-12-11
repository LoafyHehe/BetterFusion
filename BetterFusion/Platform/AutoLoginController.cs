using BetterFusion.Core;
using HarmonyLib;
using LabFusion;
using LabFusion.Menu;
using LabFusion.Network;

namespace BetterFusion.Platform;

public static class AutoLoginController
{
    private static bool _installed;
    private static bool _attemptedThisSession;
    private static bool _userExplicitlyLoggedOut;
    private static bool _loginInProgress;

    public static bool AttemptedThisSession => _attemptedThisSession;
    public static bool UserExplicitlyLoggedOut => _userExplicitlyLoggedOut;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var onDelayed = AccessTools.Method(typeof(FusionMod), nameof(FusionMod.OnMainSceneInitializeDelayed));
            if (onDelayed != null)
            {
                harmony.Patch(onDelayed, postfix: new HarmonyMethod(typeof(AutoLoginController), nameof(OnMainSceneInitializeDelayedPostfix)));
            }

            var populatePages = AccessTools.Method(typeof(MenuPageHelper), nameof(MenuPageHelper.PopulatePages));
            if (populatePages != null)
            {
                harmony.Patch(populatePages, postfix: new HarmonyMethod(typeof(AutoLoginController), nameof(OnPopulatePagesPostfix)));
            }

            var logOutMethod = AccessTools.Method(typeof(NetworkLayerManager), nameof(NetworkLayerManager.LogOut));
            if (logOutMethod != null)
            {
                harmony.Patch(logOutMethod, prefix: new HarmonyMethod(typeof(AutoLoginController), nameof(OnLogOutPrefix)));
            }

            var logInMethod = AccessTools.Method(typeof(NetworkLayerManager), nameof(NetworkLayerManager.LogIn), new[] { typeof(NetworkLayer) });
            if (logInMethod != null)
            {
                harmony.Patch(logInMethod, postfix: new HarmonyMethod(typeof(AutoLoginController), nameof(OnLogInPostfix)));
            }

            NetworkLayer.OnLoggedInEvent += OnLoggedIn;
            NetworkLayer.OnLoggedOutEvent += OnLoggedOut;

            BetterFusionLogger.Info("AutoLoginController hooks installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing AutoLoginController", ex);
        }
    }

    private static void OnMainSceneInitializeDelayedPostfix()
    {
        TryAutoLogIn("OnMainSceneInitializeDelayed");
    }

    private static void OnPopulatePagesPostfix()
    {
        TryAutoLogIn("MenuPageHelper.PopulatePages");
    }

    private static void OnLogOutPrefix()
    {
        // When the user deliberately hits "Log Out" on the menu, do not auto-login again in this session
        _userExplicitlyLoggedOut = true;
        _loginInProgress = false;
        BetterFusionLogger.Info("[Auto-Login] User initiated manual Log Out. Auto-login paused for session.");
    }

    private static void OnLogInPostfix(NetworkLayer layer)
    {
        // If user manually initiates login, clear the explicit logout flag
        _userExplicitlyLoggedOut = false;
    }

    private static void OnLoggedIn(NetworkLayer layer)
    {
        _loginInProgress = false;
        _attemptedThisSession = true;
        BetterFusionLogger.Info($"[Auto-Login] Successfully authenticated into {layer?.Title}.");
    }

    private static void OnLoggedOut(NetworkLayer layer)
    {
        _loginInProgress = false;
    }

    public static void ResetStateAndRetry()
    {
        _userExplicitlyLoggedOut = false;
        _attemptedThisSession = false;
        _loginInProgress = false;
        TryAutoLogIn("ManualToggle");
    }

    public static void TryAutoLogIn(string source)
    {
        if (!BetterFusionConfig.Instance.AutoLogInOnStartup)
        {
            return;
        }

        if (_attemptedThisSession || _userExplicitlyLoggedOut || _loginInProgress)
        {
            return;
        }

        if (NetworkLayerManager.LoggedIn)
        {
            _attemptedThisSession = true;
            return;
        }

        try
        {
            var targetLayer = NetworkLayerManager.GetTargetLayer();
            if (targetLayer == null)
            {
                BetterFusionLogger.Warn("[Auto-Login] Cannot auto-login: No target layer available.");
                return;
            }

            _attemptedThisSession = true;
            _loginInProgress = true;
            BetterFusionLogger.Info($"[Auto-Login] Automatically logging into '{targetLayer.Title}' on startup via {source}...");
            NetworkLayerManager.LogIn(targetLayer);
        }
        catch (Exception ex)
        {
            _loginInProgress = false;
            BetterFusionLogger.Error($"[Auto-Login] Exception during auto-login attempt ({source})", ex);
        }
    }
}
