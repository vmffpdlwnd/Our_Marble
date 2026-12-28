using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 말을 부위별 그림으로 겹쳐 그린다 (v1.4.2 5번). 말의 Visual 아래에 층마다 SpriteRenderer를 만들고, 모두 같은 칸을 보여 준다.
/// 지금 동작과 방향, 프레임은 PlayerPawn이 정한다. 왼쪽을 보는 방향(sw, nw)은 오른쪽 그림을 뒤집는다.
/// </summary>
public class PawnLayers
{
    private const int Columns = 8; // 한 줄의 칸 수

    private struct Layer
    {
        public SpriteRenderer Renderer;
        public Sprite[] Frames;
    }

    private readonly SpriteRenderer source; // 프리팹의 원래 그림. 재질과 정렬 층을 따라 쓴다
    private readonly List<SpriteRenderer> pool = new List<SpriteRenderer>();
    private readonly List<Layer> layers = new List<Layer>();

    public PawnLayers(SpriteRenderer source)
    {
        this.source = source;
    }

    /// <summary>고른 모습대로 층을 만든다. 그림이 모두 준비된 뒤에 부른다. (CosmeticArt.IsReady)</summary>
    public void Build(Loadout loadout, Color seatColor)
    {
        layers.Clear();
        Color hair = ToColor(CosmeticCatalog.HairColors[loadout.HairColor]);
        Color skin = ToColor(CosmeticCatalog.SkinColors[loadout.Skin]);

        var ids = new List<string> { CosmeticArt.CommonId };
        ids.AddRange(loadout.WornItems());
        foreach (string id in ids)
        {
            CosmeticSheet[] sheets = CosmeticArt.Get(id);
            if (sheets == null) continue;
            foreach (CosmeticSheet sheet in sheets)
            {
                SpriteRenderer renderer = Renderer(layers.Count);
                renderer.sortingOrder = source.sortingOrder + sheet.Order; // 말의 SortingGroup 안에서만 비교된다
                renderer.color = sheet.Tint == CosmeticTint.Seat ? seatColor
                    : sheet.Tint == CosmeticTint.Hair ? hair
                    : sheet.Tint == CosmeticTint.Skin ? skin : Color.white;
                layers.Add(new Layer { Renderer = renderer, Frames = sheet.Frames });
            }
        }
        for (int i = 0; i < pool.Count; i++) pool[i].gameObject.SetActive(i < layers.Count);
    }

    /// <summary>모든 층을 끈다.</summary>
    public void Hide()
    {
        layers.Clear();
        foreach (SpriteRenderer renderer in pool) renderer.gameObject.SetActive(false);
    }

    /// <summary>모든 층에 같은 칸을 보여 준다.</summary>
    public void Show(PlayerPawnAnimation animation, PlayerPawnDirection direction, int frame)
    {
        bool back = direction == PlayerPawnDirection.NorthEast || direction == PlayerPawnDirection.NorthWest;
        bool flip = direction == PlayerPawnDirection.SouthWest || direction == PlayerPawnDirection.NorthWest;
        int cell = ((int)animation * 2 + (back ? 1 : 0)) * Columns + frame;
        foreach (Layer layer in layers)
        {
            layer.Renderer.sprite = cell < layer.Frames.Length ? layer.Frames[cell] : null; // 이 동작에 없는 층은 비운다
            layer.Renderer.flipX = flip; // 피벗(발밑)을 기준으로 뒤집힌다
        }
    }

    private SpriteRenderer Renderer(int index)
    {
        if (index < pool.Count) return pool[index];

        var go = new GameObject("Layer" + index);
        go.layer = source.gameObject.layer;
        go.transform.SetParent(source.transform, false);
        var renderer = go.AddComponent<SpriteRenderer>();
        renderer.sharedMaterial = source.sharedMaterial;
        renderer.sortingLayerID = source.sortingLayerID;
        pool.Add(renderer);
        return renderer;
    }

    private static Color ToColor(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
}