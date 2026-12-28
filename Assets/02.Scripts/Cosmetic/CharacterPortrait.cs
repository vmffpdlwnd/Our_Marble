using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 꾸민 캐릭터의 프로필 그림 (v1.4.2 5번). 판 위의 말과 같은 모습의 상반신을 한 장으로 합쳐 Sprite로 준다.
/// 바로 돌려주고, 그림을 아직 받지 못했으면 바탕색만 있다가 받은 뒤에 같은 Sprite 안이 채워진다. 그래서 화면은 다시 그릴 필요가 없다.
/// 봇은 쓰지 않는다. 봇은 로봇 그림(PortraitLibrary.Bot)이다.
/// </summary>
public static class CharacterPortrait
{
    public const int ArtSize = 512;       // 조각 그림의 칸 크기
    // 얼굴이 크게 보이게 512x512 칸에서 이 부분만 쓴다. (왼쪽 아래 기준)
    private const int Size = 384;
    private const int CropLeft = 64;
    private const int CropBottom = 72;
    private const int MaxCached = 16;     // 만들어 둔 그림이 이보다 많으면 오래 안 쓴 것부터 지운다

    private sealed class Entry
    {
        public string Key;
        public Loadout Look;
        public int Seat;
        public List<string> Ids;
        public Texture2D Texture;
        public Sprite Sprite;
        public bool Painted;
    }

    private static readonly List<Entry> entries = new List<Entry>(); // 최근에 쓴 것이 뒤
    private static bool listening;

    /// <summary>이 모습의 프로필 그림. look이 없으면(고르지 않은 사람) 자리의 기본 모습이다. 옷과 바탕은 자리 색이다.</summary>
    public static Sprite For(Loadout look, int seat)
    {
        if (seat < 0) seat = 0;
        Loadout basic = Loadout.DefaultFor(seat);
        look = look != null ? look.Normalized(basic) : basic;
        List<string> ids = look.WornItems();
        string key = $"{seat}/{look.Skin}/{look.HairColor}/{string.Join("/", ids)}";

        Entry entry = entries.Find(e => e.Key == key);
        if (entry != null && entry.Sprite != null)
        {
            entries.Remove(entry);
        }
        else
        {
            if (entry != null) entries.Remove(entry);
            entry = NewEntry(key, look, seat, ids);
        }
        entries.Add(entry);

        if (!entry.Painted)
        {
            if (!listening) { listening = true; CosmeticArt.PortraitLoaded += PaintWaiting; }
            CosmeticArt.RequestPortraits(ids);
            TryPaint(entry);
        }
        return entry.Sprite;
    }

    private static Entry NewEntry(string key, Loadout look, int seat, List<string> ids)
    {
        while (entries.Count >= MaxCached)
        {
            Object.Destroy(entries[0].Sprite);
            Object.Destroy(entries[0].Texture);
            entries.RemoveAt(0);
        }

        // 작게 보일 때 자글거리지 않게 밉맵을 만든다
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true)
        {
            name = "CharacterPortrait",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            hideFlags = HideFlags.DontSave,
        };
        var blank = new Color32[Size * Size];
        Color32 background = UIPalette.PlayerLightColor(seat);
        for (int i = 0; i < blank.Length; i++) blank[i] = background;
        texture.SetPixels32(blank);
        texture.Apply(true);

        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.DontSave;
        return new Entry { Key = key, Look = look, Seat = seat, Ids = ids, Texture = texture, Sprite = sprite };
    }

    private static void PaintWaiting()
    {
        foreach (Entry entry in entries) if (!entry.Painted) TryPaint(entry);
    }

    private static void TryPaint(Entry entry)
    {
        if (entry.Texture == null || !CosmeticArt.IsPortraitReady(entry.Ids)) return;

        var pieces = new List<PortraitPiece>(CosmeticArt.GetPortrait(CosmeticArt.CommonId));
        foreach (string id in entry.Ids) pieces.AddRange(CosmeticArt.GetPortrait(id));
        pieces.Sort((a, b) => a.Order.CompareTo(b.Order));

        var tints = new Color32[pieces.Count];
        for (int i = 0; i < tints.Length; i++) tints[i] = CosmeticArt.ColorOf(pieces[i].Tint, entry.Look, UIPalette.PlayerColor(entry.Seat));

        entry.Texture.SetPixels32(Paint(pieces, tints, UIPalette.PlayerLightColor(entry.Seat)));
        entry.Texture.Apply(true, true); // 다 그렸으니 복사본은 버린다
        entry.Painted = true;
    }

    /// <summary>바탕색 위에 조각들을 뒤에서부터 겹친다. 줄은 아래에서 위로 간다. (Unity 텍스처와 같다)</summary>
    public static Color32[] Paint(List<PortraitPiece> pieces, Color32[] tints, Color32 background)
    {
        var canvas = new Color32[Size * Size];
        for (int i = 0; i < canvas.Length; i++) canvas[i] = background;

        for (int p = 0; p < pieces.Count; p++)
        {
            PortraitPiece piece = pieces[p];
            Color32 tint = tints[p];
            int left = piece.Left - CropLeft, bottom = piece.Bottom - CropBottom; // 보이는 부분 안에서의 자리
            int xFrom = Mathf.Max(0, -left), xTo = Mathf.Min(piece.Width, Size - left);
            int yFrom = Mathf.Max(0, -bottom), yTo = Mathf.Min(piece.Height, Size - bottom);
            for (int y = yFrom; y < yTo; y++)
            {
                int from = y * piece.Width + xFrom;
                int to = (bottom + y) * Size + left + xFrom;
                for (int x = xFrom; x < xTo; x++, from++, to++)
                {
                    Color32 source = piece.Pixels[from];
                    int a = source.a;
                    if (a == 0) continue;
                    Color32 under = canvas[to];
                    int rest = 255 - a;
                    under.r = (byte)((source.r * tint.r / 255 * a + under.r * rest) / 255);
                    under.g = (byte)((source.g * tint.g / 255 * a + under.g * rest) / 255);
                    under.b = (byte)((source.b * tint.b / 255 * a + under.b * rest) / 255);
                    canvas[to] = under;
                }
            }
        }
        return canvas;
    }
}