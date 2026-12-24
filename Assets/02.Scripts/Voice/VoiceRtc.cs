using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

/// <summary>
/// 음성의 소리 쪽 (v1.4.1 2번). 마이크를 잡고 상대마다 WebRTC로 연결하는 일을 맡는다. 누구와 언제 연결할지는 VoiceChat이 정한다.
/// - 웹(WebGL): 브라우저의 WebRTC (Assets/Plugins/WebGL/VoiceChat.jslib)
/// - Windows(.exe와 에디터): Unity의 WebRTC 패키지 (VoiceNative). 에디터는 빌드 대상이 Windows일 때만 된다
/// - 그 밖: 없다. Supported가 false라 음성 버튼이 보이지 않는다.
/// </summary>
public static class VoiceRtc
{
    public enum State { Off = 0, Starting = 1, On = 2, NoMicrophone = 3 }

#if UNITY_WEBGL && !UNITY_EDITOR
    public const bool Supported = true;

    [DllImport("__Internal")] private static extern void VoiceWeb_Start(string iceJson);
    [DllImport("__Internal")] private static extern int VoiceWeb_State();
    [DllImport("__Internal")] private static extern void VoiceWeb_SetMic(int on);
    [DllImport("__Internal")] private static extern void VoiceWeb_Offer(int peer);
    [DllImport("__Internal")] private static extern void VoiceWeb_Signal(int peer, string kind, string data);
    [DllImport("__Internal")] private static extern void VoiceWeb_Mute(int peer, int muted);
    [DllImport("__Internal")] private static extern void VoiceWeb_Close(int peer);
    [DllImport("__Internal")] private static extern string VoiceWeb_Next();
    [DllImport("__Internal")] private static extern void VoiceWeb_Stop();

    public static State Current => (State)VoiceWeb_State();
    public static void Start(string iceServersJson) => VoiceWeb_Start(iceServersJson);
    public static void SetMic(bool on) => VoiceWeb_SetMic(on ? 1 : 0);
    public static void Offer(int peer) => VoiceWeb_Offer(peer);
    public static void Signal(int peer, string kind, string data) => VoiceWeb_Signal(peer, kind, data);
    public static void Mute(int peer, bool muted) => VoiceWeb_Mute(peer, muted ? 1 : 0);
    public static void Close(int peer) => VoiceWeb_Close(peer);
    public static string Next() => VoiceWeb_Next();
    public static void Stop() => VoiceWeb_Stop();
#elif UNITY_STANDALONE_WIN
    public const bool Supported = true;

    public static State Current => VoiceNative.Current;
    public static void Start(string iceServersJson) => VoiceNative.Begin(iceServersJson);
    public static void SetMic(bool on) => VoiceNative.SetMic(on);
    public static void Offer(int peer) => VoiceNative.Offer(peer);
    public static void Signal(int peer, string kind, string data) => VoiceNative.Signal(peer, kind, data);
    public static void Mute(int peer, bool muted) => VoiceNative.Mute(peer, muted);
    public static void Close(int peer) => VoiceNative.Close(peer);
    public static string Next() => VoiceNative.Next();
    public static void Stop() => VoiceNative.End();
#else
    public static readonly bool Supported = false;

    public static State Current => State.Off;
    public static void Start(string iceServersJson) { }
    public static void SetMic(bool on) { }
    public static void Offer(int peer) { }
    public static void Signal(int peer, string kind, string data) { }
    public static void Mute(int peer, bool muted) { }
    public static void Close(int peer) { }
    public static string Next() => null;
    public static void Stop() { }
#endif
}