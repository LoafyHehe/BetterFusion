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

        var sprite = GetOrCreateRoundedSprite(radius);
        if (sprite == null)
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

                var image = button.targetGraphic as Image ?? button.GetComponent<Image>();
                if (image == null)
                {
                    continue;
                }

                // Only subtly round rectangular/untextured or sliced button backgrounds; never alter custom artwork/icons
                if (image.sprite != null && image.type != Image.Type.Sliced && !IsStockPanelSpriteName(image.sprite.name))
                {
                    continue;
                }

                image.sprite = sprite;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1f;
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Error rounding button corners: {ex.Message}");
        }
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
               name.Contains("Button", StringComparison.OrdinalIgnoreCase);
    }

    private static Sprite? GetOrCreateRoundedSprite(float radiusPx)
    {
        if (_roundedSprite != null && Math.Abs(_cachedRadius - radiusPx) < 0.1f)
        {
            return _roundedSprite;
        }

        try
        {
            const int size = 32;
            float r = Mathf.Clamp(radiusPx, 2f, 12f);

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
