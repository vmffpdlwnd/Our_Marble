using UnityEngine;

/// <summary>
/// 코드로 그린 동그라미 그림. 채팅 버튼의 새 글 점(Dot)처럼, 씬에서 그림을 연결하지 않고도 둥근 점이 필요할 때 쓴다.
/// 처음 쓸 때 한 번만 만들어 두고 같이 쓴다. 가장자리는 1픽셀 정도 부드럽게 해서 작게 그려도 각지지 않는다.
/// </summary>
public static class CircleSprite
{
    private const int Size = 64;
    private static Sprite sprite;

    public static Sprite Get()
    {
        if (sprite != null) return sprite;

        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = "CircleSprite",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };

        float radius = Size * 0.5f;
        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float dx = x + 0.5f - radius;
                float dy = y + 0.5f - radius;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius - distance); // 가장자리 1픽셀은 반투명
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = "CircleSprite";
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }
}