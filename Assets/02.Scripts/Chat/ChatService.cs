using System;
using System.Collections.Generic;

/// <summary>채팅 메시지 한 줄.</summary>
public struct ChatMessage
{
    public string Sender;     // 보낸 사람 닉네임
    public int ColorIndex;    // 보낸 사람의 플레이어 색 번호 (0~3). 로비 채팅은 색이 없어서 -1
    public string Text;
    public bool IsLocal;      // 내가 보낸 메시지인지
    public DateTime Time;     // 보낸 시각
    public string AccountId;  // 보낸 사람의 계정 번호(PlayFab ID). 신고와 차단에 쓴다. 방 채팅은 모르면 비어 있다
    public long PlayerId;     // 방 채팅에서 보낸 사람의 게임 번호. 로비 채팅은 0 (이름을 누르면 플레이어 정보, v1.4.1 9번)
}

/// <summary>
/// 채팅 창구. 화면은 통로(Room, Lobby)로 보내고 받기만 한다.
/// 로비 전체 채팅(v1.4.0)은 방 채팅과 보내는 곳(Cloudflare 서버, Photon 방)도 기록도 다르다.
/// 통로가 하나면 로비 글이 대기방 기록에 섞이고 보내는 함수도 서로 덮어쓰므로, 통로마다 따로 둔다.
/// </summary>
public static class ChatService
{
    public const int MaxLength = 60;      // 한 번에 보낼 수 있는 글자 수 (두 통로가 같다. 로비 채팅 서버도 이 값에 맞춘다)

    /// <summary>대기방과 인게임이 같이 쓰는 방 채팅. Photon 방 채팅으로 보낸다(LobbyManager.SendChat).</summary>
    public static readonly ChatChannel Room = new ChatChannel();

    /// <summary>로비 전체 채팅. 로비 채팅 서버에 연결되면 그쪽으로 보낸다(v1.4.0 3번).</summary>
    public static readonly ChatChannel Lobby = new ChatChannel();

    /// <summary>숨길 글을 정하는 함수 (v1.4.1 9-2 차단). PhotonConnection이 단다. 내 글은 숨기지 않는다.</summary>
    public static Func<ChatMessage, bool> HideRule;

    /// <summary>차단 목록이 바뀌었다. 두 통로의 기록을 다시 거르고 화면에 알린다. (차단하면 지난 글도 사라지고, 풀면 다시 보인다)</summary>
    public static void RefreshHidden()
    {
        Room.RefreshHidden();
        Lobby.RefreshHidden();
    }
}

/// <summary>
/// 채팅 통로 하나. 기록, 보내는 함수, 도착 알림을 통로마다 따로 가진다.
/// 서버 채팅이 생기면 SendRequested에 전송 함수를 달고, 서버에서 받은 메시지를 Receive로 넘기면 된다.
/// SendRequested가 비어 있으면 보낸 메시지를 그대로 되돌려 받아(로컬 에코) 혼자서도 동작한다.
/// </summary>
public class ChatChannel
{
    private const int MaxHistory = 100;   // 다시 열었을 때 보여 줄 지난 메시지 수

    private readonly List<ChatMessage> history = new List<ChatMessage>(); // 받은 글 전부 (차단한 사람의 글 포함)
    private readonly List<ChatMessage> visible = new List<ChatMessage>(); // 그중 화면에 보일 글

    /// <summary>메시지가 도착했다(내가 보낸 것 포함). 화면이 로그와 말풍선을 갱신한다. 차단한 사람의 글은 알리지 않는다.</summary>
    public event Action<ChatMessage> MessageReceived;

    /// <summary>차단이 바뀌어 지난 글 중 보일 글이 달라졌다. 화면이 로그를 처음부터 다시 그린다. (v1.4.1 9-2)</summary>
    public event Action HistoryChanged;

    /// <summary>서버로 보내는 함수. 달려 있으면 로컬 에코 대신 이 함수가 쓰인다.</summary>
    public Action<ChatMessage> SendRequested;

    /// <summary>화면에 보일 지난 글. 차단한 사람의 글은 빠져 있다.</summary>
    public IReadOnlyList<ChatMessage> History => visible;

    /// <summary>내 메시지를 보낸다. 빈 글과 공백뿐인 글은 무시한다.</summary>
    public void Send(string sender, int colorIndex, string text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        if (text.Length > ChatService.MaxLength) text = text.Substring(0, ChatService.MaxLength);

        var message = new ChatMessage { Sender = sender, ColorIndex = colorIndex, Text = text, IsLocal = true };
        if (SendRequested != null) SendRequested(message);
        else Receive(message);
    }

    /// <summary>도착한 메시지를 기록하고 알린다. 서버에서 받은 메시지와 로컬 에코가 여기로 온다.</summary>
    public void Receive(ChatMessage message)
    {
        if (message.Time == default) message.Time = DateTime.Now;
        bool hidden = IsHidden(message);
        history.Add(message);
        if (history.Count > MaxHistory) history.RemoveAt(0);
        Filter();
        if (!hidden) MessageReceived?.Invoke(message);
    }

    /// <summary>지난 글을 다시 거른다. ChatService.RefreshHidden이 부른다.</summary>
    public void RefreshHidden()
    {
        int before = visible.Count;
        Filter();
        if (visible.Count != before) HistoryChanged?.Invoke();
    }

    private void Filter()
    {
        List<ChatMessage> next = history.FindAll(message => !IsHidden(message)); // 거르는 동안 목록이 바뀌어 다시 불려도 겹치지 않게 다 고른 뒤에 바꾼다
        visible.Clear();
        visible.AddRange(next);
    }

    private static bool IsHidden(ChatMessage message) => !message.IsLocal && ChatService.HideRule != null && ChatService.HideRule(message);

    /// <summary>지난 메시지를 비운다. (방 채팅은 방을 나갔을 때)</summary>
    public void Clear()
    {
        history.Clear();
        visible.Clear();
    }
}