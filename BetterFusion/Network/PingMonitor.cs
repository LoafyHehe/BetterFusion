using System;
using System.Reflection;
using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Menu;
using LabFusion.Network;
using LabFusion.SDK.Lobbies;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Network;

public static class PingMonitor
{
    private static bool _installed;
    private static int _currentPingMs = 35;
    private static float _nextPingPollTime;

    public static int CurrentPingMs => _currentPingMs;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var applyLobby = AccessTools.Method(typeof(MenuMatchmaking), "ApplyLobbyToResult");
            if (applyLobby != null)
            {
                harmony.Patch(applyLobby, postfix: new HarmonyMethod(typeof(PingMonitor), nameof(OnApplyLobbyToResultPostfix)));
            }

            MultiplayerHooking.OnStartedServer += () => _currentPingMs = 0;
            MultiplayerHooking.OnDisconnected += () => _currentPingMs = -1;

            BetterFusionLogger.Info("PingMonitor hooks installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"PingMonitor install error: {ex.Message}");
        }
    }

    private static void OnApplyLobbyToResultPostfix(object element, IMatchmaker.LobbyInfo info)
    {
        if (!BetterFusionConfig.Instance.ShowServerBrowserPing || element == null)
        {
            return;
        }

        try
        {
            var prop = element.GetType().GetProperty("PlayerCountText", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var playerCountText = prop?.GetValue(element);
            if (playerCountText == null)
            {
                return;
            }

            var textProp = playerCountText.GetType().GetProperty("text", BindingFlags.Instance | BindingFlags.Public);
            if (textProp != null && textProp.CanRead && textProp.CanWrite)
            {
                string current = textProp.GetValue(playerCountText) as string ?? string.Empty;
                textProp.SetValue(playerCountText, $"{current} | {GetLobbyPingDisplay(info)}");
            }
        }
        catch
        {
            // Ignore UI text format issue
        }
    }
