using System.Collections;
using Epic.OnlineServices;
using Epic.OnlineServices.Logging;
using Epic.OnlineServices.Platform;
using LabFusion.Utilities;

namespace LabFusion.Network;

internal class EOSPlatform : EOSInterface
{
    private const string ProductName = "BetterFusion";
    private const string ProductVersion = "0.0.0";
    private const string ProductId = "868e9d5afdb24b80b0e9ddbbc56793b1";
    private const string ClientId = "xyza7891JNWVPphLog1Iz0AfLZUg0RZI";
    private const string ClientSecret  = "BcCYDuRZ2iYf//lxFzAqMImNyWMbYpIhcLe0hiEUIG0";
    private const string SandboxId = "e1b3e40f7bf94e50b5550a033f47ea5f";
    private const string DeploymentId = "1595f5e4d794471c8c38397611ca53cf";
    private const PlatformFlags Flags = PlatformFlags.DisableOverlay | PlatformFlags.DisableSocialOverlay;
    private const float TickInterval = 1f / 90f;

    internal PlatformInterface PlatformInterface;
    
    internal override IEnumerator InitializeAsync(Action<bool> onComplete)
    {
        if (PlatformHelper.IsAndroid)
        {
            yield return EOSJNI.InitializeAsync();
        }

        yield return null;

        if (!InitializePlatform())
        {
            onComplete?.Invoke(false);
            yield break;
        }

        yield return null;

        if (!CreatePlatform(out PlatformInterface))
        {
            onComplete?.Invoke(false);
            yield break;
        }

        yield return null;

#if DEBUG
        LoggingInterface.SetLogLevel(LogCategory.AllCategories, LogLevel.Info);
        LoggingInterface.SetCallback((ref LogMessage message) => FusionLogger.Log($"EOS -> [{message.Category}] [{message.Level.ToString()}] {message.Message}"));
#endif

        InitializeTicker();

        onComplete?.Invoke(true);

        yield return null;
    }

    private bool InitializePlatform()
    {
        var initializeOptions = new InitializeOptions
        {
            ProductName = ProductName,
            ProductVersion = ProductVersion
        };
        
        var initializeResult = PlatformInterface.Initialize(ref initializeOptions);
        if (initializeResult != Result.Success && initializeResult != Result.AlreadyConfigured)
        {
            FusionLogger.Error($"Failed to initialize EOS Platform: {initializeResult}");
            return false;
        }

        return true;
    }

    private bool CreatePlatform(out PlatformInterface platformInterface)
    {
        var options = new Options
        {
            ProductId = ProductId,
            SandboxId = SandboxId,
            DeploymentId = DeploymentId,
            ClientCredentials = new ClientCredentials
            {
                ClientId = ClientId,
                ClientSecret = ClientSecret
            },
            Flags = Flags
        };
        
        var platform = PlatformInterface.Create(ref options);
        if (platform == null)
        {
            FusionLogger.Error("Failed to create EOS Platform");
            platformInterface = null;
            return false;
        }
        
        platformInterface = platform;
        
        return true;
    }

    private void InitializeTicker()
    {
        MelonLoader.MelonCoroutines.Start(Tick());

        IEnumerator Tick()
        {
            float elapsed = 0f;

            while (PlatformInterface != null)
            {
                elapsed += TimeReferences.UnscaledDeltaTime;
                if (elapsed >= TickInterval)
                {
                    elapsed = elapsed >= TickInterval * 2f ? 0f : elapsed - TickInterval;

                    try
                    {
                        PlatformInterface.Tick();
                    }
                    catch (Exception ex)
                    {
                        FusionLogger.LogException("ticking EOS platform", ex);
                    }
                }

                yield return null;
            }
            
#if DEBUG
            FusionLogger.Log("EOS Platform ticker stopped");
#endif
            
            yield return null;
        }
    }
    
    internal override void Shutdown()
    {
        PlatformInterface?.Release();
        PlatformInterface = null;
    }
}
