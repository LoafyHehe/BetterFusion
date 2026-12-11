using BetterFusion.Core;
using BetterFusion.Network;
using HarmonyLib;
using LabFusion.Entities;
using LabFusion.Marrow;
using LabFusion.Network;
using LabFusion.Network.Serialization;
using LabFusion.Player;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using LabFusion.Voice;
using UnityEngine;

namespace BetterFusion.Social;

public static class HostVoicePolicyManager
{
    private static bool _installed;
    private static ServerVoiceMode _syncedMode = ServerVoiceMode.Proximity3D;
    private static float _syncedRangeMeters = 30f;

    public static bool CanLocalControlVoice => !NetworkInfo.HasServer || NetworkInfo.IsHost;

    public static ServerVoiceMode ActiveVoiceMode =>
        CanLocalControlVoice ? BetterFusionConfig.Instance.HostVoiceMode : _syncedMode;

    public static float ActiveRangeMeters =>
        CanLocalControlVoice ? BetterFusionConfig.Instance.HostVoiceProximityMeters : _syncedRangeMeters;

    public static event Action? OnVoicePolicyChanged;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var updateVoice = AccessTools.Method(typeof(RigVoiceSource), nameof(RigVoiceSource.UpdateVoiceSource), new[] { typeof(float), typeof(float) });
            if (updateVoice != null)
            {
                harmony.Patch(updateVoice, prefix: new HarmonyMethod(typeof(HostVoicePolicyManager), nameof(UpdateVoiceSourcePrefix)));
            }

            var setRange = AccessTools.Method(typeof(RigVoiceSource), nameof(RigVoiceSource.SetVoiceRange), new[] { typeof(float) });
            if (setRange != null)
            {
                harmony.Patch(setRange, postfix: new HarmonyMethod(typeof(HostVoicePolicyManager), nameof(SetVoiceRangePostfix)));
            }

            BetterFusionControlTransport.OnClientControlPacket += HandleClientControlPacket;
            MultiplayerHooking.OnStartedServer += OnStartedServer;
            MultiplayerHooking.OnPlayerJoined += OnPlayerJoined;
            MultiplayerHooking.OnDisconnected += OnDisconnected;

            BetterFusionLogger.Info("HostVoicePolicyManager (Host-Only Spatial/Proximity Voice) installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"HostVoicePolicyManager install warning: {ex.Message}");
        }
    }

    public static string GetStatusLabel()
    {
        string rolePrefix = CanLocalControlVoice ? "Host Voice" : "Host Policy";
        return ActiveVoiceMode == ServerVoiceMode.GlobalRadio
            ? $"{rolePrefix}: Global Radio"
            : $"{rolePrefix}: 3D Proximity ({ActiveRangeMeters:0}m)";
    }

    public static bool TryToggleVoiceMode()
    {
        if (!CanLocalControlVoice)
        {
            NotifyHostOnly();
            return false;
        }

        BetterFusionConfig.Instance.HostVoiceMode =
            BetterFusionConfig.Instance.HostVoiceMode == ServerVoiceMode.Proximity3D
                ? ServerVoiceMode.GlobalRadio
                : ServerVoiceMode.Proximity3D;
        BetterFusionConfig.Save();

        BroadcastAndApplyPolicy();
        return true;
    }

    public static bool TryCycleProximityRange()
    {
        if (!CanLocalControlVoice)
        {
            NotifyHostOnly();
            return false;
        }

        BetterFusionConfig.Instance.HostVoiceProximityMeters = BetterFusionConfig.Instance.HostVoiceProximityMeters switch
        {
            <= 16f => 30f,
            <= 35f => 60f,
            _ => 15f
        };
        BetterFusionConfig.Save();

        BroadcastAndApplyPolicy();
        return true;
    }

    private static void BroadcastAndApplyPolicy()
    {
        _syncedMode = BetterFusionConfig.Instance.HostVoiceMode;
        _syncedRangeMeters = BetterFusionConfig.Instance.HostVoiceProximityMeters;

        ApplyToAllActiveSources();

        if (NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            BetterFusionControlTransport.BroadcastToClients(ControlPacketType.ServerVoicePolicy, w =>
            {
                w.Write((byte)_syncedMode);
                w.Write(_syncedRangeMeters);
            });
        }

        OnVoicePolicyChanged?.Invoke();
    }

    private static void HandleClientControlPacket(byte senderSmallId, ControlPacketType type, NetReader reader)
    {
        if (type != ControlPacketType.ServerVoicePolicy || NetworkInfo.IsHost)
        {
            return;
        }

        var senderId = PlayerIDManager.GetPlayerID(senderSmallId);
        if (senderId == null || !senderId.IsHost)
        {
            return;
        }

        byte modeRaw = reader.ReadByte();
        float range = reader.ReadSingle();

        _syncedMode = modeRaw == (byte)ServerVoiceMode.GlobalRadio
            ? ServerVoiceMode.GlobalRadio
            : ServerVoiceMode.Proximity3D;
        _syncedRangeMeters = Mathf.Clamp(range, 8f, 120f);

        ApplyToAllActiveSources();
        OnVoicePolicyChanged?.Invoke();

        Notifier.Send(new Notification
        {
            Title = "Server Voice Updated",
            Message = _syncedMode == ServerVoiceMode.GlobalRadio
                ? "Host switched server voice to Global Radio."
                : $"Host set voice to 3D Proximity ({_syncedRangeMeters:0}m).",
            Type = NotificationType.INFORMATION,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3f
        });
    }

    private static void OnStartedServer()
    {
        _syncedMode = BetterFusionConfig.Instance.HostVoiceMode;
        _syncedRangeMeters = BetterFusionConfig.Instance.HostVoiceProximityMeters;
        ApplyToAllActiveSources();
    }

    private static void OnPlayerJoined(PlayerID id)
    {
        if (!NetworkInfo.IsHost || id == null || id.IsMe)
        {
            return;
        }

        BetterFusionControlTransport.SendToClient(id.SmallID, ControlPacketType.ServerVoicePolicy, w =>
        {
            w.Write((byte)BetterFusionConfig.Instance.HostVoiceMode);
            w.Write(BetterFusionConfig.Instance.HostVoiceProximityMeters);
        });
    }

    private static void OnDisconnected()
    {
        _syncedMode = BetterFusionConfig.Instance.HostVoiceMode;
        _syncedRangeMeters = BetterFusionConfig.Instance.HostVoiceProximityMeters;
        OnVoicePolicyChanged?.Invoke();
    }

    private static void ApplyToAllActiveSources()
    {
        try
        {
            foreach (var source in UnityEngine.Object.FindObjectsOfType<VoiceSource>())
            {
                if (source == null || source.AudioSource == null)
                {
                    continue;
                }

                if (ActiveVoiceMode == ServerVoiceMode.GlobalRadio)
                {
                    source.AudioSource.spatialBlend = 0f;
                    source.Muted = false;
                }
                else
                {
                    source.AudioSource.spatialBlend = 1f;
                    source.AudioSource.minDistance = Mathf.Max(1.5f, ActiveRangeMeters * 0.1f);
                    source.AudioSource.maxDistance = ActiveRangeMeters;
                }
            }
        }
        catch
        {
            // Ignore transient Unity audio source states
        }
    }

    private static bool UpdateVoiceSourcePrefix(RigVoiceSource __instance, float distanceSqr, float deltaTime)
    {
        if (__instance == null || __instance.VoiceSource == null)
        {
            return true;
        }

        var audio = __instance.VoiceSource.AudioSource;
        if (ActiveVoiceMode == ServerVoiceMode.GlobalRadio)
        {
            if (audio != null)
            {
                audio.spatialBlend = 0f;
            }

            __instance.VoiceSource.Muted = false;

            if (__instance.LowPassFilter != null)
            {
                __instance.LowPassFilter.cutoffFrequency = RigVoiceSource.HighFrequency;
            }

            if (__instance.JawFlapper != null)
            {
                __instance.JawFlapper.UpdateJaw(__instance.VoiceSource.Amplitude, deltaTime);
            }

            return false;
        }

        // Proximity 3D mode with host-configured range
        float range = ActiveRangeMeters;
        float minRange = Mathf.Max(1.5f, range * 0.1f);

        __instance.MinMicrophoneDistance = minRange;
        __instance.MaxMicrophoneDistance = range;

        if (audio != null)
        {
            audio.spatialBlend = 1f;
            audio.minDistance = minRange;
            audio.maxDistance = range;
        }

        return true;
    }

    private static void SetVoiceRangePostfix(RigVoiceSource __instance, float avatarHeight)
    {
        if (__instance == null || __instance.VoiceSource == null || __instance.VoiceSource.AudioSource == null)
        {
            return;
        }

        if (ActiveVoiceMode == ServerVoiceMode.GlobalRadio)
        {
            __instance.VoiceSource.AudioSource.spatialBlend = 0f;
        }
        else
        {
            float range = ActiveRangeMeters;
            float minRange = Mathf.Max(1.5f, range * 0.1f);
            __instance.MinMicrophoneDistance = minRange;
            __instance.MaxMicrophoneDistance = range;
            __instance.VoiceSource.AudioSource.spatialBlend = 1f;
            __instance.VoiceSource.AudioSource.minDistance = minRange;
            __instance.VoiceSource.AudioSource.maxDistance = range;
        }
    }

    private static void NotifyHostOnly()
    {
        Notifier.Send(new Notification
        {
            Title = "Host Only Setting",
            Message = "Only the server host can change voice proximity or radio mode.",
            Type = NotificationType.WARNING,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3f
        });
    }
}
