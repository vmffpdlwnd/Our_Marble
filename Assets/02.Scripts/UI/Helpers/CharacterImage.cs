using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// UI 안에 캐릭터를 그린다 (v1.4.2 5번). 판 위의 말(Board/PawnLayers)과 같은 그림을 Image로 겹쳐 그리고, 앞을 보고 서 있는 동작을 되풀이한다.
/// ShowItem은 상품 하나만 칸에 꽉 차게 그린다. (고르기 버튼의 그림)
/// 그림을 아직 받지 못했으면 비워 두고, 받으면 저절로 나타난다.
/// </summary>
public class CharacterImage : MonoBehaviour
{
    private const int Columns = 8;         // 그림 한 줄의 칸 수 (CosmeticSheet)
    private const int FrameCount = 6;      // 서기와 기쁨의 프레임 수
    private const int IdleRow = 0;         // 앞을 보고 서기
    private const int CheerRow = 4;        // 앞을 보고 기뻐하기
    private const float IdleSeconds = 1.2f;
    private const float CheerSeconds = 0.72f;

    private struct Layer
    {
        public Image Image;
        public Sprite[] Frames;
    }

    private readonly List<Image> pool = new List<Image>();
    private readonly List<Layer> layers = new List<Layer>();
    private Loadout look;
    private List<string> ids;  // 그릴 상품들
    private Color seatColor;
    private bool single;       // 상품 하나만 그린다
    private bool built;
    private float scale = 1f;
    private Vector2 foot;      // 칸의 왼쪽 아래에서 발밑까지
    private float elapsed;
    private bool cheering;
    private int shownCell = -1;

    /// <summary>고른 모습 전체를 그린다. footY는 칸 아래에서 발밑까지의 높이다.</summary>
    public void Show(Loadout loadout, Color seat, float size, float footY)
    {
        single = false;
        scale = size;
        foot = new Vector2(((RectTransform)transform).rect.width * 0.5f, footY);
        Set(loadout, seat, loadout.WornItems());
    }

    /// <summary>상품 하나만 그린다. 머리 색은 loadout을 따른다.</summary>
    public void ShowItem(string id, Loadout loadout, Color seat)
    {
        single = true;
        Set(loadout, seat, new List<string> { id });
    }

    /// <summary>한 번 기뻐한다. (옷을 골랐을 때)</summary>
    public void Cheer()
    {
        cheering = true;
        elapsed = 0f;
    }

    private void Set(Loadout loadout, Color seat, List<string> items)
    {
        look = loadout;
        seatColor = seat;
        ids = items;
        built = false;
        CosmeticArt.Request(ids);
        TryBuild();
    }

    private void Update()
    {
        if (!built) TryBuild();
        if (!built || single) return;

        elapsed += Time.unscaledDeltaTime;
        float duration = cheering ? CheerSeconds : IdleSeconds;
        if (elapsed >= duration)
        {
            cheering = false;
            duration = IdleSeconds;
            elapsed %= duration;
        }
        ShowCell((cheering ? CheerRow : IdleRow) * Columns + Mathf.Min(FrameCount - 1, Mathf.FloorToInt(elapsed / duration * FrameCount)));
    }

    // 그림이 모두 준비됐으면 층을 만든다. 준비되기 전에는 전에 그리던 모습을 그대로 둔다
    private void TryBuild()
    {
        if (ids == null || !CosmeticArt.IsReady(ids)) return;

        var sheets = new List<CosmeticSheet>();
        if (!single) sheets.AddRange(CosmeticArt.Get(CosmeticArt.CommonId));
        foreach (string id in ids) sheets.AddRange(CosmeticArt.Get(id));
        sheets.Sort((a, b) => a.Order.CompareTo(b.Order)); // UI는 나중에 있는 것이 앞에 그려진다

        layers.Clear();
        foreach (CosmeticSheet sheet in sheets)
        {
            Image image = ImageAt(layers.Count);
            image.color = CosmeticArt.ColorOf(sheet.Tint, look, seatColor);
            layers.Add(new Layer { Image = image, Frames = sheet.Frames });
        }
        for (int i = layers.Count; i < pool.Count; i++) pool[i].enabled = false;

        if (single) Fit();
        built = true;
        shownCell = -1;
        ShowCell(IdleRow * Columns);
    }

    // 상품 하나의 그림이 칸에 꽉 차게 크기와 자리를 정한다
    private void Fit()
    {
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        foreach (Layer layer in layers)
        {
            Sprite sprite = layer.Frames[IdleRow * Columns];
            if (sprite == null) continue;
            min = Vector2.Min(min, -sprite.pivot);
            max = Vector2.Max(max, sprite.rect.size - sprite.pivot);
        }
        if (max.x <= min.x || max.y <= min.y) return;

        Vector2 box = ((RectTransform)transform).rect.size;
        scale = Mathf.Min(box.x / (max.x - min.x), box.y / (max.y - min.y));
        foot = box * 0.5f - (min + max) * 0.5f * scale;
    }

    // 모든 층에 같은 칸을 보여 준다. 조각마다 크기가 달라서 발밑(피벗)을 기준으로 놓는다
    private void ShowCell(int cell)
    {
        if (cell == shownCell) return;
        shownCell = cell;
        foreach (Layer layer in layers)
        {
            Sprite sprite = layer.Frames[cell];
            layer.Image.enabled = sprite != null;
            if (sprite == null) continue;

            layer.Image.sprite = sprite;
            Vector2 size = sprite.rect.size;
            RectTransform rect = layer.Image.rectTransform;
            rect.pivot = new Vector2(sprite.pivot.x / size.x, sprite.pivot.y / size.y);
            rect.sizeDelta = size * scale;
            rect.anchoredPosition = foot;
        }
    }

    private Image ImageAt(int index)
    {
        if (index < pool.Count) return pool[index];

        var go = new GameObject("Layer" + index, typeof(RectTransform));
        go.layer = gameObject.layer;
        go.transform.SetParent(transform, false);
        var image = go.AddComponent<Image>();
        image.raycastTarget = false;
        image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.zero;
        pool.Add(image);
        return image;
    }
}