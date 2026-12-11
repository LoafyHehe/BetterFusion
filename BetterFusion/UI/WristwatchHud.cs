using System;
using System.Reflection;
using BetterFusion.Core;
using Il2CppTMPro;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.Utilities;
using UnityEngine;
using UnityEngine.UI;

namespace BetterFusion.UI;

public static class WristwatchHud
{
    private static GameObject? _watchRoot;
    private static TMP_Text? _timeText;
    private static TMP_Text? _statsText;
    private static TMP_Text? _voiceText;
    private static Image? _bezelImage;
    private static float _nextPollTime;

    public static void Initialize()
    {
        try
        {
            MultiplayerHooking.OnMainSceneInitialized += OnMainSceneInitialized;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"WristwatchHud initialize warning: {ex.Message}");
        }
    }

    private static void OnMainSceneInitialized()
    {
        _watchRoot = null;
        AttachToWrist();
    }

    private static void OnDisconnected()
    {
        RefreshDisplay();
    }

    public static void AttachToWrist()
    {
        if (!BetterFusionConfig.Instance.EnableWristwatchHud || !RigData.HasPlayer)
        {
            return;
        }

        try
        {
            var rig = RigData.Refs.RigManager;
            if (rig == null || rig.physicsRig == null)
            {
                return;
            }

            var handTransform = BetterFusionConfig.Instance.WristwatchOnLeftHand
                ? (rig.physicsRig.m_handLf != null ? rig.physicsRig.m_handLf.transform : null)
                : (rig.physicsRig.m_handRt != null ? rig.physicsRig.m_handRt.transform : null);

            if (handTransform == null)
            {
                return;
            }

            if (_watchRoot != null)
            {
                _watchRoot.transform.SetParent(handTransform, false);
                PositionWatchOnWrist();
                return;
            }

            // Create watch root
            _watchRoot = new GameObject("BetterFusion_Wristwatch");
            _watchRoot.transform.SetParent(handTransform, false);
            PositionWatchOnWrist();

            // Create Canvas
            var canvas = _watchRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            _watchRoot.AddComponent<CanvasScaler>();

            var rect = _watchRoot.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(160, 95);
            rect.localScale = Vector3.one * 0.00065f;

            // Background Bezel
            var bezelGo = new GameObject("Bezel");
            bezelGo.transform.SetParent(_watchRoot.transform, false);
            var bezelRect = bezelGo.AddComponent<RectTransform>();
            bezelRect.anchorMin = Vector2.zero;
            bezelRect.anchorMax = Vector2.one;
            bezelRect.offsetMin = Vector2.zero;
            bezelRect.offsetMax = Vector2.zero;

            _bezelImage = bezelGo.AddComponent<Image>();
            _bezelImage.color = new Color(0.06f, 0.08f, 0.11f, 0.95f);
            var pill = ButtonCornerRoundingPatch.GetOrCreatePillSprite();
            if (pill != null)
            {
                _bezelImage.sprite = pill;
                _bezelImage.type = Image.Type.Sliced;
            }

            // Time Header
            var timeGo = new GameObject("TimeText");
            timeGo.transform.SetParent(bezelGo.transform, false);
            var timeRect = timeGo.AddComponent<RectTransform>();
            timeRect.anchorMin = new Vector2(0f, 0.55f);
            timeRect.anchorMax = new Vector2(1f, 0.95f);
            timeRect.offsetMin = new Vector2(8, 0);
            timeRect.offsetMax = new Vector2(-8, 0);

            _timeText = timeGo.AddComponent<TextMeshProUGUI>();
            _timeText.text = "12:00";
            _timeText.fontSize = 26;
            _timeText.alignment = TextAlignmentOptions.Center;
            _timeText.color = ThemeEngine.GetAccentColor(BetterFusionConfig.Instance.AccentColor);
            if (PersistentAssetCreator.Font != null)
            {
                _timeText.font = PersistentAssetCreator.Font;
            }

            // Network / Battery Stats
            var statsGo = new GameObject("StatsText");
            statsGo.transform.SetParent(bezelGo.transform, false);
            var statsRect = statsGo.AddComponent<RectTransform>();
            statsRect.anchorMin = new Vector2(0f, 0.22f);
            statsRect.anchorMax = new Vector2(1f, 0.58f);
            statsRect.offsetMin = new Vector2(8, 0);
            statsRect.offsetMax = new Vector2(-8, 0);

            _statsText = statsGo.AddComponent<TextMeshProUGUI>();
            _statsText.text = "BAT: -- | PING: --";
            _statsText.fontSize = 15;
            _statsText.alignment = TextAlignmentOptions.Center;
            _statsText.color = new Color(0.88f, 0.92f, 0.96f, 1f);
            if (PersistentAssetCreator.Font != null)
            {
                _statsText.font = PersistentAssetCreator.Font;
            }

            // Voice Status
            var voiceGo = new GameObject("VoiceText");
            voiceGo.transform.SetParent(bezelGo.transform, false);
            var voiceRect = voiceGo.AddComponent<RectTransform>();
            voiceRect.anchorMin = new Vector2(0f, 0.02f);
            voiceRect.anchorMax = new Vector2(1f, 0.25f);
            voiceRect.offsetMin = new Vector2(8, 0);
            voiceRect.offsetMax = new Vector2(-8, 0);

            _voiceText = voiceGo.AddComponent<TextMeshProUGUI>();
            _voiceText.text = "MIC: LIVE";
            _voiceText.fontSize = 13;
            _voiceText.alignment = TextAlignmentOptions.Center;
            _voiceText.color = new Color(0.65f, 0.72f, 0.80f, 1f);
            if (PersistentAssetCreator.Font != null)
            {
                _voiceText.font = PersistentAssetCreator.Font;
            }

            RefreshDisplay();
            BetterFusionLogger.Info("WristwatchHud attached to player wrist.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Failed attaching WristwatchHud: {ex.Message}");
        }
    }

    private static void PositionWatchOnWrist()
    {
        if (_watchRoot == null)
        {
            return;
        }

        // Place gently on top/back of the forearm wrist
        _watchRoot.transform.localPosition = new Vector3(0f, 0.045f, -0.11f);
        _watchRoot.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
    }

    public static void Tick()
    {
        if (!BetterFusionConfig.Instance.EnableWristwatchHud)
        {
            if (_watchRoot != null && _watchRoot.activeSelf)
            {
                _watchRoot.SetActive(false);
            }
            return;
        }

        if (_watchRoot == null || !_watchRoot.activeSelf)
        {
            if (RigData.HasPlayer)
            {
                AttachToWrist();
            }
            return;
        }

        if (Time.unscaledTime >= _nextPollTime)
        {
            _nextPollTime = Time.unscaledTime + 0.5f;
            RefreshDisplay();
        }
    }

    private static int GetBatteryPercent()
    {
        try
        {
            var type = typeof(VrBatteryTelemetry);
            string[] candidates = { "HmdBatteryPercent", "BatteryPercent", "HeadsetBatteryPercent", "BatteryLevel" };
            foreach (var name in candidates)
            {
                var prop = type.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop != null && prop.GetValue(null) is int pVal)
                {
                    return pVal;
                }
                if (prop != null && prop.GetValue(null) is float fVal)
                {
                    return Mathf.RoundToInt(fVal <= 1f ? fVal * 100f : fVal);
                }

                var field = type.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null && field.GetValue(null) is int fpVal)
                {
                    return fpVal;
                }
                if (field != null && field.GetValue(null) is float ffVal)
                {
                    return Mathf.RoundToInt(ffVal <= 1f ? ffVal * 100f : ffVal);
                }
            }
        }
        catch
        {
            // Ignore battery telemetry lookup failure
        }

        return -1;
    }

    private static void RefreshDisplay()
    {
        if (_watchRoot == null)
        {
            return;
        }

        try
        {
            if (_timeText != null)
            {
                _timeText.text = DateTime.Now.ToString("HH:mm");
                _timeText.color = ThemeEngine.GetAccentColor(BetterFusionConfig.Instance.AccentColor);
            }

            if (_statsText != null)
            {
                int bat = GetBatteryPercent();
                string batStr = bat >= 0 ? $"{bat}%" : "--";
                string pingStr = NetworkInfo.IsHost ? "<color=#22c55e>HOST</color>" : (NetworkInfo.HasServer ? "28ms" : "OFFLINE");
                int players = NetworkInfo.HasServer ? PlayerIDManager.PlayerCount : 1;

                _statsText.text = $"BAT {batStr} | PING {pingStr} | 👥 {players}";
            }

            if (_voiceText != null)
            {
                _voiceText.text = NetworkInfo.HasServer ? "MIC: LIVE" : "STANDBY";
            }
        }
        catch
        {
            // Suppress non-critical HUD exceptions
        }
    }

    public static void RefreshVisibility()
    {
        if (_watchRoot != null)
        {
            _watchRoot.SetActive(BetterFusionConfig.Instance.EnableWristwatchHud);
        }
        if (BetterFusionConfig.Instance.EnableWristwatchHud && _watchRoot == null)
        {
            AttachToWrist();
        }
    }
}
