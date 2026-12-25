using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 황금열쇠 카드를 화면에 보여 줄 때의 이름, 설명, 그림. (v1.4.2 2번)
/// 카드 덱은 두 맵이 같이 쓰므로 에셋과 규칙은 그대로 두고, 세계여행 맵(mapId 1)에서만 보이는 것을 바꾼다.
/// 다른 맵과 표에 없는 카드는 카드 에셋의 값을 그대로 쓴다.
/// </summary>
public static class CardDisplay
{
    private const int WorldMapId = 1;
    private const string ImageFolder = "Stage/";

    private readonly struct Look
    {
        public readonly string Name;
        public readonly string Description;
        public readonly string Image;

        public Look(string name, string description, string image)
        {
            Name = name;
            Description = description;
            Image = image;
        }
    }

    // 키는 CardData.id. 글은 번역표(en.txt)의 키라서 한 글자도 다르면 영어가 안 나온다
    private static readonly Dictionary<int, Look> World = new Dictionary<int, Look>
    {
        { 0, new Look("불시착",
                       "비행기가 외딴섬에 불시착했다.\n무인도로 바로 간다.",
                       "wt_card_00_crash_landing") },
        { 1, new Look("환전 대박",
                       "환율이 올랐다! 남은 외화를 바꿔 돈을 번다.",
                       "wt_card_01_exchange_jackpot") },
        { 2, new Look("수하물 초과",
                       "짐이 너무 무겁다. 초과 요금을 낸다.",
                       "wt_card_02_extra_baggage") },
        { 3, new Look("귀국 항공편",
                       "집으로 가는 비행기에 올랐다.\n출발 칸으로 간다.",
                       "wt_card_03_flight_home") },
        { 4, new Look("길을 잘못 들었어",
                       "지도를 거꾸로 봤다. 3칸 뒤로 간다.",
                       "wt_card_04_wrong_way") },
        { 5, new Look("급행열차",
                       "급행열차를 잡아탔다. 3칸 앞으로 간다.",
                       "wt_card_05_express_train") },
        { 6, new Look("세계일주 티켓",
                       "세계일주 티켓에 당첨됐다.\n세계여행 칸으로 이동한다.",
                       "wt_card_06_world_tour_ticket") },
        { 7, new Look("봉사 여행 후원",
                       "봉사 여행에 후원금이 모였다.\n기부금 수령 칸으로 이동한다.",
                       "wt_card_07_volunteer_support") },
        { 8, new Look("국제 구호 모금",
                       "구호 모금에 함께하기로 했다.\n기부금 납부 칸으로 이동한다.",
                       "wt_card_08_relief_fund") },
        { 9, new Look("여행 중 생일",
                       "여행지에서 생일을 맞았다! 모두에게서 축하금을 받는다.",
                       "wt_card_09_birthday_abroad") },
        { 10, new Look("기념품 한턱",
                       "모두에게 기념품을 돌린다. 모두에게 돈을 준다.",
                       "wt_card_10_souvenirs") },
        { 11, new Look("태풍 피해 복구",
                       "태풍이 지나갔다.\n건물 하나당 수리비를 낸다.",
                       "wt_card_11_typhoon_repair") },
        { 12, new Look("탑승권 뒤바뀜",
                       "탑승권이 뒤바뀌었다!\n무작위 상대와 자리를 바꾼다.",
                       "wt_card_12_ticket_mixup") },
        { 13, new Look("축제 성수기",
                       "축제 기간! 내 땅 하나를 골라\n다음 통행료를 2배로 받는다.",
                       "wt_card_13_festival_season") },
        { 14, new Look("VIP 여행 패스",
                       "VIP 패스를 손에 넣었다!\n남의 땅 통행료를 한 번 내지 않는다.",
                       "wt_card_14_vip_pass") },
        { 15, new Look("얼리버드 할인",
                       "얼리버드 할인을 잡았다!\n남의 땅 통행료를 한 번 절반만 낸다.",
                       "wt_card_15_early_bird") },
        { 16, new Look("구조 수상비행기",
                       "수상비행기를 예약해 두었다.\n무인도에 갇히면 바로 탈출한다.",
                       "wt_card_16_rescue_seaplane") },
        { 17, new Look("외교 여권",
                       "외교 여권을 받았다.\n내 땅이 인수될 때 한 번 막는다.",
                       "wt_card_17_diplomatic_passport") },
        { 18, new Look("현지 건설 제휴",
                       "현지 건설사가 할인을 약속했다.\n건설할 때 건설비를 절반만 낸다.",
                       "wt_card_18_local_partner") },
        { 19, new Look("해외 수당",
                       "해외 근무 수당이 나왔다.\n다음 월급을 2배로 받는다.",
                       "wt_card_19_overseas_allowance") },
    };

    public static string Name(CardData card) => Loc.T(TryGetWorld(card, out Look look) ? look.Name : card.cardName);

    public static string Description(CardData card) => Loc.T(TryGetWorld(card, out Look look) ? look.Description : card.description);

    public static Sprite Icon(CardData card)
    {
        if (!TryGetWorld(card, out Look look)) return card.icon;

        Sprite sprite = Resources.Load<Sprite>(ImageFolder + look.Image);
        return sprite != null ? sprite : card.icon; // 그림을 못 읽어도 빈 칸이 되지 않게 원래 그림을 쓴다
    }

    private static bool TryGetWorld(CardData card, out Look look)
    {
        look = default;
        BoardData board = BoardManager.Instance != null ? BoardManager.Instance.BoardData : null;
        return board != null && board.MapId == WorldMapId && World.TryGetValue(card.id, out look);
    }
}