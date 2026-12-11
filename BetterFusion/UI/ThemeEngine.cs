using BetterFusion.Core;
using HarmonyLib;
using Il2CppTMPro;
using LabFusion.Marrow.Proxies;
using LabFusion.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class ThemeEngine
{
    private static bool _installed;
    private static readonly Dictionary<int, Color> OriginalImageColors = new();
    private static readonly Dictionary<int, Color> OriginalTextColors = new();

    public static event Action? OnThemeChanged;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var populatePages = AccessTools.Method(typeof(MenuPageHelper), nameof(MenuPageHelper.PopulatePages));
            if (populatePages != null)
            {
                harmony.Patch(populatePages, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnRootStyledPostfix)));
            }

            var populateToolbar = AccessTools.Method(typeof(MenuToolbarHelper), nameof(MenuToolbarHelper.PopulateToolbar));
            if (populateToolbar != null)
            {
                harmony.Patch(populateToolbar, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnRootStyledPostfix)));
            }

            var populateButtons = AccessTools.Method(typeof(MenuButtonHelper), nameof(MenuButtonHelper.PopulateButtons));
            if (populateButtons != null)
            {
                harmony.Patch(populateButtons, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnRootStyledPostfix)));
            }

            var populateSettings = AccessTools.Method(typeof(MenuSettings), nameof(MenuSettings.PopulateSettings));
            if (populateSettings != null)
            {
                harmony.Patch(populateSettings, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnRootStyledPostfix)));
            }

            var populateLogIn = AccessTools.Method(typeof(MenuLogIn), nameof(MenuLogIn.PopulateLogIn));
            if (populateLogIn != null)
            {
                harmony.Patch(populateLogIn, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnRootStyledPostfix)));
            }

            var showPage = AccessTools.Method(typeof(MenuPage), nameof(MenuPage.ShowPage));
            if (showPage != null)
            {
                harmony.Patch(showPage, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnMenuPageShownPostfix)));
            }

            BetterFusionLogger.Info("ThemeEngine hooks installed (Original Dark + Inverted Light).");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ThemeEngine install error: {ex.Message}");
        }
    }

    private static void OnRootStyledPostfix(GameObject __0)
    {
        if (__0 != null)
        {
            ApplyCurrentTheme(__0);
        }
    }

    private static void OnMenuPageShownPostfix(MenuPage __instance)
    {
        if (__instance != null)
        {
            ApplyCurrentTheme(__instance.gameObject);
        }
    }

    public static void ApplyCurrentTheme(GameObject? root = null)
    {
        root ??= MenuCreator.MenuGameObject;
        if (root == null)
        {
            return;
        }

        try
        {
            bool invertToLight = BetterFusionConfig.Instance.ThemeMode == MenuThemeMode.Light;

            var images = root.GetComponentsInChildren<Image>(true);
            foreach (var img in images)
            {
                if (img == null || ShouldSkipImage(img))
                {
                    continue;
                }

                int id = img.GetInstanceID();
                if (!OriginalImageColors.TryGetValue(id, out Color orig))
                {
                    orig = img.color;
                    OriginalImageColors[id] = orig;
                }

                img.color = invertToLight ? InvertRgb(orig) : orig;
            }

            var texts = root.GetComponentsInChildren<TMP_Text>(true);
            foreach (var txt in texts)
            {
                if (txt == null)
                {
                    continue;
                }

                int id = txt.GetInstanceID();
                if (!OriginalTextColors.TryGetValue(id, out Color orig))
                {
                    orig = txt.color;
                    OriginalTextColors[id] = orig;
                }

                txt.color = invertToLight ? InvertRgb(orig) : orig;
            }

            OnThemeChanged?.Invoke();
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ThemeEngine apply error: {ex.Message}");
        }
    }

    public static Color InvertRgb(Color original)
    {
        return new Color(
            Mathf.Clamp01(1f - original.r),
            Mathf.Clamp01(1f - original.g),
            Mathf.Clamp01(1f - original.b),
            original.a);
    }

    private static bool ShouldSkipImage(Image img)
    {
        string name = img.gameObject.name;
        return name.Contains("Avatar", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Preview", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Thumbnail", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Photo", StringComparison.OrdinalIgnoreCase);
    }
}
