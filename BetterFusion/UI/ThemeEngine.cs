using BetterFusion.Core;
using HarmonyLib;
using Il2CppTMPro;
using LabFusion.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class ThemeEngine
{
    private static bool _installed;

    public static event Action? OnThemeChanged;

    public static Color GetAccentColor(MenuAccentColor accent)
    {
        return accent switch
        {
            MenuAccentColor.Cyan => new Color(0.0f, 0.85f, 1.0f, 1.0f),
            MenuAccentColor.SLZOrange => new Color(1.0f, 0.45f, 0.05f, 1.0f),
            MenuAccentColor.EmeraldGreen => new Color(0.15f, 0.85f, 0.45f, 1.0f),
            MenuAccentColor.ElectricPurple => new Color(0.7f, 0.35f, 1.0f, 1.0f),
            MenuAccentColor.HotPink => new Color(1.0f, 0.25f, 0.65f, 1.0f),
            _ => new Color(0.0f, 0.85f, 1.0f, 1.0f)
        };
    }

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
                harmony.Patch(populatePages, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnPopulatePagesPostfix)));
            }

            var populateToolbar = AccessTools.Method(typeof(MenuToolbarHelper), nameof(MenuToolbarHelper.PopulateToolbar));
            if (populateToolbar != null)
            {
                harmony.Patch(populateToolbar, postfix: new HarmonyMethod(typeof(ThemeEngine), nameof(OnPopulateToolbarPostfix)));
            }

            BetterFusionLogger.Info("ThemeEngine hooks installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ThemeEngine install error: {ex.Message}");
        }
    }

    private static void OnPopulatePagesPostfix(GameObject root)
    {
        ApplyCurrentTheme(root);
    }

    private static void OnPopulateToolbarPostfix(GameObject toolbar)
    {
        ApplyCurrentTheme(toolbar);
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
            var mode = BetterFusionConfig.Instance.ThemeMode;
            var accent = GetAccentColor(BetterFusionConfig.Instance.AccentColor);

            Color panelBg;
            Color buttonBg;
            Color textColor;
            Color subtextColor;

            switch (mode)
            {
                case MenuThemeMode.CleanLight:
                    panelBg = new Color(0.93f, 0.95f, 0.97f, 0.96f);
                    buttonBg = new Color(1.0f, 1.0f, 1.0f, 0.95f);
                    textColor = new Color(0.08f, 0.12f, 0.18f, 1.0f);
                    subtextColor = new Color(0.28f, 0.34f, 0.42f, 1.0f);
                    break;

                case MenuThemeMode.MidnightOled:
                    panelBg = new Color(0.03f, 0.04f, 0.06f, 0.97f);
                    buttonBg = new Color(0.08f, 0.10f, 0.14f, 0.95f);
                    textColor = new Color(0.92f, 0.95f, 0.98f, 1.0f);
                    subtextColor = new Color(0.60f, 0.65f, 0.72f, 1.0f);
                    break;

                case MenuThemeMode.CharcoalDark:
                default:
                    panelBg = new Color(0.10f, 0.12f, 0.15f, 0.95f);
                    buttonBg = new Color(0.16f, 0.19f, 0.24f, 0.92f);
                    textColor = new Color(0.94f, 0.96f, 0.98f, 1.0f);
                    subtextColor = new Color(0.65f, 0.70f, 0.78f, 1.0f);
                    break;
            }

            // Style Panels & Canvas backgrounds
            var images = root.GetComponentsInChildren<Image>(true);
            foreach (var img in images)
            {
                if (img == null || IsIcon(img))
                {
                    continue;
                }

                string name = img.gameObject.name;

                // Panels and Window backgrounds
                if (name.Contains("panel", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Background", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("page_", StringComparison.OrdinalIgnoreCase))
                {
                    img.color = panelBg;
                }
                // Buttons & Cards
                else if (name.Contains("button", StringComparison.OrdinalIgnoreCase) ||
                         img.GetComponent<Button>() != null)
                {
                    img.color = buttonBg;
                }
            }

            // Style text typography
            var texts = root.GetComponentsInChildren<TMP_Text>(true);
            foreach (var txt in texts)
            {
                if (txt == null)
                {
                    continue;
                }

                string name = txt.gameObject.name;
                if (name.Contains("Title", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("Header", StringComparison.OrdinalIgnoreCase))
                {
                    txt.color = textColor;
                }
                else if (name.Contains("Sub", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("Version", StringComparison.OrdinalIgnoreCase))
                {
                    txt.color = subtextColor;
                }
                else if (txt.color.a > 0.1f && mode == MenuThemeMode.CleanLight && txt.color.r > 0.8f)
                {
                    txt.color = textColor;
                }
                else if (txt.color.a > 0.1f && mode != MenuThemeMode.CleanLight && txt.color.r < 0.25f)
                {
                    txt.color = textColor;
                }
            }

            OnThemeChanged?.Invoke();
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ThemeEngine apply error: {ex.Message}");
        }
    }

    private static bool IsIcon(Image img)
    {
        string name = img.gameObject.name;
        return name.Contains("Icon", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Avatar", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Preview", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Thumbnail", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Arrow", StringComparison.OrdinalIgnoreCase);
    }
}
