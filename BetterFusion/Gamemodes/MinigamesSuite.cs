using System.Collections.Generic;
using System.Linq;
using BetterFusion.Core;
using LabFusion.Data;
using LabFusion.Entities;
using LabFusion.Network;
using LabFusion.Player;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Gamemodes;

public enum MinigameType
{
    None = 0,
    Infection = 1,
    HideAndSeek = 2
}

public static class MinigamesSuite
{
    private static MinigameType _currentMode = MinigameType.None;
    private static bool _roundActive;
    private static float _roundTimeRemaining;
    private static float _nextProximityCheckTime;

    private static readonly HashSet<byte> InfectedIds = new();
    private static readonly HashSet<byte> CaughtHiderIds = new();
    private static byte _seekerId;

    public static MinigameType CurrentMode => _currentMode;
    public static bool IsRoundActive => _roundActive;
    public static float TimeRemaining => _roundTimeRemaining;

    public static void StartInfection(float durationSeconds = 180f)
    {
        if (!NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            SendNotification("Host Required", "Only the host can launch minigames.");
            return;
        }

        _currentMode = MinigameType.Infection;
        _roundActive = true;
        _roundTimeRemaining = durationSeconds;
        InfectedIds.Clear();

        // Select initial infected (Patient Zero)
        var playersList = PlayerIDManager.PlayerIDs.Where(p => p != null).ToList();
        if (playersList.Count > 0)
        {
            int index = UnityEngine.Random.Range(0, playersList.Count);
            var patientZero = playersList[index];
            InfectedIds.Add(patientZero.SmallID);

            patientZero.TryGetDisplayName(out string name);
            SendNotification("🧟 INFECTION STARTED!", $"Patient Zero: {name}! Survivors have 3 minutes to survive!");
        }
        else
        {
            SendNotification("🧟 INFECTION STARTED!", "Infection round started. Tag survivors to infect them!");
        }
    }

    public static void StartHideAndSeek(float durationSeconds = 240f)
    {
        if (!NetworkInfo.IsHost && NetworkInfo.HasServer)
        {
            SendNotification("Host Required", "Only the host can launch minigames.");
            return;
        }

        _currentMode = MinigameType.HideAndSeek;
        _roundActive = true;
        _roundTimeRemaining = durationSeconds;
        CaughtHiderIds.Clear();

        var playersList = PlayerIDManager.PlayerIDs.Where(p => p != null).ToList();
        if (playersList.Count > 0)
        {
            int index = UnityEngine.Random.Range(0, playersList.Count);
            _seekerId = playersList[index].SmallID;
            playersList[index].TryGetDisplayName(out string name);

            SendNotification("🙈 HIDE & SEEK STARTED!", $"Seeker: {name}! Hiders have 30 seconds to hide!");
        }
    }

    public static void StopCurrentMinigame()
    {
        if (!_roundActive)
        {
            return;
        }

        _roundActive = false;
        _currentMode = MinigameType.None;
        InfectedIds.Clear();
        CaughtHiderIds.Clear();

        SendNotification("Game Over", "Minigame ended by host.");
    }

    public static void Tick()
    {
        if (!_roundActive || !NetworkInfo.HasServer)
        {
            return;
        }

        _roundTimeRemaining -= Time.unscaledDeltaTime;
        if (_roundTimeRemaining <= 0f)
        {
            EndRoundByTime();
            return;
        }

        if (Time.unscaledTime >= _nextProximityCheckTime)
        {
            _nextProximityCheckTime = Time.unscaledTime + 0.5f;
            CheckProximityTags();
        }
    }

    private static void CheckProximityTags()
    {
        if (!RigData.HasPlayer)
        {
            return;
        }

        var localHeadPos = RigData.Refs.Head.position;
        byte localSmallId = PlayerIDManager.LocalSmallID;

        foreach (var player in PlayerIDManager.PlayerIDs)
        {
            if (player == null || !player.IsValid || player.IsMe)
            {
                continue;
            }

            if (NetworkPlayerManager.TryGetPlayer(player, out var netPlayer) && netPlayer.HasRig)
            {
                float dist = Vector3.Distance(localHeadPos, netPlayer.RigRefs.Head.position);
                if (dist < 1.45f)
                {
                    HandlePlayerTag(localSmallId, player.SmallID, player);
                }
            }
        }
    }

    private static void HandlePlayerTag(byte localId, byte targetId, PlayerID targetPlayer)
    {
        if (_currentMode == MinigameType.Infection)
        {
            bool localIsInfected = InfectedIds.Contains(localId);
            bool targetIsInfected = InfectedIds.Contains(targetId);

            if (localIsInfected && !targetIsInfected)
            {
                InfectedIds.Add(targetId);
                targetPlayer.TryGetDisplayName(out string targetName);
                SendNotification("💥 PLAYER INFECTED!", $"{targetName} was tagged and joined the infected!");

                if (InfectedIds.Count >= PlayerIDManager.PlayerCount)
                {
                    _roundActive = false;
                    SendNotification("🏆 ZOMBIES WIN!", "All survivors were infected!");
                }
            }
        }
        else if (_currentMode == MinigameType.HideAndSeek)
        {
            if (localId == _seekerId && !CaughtHiderIds.Contains(targetId))
            {
                CaughtHiderIds.Add(targetId);
                targetPlayer.TryGetDisplayName(out string targetName);
                SendNotification("🎯 HIDER FOUND!", $"{targetName} was caught by the seeker!");

                int totalHiders = Mathf.Max(1, PlayerIDManager.PlayerCount - 1);
                if (CaughtHiderIds.Count >= totalHiders)
                {
                    _roundActive = false;
                    SendNotification("🏆 SEEKER WINS!", "All hiders were captured!");
                }
            }
        }
    }

    private static void EndRoundByTime()
    {
        _roundActive = false;
        if (_currentMode == MinigameType.Infection)
        {
            SendNotification("🏆 SURVIVORS WIN!", "Survivors outlasted the infection timer!");
        }
        else if (_currentMode == MinigameType.HideAndSeek)
        {
            SendNotification("🏆 HIDERS WIN!", "Hiders remained hidden until the clock ran out!");
        }
        _currentMode = MinigameType.None;
    }

    private static void SendNotification(string title, string message)
    {
        Notifier.Send(new Notification
        {
            Title = title,
            Message = message,
            ShowPopup = true,
            SaveToMenu = true,
            PopupLength = 4.5f,
            Type = NotificationType.SUCCESS
        });
    }
}
