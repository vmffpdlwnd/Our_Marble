using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 내 정보 창의 꾸미기 탭 (v1.4.2 5번). 왼쪽에 지금 모습, 오른쪽에 피부색, 머리 색, 머리, 상의, 하의, 신발을 고르는 줄이 있다.
/// 고르면 바로 적용되고(CosmeticService.Pick), 계정에는 창을 닫을 때 한 번 저장한다.
/// 방 사람들에게는 방에 들어갈 때 알린다. (PhotonLobbyBridge.SendHello) 이 창은 방 밖에서만 열린다.
/// </summary>
public class CosmeticPanel : MonoBehaviour
{
    private const float PreviewWidth = 300f;
    private const float RowLeft = 324f;
    private const float RowPitch = 90f;
    private const float LabelWidth = 104f;
    private const float CellWidth = 194f;
    private const float CellHeight = 78f;
    private const float CellGap = 12f;
    private const float ColorSize = 64f;
    private const int PreviewSeat = 0; // 옷 색은 게임에서 자리 색이 된다. 여기서는 1번 자리(분홍)로 보여 준다

    private sealed class ItemCell
    {
        public CosmeticItem Item;
        public Image Background;
        public TMP_Text Label;
        public CharacterImage Icon;
    }

    private readonly List<ItemCell> items = new List<ItemCell>();
    private readonly List<Image> skinRings = new List<Image>();
    private readonly List<Image> hairRings = new List<Image>();
    private CharacterImage preview;
    private CanvasGroup bottomRow; // 원피스를 입으면 흐려지는 하의 줄
    private TMP_Text note;
    private CosmeticService service;

    /// <summary>탭 영역에 꾸미기 화면을 만든다.</summary>
    public static CosmeticPanel Build(RectTransform panel)
    {
        var view = panel.gameObject.AddComponent<CosmeticPanel>();
        view.BuildPreview(panel);

        view.BuildColorRow(NewRow(panel, 0, "피부색"), CosmeticCatalog.SkinColors, view.skinRings, i => view.Change(look => look.Skin = i));
        view.BuildColorRow(NewRow(panel, 1, "머리 색"), CosmeticCatalog.HairColors, view.hairRings, i => view.Change(look => look.HairColor = i));
        view.BuildItemRow(NewRow(panel, 2, "머리"), CosmeticSlot.Hair);
        view.BuildItemRow(NewRow(panel, 3, "상의"), CosmeticSlot.Top, CosmeticSlot.OnePiece);
        RectTransform bottom = NewRow(panel, 4, "하의");
        view.bottomRow = bottom.gameObject.AddComponent<CanvasGroup>();
        view.BuildItemRow(bottom, CosmeticSlot.Bottom);
        view.BuildItemRow(NewRow(panel, 5, "신발"), CosmeticSlot.Shoes);
        return view;
    }

    private void OnEnable()
    {
        service = PhotonConnection.Instance != null ? PhotonConnection.Instance.Cosmetics : null;
        if (service != null) service.Changed += Refresh;
    }

    // 탭을 옮기거나 창을 닫을 때 계정에 저장한다. 못 쓰면 다음 로비 연결 때 다시 쓴다
    private void OnDisable()
    {
        if (service == null) return;
        service.Changed -= Refresh;
        _ = service.SaveNowAsync();
        service = null;
    }

    // ───────────── 만들기 ─────────────

    private void BuildPreview(RectTransform panel)
    {
        var box = ReportPopup.NewRect("Preview", panel);
        box.anchorMin = Vector2.zero;
        box.anchorMax = new Vector2(0f, 1f);
        box.pivot = new Vector2(0f, 0.5f);
        box.sizeDelta = new Vector2(PreviewWidth, 0f);
        box.anchoredPosition = Vector2.zero;
        ReportPopup.AddShape(box, UIPalette.PlayerLightColor(PreviewSeat));

        var character = ReportPopup.NewRect("Character", box);
        ReportPopup.Stretch(character);
        preview = character.gameObject.AddComponent<CharacterImage>();

        note = ReportPopup.NewText("Note", box, 20f, UIPalette.InkSub, TextAlignmentOptions.Center);
        note.rectTransform.anchorMin = Vector2.zero;
        note.rectTransform.anchorMax = new Vector2(1f, 0f);
        note.rectTransform.pivot = new Vector2(0.5f, 0f);
        note.rectTransform.sizeDelta = new Vector2(-32f, 84f);
        note.rectTransform.anchoredPosition = new Vector2(0f, 14f);
        note.enableAutoSizing = true;
        note.fontSizeMin = 14f;
        note.fontSizeMax = 20f;
    }

    // 한 줄: 이름과, 오른쪽에 고를 것들이 들어갈 자리
    private static RectTransform NewRow(RectTransform panel, int index, string label)
    {
        var row = ReportPopup.NewRect("Row" + index, panel);
        row.anchorMin = new Vector2(0f, 1f);
        row.anchorMax = new Vector2(1f, 1f);
        row.pivot = new Vector2(0.5f, 1f);
        row.offsetMin = new Vector2(RowLeft, -index * RowPitch - CellHeight);
        row.offsetMax = new Vector2(0f, -index * RowPitch);

        TMP_Text text = ReportPopup.NewText("Label", row, 26f, UIPalette.Ink, TextAlignmentOptions.MidlineLeft);
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true; // 영어가 길면 줄인다
        text.fontSizeMin = 14f;
        text.fontSizeMax = 26f;
        Place(text.rectTransform, 0f, LabelWidth, CellHeight);
        Loc.Bind(text, label);
        return row;
    }

    private void BuildColorRow(RectTransform row, int[] colors, List<Image> rings, Action<int> pick)
    {
        for (int i = 0; i < colors.Length; i++)
        {
            int index = i; // 눌렀을 때 쓸 번호
            var cell = ReportPopup.NewRect("Color" + i, row);
            Place(cell, LabelWidth + 6f + i * (ColorSize + CellGap), ColorSize, ColorSize);
            Image ring = cell.gameObject.AddComponent<Image>();
            ring.sprite = CircleSprite.Get();
            var button = cell.gameObject.AddComponent<Button>();
            button.targetGraphic = ring;
            button.onClick.AddListener(() => pick(index));

            var inner = ReportPopup.NewRect("Inner", cell);
            ReportPopup.Stretch(inner);
            inner.offsetMin = new Vector2(7f, 7f);
            inner.offsetMax = new Vector2(-7f, -7f);
            Image color = inner.gameObject.AddComponent<Image>();
            color.sprite = CircleSprite.Get();
            color.color = CosmeticArt.ToColor(colors[i]);
            color.raycastTarget = false;
            rings.Add(ring);
        }
    }

    private void BuildItemRow(RectTransform row, params CosmeticSlot[] slots)
    {
        int column = 0;
        foreach (CosmeticItem item in CosmeticCatalog.All)
        {
            if (Array.IndexOf(slots, item.Slot) < 0) continue;

            CosmeticItem picked = item; // 눌렀을 때 쓸 상품
            Button button = ReportPopup.CreateButton(row, item.Id, item.Name, UIPalette.Neutral, UIPalette.Ink, 22f);
            Place((RectTransform)button.transform, LabelWidth + 6f + column * (CellWidth + CellGap), CellWidth, CellHeight);
            button.onClick.AddListener(() => PickItem(picked));

            var icon = ReportPopup.NewRect("Icon", button.transform);
            Place(icon, 10f, 56f, 60f);

            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            label.rectTransform.offsetMin = new Vector2(72f, 4f); // 그림 오른쪽
            label.rectTransform.offsetMax = new Vector2(-8f, -4f);

            items.Add(new ItemCell
            {
                Item = item,
                Background = button.GetComponent<Image>(),
                Label = label,
                Icon = icon.gameObject.AddComponent<CharacterImage>(),
            });
            column++;
        }
    }

    // 부모의 왼쪽 가운데를 기준으로 놓는다
    private static void Place(RectTransform rect, float x, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x, 0f);
    }

    // ───────────── 고르기 ─────────────

    private void PickItem(CosmeticItem item)
    {
        Change(look =>
        {
            switch (item.Slot)
            {
                case CosmeticSlot.Hair: look.Hair = item.Id; break;
                case CosmeticSlot.Top:
                case CosmeticSlot.OnePiece: look.Top = item.Id; break;
                case CosmeticSlot.Bottom: look.Bottom = item.Id; break;
                case CosmeticSlot.Shoes: look.Shoes = item.Id; break;
            }
        });
    }

    // 지금 모습에서 한 가지만 바꾼다. 이 버전이 모르는 옷이 들어 있어도 다른 칸은 그대로 둔다
    private void Change(Action<Loadout> edit)
    {
        if (service == null) return;
        Loadout next = service.Chosen != null ? service.Chosen.Copy() : Loadout.DefaultFor(PreviewSeat);
        edit(next);
        service.Pick(next); // Changed로 다시 그려진다
        preview.Cheer();
    }

    /// <summary>지금 모습에 맞춰 다시 그린다.</summary>
    public void Refresh()
    {
        if (service == null) return;
        Loadout basic = Loadout.DefaultFor(PreviewSeat);
        Loadout look = service.Chosen != null ? service.Chosen.Normalized(basic) : basic;
        Color seat = UIPalette.PlayerColor(PreviewSeat);

        preview.Show(look, seat, 1.7f, 124f);
        Loc.Bind(note, service.Chosen != null ? "옷 색은 게임에서 내 자리 색으로 바뀌어요" : "고르지 않으면 자리마다 다른 기본 모습이에요");

        for (int i = 0; i < skinRings.Count; i++) skinRings[i].color = i == look.Skin ? UIPalette.Mint : UIPalette.Neutral;
        for (int i = 0; i < hairRings.Count; i++) hairRings[i].color = i == look.HairColor ? UIPalette.Mint : UIPalette.Neutral;

        foreach (ItemCell cell in items)
        {
            bool on = cell.Item.Id == look.Hair || cell.Item.Id == look.Top || cell.Item.Id == look.Bottom || cell.Item.Id == look.Shoes;
            cell.Background.color = on ? UIPalette.Mint : UIPalette.Neutral;
            cell.Label.color = on ? Color.white : UIPalette.Ink;
            cell.Icon.ShowItem(cell.Item.Id, look, seat);
        }

        // 원피스는 하의 자리까지 차지한다
        bool dress = CosmeticCatalog.Find(look.Top)?.Slot == CosmeticSlot.OnePiece;
        bottomRow.alpha = dress ? 0.4f : 1f;
        bottomRow.interactable = !dress;
    }
}