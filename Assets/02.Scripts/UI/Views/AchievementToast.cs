using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// 업적 달성 알림 (v1.4.1 8번). 달성한 업적 이름을 토스트로 띄운다. 씬마다 있는 ToastView를 이름으로 찾아 쓴다.
/// 한 번에 여러 업적을 달성하면(예: 첫 판과 첫 승리) 토스트 하나가 사라진 뒤 다음 것을 띄운다.
/// PhotonConnection이 AchievementService.Unlocked에 이어 둔다. 씬이 바뀌어도 순서가 이어진다.
/// </summary>
public static class AchievementToast
{
    private static readonly Queue<AchievementDef> waiting = new Queue<AchievementDef>();
    private static bool showing;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        waiting.Clear();
        showing = false;
    }

    public static void Show(AchievementDef def)
    {
        if (def == null) return;
        waiting.Enqueue(def);
        if (!showing) ShowNext();
    }

    private static void ShowNext()
    {
        if (waiting.Count == 0)
        {
            showing = false;
            return;
        }

        showing = true;
        AchievementDef def = waiting.Dequeue();

        var toast = Object.FindAnyObjectByType<ToastView>(FindObjectsInactive.Include); // 토스트는 씬마다 있다
        if (toast != null) toast.ShowText(Loc.T("업적 달성: {0}", Loc.T(def.Name)));

        DOVirtual.DelayedCall(ToastView.Duration + 0.1f, ShowNext, ignoreTimeScale: true);
    }
}