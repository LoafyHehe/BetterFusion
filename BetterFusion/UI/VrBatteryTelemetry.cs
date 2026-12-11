using System.Reflection;
using BetterFusion.Core;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.UI;

public readonly struct VrBatterySnapshot
{
    public float HeadsetPercent { get; init; }
    public float LeftControllerPercent { get; init; }
    public float RightControllerPercent { get; init; }
    public bool HeadsetCharging { get; init; }

    public string FormatCompact()
    {
        static string Fmt(float v) => v >= 0f ? $"{Mathf.RoundToInt(v)}%" : "--";
        string chg = HeadsetCharging ? "+" : string.Empty;
        return $"HMD {Fmt(HeadsetPercent)}{chg}  |  L {Fmt(LeftControllerPercent)}  |  R {Fmt(RightControllerPercent)}";
    }
}

public static class VrBatteryTelemetry
{
    private static float _nextPollTime;
    private static VrBatterySnapshot _latest = new()
    {
        HeadsetPercent = -1f,
        LeftControllerPercent = -1f,
        RightControllerPercent = -1f
    };

    private static Type? _inputDevicesType;
    private static MethodInfo? _getDeviceAtXrNode;
    private static PropertyInfo? _commonUsagesBatteryProp;
    private static object? _headNode;
    private static object? _leftNode;
    private static object? _rightNode;
    private static bool _xrReflectionInitialized;

    public static VrBatterySnapshot Latest => _latest;

    public static void Tick()
    {
        if (!BetterFusionConfig.Instance.ShowBatteryTelemetry)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now < _nextPollTime)
        {
            return;
        }

        _nextPollTime = now + BetterFusionConfig.Instance.BatteryPollIntervalSeconds;
        RefreshNow();
    }

    public static void RefreshNow()
    {
        float hmd = -1f;
        float left = -1f;
        float right = -1f;
        bool charging = false;

        try
        {
            // 1. Try Oculus OVRPlugin (works on Quest standalone and PCVR Quest Link / Rift)
            TryReadOvrPlugin(ref hmd, ref left, ref right, ref charging);

            // 2. Fill missing readings via Unity XR InputDevices reflection (works for Index/Vive/WMR/OpenXR)
            if (hmd < 0f || left < 0f || right < 0f)
            {
                TryReadUnityXr(ref hmd, ref left, ref right);
            }

            // 3. Fallback on Android Quest for HMD battery via BatteryManager
            if (PlatformHelper.IsAndroid && hmd < 0f)
            {
                TryReadAndroidBatteryManager(ref hmd, ref charging);
            }

            // 4. Final OS battery fallback for laptops / handhelds
            if (hmd < 0f && SystemInfo.batteryLevel >= 0f)
            {
                hmd = SystemInfo.batteryLevel * 100f;
                charging = SystemInfo.batteryStatus == BatteryStatus.Charging;
            }
        }
        catch
        {
            // Telemetry never throws into the main update loop
        }

        _latest = new VrBatterySnapshot
        {
            HeadsetPercent = hmd,
            LeftControllerPercent = left,
            RightControllerPercent = right,
            HeadsetCharging = charging
        };
    }

    private static Type? _ovrPluginType;
    private static PropertyInfo? _ovrBatteryLevelProp;
    private static PropertyInfo? _ovrBatteryStatusProp;
    private static bool _ovrReflectionInitialized;

    private static void TryReadOvrPlugin(ref float hmd, ref float left, ref float right, ref bool charging)
    {
        try
        {
            if (!_ovrReflectionInitialized)
            {
                _ovrReflectionInitialized = true;
                _ovrPluginType = FindOvrPluginType();
                if (_ovrPluginType != null)
                {
                    _ovrBatteryLevelProp = _ovrPluginType.GetProperty("batteryLevel", BindingFlags.Public | BindingFlags.Static);
                    _ovrBatteryStatusProp = _ovrPluginType.GetProperty("batteryStatus", BindingFlags.Public | BindingFlags.Static);
                }
            }

            if (_ovrBatteryLevelProp != null)
            {
                object? rawLevel = _ovrBatteryLevelProp.GetValue(null);
                if (rawLevel is float ovrLevel)
                {
                    if (ovrLevel >= 0f && ovrLevel <= 1f)
                    {
                        hmd = ovrLevel * 100f;
                    }
                    else if (ovrLevel > 1f && ovrLevel <= 100f)
                    {
                        hmd = ovrLevel;
                    }
                }
            }

            if (_ovrBatteryStatusProp != null)
            {
                object? rawStatus = _ovrBatteryStatusProp.GetValue(null);
                if (rawStatus != null && string.Equals(rawStatus.ToString(), "Charging", StringComparison.OrdinalIgnoreCase))
                {
                    charging = true;
                }
            }
        }
        catch
        {
            // OVRPlugin may be inactive on SteamVR-only headsets
        }
    }

    private static Type? FindOvrPluginType()
    {
        string[] candidateNames =
        {
            "Il2CppOculus.VR.OVRPlugin",
            "Il2Cpp.OVRPlugin",
            "OVRPlugin"
        };

        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            foreach (var name in candidateNames)
            {
                try
                {
                    var t = asm.GetType(name, false);
                    if (t != null)
                    {
                        return t;
                    }
                }
                catch
                {
                    // Ignore dynamic or reflection-only assembly load edge cases
                }
            }
        }

        return null;
    }

    private static void TryReadUnityXr(ref float hmd, ref float left, ref float right)
    {
        if (!_xrReflectionInitialized)
        {
            _xrReflectionInitialized = true;
            try
            {
                _inputDevicesType = Type.GetType("UnityEngine.XR.InputDevices, UnityEngine.XRModule");
                var xrNodeType = Type.GetType("UnityEngine.XR.XRNode, UnityEngine.XRModule");
                var usagesType = Type.GetType("UnityEngine.XR.CommonUsages, UnityEngine.XRModule");

                if (_inputDevicesType != null && xrNodeType != null && usagesType != null)
                {
                    _getDeviceAtXrNode = _inputDevicesType.GetMethod("GetDeviceAtXRNode", new[] { xrNodeType });
                    _commonUsagesBatteryProp = usagesType.GetProperty("batteryLevel");
                    _headNode = Enum.Parse(xrNodeType, "Head");
                    _leftNode = Enum.Parse(xrNodeType, "LeftHand");
                    _rightNode = Enum.Parse(xrNodeType, "RightHand");
                }
            }
            catch
            {
                _getDeviceAtXrNode = null;
            }
        }

        if (_getDeviceAtXrNode == null || _commonUsagesBatteryProp == null)
        {
            return;
        }

        object? batteryUsage = _commonUsagesBatteryProp.GetValue(null);
        if (batteryUsage == null)
        {
            return;
        }

        if (hmd < 0f && TryReadNodeBattery(_headNode, batteryUsage, out float hmdVal))
        {
            hmd = hmdVal;
        }

        if (left < 0f && TryReadNodeBattery(_leftNode, batteryUsage, out float leftVal))
        {
            left = leftVal;
        }

        if (right < 0f && TryReadNodeBattery(_rightNode, batteryUsage, out float rightVal))
        {
            right = rightVal;
        }
    }

    private static bool TryReadNodeBattery(object? xrNode, object batteryUsage, out float percent)
    {
        percent = -1f;
        if (xrNode == null || _getDeviceAtXrNode == null)
        {
            return false;
        }

        try
        {
            object? device = _getDeviceAtXrNode.Invoke(null, new[] { xrNode });
            if (device == null)
            {
                return false;
            }

            var tryFeature = device.GetType().GetMethod("TryGetFeatureValue", new[]
            {
                batteryUsage.GetType(),
                typeof(float).MakeByRefType()
            });

            if (tryFeature == null)
            {
                return false;
            }

            var invokeArgs = new object?[] { batteryUsage, 0f };
            if (tryFeature.Invoke(device, invokeArgs) is bool ok && ok && invokeArgs[1] is float level && level >= 0f)
            {
                percent = level <= 1.001f ? level * 100f : level;
                return true;
            }
        }
        catch
        {
            // Ignore unsupported devices
        }

        return false;
    }

    private static void TryReadAndroidBatteryManager(ref float hmd, ref bool charging)
    {
        object? currentActivity = null;
        object? intent = null;
        object? intentFilter = null;

        try
        {
            var ajcType = Type.GetType("UnityEngine.AndroidJavaClass, UnityEngine.AndroidJNIModule");
            var ajoType = Type.GetType("UnityEngine.AndroidJavaObject, UnityEngine.AndroidJNIModule");
            if (ajcType == null || ajoType == null)
            {
                return;
            }

            using var playerCls = Activator.CreateInstance(ajcType, "com.unity3d.player.UnityPlayer") as IDisposable;
            if (playerCls == null)
            {
                return;
            }

            var getStatic = ajcType.GetMethods().FirstOrDefault(m =>
                m.Name == "GetStatic" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
            if (getStatic == null)
            {
                return;
            }

            var getActivityMethod = getStatic.MakeGenericMethod(ajoType);
            currentActivity = getActivityMethod.Invoke(playerCls, new object[] { "currentActivity" });
            if (currentActivity == null)
            {
                return;
            }

            intentFilter = Activator.CreateInstance(ajoType, "android.content.IntentFilter", "android.intent.action.BATTERY_CHANGED");
            var callAjo = ajoType.GetMethods().FirstOrDefault(m =>
                m.Name == "Call" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2);
            if (callAjo == null || intentFilter == null)
            {
                return;
            }

            intent = callAjo.MakeGenericMethod(ajoType).Invoke(currentActivity, new object[]
            {
                "registerReceiver",
                new object?[] { null, intentFilter }
            });
            if (intent == null)
            {
                return;
            }

            var getInt = callAjo.MakeGenericMethod(typeof(int));
            int level = (int)(getInt.Invoke(intent, new object[] { "getIntExtra", new object[] { "level", -1 } }) ?? -1);
            int scale = (int)(getInt.Invoke(intent, new object[] { "getIntExtra", new object[] { "scale", -1 } }) ?? -1);
            int status = (int)(getInt.Invoke(intent, new object[] { "getIntExtra", new object[] { "status", -1 } }) ?? -1);

            if (level >= 0 && scale > 0)
            {
                hmd = level * 100f / scale;
            }

            // BatteryManager.BATTERY_STATUS_CHARGING == 2
            charging = status == 2;
        }
        catch
        {
            // Ignore Android JNI failures on non-Android environments
        }
        finally
        {
            (intent as IDisposable)?.Dispose();
            (intentFilter as IDisposable)?.Dispose();
            (currentActivity as IDisposable)?.Dispose();
        }
    }
}
