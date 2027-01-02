using UnityEngine;

/// <summary>
/// 방 채팅(ChatService.Room)을 방 서버(LobbyNetwork의 CHAT_SEND, CHAT_BROADCAST)에 잇는다 (v1.4.0 5번).
/// 전에는 LobbyManager가 이었는데, LobbyManager는 로비 씬에만 있어서 게임 씬에서는 방 채팅을 보내지도 받지도 못했다.
/// LobbyNetwork는 씬이 바뀌어도 남으므로 거기에 한 번만 이어 두고, 로비 씬(LobbyManager)과 게임 씬(UIManager)이 둘 다 Attach를 부른다.
/// 방 서버(LocalLobbyHost)는 게임 중에도 방을 그대로 두므로, 게임 중에 보낸 글도 같은 방 사람 모두에게 간다.
/// </summary>
public static class RoomChatBridge
{
    private static LobbyNetwork attached;

    // 에디터에서 도메인 리로드 없이 플레이를 다시 시작해도 지난 플레이의 연결이 남지 않게 한다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => attached = null;

    /// <summary>방 채팅을 방 서버에 잇는다. 여러 번 불러도 한 번만 잇는다.</summary>
    public static void Attach()
    {
        LobbyNetwork net = LobbyNetwork.Instance;
        if (net == null) return;
        if (attached == net && ChatService.Room.SendRequested == (System.Action<ChatMessage>)Send) return;

        if (attached != null && attached != net) attached.OnChatBroadcast -= Receive;
        if (attached != net) net.OnChatBroadcast += Receive;
        attached = net;
        ChatService.Room.SendRequested = Send;
    }

    // ChatService.Room.Send가 부른다. 방 서버가 돌려보낸 글(CHAT_BROADCAST)로 내 글이 화면에 나오므로 여기서는 보내기만 한다
    private static void Send(ChatMessage message)
    {
        if (!LobbyManager.HasRoom || attached == null) return;
        attached.SendChatRequest(message.Text);
    }

    private static void Receive(long playerId, string content)
    {
        Who(playerId, out string name, out int colorIndex);
        PhotonConnection photon = PhotonConnection.Instance;
        ChatService.Room.Receive(new ChatMessage
        {
            Sender = name,
            ColorIndex = colorIndex,
            Text = ChatFilter.Mask(content), // 욕설은 받는 쪽에서 가린다 (v1.4.2 4번)
            IsLocal = playerId == LocalPlayer.Id,
            PlayerId = playerId, // 이름을 누르면 플레이어 정보 (v1.4.1 9번)
            AccountId = photon == null || photon.OfflineMode ? null : photon.LobbyBridge.AccountIdOf(playerId), // 차단한 사람인지 볼 때 쓴다 (v1.4.1 9-2)
        });
    }

    /// <summary>
    /// 보낸 사람의 닉네임과 색. 게임 중이면 게임 상태(말 색과 같은 순서)를, 아니면 대기방 정보(자리 순서)를 본다.
    /// 재접속으로 게임에 바로 들어와 대기방 정보가 없어도 게임 상태로 찾는다. 둘 다 없으면 "알 수 없음".
    /// </summary>
    internal static void Who(long playerId, out string name, out int colorIndex)
    {
        if (UIManager.Instance != null && GameManager.Instance != null && GameManager.Instance.gameState != null)
        {
            var players = GameManager.Instance.gameState.PlayerStates;
            int index = players.FindIndex(p => p.PlayerId == playerId);
            if (index >= 0)
            {
                name = players[index].Nickname;
                colorIndex = index;
                return;
            }
        }

        var roomPlayers = LobbyManager.CurrentRoom?.Players;
        int roomIndex = roomPlayers != null ? roomPlayers.FindIndex(p => p.playerId == playerId) : -1;
        name = roomIndex >= 0 ? roomPlayers[roomIndex].nickname : "알 수 없음";
        colorIndex = Mathf.Max(0, roomIndex); // 색은 자리 순서로 정한다 (ApplyRoomSnapshot과 같다)
    }
}