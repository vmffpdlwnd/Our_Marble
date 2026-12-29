using System;
using UnityEngine;

/// <summary>따라 하기 안내의 한 단계 (v1.4.2 6번). GuideOverlay가 보여 준다.</summary>
public sealed class GuideStep
{
    public string Text;                  // 번역표의 키
    public Func<RectTransform> Target;   // 밝게 보여 줄 곳. null이면 화면 가운데에 글만
    public Func<bool> Done;              // 다음 단계로 넘어가는 때. null이면 "다음" 버튼으로 넘어간다
    public bool Pressable;               // 밝은 곳을 누를 수 있는지
    public bool BlockOthers = true;      // 다른 곳을 어둡게 하고 못 누르게 막는지. 보드에서 칸을 골라야 할 때만 끈다
    public float WaitSeconds = 2f;       // 밝게 보여 줄 곳이 아직 없을 때 기다리는 시간. 지나면 안내를 그만둔다

    /// <summary>글만 보여 주고 "다음"을 기다린다.</summary>
    public static GuideStep Say(string text, Func<RectTransform> target = null) =>
        new GuideStep { Text = text, Target = target };

    /// <summary>밝은 곳을 눌러야 넘어간다.</summary>
    public static GuideStep Press(string text, Func<RectTransform> target, Func<bool> done) =>
        new GuideStep { Text = text, Target = target, Done = done, Pressable = true };

    /// <summary>밝은 곳을 마음대로 눌러 보고 "다음"으로 넘어간다.</summary>
    public static GuideStep Try(string text, Func<RectTransform> target) =>
        new GuideStep { Text = text, Target = target, Pressable = true };
}