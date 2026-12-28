using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 결과 창의 승리 연출 그림(왕관, 빛살, 월계수, 반짝이, 트로피). GameResultView가 쓴다.
/// 그림은 Canvas_GameResult 프리팹의 GameResultView에 연결하고, 놓는 일은 코드로 한다. 연결하지 않은 그림은 그 조각만 건너뛴다. (v1.4.2 4번)
/// </summary>
[Serializable]
public class ResultDecor
{
    [SerializeField] private Sprite crownSprite;
    [SerializeField] private Sprite raysSprite;
    [SerializeField] private Sprite laurelSprite;
    [SerializeField] private Sprite sparkleSprite;
    [SerializeField] private Sprite trophySprite;

    private const float PortraitCenterY = -156f;   // 카드 위에서 초상화 가운데까지 (프리팹: -88에서 136의 절반)
    private const float CrownX = -46f, CrownY = 54f, CrownDrop = 70f;

    private static readonly Vector2[] SparklePos = { new Vector2(80f, 52f), new Vector2(90f, -26f), new Vector2(-92f, -14f), new Vector2(26f, 84f) };
    private static readonly float[] SparkleSize = { 26f, 18f, 22f, 14f };

    private Image rays, laurel, crown;
    private readonly List<Image> sparkles = new List<Image>();
    private readonly List<Image> trophies = new List<Image>();
    private readonly List<Tween> loops = new List<Tween>();

    /// <summary>우승자 카드에 그림을 붙인다. winnerCard가 null이면(승자 없음) 카드 그림은 숨긴다.</summary>
    public void Attach(Transform window, Transform winnerCard)
    {
        KillLoops();
        CreateTrophies(window);

        Transform portrait = winnerCard != null ? winnerCard.Find("Portrait") : null;
        bool show = portrait != null;
        SetActive(rays, show);
        SetActive(laurel, show);
        SetActive(crown, show);
        foreach (var s in sparkles) SetActive(s, show);
        if (!show) return;

        // 빛살: 카드 테두리 바로 위, 배지와 초상화 아래
        if (rays == null) rays = Create("Rays", raysSprite, winnerCard, new Vector2(244f, 244f));
        if (rays != null)
        {
            Place(rays, winnerCard, new Vector2(0.5f, 1f), new Vector2(0f, PortraitCenterY));
            Transform stroke = winnerCard.Find("Stroke");
            rays.transform.SetSiblingIndex(stroke != null ? stroke.GetSiblingIndex() + 1 : 0);
        }

        // 월계수: 초상화 뒤
        if (laurel == null) laurel = Create("Laurel", laurelSprite, portrait, new Vector2(200f, 200f));
        if (laurel != null)
        {
            Place(laurel, portrait, new Vector2(0.5f, 0.5f), Vector2.zero);
            laurel.transform.SetAsFirstSibling();
        }

        // 왕관: 초상화 왼쪽 위에 비스듬히
        if (crown == null) crown = Create("Crown", crownSprite, portrait, new Vector2(72f, 56f));
        if (crown != null)
        {
            Place(crown, portrait, new Vector2(0.5f, 0.5f), new Vector2(CrownX, CrownY));
            crown.transform.localRotation = Quaternion.Euler(0f, 0f, 18f);
            crown.transform.SetAsLastSibling();
        }

        for (int i = 0; i < SparklePos.Length; i++)
        {
            if (i >= sparkles.Count) sparkles.Add(Create("Sparkle", sparkleSprite, portrait, Vector2.one * SparkleSize[i]));
            if (sparkles[i] == null) continue;
            Place(sparkles[i], portrait, new Vector2(0.5f, 0.5f), SparklePos[i]);
            sparkles[i].transform.SetAsLastSibling();
        }
    }

    /// <summary>등장 연출에 끼운다. shine은 우승자 카드가 다 나온 시각.</summary>
    public void Play(Sequence entrance, float shine)
    {
        if (rays != null)
        {
            SetAlpha(rays, 0f);
            rays.transform.localScale = Vector3.one * 0.6f;
            entrance.Insert(shine - 0.2f, rays.DOFade(0.95f, 0.4f));
            entrance.Insert(shine - 0.2f, rays.transform.DOScale(1f, 0.4f).SetEase(Ease.OutCubic));
            rays.transform.localRotation = Quaternion.identity;
            loops.Add(rays.transform.DOLocalRotate(new Vector3(0f, 0f, -360f), 14f, RotateMode.FastBeyond360)
                .SetEase(Ease.Linear).SetLoops(-1).SetDelay(shine).SetUpdate(true).SetLink(rays.gameObject));
        }

        if (laurel != null)
        {
            SetAlpha(laurel, 0f);
            laurel.transform.localScale = Vector3.one * 0.6f;
            entrance.Insert(shine - 0.1f, laurel.DOFade(1f, 0.25f));
            entrance.Insert(shine - 0.1f, laurel.transform.DOScale(1f, 0.35f).SetEase(Ease.OutBack));
        }

        if (crown != null)
        {
            SetAlpha(crown, 0f);
            var rect = crown.rectTransform;
            rect.anchoredPosition = new Vector2(CrownX, CrownY + CrownDrop);
            entrance.Insert(shine, crown.DOFade(1f, 0.15f));
            entrance.Insert(shine, rect.DOAnchorPosY(CrownY, 0.5f).SetEase(Ease.OutBounce));
        }

        for (int i = 0; i < sparkles.Count; i++)
        {
            Image s = sparkles[i];
            if (s == null) continue;
            s.transform.localScale = Vector3.zero;
            loops.Add(s.transform.DOScale(1f, 0.55f).SetEase(Ease.InOutSine).SetLoops(-1, LoopType.Yoyo)
                .SetDelay(shine + 0.3f + i * 0.22f).SetUpdate(true).SetLink(s.gameObject));
        }

        foreach (var trophy in trophies)
        {
            trophy.transform.localScale = Vector3.zero;
            entrance.Insert(0.15f, trophy.transform.DOScale(1f, 0.4f).SetEase(Ease.OutBack));
        }
    }

    private void CreateTrophies(Transform window)
    {
        if (window == null || trophies.Count > 0) return;
        foreach (float x in new[] { -160f, 160f }) // 영어 제목 "Game Result"와도 겹치지 않는 자리
        {
            Image image = Create("Trophy", trophySprite, window, new Vector2(56f, 56f));
            if (image == null) return;
            Place(image, window, new Vector2(0.5f, 1f), new Vector2(x, -64f));
            trophies.Add(image);
        }
    }

    private void KillLoops()
    {
        foreach (var tween in loops) tween.Kill();
        loops.Clear();
    }

    private static Image Create(string name, Sprite sprite, Transform parent, Vector2 size)
    {
        if (sprite == null) return null;
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.rectTransform.sizeDelta = size;
        return image;
    }

    private static void Place(Image image, Transform parent, Vector2 anchor, Vector2 position)
    {
        var rect = image.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
    }

    private static void SetActive(Image image, bool active)
    {
        if (image != null) image.gameObject.SetActive(active);
    }

    private static void SetAlpha(Image image, float alpha)
    {
        var color = image.color;
        color.a = alpha;
        image.color = color;
    }
}