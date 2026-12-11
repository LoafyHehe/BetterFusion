using BetterFusion.Core;
using LabFusion.Network;
using LabFusion.UI.Popups;
using LabFusion.Utilities;

namespace BetterFusion.Security;

public static class ConnectionStabilityMonitor
{
    private static bool _initialized;
    private static DateTime _lastJoinAttemptUtc = DateTime.MinValue;

    public static string LastLobbyCode { get; private set; } = string.Empty;
    public static string LastServerId { get; private set; } = string.Empty;
    public static string LastDisconnectReason { get; private set; } = string.Empty;
    public static DateTime LastConnectedUtc { get; private set; } = DateTime.MinValue;

    public static bool HasReconnectTarget => !string.IsNullOrWhiteSpace(LastLobbyCode);

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            MultiplayerHooking.OnStartedServer += OnConnectedOrStarted;
            MultiplayerHooking.OnJoinedServer += OnConnectedOrStarted;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
            LobbyInfoManager.OnLobbyInfoChanged += CaptureLobbyMetadata;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ConnectionStabilityMonitor hook warning: {ex.Message}");
        }
    }

    public static void CaptureLobbyMetadata()
    {
        try
        {
            if (!NetworkInfo.HasServer)
            {
                return;
            }

            string code = NetworkHelper.GetServerCode() ?? LobbyInfoManager.LobbyInfo.LobbyCode;
            if (!string.IsNullOrWhiteSpace(code))
            {
                LastLobbyCode = code.Trim();
            }

            string serverId = NetworkHelper.GetSeverID() ?? LobbyInfoManager.LobbyInfo.LobbyID;
            if (!string.IsNullOrWhiteSpace(serverId))
            {
                LastServerId = serverId.Trim();
            }
        }
        catch
        {
            // Ignore transient metadata read states
        }
    }

    public static bool TryQuickReconnect()
    {
        if (!NetworkLayerManager.LoggedIn)
        {
            return false;
        }

        if ((DateTime.UtcNow - _lastJoinAttemptUtc).TotalSeconds < 2.5)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(LastLobbyCode))
        {
            return false;
        }

        _lastJoinAttemptUtc = DateTime.UtcNow;

        try
        {
            BetterFusionLogger.Info($"Attempting quick reconnect to lobby code {LastLobbyCode}...");
            NetworkHelper.JoinServerByCode(LastLobbyCode);
            return true;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Quick reconnect failed: {ex.Message}");
            return false;
        }
    }

    public static void TryJoinLobbyByCode(string? lobbyCode)
    {
        if (string.IsNullOrWhiteSpace(lobbyCode) || !NetworkLayerManager.LoggedIn)
        {
            return;
        }

        if ((DateTime.UtcNow - _lastJoinAttemptUtc).TotalSeconds < 1.5)
        {
            return;
        }

        _lastJoinAttemptUtc = DateTime.UtcNow;
        string sanitized = NetworkSecurityValidator.SanitizeDisplayText(lobbyCode, 24);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return;
        }

        try
        {
            NetworkHelper.JoinServerByCode(sanitized);
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"JoinServerByCode({sanitized}) failed: {ex.Message}");
            Notifier.Send(new Notification
            {
                Title = "Join Failed",
                Message = $"Could not join lobby '{sanitized}'.",
                Type = NotificationType.ERROR,
                SaveToMenu = false,
                ShowPopup = true,
                PopupLength = 3.5f
            });
        }
    }

    private static void OnConnectedOrStarted()
    {
        LastConnectedUtc = DateTime.UtcNow;
        LastDisconnectReason = string.Empty;
        PacketRateLimiter.ClearAll();
        CaptureLobbyMetadata();
    }

    private static void OnDisconnected()
    {
        PacketRateLimiter.ClearAll();
        LastDisconnectReason = "Disconnected from server";
    }
}
