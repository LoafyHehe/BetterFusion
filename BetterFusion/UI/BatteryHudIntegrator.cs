using BetterFusion.Core;
using Il2CppTMPro;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.UI;

public static class BatteryHudIntegrator
{
    private const string HudObjectName = "betterfusion_BatteryHUD";

    private static GameObject? _hudObj;
    private static TMP_Text? _hudText;
    private static float _nextUiUpdate;

    public static void Initialize()
    {
        // Attached when MenuCreator spawns canvas_FusionMenu
    }

    public static void AttachToMenu(GameObject menuRoot)
    {
        try
        {
            var existing = menuRoot.transform.Find(HudObjectName);
            if (existing != null)
            {
                _hudObj = existing.gameObject;
                _hudText = existing.GetComponent<TMP_Text>();
                RefreshVisibility();
                return;
            }

            _hudObj = new GameObject(HudObjectName);
            _hudObj.transform.SetParent(menuRoot.transform, false);

            var rect = _hudObj.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(385f, 385f);
            rect.sizeDelta = new Vector2(360f, 34f);

            var tmp = _hudObj.AddComponent<TextMeshProUGUI>();
            if (PersistentAssetCreator.Font != null)
            {
                tmp.font = PersistentAssetCreator.Font;
            }

            tmp.fontSize = 15f;
            tmp.alignment = TextAlignmentOptions.TopRight;
            tmp.color = new Color(0.86f, 0.90f, 0.96f, 0.88f);
            tmp.raycastTarget = false;
            tmp.text = string.Empty;

            _hudText = tmp;

            VrBatteryTelemetry.RefreshNow();
            UpdateTextNow();
            RefreshVisibility();
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"BatteryHudIntegrator failed attaching to menu: {ex.Message}");
        }
    }

    public static void RefreshVisibility()
    {
        if (_hudObj != null)
        {
            _hudObj.SetActive(BetterFusionConfig.Instance.ShowBatteryTelemetry);
        }
    }

    public static void Tick()
    {
        if (_hudObj == null || _hudText == null || !_hudObj.activeInHierarchy)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now < _nextUiUpdate)
        {
            return;
        }

        _nextUiUpdate = now + 1.0f;
        UpdateTextNow();
    }

    private static void UpdateTextNow()
    {
        if (_hudText == null)
        {
            return;
        }

        _hudText.text = VrBatteryTelemetry.Latest.FormatCompact();
    }
}
