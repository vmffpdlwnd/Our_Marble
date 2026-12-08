using System;
using System.Collections.Generic;

/// <summary>
/// 게임이 끝난 뒤 호스트가 보내는 마무리 알림 (v1.3.3 7번). 결과 창이 승자와 토스트를 정하는 데 쓴다.
/// 잠수 비율은 호스트만 알아서, 끝날 때 한 번 모두에게 알려 준다. 큐를 거치지 않고 받는 즉시 보관한다. (GameNetwork)
/// </summary>
[Serializable]
public class GameSummaryBroadcast
{
    /// <summary>잠수 라운드가 절반 이상이라 탈주(패배)로 처리된 사람의 번호. 없으면 비어 있다</summary>
    public List<long> desertedPlayerIds = new List<long>();
}