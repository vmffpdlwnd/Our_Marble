using UnityEngine;

/// <summary>
/// 코드로 그린 마이크 그림. 음성 버튼(VoicePanel)이 글자 대신 쓴다. 씬이나 이미지 파일을 쓰지 않는다.
/// 흰색으로 그려 두고 Image.color로 물들여 쓴다. 두 가지가 있다: 기본 마이크와, 사선이 그어진 마이크(마이크 꺼짐).
/// 처음 쓸 때 한 번만 만들어 같이 쓴다. (CircleSprite와 같은 방식)
/// </summary>
public static class MicIcon
{
    private const int Size = 128;
    private static Sprite plain;
    private static Sprite slashed;

    /// <summary>slashed가 true면 사선이 그어진 마이크.</summary>
    public static Sprite Get(bool slashed)
    {
        if (slashed) return MicIcon.slashed != null ? MicIcon.slashed : (MicIcon.slashed = Build(true));
        return plain != null ? plain : (plain = Build(false));
    }

    private static Sprite Build(bool withSlash)
    {
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = withSlash ? "MicIconSlashed" : "MicIcon",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };

        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                // 0~1 좌표, 위쪽이 1
                var p = new Vector2((x + 0.5f) / Size, (y + 0.5f) / Size);
                float alpha = Coverage(MicDistance(p));
                if (withSlash)
                {
                    float slash = SegmentDistance(p, new Vector2(0.22f, 0.84f), new Vector2(0.78f, 0.16f));
                    alpha *= 1f - Coverage(slash - 0.075f); // 사선 둘레는 비워서 마이크와 구분한다
                    alpha = Mathf.Max(alpha, Coverage(slash - 0.04f));
                }
                pixels[y * Size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);

        Sprite result = Sprite.Create(texture, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        result.name = texture.name;
        result.hideFlags = HideFlags.DontSave;
        return result;
    }

    // 모양까지의 거리(안쪽이면 음수)를 가장자리 1픽셀 정도 부드러운 투명도로 바꾼다
    private static float Coverage(float distance) => Mathf.Clamp01(0.5f - distance * Size);

    // 마이크 모양: 둥근 몸통 + 아래쪽 U자 받침 + 세로 대 + 가로 바닥
    private static float MicDistance(Vector2 p)
    {
        float body = SegmentDistance(p, new Vector2(0.5f, 0.40f), new Vector2(0.5f, 0.72f)) - 0.15f;

        const float holderRadius = 0.245f, holderThickness = 0.028f;
        var holderCenter = new Vector2(0.5f, 0.47f);
        float holder = Mathf.Abs(Vector2.Distance(p, holderCenter) - holderRadius) - holderThickness;
        if (p.y > holderCenter.y) // U자는 아래 반쪽만. 끝은 둥글게
        {
            float capLeft = Vector2.Distance(p, holderCenter + new Vector2(-holderRadius, 0f)) - holderThickness;
            float capRight = Vector2.Distance(p, holderCenter + new Vector2(holderRadius, 0f)) - holderThickness;
            holder = Mathf.Min(capLeft, capRight);
        }

        float stem = SegmentDistance(p, new Vector2(0.5f, 0.225f), new Vector2(0.5f, 0.16f)) - holderThickness;
        float foot = SegmentDistance(p, new Vector2(0.36f, 0.16f), new Vector2(0.64f, 0.16f)) - holderThickness;
        return Mathf.Min(Mathf.Min(body, holder), Mathf.Min(stem, foot));
    }

    private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        return Vector2.Distance(p, a + ab * t);
    }
}