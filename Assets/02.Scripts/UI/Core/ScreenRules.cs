using System.Collections.Generic;

/// <summary>
/// 화면 설정(v1.4.1 5번)의 판단만 모은 곳. 고를 수 있는 해상도와 UI 크기 단계를 정한다.
/// 화면을 실제로 바꾸는 일은 ScreenSettings가 한다.
///
///   해상도   화면 배치를 16:9로 만들어서 16:9만 고르게 한다. 전체 화면은 모니터 크기까지(모니터 크기 포함),
///            창 모드는 모니터보다 작은 것만. (모니터만 한 창은 제목 줄과 작업 표시줄에 잘린다)
///   UI 크기  크게 키우면 화면 배치가 겹칠 수 있어 세 단계만 둔다.
/// </summary>
public static class ScreenRules
{
    public static readonly float[] ScaleSteps = { 0.9f, 1f, 1.1f };

    private static readonly (int width, int height)[] Standard =
    {
        (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160)
    };

    /// <summary>작은 것부터 늘어놓은 해상도 목록. 적어도 하나는 있다.</summary>
    public static List<(int width, int height)> Resolutions(int monitorWidth, int monitorHeight, bool fullscreen)
    {
        var list = new List<(int width, int height)>();
        foreach (var size in Standard)
        {
            bool fits = fullscreen
                ? size.width <= monitorWidth && size.height <= monitorHeight
                : size.width < monitorWidth && size.height < monitorHeight;
            if (fits) list.Add(size);
        }

        // 16:9가 아닌 모니터(1920x1200, 2560x1080 등)도 전체 화면에서는 원래 크기를 고를 수 있어야 한다
        if (fullscreen && !list.Contains((monitorWidth, monitorHeight))) list.Add((monitorWidth, monitorHeight));
        if (list.Count == 0) list.Add(Standard[0]); // 아주 작은 모니터
        return list;
    }

    /// <summary>지금 가로 크기를 넘지 않는 것 가운데 가장 큰 칸. 다 크면 첫 칸.</summary>
    public static int NearestIndex(List<(int width, int height)> list, int width)
    {
        int index = 0;
        for (int i = 0; i < list.Count; i++)
            if (list[i].width <= width) index = i;
        return index;
    }

    /// <summary>저장된 값에 가장 가까운 UI 크기 단계.</summary>
    public static int ScaleIndex(float scale)
    {
        int best = 0;
        for (int i = 1; i < ScaleSteps.Length; i++)
            if (System.Math.Abs(ScaleSteps[i] - scale) < System.Math.Abs(ScaleSteps[best] - scale)) best = i;
        return best;
    }
}