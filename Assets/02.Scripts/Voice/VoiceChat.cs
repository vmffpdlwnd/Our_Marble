using System;
using System.Collections.Generic;
using System.Linq;
using Fusion;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 방 음성 채팅 (v1.4.1 2번). 대기방과 게임에서 "음성 참여"를 누른 사람끼리 직접(P2P) 연결한다. 씬이 바뀌어도 남는다.
///
/// 연결 정보(시그널링)는 Photon 방 메시지의 음성 영역(PhotonMessenger.DomainVoice)으로 주고받는다. 참가자 → 방장 → 상대 순서다.
/// - 방장은 음성에 참여하지 않았어도, Windows여도 전달은 한다. 그래서 게임을 시작하지 않아도 스스로 생겨서 듣고 있는다.
/// - 로비와 게임의 메시지 처리는 자기 영역이 아니면 지나치므로, 옛 빌드는 음성 메시지를 조용히 무시한다. 네트워크 버전은 그대로 둔다.
///   (방장이 옛 빌드면 전달해 주지 않아서 음성만 연결되지 않는다)
///
/// 누가 연결을 거는지: 참여한 사람이 모두에게 hello를 보내고, 연결 번호가 작은 쪽이 offer를 만든다. 동시에 참여해도 서로 겹쳐 걸지 않는다.
/// 음성은 게임 상태와 상관없어서 끊겨도 게임은 그대로 한다.
/// </summary>
public class VoiceChat : MonoBehaviour
{
    private const string NotifyName = "VOICE";
    private const int Everyone = 0;

    private class Signal
    {
        public int to;      // 받는 사람의 연결 번호. 0이면 모두
        public int from;    // 보낸 사람의 연결 번호 (방장이 채운다)
        public long pid;    // 보낸 사람의 게임 번호 (방장이 채운다)
        public string kind; // hello, offer, answer, ice, bye
        public bool reply;  // hello에 대한 답인지 (답에는 다시 답하지 않는다)
        public string data;
    }

    private class RtcItem
    {
        public int peer;
        public string kind;
        public string data;
    }

    /// <summary>음성으로 이어진(이어지는 중인) 상대</summary>
    public class Peer
    {
        public int RefId;
        public long PlayerId;
        public string State = "connecting"; // 브라우저의 connectionState
        public bool Muted;
        public bool Blocked; // 차단한 사람인지 (v1.4.1 9-2). 음소거와 따로 두어서, 차단을 풀면 음소거하기 전 상태로 돌아간다
        public bool Silent => Muted || Blocked;
        public bool Seen; // 접속자 목록에서 본 적이 있는지 (목록에 늦게 오른 사람을 나간 것으로 보지 않으려고)
    }

    public static VoiceChat Instance { get; private set; }

    private readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
    private PhotonConnection connection;
    private PhotonMessenger listening;
    private string joinedRoom;
    private bool helloSent;
    private int joinAttempt; // 참여할 때마다 늘린다. 중계 정보를 기다리는 동안 나갔으면 버린다

    public bool Joined { get; private set; }
    public bool MicOn { get; private set; } = true;
    public IReadOnlyCollection<Peer> Peers => peers.Values;

    /// <summary>참여를 준비하는 중인지 (중계 정보를 받고 마이크 허용을 기다린다)</summary>
    public bool Starting => Joined && !helloSent;

    /// <summary>지금 음성을 쓸 수 있는지. (웹이나 Windows이고 온라인 방 안. Title Data GameLive의 voice로 끄지 않았을 때)</summary>
    public bool Available => VoiceRtc.Supported && connection != null && connection.IsInSession && !connection.Live.VoiceOff;

    /// <summary>참여, 마이크, 상대의 상태가 바뀔 때</summary>
    public event Action Changed;

    /// <summary>마이크를 쓸 수 없어서 참여하지 못했을 때</summary>
    public event Action MicrophoneFailed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject(nameof(VoiceChat));
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<VoiceChat>();
    }

    // ───────────── 화면이 부르는 것 ─────────────

    public void Join()
    {
        if (Joined || !Available) return;
        Joined = true;
        helloSent = false;
        MicOn = true;
        joinedRoom = connection.RoomCode;
        StartRtc(++joinAttempt);
        Changed?.Invoke();
    }

    // 서버 목록(직접 연결, 중계)을 받은 뒤 마이크를 잡는다. 마이크가 허용되면 Update에서 hello를 보낸다
    private async void StartRtc(int attempt)
    {
        string iceServers = await VoiceIce.GetAsync();
        if (this == null || !Joined || attempt != joinAttempt) return;
        VoiceRtc.Start(iceServers);
        if (!MicOn) VoiceRtc.SetMic(false); // 기다리는 동안 마이크를 껐으면 그대로
    }

    public void Leave()
    {
        if (!Joined) return;
        if (helloSent) Send(Everyone, "bye");
        Joined = false;
        helloSent = false;
        peers.Clear();
        VoiceRtc.Stop();
        Changed?.Invoke();
    }

    public void SetMic(bool on)
    {
        MicOn = on;
        VoiceRtc.SetMic(on);
        Changed?.Invoke();
    }

    /// <summary>내 쪽에서만 그 사람의 소리를 끄거나 켠다.</summary>
    public void SetMuted(int refId, bool muted)
    {
        if (!peers.TryGetValue(refId, out Peer peer)) return;
        peer.Muted = muted;
        VoiceRtc.Mute(refId, peer.Silent);
        Changed?.Invoke();
    }

    private const float BlockCheckInterval = 0.5f;
    private float nextBlockCheck;

    // 차단한 사람의 소리를 끈다 (v1.4.1 9-2). 차단 목록이 바뀌거나, 상대의 계정 번호를 늦게 알게 될 수 있어서 자주 다시 본다
    private void CheckBlocks()
    {
        if (Time.unscaledTime < nextBlockCheck) return;
        nextBlockCheck = Time.unscaledTime + BlockCheckInterval;

        bool changed = false;
        foreach (Peer peer in peers.Values) changed |= CheckBlock(peer);
        if (changed) Changed?.Invoke();
    }

    private bool CheckBlock(Peer peer)
    {
        bool blocked = connection.Friends.IsBlocked(connection.LobbyBridge.AccountIdOf(peer.PlayerId));
        if (blocked == peer.Blocked) return false;
        peer.Blocked = blocked;
        VoiceRtc.Mute(peer.RefId, peer.Silent);
        return true;
    }

    // 연결을 새로 만들면 소리 쪽의 음소거가 풀려 있으므로, 소리가 나기 전에 다시 건다
    private void ApplySilence(int refId)
    {
        if (!peers.TryGetValue(refId, out Peer peer)) return;
        CheckBlock(peer);
        if (peer.Silent) VoiceRtc.Mute(refId, true);
    }

    // ───────────── 매 프레임 ─────────────

    private void Update()
    {
        Listen();
        if (!Joined) return;

        // 방에서 나갔거나 다른 방이 됐거나 음성이 꺼졌으면 끈다
        if (!Available || connection.RoomCode != joinedRoom)
        {
            Leave();
            return;
        }

        if (!helloSent)
        {
            VoiceRtc.State state = VoiceRtc.Current;
            if (state == VoiceRtc.State.NoMicrophone)
            {
                Leave();
                MicrophoneFailed?.Invoke();
            }
            else if (state == VoiceRtc.State.On)
            {
                helloSent = true;
                Send(Everyone, "hello");
                Changed?.Invoke();
            }
            return;
        }

        ReadRtc();
        DropGone();
        CheckBlocks();
    }

    // 메신저는 PhotonConnection이 생긴 뒤에 있다. 여기서 만들지는 않고 생기기를 기다린다
    private void Listen()
    {
        if (connection == null) connection = FindAnyObjectByType<PhotonConnection>();
        if (connection == null || connection.Messenger == null || listening == connection.Messenger) return;

        listening = connection.Messenger;
        listening.RequestReceived += OnRequest;
        listening.NotifyReceived += OnNotify;
    }

    // 소리 쪽(VoiceRtc)이 만든 연결 정보는 상대에게 보내고, 연결 상태는 기억한다
    private void ReadRtc()
    {
        string text;
        while ((text = VoiceRtc.Next()) != null)
        {
            RtcItem item = JsonConvert.DeserializeObject<RtcItem>(text);
            if (item.kind == "state")
            {
                if (peers.TryGetValue(item.peer, out Peer peer)) peer.State = item.data;
                Debug.Log($"[Voice] {item.peer}번: {item.data}");
                Changed?.Invoke();
            }
            else
            {
                Send(item.peer, item.kind, item.data);
            }
        }
    }

    // 연결이 끊긴 사람은 목록에서 지운다 (나간다고 알리지 못하고 끊긴 사람)
    private void DropGone()
    {
        List<int> gone = null;
        foreach (Peer peer in peers.Values)
        {
            if (connection.IsPlayerPresent(peer.RefId)) peer.Seen = true;
            else if (peer.Seen) (gone ?? (gone = new List<int>())).Add(peer.RefId);
        }
        if (gone == null) return;

        foreach (int refId in gone) Remove(refId);
        Changed?.Invoke();
    }

    private void Remove(int refId)
    {
        peers.Remove(refId);
        VoiceRtc.Close(refId);
    }

    // ───────────── 주고받기 ─────────────

    private void Send(int to, string kind, string data = null, bool reply = false)
    {
        var signal = new Signal { to = to, kind = kind, data = data, reply = reply };
        connection.Messenger.SendRequest(PhotonMessenger.DomainVoice, JsonConvert.SerializeObject(signal));
    }

    // 방장: 받은 것을 상대에게 전달한다. 보낸 사람은 적힌 값이 아니라 연결로 정한다
    private void OnRequest(PlayerRef sender, int domain, string json)
    {
        if (domain != PhotonMessenger.DomainVoice || !connection.IsMaster) return;

        Signal signal = Read(json);
        if (signal == null) return;
        signal.from = sender.PlayerId;
        signal.pid = connection.Registry.GameIdOfRef(sender.PlayerId);
        string relayed = JsonConvert.SerializeObject(signal);

        if (signal.to != Everyone)
        {
            listening.SendNotify(connection.FindPlayerRef(signal.to), PhotonMessenger.DomainVoice, NotifyName, relayed);
            return;
        }
        foreach (PlayerRef player in connection.Players.ToList())
            if (player.PlayerId != sender.PlayerId) listening.SendNotify(player, PhotonMessenger.DomainVoice, NotifyName, relayed);
    }

    // 참가자: 상대가 보낸 것
    private void OnNotify(PlayerRef sender, int domain, string typeName, string json)
    {
        if (domain != PhotonMessenger.DomainVoice || !Joined || !helloSent) return; // 참여하기 전에 온 것은 버린다. 참여하면 내가 hello를 보낸다

        Signal signal = Read(json);
        if (signal == null) return;
        int me = connection.LocalPlayerRef.PlayerId;
        if (signal.from == me) return;

        switch (signal.kind)
        {
            case "hello":
                Remove(signal.from); // 나갔다 다시 참여한 사람이면 지난 연결을 버린다
                peers[signal.from] = new Peer { RefId = signal.from, PlayerId = signal.pid };
                if (me < signal.from)
                {
                    VoiceRtc.Offer(signal.from);
                    ApplySilence(signal.from);
                }
                else if (!signal.reply) Send(signal.from, "hello", reply: true); // 걸 쪽은 상대라서, 내가 있다고 알려 준다
                break;
            case "offer":
            case "answer":
            case "ice":
                if (!peers.ContainsKey(signal.from)) peers[signal.from] = new Peer { RefId = signal.from, PlayerId = signal.pid };
                VoiceRtc.Signal(signal.from, signal.kind, signal.data);
                ApplySilence(signal.from);
                break;
            case "bye":
                Remove(signal.from);
                break;
            default:
                return;
        }
        Changed?.Invoke();
    }

    private static Signal Read(string json)
    {
        try { return JsonConvert.DeserializeObject<Signal>(json); }
        catch (Exception e) { Debug.LogWarning("[Voice] 음성 메시지를 읽지 못했습니다: " + e.Message); return null; }
    }
}