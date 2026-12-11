using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class ButtonCornerRoundingPatch
{
    private static bool _installed;
    private static Sprite? _roundedSprite;
    private static Sprite? _pillSprite;
    private static float _cachedRadius = -1f;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var populateButtons = AccessTools.Method(typeof(MenuButtonHelper), nameof(MenuButtonHelper.PopulateButtons));
            if (populateButtons != null)
            {
                harmony.Patch(populateButtons, postfix: new HarmonyMethod(typeof(ButtonCornerRoundingPatch), nameof(PopulateButtonsPostfix)));
            }

            var populateLogIn = AccessTools.Method(typeof(MenuLogIn), nameof(MenuLogIn.PopulateLogIn));
            if (populateLogIn != null)
            {
                harmony.Patch(populateLogIn, postfix: new HarmonyMethod(typeof(ButtonCornerRoundingPatch), nameof(PopulateLogInPostfix)));
            }

            var populatePages = AccessTools.Method(typeof(MenuPageHelper), nameof(MenuPageHelper.PopulatePages));
            if (populatePages != null)
            {
                harmony.Patch(populatePages, postfix: new HarmonyMethod(typeof(ButtonCornerRoundingPatch), nameof(PopulatePagesPostfix)));
            }

            BetterFusionLogger.Info("ButtonCornerRoundingPatch hooks installed (enhanced curvature & login pill support).");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ButtonCornerRoundingPatch hook failed: {ex.Message}");
        }
    }

    private static void PopulateButtonsPostfix(GameObject root)
    {
        ApplyToHierarchy(root);
    }

    private static void PopulatePagesPostfix(GameObject root)
    {
        ApplyToHierarchy(root);
    }

    private static void PopulateLogInPostfix(GameObject logInGameObject)
    {
        ApplyToHierarchy(logInGameObject);
        ApplySpecialLoginButtonRounding(logInGameObject);
    }

    public static void ApplyToHierarchy(GameObject? root)
    {
        if (root == null)
        {
            return;
        }

        float radius = BetterFusionConfig.Instance.ButtonCornerRadiusPx;
        if (radius <= 0.5f)
        {
            return;
        }

        var standardSprite = GetOrCreateRoundedSprite(radius);
        var pillSprite = GetOrCreatePillSprite();
        if (standardSprite == null)
        {
            return;
        }

        try
        {
            var buttons = root.GetComponentsInChildren<Button>(true);
            foreach (var button in buttons)
            {
                if (button == null)
                {
                    continue;
                }

                bool isLoginButton = IsLoginButton(button);
                var targetSprite = (isLoginButton && BetterFusionConfig.Instance.ExtraRoundedLoginButton && pillSprite != null)
                    ? pillSprite
                    : standardSprite;

                // Style all background image components on the button hierarchy
                var images = button.GetComponentsInChildren<Image>(true);
                foreach (var image in images)
                {
                    if (image == null || IsIconOrGraphic(image))
                    {
                        continue;
                    }

                    // Only round rectangular, untextured, or stock UI panel backgrounds
                    if (image.sprite != null && image.type != Image.Type.Sliced && !IsStockPanelSpriteName(image.sprite.name))
                    {
                        continue;
                    }

                    image.sprite = targetSprite;
                    image.type = Image.Type.Sliced;
                    image.pixelsPerUnitMultiplier = 1f;
                }
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error rounding button corners: {ex.Message}");
        }
    }

    public static void ApplySpecialLoginButtonRounding(GameObject logInGameObject)
    {
        try
        {
            var pillSprite = GetOrCreatePillSprite();
            if (pillSprite == null)
            {
                return;
            }

            var layerPanel = logInGameObject.transform.Find("panel_Layer");
            if (layerPanel == null)
            {
                return;
            }

            var layoutOptions = layerPanel.Find("layout_Options");
            if (layoutOptions == null)
            {
                return;
            }

            // Target the login button directly and give it maximum pill curvature
            var logInButton = layoutOptions.Find("button_LogIn");
            if (logInButton != null)
            {
                var images = logInButton.GetComponentsInChildren<Image>(true);
                foreach (var img in images)
                {
                    if (img != null && !IsIconOrGraphic(img))
                    {
                        img.sprite = pillSprite;
                        img.type = Image.Type.Sliced;
                        img.pixelsPerUnitMultiplier = 1f;
                    }
                }
            }

            // Also round the change layer button smoothly
            var cycleButton = layoutOptions.Find("button_CycleLayer");
            if (cycleButton != null)
            {
                var roundedSprite = GetOrCreateRoundedSprite(BetterFusionConfig.Instance.ButtonCornerRadiusPx);
                if (roundedSprite != null)
                {
                    var images = cycleButton.GetComponentsInChildren<Image>(true);
                    foreach (var img in images)
                    {
                        if (img != null && !IsIconOrGraphic(img))
                        {
                            img.sprite = roundedSprite;
                            img.type = Image.Type.Sliced;
                            img.pixelsPerUnitMultiplier = 1f;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed applying special login button rounding: {ex.Message}");
        }
    }

    private static bool IsLoginButton(Button button)
    {
        string name = button.gameObject.name;
        if (name.Contains("LogIn", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Login", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        Transform? parent = button.transform.parent;
        while (parent != null)
        {
            if (parent.name.Contains("page_LogIn", StringComparison.OrdinalIgnoreCase) ||
                parent.name.Contains("panel_Layer", StringComparison.OrdinalIgnoreCase))
            {
                if (name.Contains("button_LogIn", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            parent = parent.parent;
        }

        return false;
    }

    private static bool IsIconOrGraphic(Image image)
    {
        string name = image.gameObject.name;
        if (name.Contains("Icon", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Avatar", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Preview", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Thumbnail", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Arrow", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Label", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Text", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static bool IsStockPanelSpriteName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return true;
        }

        return name.Contains("Background", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("UISprite", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Rounded", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Panel", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Button", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Square", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Default", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("UI", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Fill", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Box", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Base", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Outline", StringComparison.OrdinalIgnoreCase);
    }

    public static Sprite? GetOrCreateRoundedSprite(float radiusPx)
    {
        if (_roundedSprite != null && Math.Abs(_cachedRadius - radiusPx) < 0.1f)
        {
            return _roundedSprite;
        }

        try
        {
            const int size = 64;
            float r = Mathf.Clamp(radiusPx, 2f, 26f);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "BetterFusion_RoundedButtonTex";

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float alpha = SampleRoundedAlpha(x + 0.5f, y + 0.5f, size, size, r);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            var border = new Vector4(r + 2f, r + 2f, r + 2f, r + 2f);
            _roundedSprite = Sprite.Create(
                tex,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                border);
            _roundedSprite.name = "BetterFusion_RoundedButtonSprite";
            _cachedRadius = radiusPx;
            return _roundedSprite;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed generating rounded button sprite: {ex.Message}");
            return null;
        }
    }

    public static Sprite? GetOrCreatePillSprite()
    {
        if (_pillSprite != null)
        {
            return _pillSprite;
        }

        try
        {
            const int size = 64;
            const float r = 26f; // High-curvature pill radius

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "BetterFusion_PillButtonTex";

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float alpha = SampleRoundedAlpha(x + 0.5f, y + 0.5f, size, size, r);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            var border = new Vector4(28f, 28f, 28f, 28f);
            _pillSprite = Sprite.Create(
                tex,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                border);
            _pillSprite.name = "BetterFusion_PillButtonSprite";
            return _pillSprite;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed generating pill button sprite: {ex.Message}");
            return null;
        }
    }

    private static float SampleRoundedAlpha(float px, float py, float width, float height, float r)
    {
        float cx = Mathf.Clamp(px, r, width - r);
        float cy = Mathf.Clamp(py, r, height - r);
        float dx = px - cx;
        float dy = py - cy;
        float dist = Mathf.Sqrt(dx * dx + dy * dy);
        return Mathf.Clamp01(r - dist + 0.75f);
    }
}
