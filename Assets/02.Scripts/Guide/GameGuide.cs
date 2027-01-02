using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 첫 게임의 따라 하기 안내 (v1.4.2 6번). 주사위, 땅 사기 같은 창이 처음 열릴 때 그 창만 밝게 하고 무엇인지 알려 준다. 안내마다 한 번씩만 나온다.
/// 게임 진행에는 손대지 않는다. 창의 버튼을 누르거나 제한 시간이 지나 창이 닫히면 안내도 사라진다. (온라인에서도 다른 사람을 기다리게 하지 않는다)
/// 규칙 숫자는 적지 않는다. 자세한 규칙은 규칙 안내 창(RulesGuidePopup)에 있다.
/// </summary>
public class GameGuide : MonoBehaviour
{
    private sealed class Hint
    {
        public Func<bool> Open;
        public Func<RectTransform> Target;
        public string Text;
        public bool OnBoard; // 보드에서 칸을 골라야 해서 다른 곳을 막지 않는다
    }

    // 목록의 순서가 저장되는 번호다(GuideProgress). 순서를 바꾸지 않고 뒤에 더한다. 16개까지
    private readonly List<Hint> hints = new List<Hint>();
    private Func<bool> busy;
    private Image shapeSource;
    private TMP_Text fontSource;

    /// <param name="busy">설정이나 나가기 창이 떠 있어서 기다려야 하는지</param>
    public void Init(Func<bool> busy, Image shapeSource, TMP_Text fontSource)
    {
        this.busy = busy;
        this.shapeSource = shapeSource;
        this.fontSource = fontSource;
    }

    /// <summary>안내를 하나 더한다. open이 처음 참이 될 때 보여 주고, 거짓이 되면 닫는다.</summary>
    public void Add(string text, Func<bool> open, Func<RectTransform> target, bool onBoard = false) =>
        hints.Add(new Hint { Text = text, Open = open, Target = target, OnBoard = onBoard });

    private void Update()
    {
        if (!GuideProgress.AnyGameHint || GuideOverlay.IsOpen || busy()) return;

        for (int i = 0; i < hints.Count; i++)
        {
            Hint hint = hints[i];
            if (!GuideProgress.NeedsGameHint(i) || !hint.Open()) continue;

            GuideProgress.GameHintShown(i);
            var step = new GuideStep
            {
                Text = hint.Text,
                Target = hint.Target,
                Done = () => !hint.Open(),
                Pressable = true,
                BlockOthers = !hint.OnBoard,
                WaitSeconds = 0.5f,
            };
            GuideOverlay.Run(new List<GuideStep> { step }, "안내 끄기", GuideProgress.StopGameHints, shapeSource, fontSource);
            return;
        }
    }
}