using System.Collections.Concurrent;
using BetterFusion.Core;
using BetterFusion.Platform;
using LabFusion.UI.Popups;
using LabFusion.Utilities;
using UnityEngine;

namespace BetterFusion.Social;

public static class VoiceAndFaceTimeController
{
    private const int SampleRate = 16000;
    private const int MicClipLengthSec = 1;
    private const int PcmChunkSamples = 800; // ~50ms @ 16kHz -> 800 bytes PCM8/uLaw-style quantized or 1600 bytes

    private static bool _initialized;
    private static AudioClip? _micClip;
    private static string? _micDevice;
    private static int _lastMicSamplePos;

    private static GameObject? _audioHostObj;
    private static AudioSource? _playbackSource;
    private static AudioClip? _playbackClip;
    private static int _playbackWritePos;
    private static readonly ConcurrentQueue<float[]> IncomingAudioQueue = new();

    private static Camera? _povCamera;
    private static RenderTexture? _povRt;
    private static Texture2D? _captureTex;
    private static Texture2D? _remoteVideoTex;
    private static byte[]? _pendingRemoteJpeg;
    private static readonly object VideoLock = new();
    private static float _nextVideoCaptureTime;

    public static SocialCallState CallState { get; private set; } = SocialCallState.Idle;
    public static string ActivePeerId { get; private set; } = string.Empty;
    public static string ActivePeerName { get; private set; } = string.Empty;
    public static bool LocalMuted { get; set; }
    public static bool LocalVideoEnabled { get; set; }

    public static Texture2D? RemoteVideoTexture => _remoteVideoTex;

    public static event Action? OnCallStateChanged;
    public static event Action<Texture2D>? OnRemoteVideoUpdated;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        SocialNetworkTransport.OnCallSignalReceived += HandleSignal;
        SocialNetworkTransport.OnVoiceAudioReceived += HandleRemoteAudio;
        SocialNetworkTransport.OnVideoFrameReceived += HandleRemoteVideo;
    }

    public static void Shutdown()
    {
        if (CallState != SocialCallState.Idle)
        {
            HangUp();
        }

        StopCaptureDevices();
    }

    public static void StartOutgoingCall(string peerPlatformId, string peerName)
    {
        if (!BetterFusionConfig.Instance.EnableVoiceCalls || string.IsNullOrWhiteSpace(peerPlatformId))
        {
            return;
        }

        if (CallState != SocialCallState.Idle)
        {
            HangUp();
        }

        ActivePeerId = peerPlatformId;
        ActivePeerName = peerName;
        CallState = SocialCallState.OutgoingRinging;
        LocalVideoEnabled = BetterFusionConfig.Instance.EnableFaceTimeVideo && !PlatformHelper.IsAndroid;

        SocialNetworkTransport.SendCallSignal(peerPlatformId, SocialPacketType.CallOffer);
        OnCallStateChanged?.Invoke();
    }

    public static void AcceptIncomingCall()
    {
        if (CallState != SocialCallState.IncomingRinging || string.IsNullOrWhiteSpace(ActivePeerId))
        {
            return;
        }

        CallState = SocialCallState.Connected;
        LocalVideoEnabled = BetterFusionConfig.Instance.EnableFaceTimeVideo && !PlatformHelper.IsAndroid;
        SocialNetworkTransport.SendCallSignal(ActivePeerId, SocialPacketType.CallAccept);
        StartCaptureDevices();
        OnCallStateChanged?.Invoke();
    }

    public static void DeclineIncomingCall()
    {
        if (string.IsNullOrWhiteSpace(ActivePeerId))
        {
            ResetCall();
            return;
        }

        SocialNetworkTransport.SendCallSignal(ActivePeerId, SocialPacketType.CallDecline);
        ResetCall();
    }

    public static void HangUp()
    {
        if (!string.IsNullOrWhiteSpace(ActivePeerId))
        {
            SocialNetworkTransport.SendCallSignal(ActivePeerId, SocialPacketType.CallHangup);
        }

        ResetCall();
    }

    public static void ToggleVideo()
    {
        if (!BetterFusionConfig.Instance.EnableFaceTimeVideo)
        {
            LocalVideoEnabled = false;
            return;
        }

        LocalVideoEnabled = !LocalVideoEnabled;
        OnCallStateChanged?.Invoke();
    }

    public static void Tick()
    {
        if (CallState != SocialCallState.Connected || string.IsNullOrEmpty(ActivePeerId))
        {
            return;
        }

        try
        {
            TickMicrophone();
            TickPlaybackAudio();
            TickFaceTimeVideoCapture();
            TickRemoteVideoApply();
        }
        catch
        {
            // Keep calls non-blocking & exception-safe
        }
    }

    private static void HandleSignal(string fromId, string fromName, SocialPacketType signal)
    {
        switch (signal)
        {
            case SocialPacketType.CallOffer:
                if (CallState == SocialCallState.Idle && BetterFusionConfig.Instance.EnableVoiceCalls)
                {
                    ActivePeerId = fromId;
                    ActivePeerName = fromName;
                    CallState = SocialCallState.IncomingRinging;
                    OnCallStateChanged?.Invoke();

                    Notifier.Send(new Notification
                    {
                        Title = "Incoming Better Fusion Call",
                        Message = $"{fromName} is calling you.",
                        Type = NotificationType.INFORMATION,
                        SaveToMenu = true,
                        ShowPopup = true,
                        PopupLength = 10f,
                        OnAccepted = AcceptIncomingCall,
                        OnDeclined = DeclineIncomingCall
                    });
                }
                else
                {
                    SocialNetworkTransport.SendCallSignal(fromId, SocialPacketType.CallDecline);
                }
                break;

            case SocialPacketType.CallAccept:
                if (CallState == SocialCallState.OutgoingRinging &&
                    string.Equals(ActivePeerId, fromId, StringComparison.Ordinal))
                {
                    CallState = SocialCallState.Connected;
                    StartCaptureDevices();
                    OnCallStateChanged?.Invoke();
                }
                break;

            case SocialPacketType.CallDecline:
            case SocialPacketType.CallHangup:
                if (string.Equals(ActivePeerId, fromId, StringComparison.Ordinal))
                {
                    ResetCall();
                }
                break;
        }
    }

    private static void HandleRemoteAudio(string fromId, byte[] compressedPcm)
    {
        if (CallState != SocialCallState.Connected || !string.Equals(ActivePeerId, fromId, StringComparison.Ordinal))
        {
            return;
        }

        var samples = new float[compressedPcm.Length];
        for (int i = 0; i < compressedPcm.Length; i++)
        {
            // Restore signed 8-bit PCM to normalized [-1, 1]
            sbyte s = unchecked((sbyte)compressedPcm[i]);
            samples[i] = s / 127f;
        }

        if (IncomingAudioQueue.Count < 16)
        {
            IncomingAudioQueue.Enqueue(samples);
        }
    }

    private static void HandleRemoteVideo(string fromId, byte[] jpegBytes, int w, int h)
    {
        if (CallState != SocialCallState.Connected || !string.Equals(ActivePeerId, fromId, StringComparison.Ordinal))
        {
            return;
        }

        lock (VideoLock)
        {
            _pendingRemoteJpeg = jpegBytes;
        }
    }

    private static void StartCaptureDevices()
    {
        try
        {
            if (Microphone.devices != null && Microphone.devices.Length > 0)
            {
                _micDevice = Microphone.devices[0];
                _micClip = Microphone.Start(_micDevice, true, MicClipLengthSec, SampleRate);
                _lastMicSamplePos = 0;
            }
        }
        catch (Exception ex)
        {
            BetterFusionLogger.Warn($"Microphone start failed (audio playback still available): {ex.Message}");
        }

        EnsureAudioPlayback();
    }

    private static void StopCaptureDevices()
    {
        try
        {
            if (!string.IsNullOrEmpty(_micDevice) && Microphone.IsRecording(_micDevice))
            {
                Microphone.End(_micDevice);
            }
        }
        catch
        {
            // Ignore
        }

        _micClip = null;
        _micDevice = null;

        if (_playbackSource != null)
        {
            _playbackSource.Stop();
        }

        while (IncomingAudioQueue.TryDequeue(out _)) { }
    }

    private static void ResetCall()
    {
        StopCaptureDevices();
        CallState = SocialCallState.Idle;
        ActivePeerId = string.Empty;
        ActivePeerName = string.Empty;
        LocalVideoEnabled = false;
        OnCallStateChanged?.Invoke();
    }

    private static void EnsureAudioPlayback()
    {
        if (_audioHostObj != null)
        {
            if (_playbackSource != null && !_playbackSource.isPlaying)
            {
                _playbackSource.Play();
            }
            return;
        }

        _audioHostObj = new GameObject("BetterFusion_SocialVoiceAudio");
        UnityEngine.Object.DontDestroyOnLoad(_audioHostObj);
        _playbackSource = _audioHostObj.AddComponent<AudioSource>();
        _playbackSource.spatialBlend = 0f;
        _playbackSource.volume = 0.9f;
        _playbackSource.loop = true;

        _playbackClip = AudioClip.Create("BetterFusion_CallStream", SampleRate * 2, 1, SampleRate, false);
        _playbackSource.clip = _playbackClip;
        _playbackWritePos = 0;
        _playbackSource.Play();
    }

    private static void TickMicrophone()
    {
        if (LocalMuted || _micClip == null || _micDevice == null || !Microphone.IsRecording(_micDevice))
        {
            return;
        }

        int currentPos = Microphone.GetPosition(_micDevice);
        int totalSamples = _micClip.samples;
        if (totalSamples <= 0)
        {
            return;
        }

        int available = currentPos >= _lastMicSamplePos
            ? currentPos - _lastMicSamplePos
            : (totalSamples - _lastMicSamplePos) + currentPos;

        if (available < PcmChunkSamples)
        {
            return;
        }

        var raw = new float[PcmChunkSamples];
        _micClip.GetData(raw, _lastMicSamplePos);
        _lastMicSamplePos = (_lastMicSamplePos + PcmChunkSamples) % totalSamples;

        var encoded = new byte[PcmChunkSamples];
        for (int i = 0; i < PcmChunkSamples; i++)
        {
            int q = Mathf.Clamp(Mathf.RoundToInt(raw[i] * 127f), -127, 127);
            encoded[i] = unchecked((byte)(sbyte)q);
        }

        SocialNetworkTransport.SendVoiceAudio(ActivePeerId, encoded);
    }

    private static void TickPlaybackAudio()
    {
        if (_playbackClip == null)
        {
            return;
        }

        int clipLen = _playbackClip.samples;
        while (IncomingAudioQueue.TryDequeue(out var chunk))
        {
            _playbackClip.SetData(chunk, _playbackWritePos);
            _playbackWritePos = (_playbackWritePos + chunk.Length) % clipLen;
        }
    }

    private static void TickFaceTimeVideoCapture()
    {
        if (!LocalVideoEnabled || !BetterFusionConfig.Instance.EnableFaceTimeVideo)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now < _nextVideoCaptureTime)
        {
            return;
        }

        float fps = Mathf.Clamp(BetterFusionConfig.Instance.FaceTimeTargetFps, 1f, 12f);
        _nextVideoCaptureTime = now + (1f / fps);

        Camera? cam = Camera.main;
        if (cam == null)
        {
            return;
        }

        int res = Mathf.Clamp(BetterFusionConfig.Instance.FaceTimeResolution, 64, 192);
        if (_povRt == null || _povRt.width != res)
        {
            _povRt = new RenderTexture(res, res, 16, RenderTextureFormat.ARGB32);
            _captureTex = new Texture2D(res, res, TextureFormat.RGB24, false);
        }

        if (_captureTex == null)
        {
            return;
        }

        if (_povCamera == null)
        {
            var go = new GameObject("BetterFusion_FaceTimeCam");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _povCamera = go.AddComponent<Camera>();
            _povCamera.enabled = false;
        }

        _povCamera.CopyFrom(cam);
        _povCamera.targetTexture = _povRt;
        _povCamera.Render();

        var prev = RenderTexture.active;
        RenderTexture.active = _povRt;
        _captureTex.ReadPixels(new Rect(0, 0, res, res), 0, 0, false);
        _captureTex.Apply(false, false);
        RenderTexture.active = prev;

        byte[] jpg = ImageConversion.EncodeToJPG(_captureTex, 45);
        if (jpg != null && jpg.Length > 0)
        {
            SocialNetworkTransport.SendVideoFrame(ActivePeerId, jpg, res, res);
        }
    }

    private static void TickRemoteVideoApply()
    {
        byte[]? pending = null;
        lock (VideoLock)
        {
            if (_pendingRemoteJpeg != null)
            {
                pending = _pendingRemoteJpeg;
                _pendingRemoteJpeg = null;
            }
        }

        if (pending == null)
        {
            return;
        }

        _remoteVideoTex ??= new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (ImageConversion.LoadImage(_remoteVideoTex, pending, false))
        {
            OnRemoteVideoUpdated?.Invoke(_remoteVideoTex);
        }
    }
}
