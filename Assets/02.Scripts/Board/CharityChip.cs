using TMPro;
using UnityEngine;

/// <summary>
/// 기부금 수령 칸의 쌓인 금액 칩 (v1.3.2). 칸 이름 밑에 흰 둥근 배경과 진한 초록 글씨로 "₩100,000"을 보여 준다.
/// 0원이면 숨긴다. BoardController.SetCharityAmount가 금액이 바뀔 때만 부른다.
/// 프리팹을 고치지 않으려고 처음 보여 줄 때 코드로 만든다: 글씨는 칸 이름 글자(TextMeshPro)를 복사하고,
/// 배경은 둥근 그림을 코드로 그려 9칸 나누기(Sliced)로 글씨 크기에 맞춘다.
/// (TextMeshPro의 mark 태그는 글자 위에 덮는 막이라, 흰 배경을 깔면 글씨가 흐려져서 쓰지 않는다)
/// 기부금 수령 칸은 보드 맨 위 모서리(16번)라 바로 아래 앞쪽에 옆 칸 두 개가 겹친다. 칩이 마름모 칸 밖으로 나가지 않게
/// 칩이 보이는 동안 칸 이름을 조금 올리고 칩을 이름 바로 아래에 붙인다. 그리기 순서도 칸의 모든 부분(최대 10)보다 위, 말(100)보다 아래로 둔다.
/// </summary>
public class CharityChip : MonoBehaviour
{
    private static readonly Color TextColor = new Color32(30, 140, 90, 255);   // 진한 초록
    private static readonly Color BackColor = new Color(1f, 1f, 1f, 0.85f);    // 흰 반투명
    private const float FontSize = 2.8f;        // 칸 이름(최대 4.6)보다 작게
    private const float NameLift = 0.15f;       // 칩이 보이는 동안 칸 이름을 올리는 만큼 (월드 단위)
    private const float ChipDrop = 0.3f;        // 칸 이름의 원래 중심에서 칩 중심까지 내리는 만큼 (마름모 칸 안에 들어오게)
    private const float PadX = 0.2f;            // 글씨 좌우 여백
    private const float PadY = 0.05f;           // 글씨 위아래 여백
    private const int BackSortingOrder = 11;    // 칸 이름(10)과 옆 칸 글씨보다 위, 말(100)보다 아래
    private const int TextSortingOrder = 12;

    // 둥근 그림: 64x64에 모서리 반지름 30. 9칸 나누기 테두리 30을 128px = 1단위로 그려서 칩 높이 약 0.47까지 양 끝이 반원이 된다
    private const int SpritePixels = 64;
    private const int CornerRadius = 30;
    private const float SpritePixelsPerUnit = 128f;
    private static Sprite roundedSprite;

    private GameObject root;
    private TMP_Text amountText;
    private SpriteRenderer back;
    private Transform nameTransform;
    private Vector3 nameOrigin; // 칸 이름의 원래 위치. 칩을 숨기면 되돌린다

    /// <summary>칸에 칩을 붙인다. 이미 있으면 그것을 쓴다.</summary>
    public static CharityChip Attach(BoardTile tile)
    {
        var chip = tile.GetComponent<CharityChip>();
        return chip != null ? chip : tile.gameObject.AddComponent<CharityChip>();
    }

    /// <summary>쌓인 금액을 보여 준다. 0 이하면 숨긴다.</summary>
    public void Show(long amount)
    {
        if (amount <= 0)
        {
            if (root != null) root.SetActive(false);
            if (nameTransform != null) nameTransform.localPosition = nameOrigin;
            return;
        }

        if (!Ensure()) return;
        root.SetActive(true);
        nameTransform.localPosition = nameOrigin + Vector3.up * NameLift;
        amountText.text = $"₩{UIPalette.Money(amount)}";

        // 글씨 크기에 맞춰 배경을 늘린다
        amountText.ForceMeshUpdate();
        Vector2 size = amountText.GetRenderedValues(false);
        back.size = new Vector2(size.x + PadX * 2f, size.y + PadY * 2f);
    }

    // 칩 오브젝트를 처음 한 번 만든다. 칸 이름 글자가 없으면 만들지 않는다
    private bool Ensure()
    {
        if (root != null) return true;

        TMP_Text nameText = GetComponentInChildren<TMP_Text>(true);
        if (nameText == null) return false;
        Renderer nameRenderer = nameText.GetComponent<Renderer>();
        nameTransform = nameText.transform;
        nameOrigin = nameTransform.localPosition;

        // 칸 이름과 같은 부모 밑, 이름 바로 아래에 둔다 (모서리 칸이 돌아가 있어도 같이 돈다)
        root = new GameObject("CharityChip");
        root.transform.SetParent(nameTransform.parent, false);
        root.transform.localPosition = nameOrigin + Vector3.down * ChipDrop;
        root.transform.localRotation = nameTransform.localRotation;

        // 글씨: 칸 이름을 복사해 글꼴과 정렬 방식을 그대로 쓴다
        GameObject textObject = Instantiate(nameText.gameObject, root.transform);
        textObject.name = "Amount";
        textObject.transform.localPosition = Vector3.zero;
        textObject.transform.localRotation = Quaternion.identity;
        amountText = textObject.GetComponent<TMP_Text>();
        amountText.enableAutoSizing = false;
        amountText.fontSize = FontSize;
        amountText.fontStyle = FontStyles.Bold;
        amountText.color = TextColor;
        amountText.alignment = TextAlignmentOptions.Center;
        amountText.textWrappingMode = TextWrappingModes.NoWrap;
        amountText.overflowMode = TextOverflowModes.Overflow;
        Renderer amountRenderer = textObject.GetComponent<Renderer>();
        if (amountRenderer != null) amountRenderer.sortingOrder = TextSortingOrder;

        // 배경: 글씨 바로 뒤에 그린다 (칸의 모든 부분과 옆 칸보다는 앞)
        var backObject = new GameObject("Back");
        backObject.transform.SetParent(root.transform, false);
        back = backObject.AddComponent<SpriteRenderer>();
        back.sprite = RoundedSprite();
        back.drawMode = SpriteDrawMode.Sliced;
        back.color = BackColor;
        var tileRenderer = GetComponent<SpriteRenderer>();
        if (tileRenderer != null) back.sharedMaterial = tileRenderer.sharedMaterial; // 칸과 같은 재질 (조명 설정이 같게)
        if (nameRenderer != null) back.sortingLayerID = nameRenderer.sortingLayerID;
        back.sortingOrder = BackSortingOrder;
        return true;
    }

    // 모서리가 둥근 흰 네모를 코드로 그린다. 한 번만 만들어 모든 칩이 같이 쓴다
    private static Sprite RoundedSprite()
    {
        if (roundedSprite != null) return roundedSprite;

        var texture = new Texture2D(SpritePixels, SpritePixels, TextureFormat.RGBA32, false)
        {
            name = "CharityChipRounded",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };

        var pixels = new Color32[SpritePixels * SpritePixels];
        for (int y = 0; y < SpritePixels; y++)
        for (int x = 0; x < SpritePixels; x++)
        {
            // 가장 가까운 모서리 원의 중심까지 거리로 가장자리를 부드럽게 깎는다
            float cx = Mathf.Clamp(x + 0.5f, CornerRadius, SpritePixels - CornerRadius);
            float cy = Mathf.Clamp(y + 0.5f, CornerRadius, SpritePixels - CornerRadius);
            float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
            float alpha = Mathf.Clamp01(CornerRadius + 0.5f - distance);
            pixels[y * SpritePixels + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        var border = new Vector4(CornerRadius, CornerRadius, CornerRadius, CornerRadius);
        roundedSprite = Sprite.Create(texture, new Rect(0, 0, SpritePixels, SpritePixels), new Vector2(0.5f, 0.5f),
                                      SpritePixelsPerUnit, 0, SpriteMeshType.FullRect, border);
        roundedSprite.name = "CharityChipRounded";
        return roundedSprite;
    }
}