using System.Runtime.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

[JsonConverter(typeof(StringEnumConverter))]
public enum GameMessageType
{
    [EnumMember(Value = "AWAITING_ROLL")]
    DICE_ROLLED,
    
    [EnumMember(Value = "AWAITING_DESTINATION")]
    DESTINATION_CHOSEN,
    
    [EnumMember(Value = "AWAITING_PURCHASE")]
    PROPERTY_PURCHASED,
    
    [EnumMember(Value = "AWAITING_BUILD")]
    BUILT,
    
    [EnumMember(Value = "AWAITING_ACQUIRE")]
    PROPERTY_ACQUIRED,
    
    [EnumMember(Value = "AWAITING_DRAW_CARD")] // 서버 TurnPhase.AWAITING_DRAW_CARD와 이름이 같아야 GAME_STATE_SYNC의 phase를 읽을 수 있다
    CARD_DRAWN,
    
    [EnumMember(Value = "AWAITING_SELL")]
    PROPERTIES_SOLD,

    [EnumMember(Value = "AWAITING_TOLL_DOUBLE")] // 통행료 2배 카드: 내 땅 하나를 고르기를 기다린다
    TOLL_DOUBLE_CHOSEN,

    [EnumMember(Value = "AWAITING_TOLL_CARD")] // 남의 땅에 도착: 통행료 면제권·반값권을 쓸지 고르기를 기다린다
    TOLL_CARD_CHOSEN,

    [EnumMember(Value = "AWAITING_TAKEOVER_SHIELD")] // 인수를 골랐고 땅 주인이 인수 방지권을 들고 있다: 주인이 쓸지 고르기를 기다린다 (차례가 아닌 사람의 입력)
    TAKEOVER_SHIELD_CHOSEN,
      
    // 파산 신청 알림. 기다리는 단계(phase)가 아니라서 EnumMember가 없다. (어느 입력 단계에서나 올 수 있다)
    BANKRUPTCY_DECLARED,

    GAME_STATE_SYNC,

    // 게임이 끝난 뒤 호스트가 보내는 마무리 알림 (v1.3.3). 잠수로 탈주 처리된 사람. 큐를 거치지 않고 바로 보관한다 (GameNetwork.LastSummary)
    GAME_SUMMARY,
    
    GAME_ERROR
}