using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>
/// 게임 밖 페이지를 여는 일과 계정 번호 복사 (v1.4.0 7번). "문의하기"와 구버전 안내의 "받으러 가기"가 같이 쓴다.
///
/// 업데이트를 받을 주소는 빌드에 넣지 않고 PlayFab Title Data의 UpdateLinks 키에서 읽는다.
/// 옛 빌드는 다시 올리지 않고 주소만 바꿔서 다른 곳(스토어)으로 안내할 수 있어야 하기 때문이다.
///   예: { "url": "https://vmffpdlwnd35.itch.io/our-dice-trip" }
/// </summary>
public static class AppLinks
{
    /// <summary>문의, 이의 제기, 버그 제보를 받는 itch.io 게시판</summary>
    public const string BoardUrl = "https://vmffpdlwnd35.itch.io/our-dice-trip/community";

    /// <summary>PlayFab Title Data의 키</summary>
    public const string TitleDataKey = "UpdateLinks";

    public static void Open(string url) => Application.OpenURL(url);

    /// <summary>Title Data 값(JSON)에서 업데이트 주소를 꺼낸다. 없거나 깨졌거나 https 주소가 아니면 null</summary>
    public static string ParseUpdateUrl(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            string url = (string)JObject.Parse(json)["url"];
            // 운영하는 사람이 손으로 적는 값이라, 웹 주소가 아닌 것은 열지 않는다
            return url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>업데이트 주소를 읽는다. 읽지 못하면 null</summary>
    public static async Task<string> LoadUpdateUrlAsync()
    {
        PhotonConnection photon = PhotonConnection.Instance;
        if (photon == null) return null;

        PlayFabRest.Result result = await photon.Identity.CallAsync("/Client/GetTitleData", new { Keys = new[] { TitleDataKey } });
        if (!result.Ok)
        {
            photon.WriteLog($"업데이트 주소를 읽지 못했습니다 ({result.ErrorCode})");
            return null;
        }

        return ParseUpdateUrl((string)result.Data?["Data"]?[TitleDataKey]);
    }

    /// <summary>내 계정 번호(PlayFab ID)를 복사하고, 화면에 띄울 안내(이미 번역한 글)를 돌려준다. 이의 제기 글에 붙여 넣는 용도다.</summary>
    public static string CopyAccountId()
    {
        PhotonConnection photon = PhotonConnection.Instance;
        string id = photon != null ? photon.Identity.PlayFabId : null;
        if (string.IsNullOrEmpty(id)) return Loc.T("계정 번호를 아직 받지 못했어요. 잠시 후 다시 눌러 주세요");

        // 브라우저가 복사를 막으면 손으로 옮겨 적을 수 있게 번호를 보여 준다
        return ClipboardCopy.Copy(id) ? Loc.T("계정 번호를 복사했어요") : Loc.T("복사하지 못했어요. 계정 번호: {0}", id);
    }
}