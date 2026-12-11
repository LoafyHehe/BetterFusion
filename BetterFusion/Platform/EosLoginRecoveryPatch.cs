using System.Collections;
using System.Reflection;
using BetterFusion.Core;
using Epic.OnlineServices;
using Epic.OnlineServices.Connect;
using Epic.OnlineServices.Logging;
using Epic.OnlineServices.Platform;
using HarmonyLib;
using LabFusion.Network;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Platform;

public static class EosLoginRecoveryPatch
{
    private static bool _installed;
    private static bool _eosLogCallbackRegistered;

    private static readonly FieldInfo? VoiceManagerField =
        AccessTools.Field(typeof(EpicGamesNetworkLayer), "_voiceManager");

    private static readonly FieldInfo? MatchmakerField =
        AccessTools.Field(typeof(EpicGamesNetworkLayer), "_matchmaker");

    private static readonly MethodInfo? UnhookEventsMethod =
        AccessTools.Method(typeof(EpicGamesNetworkLayer), "UnhookEvents");

    private static readonly MethodInfo? GetDisplayNameAsyncMethod =
        AccessTools.Method(typeof(EOSConnect), "GetDisplayNameAsync", new[] { typeof(Action<string>) });

    private static readonly MethodInfo? RegisterAuthExpirationMethod =
        AccessTools.Method(typeof(EOSConnect), "RegisterAuthExpiration");

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var deinitMethod = AccessTools.Method(typeof(EpicGamesNetworkLayer), nameof(EpicGamesNetworkLayer.OnDeinitializeLayer));
            if (deinitMethod != null)
            {
                harmony.Patch(
                    deinitMethod,
                    prefix: new HarmonyMethod(typeof(EosLoginRecoveryPatch), nameof(OnDeinitializeLayerPrefix)));
            }

            var initPlatformMethod = AccessTools.Method(typeof(EOSPlatform), "InitializePlatform");
            if (initPlatformMethod != null)
            {
                harmony.Patch(
                    initPlatformMethod,
                    prefix: new HarmonyMethod(typeof(EosLoginRecoveryPatch), nameof(InitializePlatformPrefix)));
            }

            var createPlatformMethod = AccessTools.Method(typeof(EOSPlatform), "CreatePlatform");
            if (createPlatformMethod != null)
            {
                harmony.Patch(
                    createPlatformMethod,
                    prefix: new HarmonyMethod(typeof(EosLoginRecoveryPatch), nameof(CreatePlatformPrefix)),
                    postfix: new HarmonyMethod(typeof(EosLoginRecoveryPatch), nameof(CreatePlatformPostfix)));
            }

            var eosConnectInitMethod = AccessTools.Method(typeof(EOSConnect), nameof(EOSConnect.InitializeAsync), new[] { typeof(Action<bool>) });
            if (eosConnectInitMethod != null)
            {
                harmony.Patch(
                    eosConnectInitMethod,
                    prefix: new HarmonyMethod(typeof(EosLoginRecoveryPatch), nameof(EosConnectInitializeAsyncPrefix)));
            }

            BetterFusionLogger.Info("EOS login recovery & diagnostics patches installed.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Failed installing EosLoginRecoveryPatch", ex);
        }
    }

    private static bool InitializePlatformPrefix(ref bool __result)
    {
        var cfg = BetterFusionConfig.Instance;
        if (string.IsNullOrWhiteSpace(cfg.EosProductName) && string.IsNullOrWhiteSpace(cfg.EosProductVersion))
        {
            return true;
        }

        try
        {
            var initializeOptions = new InitializeOptions
            {
                ProductName = string.IsNullOrWhiteSpace(cfg.EosProductName) ? "Fusion" : cfg.EosProductName.Trim(),
                ProductVersion = string.IsNullOrWhiteSpace(cfg.EosProductVersion) ? "0.0.1" : cfg.EosProductVersion.Trim()
            };

            var initializeResult = PlatformInterface.Initialize(ref initializeOptions);
            if (initializeResult != Result.Success && initializeResult != Result.AlreadyConfigured)
            {
                BetterFusionLogger.Error($"Failed to initialize EOS Platform (custom): {initializeResult}");
                __result = false;
                return false;
            }

            __result = true;
            return false;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Custom InitializePlatform failed, falling back to Fusion default", ex);
            return true;
        }
    }

    // Prevents Fusion 0.2.1's NullReferenceException crash when EpicGamesNetworkLayer fails login before OnInitializeLayer runs.
    private static bool OnDeinitializeLayerPrefix(EpicGamesNetworkLayer __instance)
    {
        try
        {
            var voice = VoiceManagerField?.GetValue(__instance);
            if (voice != null)
            {
                // Normal initialized state -> let Fusion run full cleanup
                return true;
            }

            MatchmakerField?.SetValue(__instance, null);
            __instance.Disconnect();
            UnhookEventsMethod?.Invoke(__instance, null);
            __instance.Runtime?.Shutdown();
            return false;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Safe cleanup during EpicGamesNetworkLayer.OnDeinitializeLayer: {ex.Message}");
            return false;
        }
    }

    private static bool CreatePlatformPrefix(out PlatformInterface? platformInterface, ref bool __result)
    {
        platformInterface = null;

        var cfg = BetterFusionConfig.Instance;
        if (!HasCustomEosCredentials(cfg))
        {
            return true;
        }

        try
        {
            var options = new Options
            {
                ProductId = cfg.EosProductId.Trim(),
                SandboxId = cfg.EosSandboxId.Trim(),
                DeploymentId = cfg.EosDeploymentId.Trim(),
                ClientCredentials = new ClientCredentials
                {
                    ClientId = cfg.EosClientId.Trim(),
                    ClientSecret = cfg.EosClientSecret.Trim()
                },
                Flags = PlatformFlags.DisableOverlay | PlatformFlags.DisableSocialOverlay
            };

            var platform = PlatformInterface.Create(ref options);
            if (platform == null)
            {
                BetterFusionLogger.Error("Failed to create EOS Platform with custom BetterFusion config credentials.");
                __result = false;
                return false;
            }

            platformInterface = platform;
            __result = true;
            BetterFusionLogger.Info($"Created EOS Platform using custom credentials from config (ClientId prefix: {MaskPrefix(cfg.EosClientId)}).");
            return false;
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Error("Custom EOS Platform creation failed, falling back to default credentials", ex);
            return true;
        }
    }

    private static void CreatePlatformPostfix(bool __result)
    {
        if (!__result || !BetterFusionConfig.Instance.EnableEosSdkLogging || _eosLogCallbackRegistered)
        {
            return;
        }

        try
        {
            _eosLogCallbackRegistered = true;
            LoggingInterface.SetLogLevel(LogCategory.AllCategories, LogLevel.Warning);
            LoggingInterface.SetLogLevel(LogCategory.Auth, LogLevel.Info);
            LoggingInterface.SetLogLevel(LogCategory.Connect, LogLevel.Info);
            LoggingInterface.SetLogLevel(LogCategory.Http, LogLevel.Warning);
            LoggingInterface.SetCallback((ref LogMessage message) =>
            {
                string text = $"[EOS-SDK] [{message.Category}] [{message.Level}] {message.Message}";
                if (message.Level <= LogLevel.Error)
                {
                    BetterFusionLogger.Error(text);
                }
                else if (message.Level == LogLevel.Warning)
                {
                    BetterFusionLogger.Warn(text);
                }
                else
                {
                    BetterFusionLogger.Info(text);
                }
            });
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Could not register EOS SDK logging callback: {ex.Message}");
        }
    }

    private static bool EosConnectInitializeAsyncPrefix(EOSConnect __instance, Action<bool> onComplete, ref IEnumerator __result)
    {
        __result = InitializeAndRecoverAsync(__instance, onComplete);
        return false;
    }

    private static IEnumerator InitializeAndRecoverAsync(EOSConnect connect, Action<bool> onComplete)
    {
        // Step 1: Ensure a local EOS DeviceId exists
        Result deviceIdResult = Result.NotConfigured;
        yield return CreateDeviceIdAsync(connect.ConnectInterface, r => deviceIdResult = r);

        if (deviceIdResult != Result.Success && deviceIdResult != Result.DuplicateNotAllowed)
        {
            BetterFusionLogger.Error($"EOS CreateDeviceId failed: {deviceIdResult}");
            onComplete?.Invoke(false);
            yield break;
        }

        // Step 2: Resolve player display name cleanly using Fusion's existing platform helper
        if (GetDisplayNameAsyncMethod != null)
        {
            IEnumerator? nameRoutine = null;
            try
            {
                var callback = new Action<string>(name => connect.LocalDisplayName = name);
                nameRoutine = GetDisplayNameAsyncMethod.Invoke(connect, new object[] { callback }) as IEnumerator;
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"GetDisplayNameAsync failed: {ex.Message}");
            }

            if (nameRoutine != null)
            {
                yield return nameRoutine;
            }
        }

        if (string.IsNullOrWhiteSpace(connect.LocalDisplayName))
        {
            connect.LocalDisplayName = "FusionPlayer";
        }

        // Step 3: Attempt Connect.Login
        Result loginResult = Result.NotConfigured;
        ProductUserId? userId = null;
        ContinuanceToken? continuanceToken = null;

        yield return ConnectLoginOnceAsync(
            connect.ConnectInterface,
            connect.LocalDisplayName,
            (res, uid, token) =>
            {
                loginResult = res;
                userId = uid;
                continuanceToken = token;
            });

        // Step 4: If stale/mismatched DeviceId from another EOS ClientId caused AuthWrongClient, delete & regenerate once
        if (IsRecoverableDeviceIdAuthFailure(loginResult) && BetterFusionConfig.Instance.AutoResetStaleEosDeviceId)
        {
            BetterFusionLogger.Warn(
                $"EOS Connect.Login returned {loginResult}; clearing stale local EOS DeviceId and retrying with a fresh DeviceId...");

            Result deleteResult = Result.NotConfigured;
            yield return DeleteDeviceIdAsync(connect.ConnectInterface, r => deleteResult = r);
            BetterFusionLogger.Info($"EOS DeleteDeviceId result: {deleteResult}");

            Result recreateResult = Result.NotConfigured;
            yield return CreateDeviceIdAsync(connect.ConnectInterface, r => recreateResult = r);
            BetterFusionLogger.Info($"EOS CreateDeviceId (after reset) result: {recreateResult}");

            if (recreateResult == Result.Success || recreateResult == Result.DuplicateNotAllowed)
            {
                loginResult = Result.NotConfigured;
                userId = null;
                continuanceToken = null;

                yield return ConnectLoginOnceAsync(
                    connect.ConnectInterface,
                    connect.LocalDisplayName,
                    (res, uid, token) =>
                    {
                        loginResult = res;
                        userId = uid;
                        continuanceToken = token;
                    });
            }
        }

        // Step 5: Handle brand-new user creation via ContinuanceToken
        if (loginResult == Result.InvalidUser && continuanceToken != null)
        {
            var createUserOptions = new CreateUserOptions
            {
                ContinuanceToken = continuanceToken
            };

            bool createUserFinished = false;
            connect.ConnectInterface.CreateUser(ref createUserOptions, null, (ref CreateUserCallbackInfo data) =>
            {
                if (data.ResultCode == Result.Success)
                {
                    userId = data.LocalUserId;
                }
                else
                {
                    BetterFusionLogger.Error($"EOS CreateUser failed: {data.ResultCode}");
                }

                createUserFinished = true;
            });

            while (!createUserFinished)
            {
                yield return null;
            }
        }

        connect.LocalUserId = userId;
        bool success = connect.LocalUserId != null;

        if (success)
        {
            try
            {
                RegisterAuthExpirationMethod?.Invoke(connect, null);
            }
            catch (Exception ex)
            {
                BetterFusionLogger.Warn($"RegisterAuthExpiration failed: {ex.Message}");
            }
        }
        else if (loginResult == Result.AuthWrongClient)
        {
            bool usingCustom = HasCustomEosCredentials(BetterFusionConfig.Instance);
            BetterFusionLogger.Error(
                usingCustom
                    ? "EOS Login still failed with AuthWrongClient using custom credentials in betterfusion_settings.json. Verify ClientPolicy (Peer2Peer), ClientId, ClientSecret, ProductId, SandboxId, and DeploymentId in Epic Dev Portal."
                    : "EOS Login still failed with AuthWrongClient after DeviceId reset. Fusion 0.2.1's embedded EOS ClientId was rejected by Epic's servers; you can set your own Epic Dev Portal credentials in UserData/BetterFusion/betterfusion_settings.json.");

            Notifier.Send(new Notification
            {
                Title = "Epic Login Failed (AuthWrongClient)",
                Message = usingCustom
                    ? "Custom EOS credentials in betterfusion_settings.json were rejected by Epic."
                    : "Fusion 0.2.1's built-in EOS ClientId was rejected by Epic. See Latest.log or add EOS credentials to BetterFusion config.",
                ShowPopup = true,
                SaveToMenu = true,
                PopupLength = 8f,
                Type = NotificationType.ERROR
            });
        }
        else if (loginResult != Result.Success && loginResult != Result.InvalidUser)
        {
            BetterFusionLogger.Error($"EOS Login failed: {loginResult}");
        }

        // Invoke callback exactly once (vanilla EOSConnect accidentally invoked false twice on failure)
        onComplete?.Invoke(success);
    }

    private static IEnumerator CreateDeviceIdAsync(ConnectInterface connectInterface, Action<Result> onDone)
    {
        var createDeviceIdOptions = new CreateDeviceIdOptions
        {
            DeviceModel = SystemInfo.deviceModel
        };

        Result result = Result.NotConfigured;
        bool finished = false;
        connectInterface.CreateDeviceId(ref createDeviceIdOptions, null, (ref CreateDeviceIdCallbackInfo data) =>
        {
            result = data.ResultCode;
            finished = true;
        });

        while (!finished)
        {
            yield return null;
        }

        onDone(result);
    }

    private static IEnumerator DeleteDeviceIdAsync(ConnectInterface connectInterface, Action<Result> onDone)
    {
        var deleteOptions = new DeleteDeviceIdOptions();
        Result result = Result.NotConfigured;
        bool finished = false;
        connectInterface.DeleteDeviceId(ref deleteOptions, null, (ref DeleteDeviceIdCallbackInfo data) =>
        {
            result = data.ResultCode;
            finished = true;
        });

        while (!finished)
        {
            yield return null;
        }

        onDone(result);
    }

    private static IEnumerator ConnectLoginOnceAsync(
        ConnectInterface connectInterface,
        string displayName,
        Action<Result, ProductUserId?, ContinuanceToken?> onDone)
    {
        var loginOptions = new LoginOptions
        {
            Credentials = new Credentials
            {
                Type = ExternalCredentialType.DeviceidAccessToken,
                Token = null
            },
            UserLoginInfo = new UserLoginInfo
            {
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? "Unknown" : displayName
            }
        };

        Result result = Result.NotConfigured;
        ProductUserId? uid = null;
        ContinuanceToken? token = null;
        bool finished = false;

        connectInterface.Login(ref loginOptions, null, (ref LoginCallbackInfo data) =>
        {
            result = data.ResultCode;
            if (data.ResultCode == Result.Success)
            {
                uid = data.LocalUserId;
            }
            else if (data.ResultCode == Result.InvalidUser)
            {
                token = data.ContinuanceToken;
            }

            finished = true;
        });

        while (!finished)
        {
            yield return null;
        }

        onDone(result, uid, token);
    }

    private static bool IsRecoverableDeviceIdAuthFailure(Result result)
    {
        return result == Result.AuthWrongClient
            || result == Result.AuthWrongAccount
            || result == Result.AuthInvalidToken
            || result == Result.AuthInvalidRefreshToken
            || result == Result.InvalidAuth;
    }

    private static bool HasCustomEosCredentials(BetterFusionConfigData cfg)
    {
        return !string.IsNullOrWhiteSpace(cfg.EosProductId)
            && !string.IsNullOrWhiteSpace(cfg.EosClientId)
            && !string.IsNullOrWhiteSpace(cfg.EosClientSecret)
            && !string.IsNullOrWhiteSpace(cfg.EosSandboxId)
            && !string.IsNullOrWhiteSpace(cfg.EosDeploymentId);
    }

    private static string MaskPrefix(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= 8 ? trimmed : trimmed.Substring(0, 8) + "...";
    }
}
