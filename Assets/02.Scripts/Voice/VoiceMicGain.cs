#if UNITY_STANDALONE_WIN
using UnityEngine;

/// <summary>
/// Windows에서 보내는 마이크 소리를 키운다 (v1.4.1 2번). 브라우저는 마이크 음량을 알아서 맞추지만 Unity의 마이크는 그대로라 작게 들린다.
/// 말소리의 가장 큰 값이 TargetPeak쯤 되게 키우고, 큰 소리가 들어오면 바로 줄여서 찢어지지 않게 한다.
/// 소리를 보내는 것(WebRTC가 붙이는 필터)보다 먼저 같은 AudioSource의 GameObject에 붙여야 한다. 필터는 붙인 순서대로 돈다.
/// </summary>
public class VoiceMicGain : MonoBehaviour
{
    private const float TargetPeak = 0.5f;    // 키운 뒤 말소리의 가장 큰 값 (1이 최대)
    private const float MaxGain = 12f;        // 가장 많이 키우는 배수
    private const float StartGain = 4f;       // 처음 말하기 전의 배수
    private const float QuietPeak = 0.006f;   // 이보다 작으면 말이 없는 것으로 보고 배수를 올리지 않는다 (주변 잡음을 키우지 않게)
    private const float GainRisePerSecond = 2f; // 배수는 1초에 2배까지만 오른다
    private const float LevelKeepPerSecond = 0.5f; // 기억한 말소리 크기는 1초에 절반으로 줄어든다

    private int sampleRate = 48000;
    private float level;
    private float gain = StartGain;

    private void Awake() => sampleRate = Mathf.Max(1, AudioSettings.outputSampleRate); // 소리 스레드에서는 읽지 않는다

    // 소리 스레드에서 불린다. Unity 오브젝트를 만지지 않는다
    private void OnAudioFilterRead(float[] data, int channels)
    {
        float peak = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            float value = data[i] < 0f ? -data[i] : data[i];
            if (value > peak) peak = value;
        }

        float seconds = (float)data.Length / channels / sampleRate;
        float kept = level * (float)System.Math.Pow(LevelKeepPerSecond, seconds);
        level = peak > kept ? peak : kept;

        float wanted = level > 0f ? System.Math.Min(MaxGain, System.Math.Max(1f, TargetPeak / level)) : gain;
        float next = gain;
        if (wanted < gain) next = wanted; // 커진 소리는 바로 줄인다
        else if (peak >= QuietPeak) next = System.Math.Min(wanted, gain * (float)System.Math.Pow(GainRisePerSecond, seconds));

        // 올릴 때는 천천히 이어 붙여 딱 소리가 나지 않게 하고, 줄일 때는 처음부터 줄인 값을 쓴다
        float from = next < gain ? next : gain;
        for (int i = 0; i < data.Length; i++)
        {
            float value = data[i] * (from + (next - from) * i / data.Length);
            data[i] = value > 1f ? 1f : value < -1f ? -1f : value;
        }
        gain = next;
    }
}
#endif