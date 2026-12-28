using System.Collections.Generic;

/// <summary>꾸미기 상품이 차지하는 칸.</summary>
public enum CosmeticSlot
{
    Hair,
    Top,
    Bottom,
    OnePiece, // 상의와 하의 칸을 둘 다 차지한다 (고른 모습에서는 상의 자리에 담는다)
    Shoes,
}

/// <summary>꾸미기 상품 하나.</summary>
public sealed class CosmeticItem
{
    public readonly string Id;     // 그림 파일 이름과 같다. 계정에 저장되므로 바꾸지 않는다
    public readonly string Name;   // 번역표의 키
    public readonly CosmeticSlot Slot;

    public CosmeticItem(string id, string name, CosmeticSlot slot)
    {
        Id = id;
        Name = name;
        Slot = slot;
    }
}

/// <summary>
/// 캐릭터 꾸미기 상품 목록과 색 (v1.4.2 5번). 여기에 한 줄을 더하면 상품이 는다. 지금은 무료 기본 10개다.
/// 그림은 CosmeticArt가 StreamingAssets/Cosmetics에서 읽는다. 목록에 없는 상품(새 버전의 옷)은 기본 옷으로 보인다(Loadout).
/// Unity 기능을 쓰지 않는 클래스다.
/// </summary>
public static class CosmeticCatalog
{
    public static readonly CosmeticItem[] All =
    {
        new CosmeticItem("hair_bob", "단발", CosmeticSlot.Hair),
        new CosmeticItem("hair_short", "짧은 머리", CosmeticSlot.Hair),
        new CosmeticItem("hair_pony", "포니테일", CosmeticSlot.Hair),
        new CosmeticItem("top_tee_short", "반팔 티셔츠", CosmeticSlot.Top),
        new CosmeticItem("top_tee_long", "긴팔 티셔츠", CosmeticSlot.Top),
        new CosmeticItem("dress_basic", "원피스", CosmeticSlot.OnePiece),
        new CosmeticItem("bottom_shorts", "반바지", CosmeticSlot.Bottom),
        new CosmeticItem("bottom_long", "긴바지", CosmeticSlot.Bottom),
        new CosmeticItem("shoes_sneaker", "운동화", CosmeticSlot.Shoes),
        new CosmeticItem("shoes_mary", "구두", CosmeticSlot.Shoes),
    };

    /// <summary>고를 수 있는 피부색 (0xRRGGBB). 번호가 저장되므로 순서를 바꾸지 않고 뒤에 더한다.</summary>
    public static readonly int[] SkinColors = { 0xFFE3CF, 0xF3C9A6, 0xD9A27A, 0xA8714E };

    /// <summary>고를 수 있는 머리 색 (0xRRGGBB). 번호가 저장되므로 순서를 바꾸지 않고 뒤에 더한다.</summary>
    public static readonly int[] HairColors = { 0x6B4A35, 0x3B3442, 0xE6B65C, 0xC0643F, 0x8A8FA8 };

    private static Dictionary<string, CosmeticItem> byId;

    /// <summary>상품을 찾는다. 모르는 상품이면 null</summary>
    public static CosmeticItem Find(string id)
    {
        if (byId == null)
        {
            byId = new Dictionary<string, CosmeticItem>();
            foreach (CosmeticItem item in All) byId[item.Id] = item;
        }
        return id != null && byId.TryGetValue(id, out CosmeticItem found) ? found : null;
    }
}