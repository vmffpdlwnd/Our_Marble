using UnityEngine;

/// <summary>봇의 프로필 그림. 사람은 꾸민 캐릭터를 쓴다. (CharacterPortrait)</summary>
public static class PortraitLibrary
{
    private static Sprite bot;

    /// <summary>봇 전용 로봇 그림 (Resources/BotPortrait)</summary>
    public static Sprite Bot => bot != null ? bot : bot = Resources.Load<Sprite>("BotPortrait/portrait_bot");
}