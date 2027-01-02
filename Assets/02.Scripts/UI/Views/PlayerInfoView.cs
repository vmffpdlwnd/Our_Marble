using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 모서리 플레이어 정보 카드 1장. PlayerInfo_N에 붙는다.
/// 이름·등수·자산 표시, 차례 강조, 파산 표시, 돈 변화 연출, 들고 있는 황금열쇠 아이콘을 담당한다.
/// 초상화 아래의 작은 표시(뉴비, 봇 성향, v1.3)도 여기서 보인다.
/// </summary>
public class PlayerInfoView : UIView
{
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private Image portraitImage;
    [SerializeField] private Image rankBadge;
    [SerializeField] private TMP_Text rankText;
    [SerializeField] private TMP_Text totalAssetText;
    [SerializeField] private TMP_Text cashText;
    [SerializeField] private GameObject turnHighlight;
    [SerializeField] private GameObject bankruptOverlay;
    [Tooltip("들고 있는 보관형 황금열쇠 아이콘을 넣을 빈 자리. 아이콘 배치는 이 오브젝트의 Horizontal Layout Group이 한다.")]
    [SerializeField] private RectTransform heldCards;

    [Header("돈 변화")]
    [SerializeField] private CanvasGroup moneyChange;
    [SerializeField] private Image moneyChangeBackground;
    [SerializeField] private Image moneyChangeStroke;
    [SerializeField] private TMP_Text moneyChangeReason;
    [SerializeField] private TMP_Text moneyChangeAmount;
    [SerializeField] private float moneyChangeDuration = 1.4f;
    [SerializeField] private float moneyChangeDistance = 24f;

    private Coroutine moneyChangeRoutine;
    private Vector2 moneyChangeOrigin;

    public override void Bind()
    {
        nameText = Find<TMP_Text>("Card/Info/NameText");
        portraitImage = Find<Image>("Card/Portrait/PortraitMask/PortraitImage");
        rankBadge = Find<Image>("Card/RankBadge");
        rankText = Find<TMP_Text>("Card/RankBadge/RankText");
        totalAssetText = Find<TMP_Text>("Card/Info/TotalAssetRow/TotalAssetText");
        cashText = Find<TMP_Text>("Card/Info/CashRow/CashText");
        turnHighlight = FindObject("TurnHighlight");
        bankruptOverlay = FindObject("Card/BankruptOverlay");
        heldCards = FindObject("Card/HeldCards")?.transform as RectTransform;

        // MoneyChange_N (N은 카드 번호)
        foreach (Transform child in transform)
        {
            if (!child.name.StartsWith("MoneyChange")) continue;
            moneyChange = child.GetComponent<CanvasGroup>();
            moneyChangeBackground = child.Find("Background")?.GetComponent<Image>();
            moneyChangeStroke = child.Find("Stroke")?.GetComponent<Image>();
            moneyChangeReason = child.Find("ReasonText")?.GetComponent<TMP_Text>();
            moneyChangeAmount = child.Find("AmountText")?.GetComponent<TMP_Text>();
        }
        if (moneyChange == null) Debug.LogWarning($"[PlayerInfoView] {name}에 MoneyChange 없음", this);
    }

    private void Awake()
    {
        if (moneyChange != null)
        {
            moneyChangeOrigin = ((RectTransform)moneyChange.transform).anchoredPosition;
            moneyChange.gameObject.SetActive(false);
        }
    }

    // 카드가 꺼지면 돈 변화 연출이 중간 위치·투명도로 남지 않게 정리한다 (코루틴은 꺼질 때 멈춘다)
    private void OnDisable()
    {
        moneyChangeRoutine = null;
        if (moneyChange == null) return;
        ((RectTransform)moneyChange.transform).anchoredPosition = moneyChangeOrigin;
        moneyChange.alpha = 1f;
        moneyChange.gameObject.SetActive(false);
    }

    /// <summary>이름, 초상화, 플레이어 색(0~3).</summary>
    public void SetProfile(string playerName, Sprite portrait, int playerColorIndex)
    {
        if (nameText != null) nameText.text = Loc.TName(playerName);
        SetPortrait(portraitImage, portrait, UIPalette.PlayerLightColor(playerColorIndex));
    }
    
    // 초상화 시스템 구현 전, 이름만이라도 갱신하기 위해 임시 구현한 함수
    public void SetName(string playerName)
    {
        if (nameText != null) nameText.text = Loc.TName(playerName);
    }

    /// <summary>등수(1~4). 이전과 달라지면 배지가 뒤집히며 바뀐다(첫 설정은 바로 표시).</summary>
    public void SetRank(int rank, bool animate = true)
    {
        if (rank == currentRank) return;
        bool flip = animate && currentRank > 0 && rankBadge != null && rankBadge.isActiveAndEnabled;
        currentRank = rank;

        if (!flip)
        {
            // 진행 중인 뒤집기가 나중에 낡은 등수로 덮어쓰지 않게 끊고 모양을 되돌린다
            rankFlip?.Kill();
            if (rankBadge != null) rankBadge.transform.localScale = Vector3.one;
            ApplyRank(rank);
            return;
        }

        var badge = rankBadge.transform;
        rankFlip?.Kill();
        badge.localScale = Vector3.one;
        rankFlip = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
            .Append(badge.DOScaleX(0f, 0.12f).SetEase(Ease.InQuad))
            .AppendCallback(() => ApplyRank(rank))
            .Append(badge.DOScaleX(1f, 0.22f).SetEase(Ease.OutBack, 2f))
            // 세로만 살짝 튄다 (가로 뒤집기와 같은 축을 건드리지 않도록 Y만 트윈)
            .Join(badge.DOScaleY(1.15f, 0.11f).SetLoops(2, LoopType.Yoyo));
    }

    /// <summary>등수 글자만 지금 언어로 다시 쓴다. 연출은 없다. 게임 중에 언어를 바꿨을 때 UIManager가 부른다.</summary>
    public void RefreshRankText()
    {
        if (currentRank > 0 && rankText != null) rankText.text = Loc.Rank(currentRank, 60);
    }

    private void ApplyRank(int rank)
    {
        if (rankText != null) rankText.text = Loc.Rank(rank, 60);
        if (rankBadge != null) rankBadge.color = UIPalette.Rank[Mathf.Clamp(rank - 1, 0, UIPalette.Rank.Length - 1)];
    }

    private int currentRank;
    private Sequence rankFlip;

    /// <summary>화면에 맞춰 둔(굴러가는 중이면 굴러서 도착할) 현금. 동기화 때 서버 값과 비교한다.</summary>
    public long CashTarget { get; private set; }

    /// <summary>지금 차례 강조가 켜져 있는지.</summary>
    public bool IsTurnShown => turnHighlight != null && turnHighlight.activeSelf;

    /// <summary>현금과 총 자산. animate면 이전 값에서 굴려서 바뀐다(첫 설정은 바로 표시).</summary>
    public void SetMoney(long cash, long totalAsset, bool animate = true)
    {
        CashTarget = cash;
        CashRoll.Set(cash, animate);
        TotalRoll.Set(totalAsset, animate);
    }

    // Awake 전에 불릴 수 있어 처음 쓸 때 만든다
    private RollingNumber cashRoll;
    private RollingNumber totalRoll;
    private RollingNumber CashRoll => cashRoll ??= new RollingNumber(cashText, UIPalette.Money);
    private RollingNumber TotalRoll => totalRoll ??= new RollingNumber(totalAssetText, UIPalette.Money);

    /// <summary>차례 강조. animate면 서서히 켜지고 꺼진다.</summary>
    public void SetTurn(bool isMyTurn, bool animate = true)
    {
        if (turnHighlight == null) return;
        var group = turnHighlight.GetComponent<CanvasGroup>();
        if (group == null) group = turnHighlight.AddComponent<CanvasGroup>();
        group.DOKill();

        if (!animate || !isActiveAndEnabled)
        {
            group.alpha = 1f;
            turnHighlight.SetActive(isMyTurn);
            return;
        }

        if (isMyTurn)
        {
            if (!turnHighlight.activeSelf) group.alpha = 0f;
            turnHighlight.SetActive(true);
            group.DOFade(1f, 0.35f).SetUpdate(true).SetLink(gameObject);
        }
        else if (turnHighlight.activeSelf)
        {
            group.DOFade(0f, 0.25f).SetUpdate(true).SetLink(gameObject)
                .OnComplete(() => { turnHighlight.SetActive(false); group.alpha = 1f; });
        }
    }

    /// <summary>현금 옆 금화 아이콘. 코인 이동 연출의 출발·도착 지점.</summary>
    public RectTransform CashIcon
    {
        get
        {
            if (cashIcon == null && cashText != null) cashIcon = cashText.transform.parent.Find("CashIcon") as RectTransform;
            return cashIcon;
        }
    }
    private RectTransform cashIcon;

    /// <summary>파산 표시. animate면 카드가 어두워지고 도장이 "쾅" 찍히며 카드가 흔들린다.</summary>
    public void SetBankrupt(bool isBankrupt, bool animate = true)
    {
        if (bankruptOverlay == null) return;
        var group = bankruptOverlay.GetComponent<CanvasGroup>();
        if (group == null) group = bankruptOverlay.AddComponent<CanvasGroup>();
        var stamp = bankruptOverlay.transform.Find("Stamp");
        if (stamp != null && !hasStampRest)
        {
            stampRestRotation = stamp.localRotation;
            hasStampRest = true;
        }

        // 이전 연출이 중간에 끊겨도 원래 상태로 돌려 놓는다
        var root = (RectTransform)transform;
        if (!hasRootRest) { rootRestPosition = root.anchoredPosition; hasRootRest = true; }
        bankruptSequence?.Kill();
        root.anchoredPosition = rootRestPosition;
        group.alpha = 1f;
        if (stamp != null)
        {
            stamp.localScale = Vector3.one;
            stamp.localRotation = stampRestRotation;
            foreach (var g in stamp.GetComponentsInChildren<Graphic>()) g.canvasRenderer.SetAlpha(1f);
        }

        bool play = animate && isBankrupt && !bankruptOverlay.activeSelf && isActiveAndEnabled;
        bankruptOverlay.SetActive(isBankrupt);
        if (!play) return;

        group.alpha = 0f;
        bankruptSequence = DOTween.Sequence().SetUpdate(true).SetLink(gameObject)
            .Append(group.DOFade(1f, 0.3f));
        if (stamp == null) return;

        // 크고 비스듬하게 떠 있다가 빠르게 내려찍힌다
        stamp.localScale = Vector3.one * 2.4f;
        stamp.localRotation = stampRestRotation * Quaternion.Euler(0f, 0f, -14f);
        var stampImages = stamp.GetComponentsInChildren<Graphic>();
        foreach (var g in stampImages) g.canvasRenderer.SetAlpha(0f);

        bankruptSequence
            .Insert(0.15f, stamp.DOScale(1f, 0.22f).SetEase(Ease.InQuad))
            .Insert(0.15f, stamp.DOLocalRotateQuaternion(stampRestRotation, 0.22f).SetEase(Ease.InQuad))
            .InsertCallback(0.15f, () => { foreach (var g in stampImages) g.CrossFadeAlpha(1f, 0.12f, true); })
            // 찍히는 순간 카드가 흔들리고 도장이 살짝 튄다
            .Insert(0.37f, ((RectTransform)transform).DOShakeAnchorPos(0.35f, 12f, 22, 90f, false, true))
            .Insert(0.37f, stamp.DOPunchScale(Vector3.one * 0.12f, 0.25f, 5, 0.6f));
    }

    private Sequence bankruptSequence;
    private Quaternion stampRestRotation = Quaternion.identity;
    private bool hasStampRest;
    private Vector2 rootRestPosition;
    private bool hasRootRest;

    // ───────────── 초상화 아래 표시 (v1.3) ─────────────
    // 뉴비 옵션을 켠 사람은 "뉴비", 봇은 성향 이름을 보인다. 프리팹을 고치지 않고 등수 배지를 복사해 초상화 아래에 붙인다.

    private const float TagWidth = 104f;
    private const float TagHeight = 34f;
    private const float TagFontSize = 22f;
    private static readonly Color BotTagColor = new Color32(205, 210, 224, 255);

    private Image tagBadge;
    private TMP_Text tagText;
    private string tagKey; // 번역 전 한국어 글. 언어가 바뀌면 다시 번역한다

    /// <summary>초상화 아래 표시. text가 비어 있으면 숨긴다. isNewbie면 뉴비 색, 아니면(봇 성향) 회색이다.</summary>
    public void SetTag(string text, bool isNewbie)
    {
        tagKey = text;
        if (string.IsNullOrEmpty(text))
        {
            if (tagBadge != null) tagBadge.gameObject.SetActive(false);
            return;
        }

        EnsureTagBadge();
        if (tagBadge == null) return;
        tagBadge.gameObject.SetActive(true);
        tagBadge.color = isNewbie ? UIPalette.Mint : BotTagColor;
        if (tagText != null) tagText.text = Loc.T(text);
    }

    /// <summary>표시 글자만 지금 언어로 다시 쓴다. 게임 중에 언어를 바꿨을 때 UIManager가 부른다.</summary>
    public void RefreshTagText()
    {
        if (!string.IsNullOrEmpty(tagKey) && tagText != null) tagText.text = Loc.T(tagKey);
        if (islandTurns > 0 && islandText != null) islandText.text = Loc.T(StageText.Of("무인도 {0}턴"), islandTurns);
    }

    // ───── 플레이어 정보 버튼 (v1.4.2 4번. 전에는 신고 버튼) ─────
    // 등수 배지가 있는 쪽의 아래 모서리에 둔다. (카드마다 초상화와 글이 있는 쪽이 달라서, 배지 쪽이 항상 비어 있다)
    private Button infoButton;

    /// <summary>플레이어 정보 창(친구, 차단, 신고)을 여는 버튼. 초상화를 눌러도 열린다. onOpenInfo가 null이면 숨긴다. (자기 자신, 봇)</summary>
    public void SetOpenInfo(Action onOpenInfo)
    {
        PlayerInfoPopup.SetClick(portraitImage, onOpenInfo);
        if (rankBadge == null) return;
        var badge = (RectTransform)rankBadge.transform;
        Button button = ReportPopup.SetInfoButton(ref infoButton, badge.parent, rankBadge, rankText, onOpenInfo);
        if (button == null) return;

        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(badge.anchorMin.x, 0f);
        rect.sizeDelta = new Vector2(76f, 34f);
        rect.anchoredPosition = new Vector2(badge.anchoredPosition.x, 14f);
    }

    // ───── 무인도 배지 (v1.3.2) ─────
    // 무인도에 갇힌 동안 초상화 위 테두리에 남은 영업정지 턴을 보여 준다. 아래 테두리의 표시(뉴비, 봇 성향)와 겹치지 않게 위에 둔다.
    // 등수 배지를 복사해 코드로 만든다. (프리팹을 고치지 않는다)
    private const float IslandBadgeWidth = 144f; // 표시(104)보다 넓게. "영업정지 3턴"이 들어가야 한다
    private static readonly Color IslandBadgeColor = new Color32(142, 205, 255, 255); // 보드의 무인도 칸 색과 같다
    private Image islandBadge;
    private TMP_Text islandText;
    private int islandTurns; // 지금 보여 주는 남은 턴. 0이면 숨김. 바뀔 때만 다시 쓴다

    /// <summary>무인도 남은 영업정지 턴을 보여 준다. 0 이하면 숨긴다. (파산했으면 0으로 부른다) 같은 값이면 아무것도 하지 않는다.</summary>
    public void SetIslandTurns(int turns)
    {
        turns = Mathf.Max(0, turns);
        if (turns == islandTurns) return;
        islandTurns = turns;

        if (turns == 0)
        {
            if (islandBadge != null) islandBadge.gameObject.SetActive(false);
            return;
        }

        EnsureIslandBadge();
        if (islandBadge == null) return;
        islandBadge.gameObject.SetActive(true);
        if (islandText != null) islandText.text = Loc.T(StageText.Of("무인도 {0}턴"), turns);
    }

    private void EnsureIslandBadge()
    {
        if (islandBadge != null || rankBadge == null) return;
        var portrait = transform.Find("Card/Portrait") as RectTransform;
        if (portrait == null) return;

        islandBadge = Instantiate(rankBadge, portrait);
        islandBadge.name = "IslandBadge";
        islandBadge.transform.localScale = Vector3.one; // 등수 배지가 뒤집히는 중에 복사해도 원래 크기로
        islandBadge.color = IslandBadgeColor;

        var rect = (RectTransform)islandBadge.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(IslandBadgeWidth, TagHeight);
        rect.anchoredPosition = Vector2.zero; // 초상화 위 테두리에 걸친다

        islandText = islandBadge.GetComponentInChildren<TMP_Text>(true);
        if (islandText != null)
        {
            islandText.enableAutoSizing = false;
            islandText.fontSize = TagFontSize;
        }
    }

    private void EnsureTagBadge()
    {
        if (tagBadge != null || rankBadge == null) return;
        var portrait = transform.Find("Card/Portrait") as RectTransform;
        if (portrait == null) return;

        tagBadge = Instantiate(rankBadge, portrait);
        tagBadge.name = "TagBadge";
        tagBadge.transform.localScale = Vector3.one; // 등수 배지가 뒤집히는 중에 복사해도 원래 크기로

        var rect = (RectTransform)tagBadge.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(TagWidth, TagHeight);
        rect.anchoredPosition = Vector2.zero; // 초상화 아래 테두리에 걸친다

        tagText = tagBadge.GetComponentInChildren<TMP_Text>(true);
        if (tagText != null)
        {
            tagText.enableAutoSizing = false;
            tagText.fontSize = TagFontSize;
        }
    }

    /// <summary>
    /// 들고 있는 보관형 황금열쇠 아이콘을 cards 순서대로 보여 준다. 빈 목록이면 모두 숨긴다.
    /// 아이콘을 누르면 onClick(카드 id)을 부른다. (UIManager가 카드 창으로 이름과 설명을 보여 준다)
    /// 아이콘 오브젝트는 처음 필요할 때 만들고, 남는 것은 지우지 않고 꺼 둔다. (카드를 쓰고 얻을 때마다 새로 만들지 않게)
    /// 높이는 HeldCards 자리의 높이이고, 너비는 그림 비율을 따른다.
    /// </summary>
    public void SetHeldCards(IReadOnlyList<CardData> cards, Action<int> onClick)
    {
        // 자리를 나중에 만든 씬에서 Bind를 다시 하지 않아도 되게, 연결이 비어 있으면 이름으로 한 번 찾는다
        if (heldCards == null) heldCards = transform.Find("Card/HeldCards") as RectTransform;
        if (heldCards == null)
        {
            // 자리가 없으면 아이콘이 조용히 안 보이므로 한 번 알린다. (이름 끝의 띄어쓰기처럼 눈에 안 띄는 차이로 못 찾는 경우가 있었다)
            if (!warnedNoHeldCards && cards.Count > 0)
            {
                warnedNoHeldCards = true;
                Debug.LogWarning($"[PlayerInfoView] '{name}/Card/HeldCards' 오브젝트 없음. 들고 있는 황금열쇠 아이콘을 보여 줄 수 없습니다. (이름 앞뒤 띄어쓰기 확인)", this);
            }
            return;
        }

        heldCardClicked = onClick;
        float height = heldCards.rect.height > 0f ? heldCards.rect.height : 32f;
        for (int i = 0; i < cards.Count; i++)
        {
            Sprite sprite = cards[i] != null ? CardDisplay.Icon(cards[i]) : null;
            if (i >= heldCardIcons.Count) CreateHeldCardIcon();

            Image icon = heldCardIcons[i];
            heldCardShownIds[i] = cards[i] != null ? cards[i].id : 0;
            icon.sprite = sprite;
            float aspect = sprite != null && sprite.rect.height > 0f ? sprite.rect.width / sprite.rect.height : 1f;
            ((RectTransform)icon.transform).sizeDelta = new Vector2(height * aspect, height);
            icon.gameObject.SetActive(sprite != null); // 그림이 없는 카드는 자리를 차지하지 않게 숨긴다
        }
        for (int i = cards.Count; i < heldCardIcons.Count; i++)
            heldCardIcons[i].gameObject.SetActive(false);
    }

    private readonly List<Image> heldCardIcons = new List<Image>();
    private readonly List<int> heldCardShownIds = new List<int>(); // 아이콘 자리마다 지금 보여 주는 카드 id
    private Action<int> heldCardClicked;
    private bool warnedNoHeldCards; // 자리가 없다는 경고는 한 번만 띄운다

    private void CreateHeldCardIcon()
    {
        int index = heldCardIcons.Count;
        var go = new GameObject($"HeldCard_{index}", typeof(RectTransform), typeof(Image), typeof(Button));
        ((RectTransform)go.transform).SetParent(heldCards, false);

        var image = go.GetComponent<Image>();
        image.preserveAspect = true;
        image.raycastTarget = true; // 눌러서 카드를 볼 수 있게

        // 누르면 이 자리의 카드 id를 넘긴다. (자리는 재사용되므로 id는 누를 때 읽는다)
        go.GetComponent<Button>().onClick.AddListener(() =>
        {
            int id = heldCardShownIds[index];
            if (id != 0) heldCardClicked?.Invoke(id);
        });

        heldCardIcons.Add(image);
        heldCardShownIds.Add(0);
    }

    /// <summary>카드 옆에 "사유 +금액"을 띄웠다가 사라지게 한다. amount가 음수면 손실.</summary>
    public void ShowMoneyChange(string reason, long amount)
    {
        // 꺼진 카드에서는 코루틴을 시작할 수 없어서 건너뛴다
        if (moneyChange == null || !isActiveAndEnabled) return;

        bool gain = amount >= 0;
        if (moneyChangeBackground != null) moneyChangeBackground.color = gain ? UIPalette.GainBg : UIPalette.LossBg;
        if (moneyChangeStroke != null) moneyChangeStroke.color = gain ? UIPalette.GainStroke : UIPalette.LossStroke;
        if (moneyChangeReason != null)
        {
            moneyChangeReason.text = Loc.T(reason); // 사유는 한국어 문장을 키로 번역한다
            moneyChangeReason.color = gain ? UIPalette.GainText : UIPalette.LossText;
        }
        if (moneyChangeAmount != null)
        {
            moneyChangeAmount.text = UIPalette.SignedMoney(amount);
            moneyChangeAmount.color = gain ? UIPalette.GainText : UIPalette.LossText;
        }

        if (moneyChangeRoutine != null) StopCoroutine(moneyChangeRoutine);
        moneyChangeRoutine = StartCoroutine(PlayMoneyChange());
    }

    private IEnumerator PlayMoneyChange()
    {
        var rect = (RectTransform)moneyChange.transform;
        // 위쪽 카드는 아래로, 아래쪽 카드는 위로 (카드에서 멀어지는 방향)
        float direction = rect.pivot.y > 0.5f ? -1f : 1f;

        moneyChange.gameObject.SetActive(true);
        for (float t = 0f; t < moneyChangeDuration; t += Time.deltaTime)
        {
            float p = t / moneyChangeDuration;
            rect.anchoredPosition = moneyChangeOrigin + new Vector2(0f, direction * moneyChangeDistance * p);
            // 앞 60%는 그대로 보이고 이후 사라진다
            moneyChange.alpha = p < 0.6f ? 1f : 1f - (p - 0.6f) / 0.4f;
            yield return null;
        }

        rect.anchoredPosition = moneyChangeOrigin;
        moneyChange.gameObject.SetActive(false);
        moneyChangeRoutine = null;
    }
}