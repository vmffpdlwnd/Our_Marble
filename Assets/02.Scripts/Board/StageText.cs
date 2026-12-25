using System.Collections.Generic;

/// <summary>
/// 맵마다 다르게 부르는 특수 칸 이름. (v1.4.2 2번)
/// 프랜차이즈 거리(mapId 2)에서는 무인도를 영업정지, 세계여행을 배달 출장이라고 부른다. 규칙은 같고 화면에 보이는 글만 다르다.
/// 쓰는 법: Loc.T(StageText.Of("무인도")). 다른 맵이거나 표에 없는 글은 그대로 돌려준다.
/// 카드의 이름과 설명은 CardDisplay가 맡는다.
/// </summary>
public static class StageText
{
    private const int FranchiseMapId = 2;

    // 값은 번역표(en.txt)의 키라서 한 글자도 다르면 영어가 안 나온다
    private static readonly Dictionary<string, string> Franchise = new Dictionary<string, string>
    {
        { "무인도", "영업정지" },
        { "세계여행", "배달 출장" },
        { "무인도 {0}턴", "영업정지 {0}턴" },
        { "무인도 탈출", "영업 재개" },
        { "무인도 탈출!", "영업 재개!" },
        { "무인도 탈출권 <b>{0}장</b>", "영업정지 해제권 <b>{0}장</b>" },
        { "뉴비 옵션: 세계여행 목적지는 자동으로 골라요", "뉴비 옵션: 배달 출장 목적지는 자동으로 골라요" },
    };

    public static string Of(string ko)
    {
        BoardData board = BoardManager.Instance != null ? BoardManager.Instance.BoardData : null;
        if (board == null || board.MapId != FranchiseMapId) return ko;
        return Franchise.TryGetValue(ko, out string text) ? text : ko;
    }
}