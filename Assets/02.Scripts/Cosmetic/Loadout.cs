using System.Collections.Generic;

/// <summary>
/// 캐릭터의 고른 모습 (v1.4.2 5번): 피부색, 머리 색, 머리, 상의, 하의, 신발.
/// 원피스는 상의 자리(Top)에 담고, 그동안 하의는 그리지 않는다. (하의 값은 남겨 둬서 상의로 돌아오면 다시 입는다)
/// 모르는 상품이나 칸이 맞지 않는 상품은 Normalized에서 기본 옷으로 바꾼다. (새 버전의 옷을 옛 버전에서 봐도 깨지지 않게)
/// Unity 기능을 쓰지 않는 클래스다.
/// </summary>
public sealed class Loadout
{
    public int Skin;      // CosmeticCatalog.SkinColors의 번호
    public int HairColor; // CosmeticCatalog.HairColors의 번호
    public string Hair;
    public string Top;    // 상의나 원피스
    public string Bottom;
    public string Shoes;

    // 고르지 않은 사람과 봇의 모습. 자리마다 달라서 옷 색을 못 봐도 구별된다
    private static readonly Loadout[] Defaults =
    {
        new Loadout { HairColor = 0, Hair = "hair_bob", Top = "dress_basic", Bottom = "bottom_shorts", Shoes = "shoes_mary" },
        new Loadout { HairColor = 1, Hair = "hair_short", Top = "top_tee_short", Bottom = "bottom_long", Shoes = "shoes_sneaker" },
        new Loadout { HairColor = 3, Hair = "hair_pony", Top = "top_tee_short", Bottom = "bottom_shorts", Shoes = "shoes_sneaker" },
        new Loadout { HairColor = 2, Hair = "hair_short", Top = "top_tee_long", Bottom = "bottom_long", Shoes = "shoes_sneaker" },
    };

    /// <summary>자리 번호(0부터)의 기본 모습.</summary>
    public static Loadout DefaultFor(int slotIndex)
    {
        int index = slotIndex % Defaults.Length;
        return Defaults[index < 0 ? 0 : index].Copy();
    }

    public Loadout Copy() => (Loadout)MemberwiseClone();

    /// <summary>모르는 값을 기본 모습(fallback)의 값으로 바꾼 새 모습.</summary>
    public Loadout Normalized(Loadout fallback)
    {
        return new Loadout
        {
            Skin = Skin >= 0 && Skin < CosmeticCatalog.SkinColors.Length ? Skin : fallback.Skin,
            HairColor = HairColor >= 0 && HairColor < CosmeticCatalog.HairColors.Length ? HairColor : fallback.HairColor,
            Hair = Fits(Hair, CosmeticSlot.Hair) ? Hair : fallback.Hair,
            Top = Fits(Top, CosmeticSlot.Top) || Fits(Top, CosmeticSlot.OnePiece) ? Top : fallback.Top,
            Bottom = Fits(Bottom, CosmeticSlot.Bottom) ? Bottom : fallback.Bottom,
            Shoes = Fits(Shoes, CosmeticSlot.Shoes) ? Shoes : fallback.Shoes,
        };
    }

    /// <summary>그려야 하는 상품들. 원피스를 입었으면 하의는 빠진다.</summary>
    public List<string> WornItems()
    {
        var items = new List<string> { Hair, Top, Shoes };
        if (!Fits(Top, CosmeticSlot.OnePiece)) items.Add(Bottom);
        return items;
    }

    private static bool Fits(string id, CosmeticSlot slot)
    {
        CosmeticItem item = CosmeticCatalog.Find(id);
        return item != null && item.Slot == slot;
    }
}