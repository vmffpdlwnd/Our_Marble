#if UNITY_STANDALONE_WIN
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.WebRTC;
using UnityEngine;

/// <summary>
/// Windows(.exe와 에디터)의 음성 소리 쪽 (v1.4.1 2번). Unity의 WebRTC 패키지(com.unity.webrtc)를 쓴다.
/// 웹의 VoiceChat.jslib와 같은 일을 하고, 주고받는 글의 모양(offer, answer, ice)도 브라우저와 같아서 웹과 Windows가 서로 이어진다.
/// VoiceRtc만 부른다. 음성을 켤 때 생기고 끄면 없어진다.
/// 울림(에코) 제거가 없어서, Windows에서는 이어폰을 써야 상대에게 자기 소리가 되돌아가지 않는다.
/// </summary>
public class VoiceNative : MonoBehaviour
{
    private const float MicWaitSeconds = 3f; // 이 시간 안에 마이크 소리가 들어오지 않으면 쓸 수 없는 것으로 본다

    private class Link
    {
        public RTCPeerConnection Connection;
        public AudioSource Audio;
        public bool Muted;
        public bool RemoteSet;                                   // 상대 설명(offer, answer)을 넣었는지
        public bool DescriptionSent;                             // 내 설명을 보냈는지
        public readonly List<string> Incoming = new List<string>(); // 상대 설명보다 먼저 온 ice
        public readonly List<string> Outgoing = new List<string>(); // 내 설명보다 먼저 만들어진 ice
    }

#if UNITY_EDITOR
    // 중계(TURN)가 되는지 시험하는 메뉴. 켜면 에디터는 직접 연결을 쓰지 않는다. 음성에 참여하기 전에 켠다
    private const string RelayMenu = "Tools/음성 중계(TURN)만 쓰기";
    private const string RelayOnlyKey = "Voice.RelayOnly";

    [UnityEditor.MenuItem(RelayMenu)]
    private static void ToggleRelayOnly() => UnityEditor.EditorPrefs.SetBool(RelayOnlyKey, !UnityEditor.EditorPrefs.GetBool(RelayOnlyKey));

    [UnityEditor.MenuItem(RelayMenu, true)]
    private static bool CheckRelayOnly()
    {
        UnityEditor.Menu.SetChecked(RelayMenu, UnityEditor.EditorPrefs.GetBool(RelayOnlyKey));
        return true;
    }
#endif

    private static VoiceNative instance;

    private readonly Dictionary<int, Link> links = new Dictionary<int, Link>();
    private readonly Queue<string> queue = new Queue<string>();
    private RTCIceServer[] iceServers;
    private AudioClip clip;
    private AudioSource mic;
    private AudioStreamTrack micTrack;
    private bool micOn = true;
    private float startedAt;
    private VoiceRtc.State state = VoiceRtc.State.Off;

    public static VoiceRtc.State Current => instance != null ? instance.state : VoiceRtc.State.Off;

    // ───────────── VoiceRtc가 부르는 것 ─────────────

    public static void Begin(string iceServersJson)
    {
        End();
        var go = new GameObject(nameof(VoiceNative));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<VoiceNative>();
        instance.StartMicrophone(iceServersJson);
    }

    public static void End()
    {
        if (instance == null) return;
        instance.Release();
        Destroy(instance.gameObject);
        instance = null;
    }

    public static void SetMic(bool on)
    {
        if (instance != null) instance.ApplyMic(on);
    }

    public static void Offer(int peer)
    {
        if (instance == null || instance.state != VoiceRtc.State.On) return;
        instance.StartCoroutine(instance.MakeOffer(peer));
    }

    public static void Signal(int peer, string kind, string data)
    {
        if (instance == null || instance.state != VoiceRtc.State.On) return;
        if (kind == "offer") instance.StartCoroutine(instance.MakeAnswer(peer, data));
        else if (kind == "answer") instance.StartCoroutine(instance.AcceptAnswer(peer, data));
        else if (kind == "ice") instance.AddIce(peer, data);
    }

    public static void Mute(int peer, bool muted)
    {
        if (instance == null || !instance.links.TryGetValue(peer, out Link link)) return;
        link.Muted = muted;
        if (link.Audio == null) return;
        // 받은 소리는 AudioSource가 도는 동안에만 채워지므로, 멈추면 확실히 들리지 않는다
        if (muted) link.Audio.Stop();
        else link.Audio.Play();
    }

    public static void Close(int peer)
    {
        if (instance != null) instance.CloseLink(peer);
    }

    public static string Next() => instance != null && instance.queue.Count > 0 ? instance.queue.Dequeue() : null;

    // ───────────── 마이크 ─────────────

    private void StartMicrophone(string iceServersJson)
    {
        iceServers = ParseIceServers(iceServersJson);

        if (Microphone.devices.Length > 0)
        {
            Microphone.GetDeviceCaps(null, out int min, out int max);
            int rate = max > 0 ? Mathf.Clamp(AudioSettings.outputSampleRate, min, max) : AudioSettings.outputSampleRate;
            clip = Microphone.Start(null, true, 1, rate); // 1초짜리를 계속 덮어쓴다
        }
        if (clip == null)
        {
            state = VoiceRtc.State.NoMicrophone;
            return;
        }

        mic = CreateSource("Mic");
        mic.clip = clip;
        mic.gameObject.AddComponent<VoiceMicGain>(); // 보내는 필터(AudioStreamTrack)보다 먼저 붙여야 키운 소리가 나간다
        startedAt = Time.unscaledTime;
        state = VoiceRtc.State.Starting;
    }

    private void Update()
    {
        if (state == VoiceRtc.State.Starting)
        {
            if (Microphone.GetPosition(null) > Lead)
            {
                micTrack = new AudioStreamTrack(mic); // 이 AudioSource의 소리를 보낸다. 내 스피커로는 나오지 않는다
                state = VoiceRtc.State.On;
                ApplyMic(micOn);
            }
            else if (Time.unscaledTime - startedAt > MicWaitSeconds)
            {
                Debug.LogWarning("[Voice] 마이크에서 소리가 들어오지 않습니다. Windows 마이크 권한을 확인하세요");
                state = VoiceRtc.State.NoMicrophone;
            }
            return;
        }
        if (state == VoiceRtc.State.On && micOn) KeepUp();
    }

    private void ApplyMic(bool on)
    {
        micOn = on;
        if (micTrack == null) return;
        micTrack.Enabled = on;
        if (on)
        {
            Seek();
            mic.Play();
        }
        else mic.Stop(); // 소리를 아예 넘기지 않는다
    }

    private int Lead => clip.frequency / 20; // 녹음되는 곳보다 0.05초 뒤를 읽는다

    private void Seek() => mic.timeSamples = (Microphone.GetPosition(null) - Lead + clip.samples) % clip.samples;

    // 마이크와 재생의 시계가 조금씩 달라서, 읽는 곳이 녹음되는 곳을 앞지르거나 많이 뒤처지면 다시 맞춘다
    private void KeepUp()
    {
        int lag = (Microphone.GetPosition(null) - mic.timeSamples + clip.samples) % clip.samples;
        if (lag < clip.frequency / 100 || lag > clip.frequency / 5) Seek();
    }

    private AudioSource CreateSource(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.priority = 0;        // 효과음이 많이 겹쳐도 밀려나지 않게
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
        return source;
    }

    // ───────────── 연결 ─────────────

    private IEnumerator MakeOffer(int peer)
    {
        Link link = CreateLink(peer);

        var create = link.Connection.CreateOffer();
        yield return create;
        if (!IsCurrent(peer, link)) yield break;
        if (create.IsError) { Fail(peer, create.Error.message); yield break; }

        RTCSessionDescription offer = create.Desc;
        var apply = link.Connection.SetLocalDescription(ref offer);
        yield return apply;
        if (!IsCurrent(peer, link)) yield break;
        if (apply.IsError) { Fail(peer, apply.Error.message); yield break; }

        SendDescription(peer, link, offer);
    }

    private IEnumerator MakeAnswer(int peer, string data)
    {
        if (!TryReadDescription(data, out RTCSessionDescription offer)) yield break;
        Link link = CreateLink(peer);

        var remote = link.Connection.SetRemoteDescription(ref offer);
        yield return remote;
        if (!IsCurrent(peer, link)) yield break;
        if (remote.IsError) { Fail(peer, remote.Error.message); yield break; }
        FlushIncoming(link);

        var create = link.Connection.CreateAnswer();
        yield return create;
        if (!IsCurrent(peer, link)) yield break;
        if (create.IsError) { Fail(peer, create.Error.message); yield break; }

        RTCSessionDescription answer = create.Desc;
        var apply = link.Connection.SetLocalDescription(ref answer);
        yield return apply;
        if (!IsCurrent(peer, link)) yield break;
        if (apply.IsError) { Fail(peer, apply.Error.message); yield break; }

        SendDescription(peer, link, answer);
    }

    private IEnumerator AcceptAnswer(int peer, string data)
    {
        if (!links.TryGetValue(peer, out Link link) || !TryReadDescription(data, out RTCSessionDescription answer)) yield break;

        var remote = link.Connection.SetRemoteDescription(ref answer);
        yield return remote;
        if (!IsCurrent(peer, link)) yield break;
        if (remote.IsError) { Fail(peer, remote.Error.message); yield break; }
        FlushIncoming(link);
    }

    private Link CreateLink(int peer)
    {
        bool muted = links.TryGetValue(peer, out Link previous) && previous.Muted;
        CloseLink(peer);

        var config = new RTCConfiguration { iceServers = iceServers };
#if UNITY_EDITOR
        if (UnityEditor.EditorPrefs.GetBool(RelayOnlyKey)) config.iceTransportPolicy = RTCIceTransportPolicy.Relay;
#endif
        var link = new Link { Connection = new RTCPeerConnection(ref config), Muted = muted };
        links[peer] = link;

        link.Connection.OnIceCandidate = candidate =>
        {
            if (!IsCurrent(peer, link)) return;
            if (candidate.Candidate.Contains(" typ relay")) Debug.Log("[Voice] 중계 후보를 만들었습니다");
            string json = JsonConvert.SerializeObject(new { candidate = candidate.Candidate, sdpMid = candidate.SdpMid, sdpMLineIndex = candidate.SdpMLineIndex });
            if (link.DescriptionSent) Push(peer, "ice", json);
            else link.Outgoing.Add(json); // 상대가 내 설명보다 ice를 먼저 받으면 버리게 된다
        };
        link.Connection.OnConnectionStateChange = changed =>
        {
            if (IsCurrent(peer, link)) Push(peer, "state", changed.ToString().ToLowerInvariant()); // 브라우저의 connectionState와 같은 글
        };
        link.Connection.OnTrack = e =>
        {
            if (IsCurrent(peer, link) && e.Track is AudioStreamTrack remote) Play(link, remote);
        };

        link.Connection.AddTrack(micTrack);
        return link;
    }

    private void Play(Link link, AudioStreamTrack remote)
    {
        if (link.Audio == null) link.Audio = CreateSource("Peer");
        link.Audio.SetTrack(remote);
        link.Audio.Play();
        if (link.Muted) link.Audio.Stop();
    }

    private bool IsCurrent(int peer, Link link) => links.TryGetValue(peer, out Link now) && now == link;

    private void CloseLink(int peer)
    {
        if (!links.TryGetValue(peer, out Link link)) return;
        links.Remove(peer);

        link.Connection.OnIceCandidate = null;
        link.Connection.OnConnectionStateChange = null;
        link.Connection.OnTrack = null;
        if (link.Audio != null) link.Audio.Stop();
        link.Connection.Close();
        link.Connection.Dispose();
        if (link.Audio != null) Destroy(link.Audio.gameObject);
    }

    private void Release()
    {
        StopAllCoroutines();
        foreach (int peer in links.Keys.ToList()) CloseLink(peer);
        if (mic != null) mic.Stop();
        micTrack?.Dispose();
        micTrack = null;
        if (clip != null)
        {
            Microphone.End(null);
            clip = null;
        }
        queue.Clear();
        state = VoiceRtc.State.Off;
    }

    private void OnApplicationQuit() => Release();

    // ───────────── 주고받는 글 ─────────────

    private void Push(int peer, string kind, string data) => queue.Enqueue(JsonConvert.SerializeObject(new { peer, kind, data }));

    private void Fail(int peer, string reason)
    {
        Debug.LogWarning($"[Voice] {peer}번과 연결하지 못했습니다: {reason}");
        Push(peer, "state", "failed");
    }

    private void SendDescription(int peer, Link link, RTCSessionDescription description)
    {
        Push(peer, description.type.ToString().ToLowerInvariant(),
            JsonConvert.SerializeObject(new { type = description.type.ToString().ToLowerInvariant(), sdp = description.sdp }));
        link.DescriptionSent = true;
        foreach (string json in link.Outgoing) Push(peer, "ice", json);
        link.Outgoing.Clear();
    }

    private static bool TryReadDescription(string data, out RTCSessionDescription description)
    {
        description = default;
        try
        {
            JObject json = JObject.Parse(data);
            description.type = (RTCSdpType)Enum.Parse(typeof(RTCSdpType), (string)json["type"], true);
            description.sdp = (string)json["sdp"];
            return !string.IsNullOrEmpty(description.sdp);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Voice] 연결 설명을 읽지 못했습니다: " + e.Message);
            return false;
        }
    }

    private void AddIce(int peer, string data)
    {
        if (!links.TryGetValue(peer, out Link link)) return;
        if (link.RemoteSet) Apply(link, data);
        else link.Incoming.Add(data);
    }

    private static void FlushIncoming(Link link)
    {
        link.RemoteSet = true;
        foreach (string data in link.Incoming) Apply(link, data);
        link.Incoming.Clear();
    }

    private static void Apply(Link link, string data)
    {
        try
        {
            JObject json = JObject.Parse(data);
            string candidate = (string)json["candidate"];
            if (string.IsNullOrEmpty(candidate)) return; // 더 없다는 표시
            link.Connection.AddIceCandidate(new RTCIceCandidate(new RTCIceCandidateInit
            {
                candidate = candidate,
                sdpMid = (string)json["sdpMid"],
                sdpMLineIndex = (int?)json["sdpMLineIndex"],
            }));
        }
        catch (Exception e) { Debug.LogWarning("[Voice] ice를 넣지 못했습니다: " + e.Message); }
    }

    // 웹과 같은 모양([{"urls":"stun:..."}])을 읽는다. urls는 하나거나 여러 개, TURN이면 username과 credential이 있다
    private static RTCIceServer[] ParseIceServers(string json) => JArray.Parse(json).Select(server => new RTCIceServer
    {
        urls = server["urls"] is JArray many ? many.Select(url => (string)url).ToArray() : new[] { (string)server["urls"] },
        username = (string)server["username"],
        credential = (string)server["credential"],
    }).ToArray();
}
#endif