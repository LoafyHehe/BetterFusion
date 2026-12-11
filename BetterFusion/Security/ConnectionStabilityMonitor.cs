using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Network;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using Newtonsoft.Json;

namespace BetterFusion.Security;

public sealed class SessionRecoveryState
{
    public bool WasInServer { get; set; }
    public bool WasHost { get; set; }
    public string LastLobbyCode { get; set; } = string.Empty;
    public string LastServerName { get; set; } = string.Empty;
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class ConnectionStabilityMonitor
{
    private const int MaxAutoReconnectRetries = 3;

    private static bool _initialized;
    private static DateTime _lastJoinAttemptUtc = DateTime.MinValue;
    private static bool _intentionalDisconnect;
    private static bool _wasHostInLastSession;
    private static bool _autoReconnectPending;
    private static int _autoReconnectAttempt;
    private static DateTime _nextAutoReconnectUtc = DateTime.MinValue;
    private static bool _crashPromptCheckedThisSession;
    private static DateTime _pendingCrashAutoRejoinUtc = DateTime.MinValue;

    public static string LastLobbyCode { get; private set; } = string.Empty;
    public static string LastServerName { get; private set; } = string.Empty;
    public static string LastServerId { get; private set; } = string.Empty;
    public static string LastDisconnectReason { get; private set; } = string.Empty;
    public static DateTime LastConnectedUtc { get; private set; } = DateTime.MinValue;

    public static bool HasReconnectTarget => !string.IsNullOrWhiteSpace(LastLobbyCode);
    public static bool IsAutoReconnectPending => _autoReconnectPending;

    private static string RecoveryFilePath => Path.Combine(BetterFusionConfig.DataDirectory, "session_recovery.json");

    public static void Initialize(HarmonyLib.Harmony? harmony = null)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        try
        {
            LoadPersistedRecoveryState();

            if (harmony != null)
            {
                var disconnectMethod = AccessTools.Method(typeof(NetworkHelper), nameof(NetworkHelper.Disconnect), new[] { typeof(string) });
                if (disconnectMethod != null)
                {
                    harmony.Patch(disconnectMethod, prefix: new HarmonyMethod(typeof(ConnectionStabilityMonitor), nameof(OnDisconnectPrefix)));
                }

                var logOutMethod = AccessTools.Method(typeof(NetworkLayerManager), nameof(NetworkLayerManager.LogOut));
                if (logOutMethod != null)
                {
                    harmony.Patch(logOutMethod, prefix: new HarmonyMethod(typeof(ConnectionStabilityMonitor), nameof(OnLogOutPrefix)));
                }
            }

            MultiplayerHooking.OnStartedServer += OnConnectedOrStarted;
            MultiplayerHooking.OnJoinedServer += OnConnectedOrStarted;
            MultiplayerHooking.OnDisconnected += OnDisconnected;
            LobbyInfoManager.OnLobbyInfoChanged += CaptureLobbyMetadata;
            NetworkLayer.OnLoggedInEvent += OnLoggedIn;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"ConnectionStabilityMonitor hook warning: {ex.Message}");
        }
    }

    public static void Tick()
    {
        if (_pendingCrashAutoRejoinUtc != DateTime.MinValue && DateTime.UtcNow >= _pendingCrashAutoRejoinUtc)
        {
            _pendingCrashAutoRejoinUtc = DateTime.MinValue;
            if (!NetworkInfo.HasServer && NetworkLayerManager.LoggedIn && HasReconnectTarget)
            {
                TryQuickReconnect();
            }
        }

        if (!_autoReconnectPending)
        {
            return;
        }

        if (NetworkInfo.HasServer)
        {
            _autoReconnectPending = false;
            _autoReconnectAttempt = 0;
            return;
        }

        if (!NetworkLayerManager.LoggedIn || !HasReconnectTarget)
        {
            return;
        }

        if (DateTime.UtcNow >= _nextAutoReconnectUtc)
        {
            _autoReconnectAttempt++;
            if (_autoReconnectAttempt > MaxAutoReconnectRetries)
            {
                _autoReconnectPending = false;
                Notifier.Send(new Notification
                {
                    Title = "Auto-Reconnect Stopped",
                    Message = $"Could not rejoin '{LastLobbyCode}' after {MaxAutoReconnectRetries} attempts.",
                    Type = NotificationType.WARNING,
                    SaveToMenu = false,
                    ShowPopup = true,
                    PopupLength = 4f
                });
                return;
            }

            _nextAutoReconnectUtc = DateTime.UtcNow.AddSeconds(7);
            BetterFusionLogger.Info($"Auto-reconnect attempt {_autoReconnectAttempt}/{MaxAutoReconnectRetries} -> {LastLobbyCode}");
            TryQuickReconnect();
        }
    }

    public static void CancelAutoReconnect()
    {
        _autoReconnectPending = false;
        _autoReconnectAttempt = 0;
        _pendingCrashAutoRejoinUtc = DateTime.MinValue;
        SavePersistedRecoveryState(wasInServer: false);
    }

    public static void MarkCleanShutdown()
    {
        _intentionalDisconnect = true;
        _autoReconnectPending = false;
        _pendingCrashAutoRejoinUtc = DateTime.MinValue;
        SavePersistedRecoveryState(wasInServer: false);
    }

    public static void CaptureLobbyMetadata()
    {
        try
        {
            if (!NetworkInfo.HasServer)
            {
                return;
            }

            _wasHostInLastSession = NetworkInfo.IsHost;

            string code = NetworkHelper.GetServerCode() ?? LobbyInfoManager.LobbyInfo.LobbyCode ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(code))
            {
                LastLobbyCode = code.Trim();
            }

            string serverId = NetworkHelper.GetSeverID() ?? LobbyInfoManager.LobbyInfo.LobbyID ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(serverId))
            {
                LastServerId = serverId.Trim();
            }

            string name = LobbyInfoManager.LobbyInfo.LobbyName;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = string.IsNullOrWhiteSpace(LobbyInfoManager.LobbyInfo.LobbyHostName)
                    ? "Server"
                    : $"{LobbyInfoManager.LobbyInfo.LobbyHostName}'s Server";
            }
            LastServerName = NetworkSecurityValidator.SanitizeDisplayText(name, 48);

            SavePersistedRecoveryState(wasInServer: true);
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

    private static void OnDisconnectPrefix(string reason)
    {
        bool blockedReason = !string.IsNullOrWhiteSpace(reason) &&
                             (reason.Contains("Kicked", StringComparison.OrdinalIgnoreCase) ||
                              reason.Contains("Banned", StringComparison.OrdinalIgnoreCase));

        // Direct call to Disconnect("") from local leave button / logout counts as intentional
        if (string.IsNullOrWhiteSpace(reason) || blockedReason)
        {
            _intentionalDisconnect = true;
            LastDisconnectReason = reason ?? string.Empty;
        }
    }

    private static void OnLogOutPrefix()
    {
        _intentionalDisconnect = true;
        _autoReconnectPending = false;
        SavePersistedRecoveryState(wasInServer: false);
    }

    private static void OnLoggedIn(NetworkLayer layer)
    {
        if (_crashPromptCheckedThisSession)
        {
            return;
        }

        _crashPromptCheckedThisSession = true;

        var recovered = LoadPersistedRecoveryState();
        if (recovered == null || !recovered.WasInServer || recovered.WasHost || string.IsNullOrWhiteSpace(recovered.LastLobbyCode))
        {
            return;
        }

        if ((DateTime.UtcNow - recovered.SavedAtUtc).TotalMinutes > 45)
        {
            SavePersistedRecoveryState(wasInServer: false);
            return;
        }

        LastLobbyCode = recovered.LastLobbyCode;
        LastServerName = recovered.LastServerName;
        SavePersistedRecoveryState(wasInServer: false);

        if (BetterFusionConfig.Instance.AutoRejoinAfterCrash)
        {
            _pendingCrashAutoRejoinUtc = DateTime.UtcNow.AddSeconds(3);
            Notifier.Send(new Notification
            {
                Title = "Crash Recovery",
                Message = $"Rejoining {LastServerName} ({LastLobbyCode}) in 3s...",
                Type = NotificationType.INFORMATION,
                SaveToMenu = false,
                ShowPopup = true,
                PopupLength = 3.5f
            });
        }
        else
        {
            string codeCopy = LastLobbyCode;
            Notifier.Send(new Notification
            {
                Title = "Crash Recovery Available",
                Message = $"Rejoin previous lobby: {LastServerName} ({codeCopy})?",
                Type = NotificationType.INFORMATION,
                SaveToMenu = true,
                ShowPopup = true,
                PopupLength = 8f,
                OnAccepted = () => TryJoinLobbyByCode(codeCopy)
            });
        }
    }

    private static void OnConnectedOrStarted()
    {
        _intentionalDisconnect = false;
        _autoReconnectPending = false;
        _autoReconnectAttempt = 0;
        _pendingCrashAutoRejoinUtc = DateTime.MinValue;
        LastConnectedUtc = DateTime.UtcNow;
        LastDisconnectReason = string.Empty;
        PacketRateLimiter.ClearAll();
        CaptureLobbyMetadata();
    }

    private static void OnDisconnected()
    {
        PacketRateLimiter.ClearAll();
        bool wasIntentional = _intentionalDisconnect;
        _intentionalDisconnect = false;
        SavePersistedRecoveryState(wasInServer: false);

        if (wasIntentional || _wasHostInLastSession || !BetterFusionConfig.Instance.AutoReconnectOnDrop || !HasReconnectTarget)
        {
            LastDisconnectReason = string.IsNullOrEmpty(LastDisconnectReason) ? "Disconnected from server" : LastDisconnectReason;
            return;
        }

        LastDisconnectReason = "Connection dropped unexpectedly";
        _autoReconnectPending = true;
        _autoReconnectAttempt = 0;
        _nextAutoReconnectUtc = DateTime.UtcNow.AddSeconds(3.5);

        Notifier.Send(new Notification
        {
            Title = "Connection Lost",
            Message = $"Auto-reconnecting to {LastLobbyCode} in 3s...",
            Type = NotificationType.WARNING,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3.5f
        });
    }

    private static SessionRecoveryState? LoadPersistedRecoveryState()
    {
        try
        {
            if (!File.Exists(RecoveryFilePath))
            {
                return null;
            }

            var json = File.ReadAllText(RecoveryFilePath);
            var parsed = JsonConvert.DeserializeObject<SessionRecoveryState>(json);
            if (parsed != null && !string.IsNullOrWhiteSpace(parsed.LastLobbyCode))
            {
                LastLobbyCode = parsed.LastLobbyCode;
                LastServerName = parsed.LastServerName;
            }

            return parsed;
        }
        catch
        {
            return null;
        }
    }

    private static void SavePersistedRecoveryState(bool wasInServer)
    {
        try
        {
            Directory.CreateDirectory(BetterFusionConfig.DataDirectory);
            var state = new SessionRecoveryState
            {
                WasInServer = wasInServer,
                WasHost = _wasHostInLastSession,
                LastLobbyCode = LastLobbyCode,
                LastServerName = LastServerName,
                SavedAtUtc = DateTime.UtcNow
            };
            File.WriteAllText(RecoveryFilePath, JsonConvert.SerializeObject(state, Formatting.Indented));
        }
        catch
        {
            // Ignore IO error
        }
    }
}
