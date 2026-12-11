using BetterFusion.Core;
using HarmonyLib;
using LabFusion.Downloading;
using LabFusion.Downloading.ModIO;
using LabFusion.UI.Popups;

namespace BetterFusion.Optimization;

public static class DownloaderGuard
{
    private static bool _installed;
    private static int _blockedCount;
    private static int _lastWarnedModId;

    public static int BlockedCount => _blockedCount;

    public static void Install(HarmonyLib.Harmony harmony)
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            var enqueue = AccessTools.Method(typeof(ModIODownloader), nameof(ModIODownloader.EnqueueDownload), new[] { typeof(ModTransaction) });
            if (enqueue != null)
            {
                harmony.Patch(enqueue, prefix: new HarmonyMethod(typeof(DownloaderGuard), nameof(EnqueueDownloadPrefix)));
            }

            BetterFusionLogger.Info("DownloaderGuard installed on ModIODownloader.");
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"DownloaderGuard install warning: {ex.Message}");
        }
    }

    public static string GetStatusSummary()
    {
        if (ModIODownloader.IsDownloading && ModIODownloader.CurrentTransaction != null)
        {
            var tx = ModIODownloader.CurrentTransaction;
            int pct = (int)Math.Round(Math.Clamp(tx.Progress, 0f, 1f) * 100f);
            int queued = ModIODownloader.QueuedTransactions.Count;
            return $"Downloading Mod #{tx.ModFile.ModID}: {pct}% ({queued} queued)";
        }

        int limitMb = BetterFusionConfig.Instance.MaxModDownloadMb;
        string limitStr = limitMb <= 0 ? "Unlimited" : $"{limitMb} MB";
        if (BetterFusionConfig.Instance.BlockAutoModDownloads)
        {
            return $"Idle (Auto-Downloads Blocked, {_blockedCount} skipped)";
        }

        return $"Idle (Limit: {limitStr}, {_blockedCount} blocked)";
    }

    public static string GetLimitLabel()
    {
        int limitMb = BetterFusionConfig.Instance.MaxModDownloadMb;
        return limitMb <= 0 ? "Unlimited" : $"{limitMb} MB";
    }

    public static void CycleDownloadLimitMb()
    {
        BetterFusionConfig.Instance.MaxModDownloadMb = BetterFusionConfig.Instance.MaxModDownloadMb switch
        {
            25 => 50,
            50 => 100,
            100 => 250,
            250 => 500,
            500 => 0,
            _ => 25
        };
        BetterFusionConfig.Save();
    }

    public static void CancelAllDownloads()
    {
        int queued = ModIODownloader.QueuedTransactions.Count;
        bool active = ModIODownloader.IsDownloading;

        ModIODownloader.CancelQueue();
        ModIODownloader.CancelActiveDownload();

        Notifier.Send(new Notification
        {
            Title = "Downloads Cancelled",
            Message = active || queued > 0
                ? $"Stopped active download and cleared {queued} queued mod(s)."
                : "No mod downloads were running.",
            Type = NotificationType.INFORMATION,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3f
        });
    }

    private static bool EnqueueDownloadPrefix(ModTransaction transaction)
    {
        if (transaction == null || !BetterFusionConfig.Instance.EnableDownloadGuard)
        {
            return true;
        }

        int modId = transaction.ModFile.ModID;

        if (BetterFusionConfig.Instance.BlockAutoModDownloads)
        {
            _blockedCount++;
            transaction.Callback?.Invoke(DownloadCallbackInfo.CanceledCallback);
            NotifyBlockedOnce(modId, "Auto-downloads blocked by Downloader Guard.");
            return false;
        }

        int maxMb = BetterFusionConfig.Instance.MaxModDownloadMb;
        if (maxMb > 0)
        {
            long limitBytes = maxMb * 1024L * 1024L;
            if (!transaction.MaxBytes.HasValue || transaction.MaxBytes.Value > limitBytes)
            {
                transaction.MaxBytes = limitBytes;
            }
        }

        // Notify user cleanly if a download fails due to exceeding our size guard
        transaction.HookDownload(info =>
        {
            if (info.Result == ModResult.FAILED && maxMb > 0)
            {
                _blockedCount++;
                NotifyBlockedOnce(modId, $"Mod #{modId} skipped or exceeded {maxMb} MB guard.");
            }
        });

        return true;
    }

    private static void NotifyBlockedOnce(int modId, string message)
    {
        if (_lastWarnedModId == modId)
        {
            return;
        }

        _lastWarnedModId = modId;
        Notifier.Send(new Notification
        {
            Title = "Downloader Guard",
            Message = message,
            Type = NotificationType.WARNING,
            SaveToMenu = false,
            ShowPopup = true,
            PopupLength = 3.5f
        });
    }
}
