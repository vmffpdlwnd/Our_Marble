using System;
using System.Collections.Generic;

[Serializable]
public class RoomSnapshot
{
    public string roomId;
    public string roomName; // 방 이름. 방을 만들 때 정해서 방장이 바뀌어도 그대로다. 없으면(옛 방) 방장 닉네임으로 대신 만든다
    public long hostId;
    public int mapId;
    public RoomStatus status;
    public GameConfig config;
    public List<PlayerSnapshot> Players;
    public int maxPlayers;
    public int botCount;
    public string password; // 방 비밀번호 (v1.3). 방 안의 사람에게만 가는 정보라 담는다. 없으면 비밀번호 없는 방

    // 결과 확인 대기 (v1.3.3 8번). 게임이 끝날 때 연결이 끊겨 있던 사람이 돌아와 결과를 볼 때까지 방을 붙잡아 둔다.
    // 방장이 바뀌어도 이어지도록 방 정보에 담는다.
    public long resultHoldUntil;        // 대기가 끝나는 때 (UTC 밀리초). 0이면 대기 중이 아니다
    public List<long> resultPendingIds; // 아직 결과를 보지 못한 사람. 없으면 비어 있거나 null

    /// <summary>결과 확인 대기 중인지</summary>
    public bool IsHoldingResult() => resultHoldUntil > 0; // 속성으로 두면 JSON에 같이 실리므로 함수로 둔다

    /// <summary>결과 확인 대기가 끝나기까지 남은 초. 대기 중이 아니면 0. 대기 중이면 시계가 지나도 1 이상이다 (방장이 끝낼 때까지 기다린다)</summary>
    public int ResultHoldSecondsLeft()
    {
        if (!IsHoldingResult()) return 0;
        double left = (resultHoldUntil - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000.0;
        return Math.Max(1, (int)Math.Ceiling(left));
    }

    /// <summary>이 사람이 결과를 보러 돌아올 사람인지</summary>
    public bool IsResultPending(long playerId) => IsHoldingResult() && resultPendingIds != null && resultPendingIds.Contains(playerId);
}

public enum RoomStatus
{
    WAITING,
    PLAYING
}

public class PlayerSnapshot
{
    public long playerId;
    public String nickname;
    public bool ready;
    public bool bot; // 봇이면 true. 봇도 players 목록에 사람과 함께 들어 있다
    public int? portraitId; // 고른 초상화 번호. 서버가 주지 않았거나 고르지 않았으면 없음
    public bool newbie;     // 뉴비 옵션을 켰는지 (v1.3). 주지 않으면 false
    public Loadout loadout; // 고른 꾸미기 (v1.4.2 5번). 고르지 않았거나 봇이면 없음
}