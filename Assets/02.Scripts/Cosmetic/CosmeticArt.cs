using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>무엇의 색을 곱하는지. 옷은 자리 색, 머리는 고른 머리 색, 몸은 고른 피부색이다.</summary>
public enum CosmeticTint
{
    None,
    Seat,
    Hair,
    Skin,
}

/// <summary>한 상품의 그림 한 층. 칸 번호는 줄 x 8 + 프레임이다. (줄: 서기, 뛰기, 기쁨, 슬픔마다 앞과 뒤)</summary>
public sealed class CosmeticSheet
{
    public int Order;          // 겹치는 순서. 작을수록 뒤
    public CosmeticTint Tint;
    public Sprite[] Frames;    // 빈 칸은 null
}

/// <summary>프로필 그림의 한 조각. 자리는 512x512 칸의 왼쪽 아래 기준이고, 픽셀 줄은 아래에서 위로 간다. (CharacterPortrait가 합친다)</summary>
public sealed class PortraitPiece
{
    public int Order;
    public CosmeticTint Tint;
    public int Left, Bottom, Width, Height;
    public Color32[] Pixels;
}

/// <summary>
/// 꾸미기 그림을 불러오는 곳 (v1.4.2 5번). 불러오는 코드는 여기에만 둔다. (방식을 바꾸게 되면 이 파일만 고친다)
/// 그림은 StreamingAssets/Cosmetics/상품 이름.png이고, 자르는 자리는 같은 폴더의 index.json에 있다. 프로필 그림의 조각은 Portraits 폴더에 있다.
/// 처음 화면이 뜨기 전에 받는 파일에 들어가지 않게 StreamingAssets에 두고, 로비에 처음 들어올 때 받는다. (배경음과 같은 방식)
/// 받지 못해도 게임은 그대로 한다. 말은 옛 그림으로 보이고, 다음에 다시 부를 때 한 번 더 받아 본다.
/// </summary>
public class CosmeticArt : MonoBehaviour
{
    /// <summary>항상 그리는 것 (그림자, 몸, 머리, 얼굴, 팔, 먼지)</summary>
    public const string CommonId = "common";

    private const string Folder = "Cosmetics";
    private const float PixelsPerUnit = 100f;
    private static readonly Vector2 Foot = new Vector2(120f, 260f); // 240x288 칸 안에서 발밑 (왼쪽 위 기준)

    private static CosmeticArt instance;
    private readonly Dictionary<string, CosmeticSheet[]> loaded = new Dictionary<string, CosmeticSheet[]>();
    private readonly HashSet<string> wanted = new HashSet<string>(); // 받을 것 (받는 중인 것 포함)
    private readonly Dictionary<string, PortraitPiece[]> portraits = new Dictionary<string, PortraitPiece[]>();
    private readonly HashSet<string> wantedPortraits = new HashSet<string>();
    private JObject index;
    private bool running;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        var go = new GameObject(nameof(CosmeticArt));
        DontDestroyOnLoad(go);
        instance = go.AddComponent<CosmeticArt>();
    }

    private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;
    private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

    // 게임이 시작될 때 말이 바뀌어 보이지 않게, 로비에서 미리 받아 둔다
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "LobbyScene") return;
        var ids = new List<string>();
        foreach (CosmeticItem item in CosmeticCatalog.All) ids.Add(item.Id);
        Request(ids);
    }

    /// <summary>상품들의 그림을 받기 시작한다. 이미 받았거나 받는 중이면 아무것도 하지 않는다. 항상 그리는 것도 같이 받는다.</summary>
    public static void Request(IEnumerable<string> ids)
    {
        if (instance == null) Create();
        instance.Want(CommonId);
        foreach (string id in ids) instance.Want(id);
        if (!instance.running && instance.wanted.Count > 0) instance.StartCoroutine(instance.LoadWanted());
    }

    /// <summary>상품들의 그림이 모두 준비됐는지. (항상 그리는 것 포함)</summary>
    public static bool IsReady(IEnumerable<string> ids)
    {
        if (instance == null || !instance.loaded.ContainsKey(CommonId)) return false;
        foreach (string id in ids) if (!instance.loaded.ContainsKey(id)) return false;
        return true;
    }

    /// <summary>상품의 그림 층들. 아직 받지 못했으면 null</summary>
    public static CosmeticSheet[] Get(string id) =>
        instance != null && instance.loaded.TryGetValue(id, out CosmeticSheet[] sheets) ? sheets : null;

    // ───────────── 프로필 그림의 조각 ─────────────

    /// <summary>프로필 그림의 조각을 하나 받을 때마다 불린다.</summary>
    public static event Action PortraitLoaded;

    /// <summary>상품들의 프로필 조각을 받기 시작한다. 이미 받았거나 받는 중이면 아무것도 하지 않는다.</summary>
    public static void RequestPortraits(IEnumerable<string> ids)
    {
        if (instance == null) Create();
        if (!instance.portraits.ContainsKey(CommonId)) instance.wantedPortraits.Add(CommonId);
        foreach (string id in ids) if (!instance.portraits.ContainsKey(id)) instance.wantedPortraits.Add(id);
        if (!instance.running && instance.wantedPortraits.Count > 0) instance.StartCoroutine(instance.LoadWanted());
    }

    /// <summary>상품들의 프로필 조각이 모두 준비됐는지. (항상 그리는 것 포함)</summary>
    public static bool IsPortraitReady(IEnumerable<string> ids)
    {
        if (instance == null || !instance.portraits.ContainsKey(CommonId)) return false;
        foreach (string id in ids) if (!instance.portraits.ContainsKey(id)) return false;
        return true;
    }

    /// <summary>상품의 프로필 조각들. 상반신에 안 보이는 상품(신발)은 비어 있다. 준비된 뒤에 부른다.</summary>
    public static PortraitPiece[] GetPortrait(string id) => instance.portraits[id];

    /// <summary>층에 곱할 색.</summary>
    public static Color ColorOf(CosmeticTint tint, Loadout look, Color seatColor)
    {
        switch (tint)
        {
            case CosmeticTint.Seat: return seatColor;
            case CosmeticTint.Hair: return ToColor(CosmeticCatalog.HairColors[look.HairColor]);
            case CosmeticTint.Skin: return ToColor(CosmeticCatalog.SkinColors[look.Skin]);
            default: return Color.white;
        }
    }

    /// <summary>0xRRGGBB를 색으로 바꾼다.</summary>
    public static Color ToColor(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    private void Want(string id)
    {
        if (!string.IsNullOrEmpty(id) && !loaded.ContainsKey(id)) wanted.Add(id);
    }

    // ───────────── 받기 ─────────────

    // 하나씩 차례로 받는다. 받는 사이에 더 부르면 이어서 받는다. 못 받은 것은 빼서, 다음에 부를 때 다시 받는다
    private IEnumerator LoadWanted()
    {
        running = true;
        if (index == null) yield return LoadIndex();
        if (index == null)
        {
            wanted.Clear();
            wantedPortraits.Clear();
        }

        while (wanted.Count > 0 || wantedPortraits.Count > 0)
        {
            // 프로필 그림은 로비에 바로 보여서 먼저 받는다
            if (wantedPortraits.Count > 0)
            {
                string portrait = First(wantedPortraits);
                if (index["portraits"]?[portrait] is JObject art) yield return LoadPortrait(portrait, art);
                else portraits[portrait] = new PortraitPiece[0]; // 신발처럼 상반신에 안 보이는 상품
                wantedPortraits.Remove(portrait);
                if (portraits.ContainsKey(portrait)) PortraitLoaded?.Invoke();
                continue;
            }

            string id = First(wanted);
            if (index["items"]?[id] is JObject item) yield return LoadItem(id, item);
            else Debug.LogWarning($"[CosmeticArt] index.json에 {id}이(가) 없습니다");
            wanted.Remove(id);
        }
        running = false;
    }

    private static string First(HashSet<string> set)
    {
        foreach (string id in set) return id;
        return null;
    }

    private IEnumerator LoadIndex()
    {
        using (UnityWebRequest request = UnityWebRequest.Get(Url("index.json")))
        {
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("[CosmeticArt] 꾸미기 그림 목록을 받지 못했습니다: " + request.error);
                yield break;
            }
            try { index = JObject.Parse(request.downloadHandler.text); }
            catch (Exception e) { Debug.LogWarning("[CosmeticArt] 꾸미기 그림 목록을 읽지 못했습니다: " + e.Message); }
        }
    }

    private IEnumerator LoadItem(string id, JObject item)
    {
        // nonReadable: 그래픽 메모리에만 두고 복사본을 남기지 않는다
        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(Url(id + ".png"), true))
        {
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[CosmeticArt] 꾸미기 그림 {id}을(를) 받지 못했습니다: {request.error}");
                yield break;
            }
            try
            {
                Texture2D texture = DownloadHandlerTexture.GetContent(request);
                texture.name = id;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Bilinear;
                loaded[id] = Cut(texture, (JArray)item["sheets"]);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CosmeticArt] 꾸미기 그림 {id}을(를) 자르지 못했습니다: {e.Message}");
            }
        }
    }

    // 프로필 조각은 겹쳐서 한 장으로 만들어야 해서 픽셀을 읽어 둔다
    private IEnumerator LoadPortrait(string id, JObject item)
    {
        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(Url($"Portraits/{id}.png"), false))
        {
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[CosmeticArt] 프로필 그림 {id}을(를) 받지 못했습니다: {request.error}");
                yield break;
            }
            try
            {
                Texture2D texture = DownloadHandlerTexture.GetContent(request);
                portraits[id] = CutPortrait(texture.GetPixels32(), texture.width, texture.height, (JArray)item["sheets"]);
                Destroy(texture);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[CosmeticArt] 프로필 그림 {id}을(를) 자르지 못했습니다: {e.Message}");
            }
        }
    }

    // 웹은 게임과 같은 곳의 주소, Windows와 에디터는 설치 폴더의 파일
    private static string Url(string file)
    {
        string path = $"{Application.streamingAssetsPath}/{Folder}/{file}";
        return path.Contains("://") ? path : new Uri(path).AbsoluteUri;
    }

    // ───────────── 자르기 ─────────────

    // 칸 하나는 [x, y, w, h, ox, oy]: 그림 안의 사각형(왼쪽 위 기준)과, 원래 240x288 칸에서 있던 자리.
    // 피벗을 발밑에 맞추므로 잘라 낸 조각들을 같은 자리에 겹치면 원래 그림이 된다
    private static CosmeticSheet[] Cut(Texture2D texture, JArray sheets)
    {
        var made = new Dictionary<string, Sprite>(); // 같은 조각을 여러 칸이 같이 쓴다
        var result = new CosmeticSheet[sheets.Count];
        for (int s = 0; s < sheets.Count; s++)
        {
            var frames = (JArray)sheets[s]["frames"];
            var sprites = new Sprite[frames.Count];
            for (int i = 0; i < frames.Count; i++)
            {
                if (!(frames[i] is JArray cell)) continue;
                string key = cell.ToString(Newtonsoft.Json.Formatting.None);
                if (!made.TryGetValue(key, out Sprite sprite))
                {
                    float x = (float)cell[0], y = (float)cell[1], w = (float)cell[2], h = (float)cell[3], ox = (float)cell[4], oy = (float)cell[5];
                    var rect = new Rect(x, texture.height - y - h, w, h);
                    var pivot = new Vector2((Foot.x - ox) / w, (oy + h - Foot.y) / h); // 0~1 밖이어도 된다
                    sprite = Sprite.Create(texture, rect, pivot, PixelsPerUnit, 0, SpriteMeshType.FullRect);
                    made[key] = sprite;
                }
                sprites[i] = sprite;
            }
            result[s] = new CosmeticSheet { Order = (int)sheets[s]["layer"], Tint = TintOf((string)sheets[s]["tint"]), Frames = sprites };
        }
        return result;
    }

    /// <summary>프로필 조각을 자른다. 칸은 [x, y, w, h, ox, oy]로 말의 그림과 같고, 원래 칸은 512x512다.</summary>
    public static PortraitPiece[] CutPortrait(Color32[] pixels, int width, int height, JArray sheets)
    {
        var pieces = new PortraitPiece[sheets.Count];
        for (int s = 0; s < sheets.Count; s++)
        {
            var frame = (JArray)sheets[s]["frame"];
            int x = (int)frame[0], y = (int)frame[1], w = (int)frame[2], h = (int)frame[3];
            var cut = new Color32[w * h];
            for (int row = 0; row < h; row++) Array.Copy(pixels, (height - y - h + row) * width + x, cut, row * w, w);
            pieces[s] = new PortraitPiece
            {
                Order = (int)sheets[s]["layer"],
                Tint = TintOf((string)sheets[s]["tint"]),
                Left = (int)frame[4],
                Bottom = CharacterPortrait.ArtSize - (int)frame[5] - h,
                Width = w,
                Height = h,
                Pixels = cut,
            };
        }
        return pieces;
    }

    private static CosmeticTint TintOf(string name)
    {
        switch (name)
        {
            case "seat": return CosmeticTint.Seat;
            case "hair": return CosmeticTint.Hair;
            case "skin": return CosmeticTint.Skin;
            default: return CosmeticTint.None;
        }
    }
}