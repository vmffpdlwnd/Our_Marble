using System;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 음성 연결에 쓸 서버 목록(ICE)을 받아 온다 (v1.4.1 2번). 직접 연결이 막히는 네트워크는 Cloudflare TURN이 중계한다.
/// TURN 접속 정보는 저장소에 두지 않고, 로비 채팅 서버(Worker)가 로그인한 사람에게 잠깐 쓰는 것을 발급한다. (server/lobby-chat의 /turn)
/// 받지 못하면 직접 연결용 STUN만 돌려주므로, 서버가 꺼져 있어도 직접 연결되는 네트워크에서는 음성이 된다.
/// </summary>
public static class VoiceIce
{
    private const string StunOnly = "[{\"urls\":\"stun:stun.cloudflare.com:3478\"}]";
    private const float TimeoutSeconds = 5f;
    private const float ReuseSeconds = 3600f; // 받은 것은 1시간 동안 다시 쓴다 (서버가 주는 유효 시간은 4시간)

    private static string cached;
    private static float cachedUntil;

    /// <summary>RTCPeerConnection의 iceServers 배열(JSON)</summary>
    public static async Task<string> GetAsync()
    {
        if (cached != null && Time.realtimeSinceStartup < cachedUntil) return cached;
        try
        {
            string url = Url();
            PhotonConnection photon = PhotonConnection.Instance;
            string ticket = url != null && photon != null && photon.Identity != null ? await photon.Identity.GetSessionTicketAsync() : null;
            if (string.IsNullOrEmpty(ticket)) return StunOnly;

            using (var request = new UnityWebRequest(url, "POST"))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes("{}"));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/json");
                request.SetRequestHeader("X-Authorization", ticket);

                UnityWebRequestAsyncOperation operation = request.SendWebRequest();
                float until = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!operation.isDone && Time.realtimeSinceStartup < until)
                    await Task.Yield(); // 웹에서도 쓰려고 프레임마다 확인한다
                if (!operation.isDone) request.Abort();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[Voice] 중계 정보를 받지 못해 직접 연결만 씁니다: {request.responseCode} {request.error}");
                    return StunOnly;
                }

                JArray servers = JObject.Parse(request.downloadHandler.text)["iceServers"] as JArray;
                if (servers == null || servers.Count == 0) return StunOnly;

                cached = servers.ToString(Formatting.None);
                cachedUntil = Time.realtimeSinceStartup + ReuseSeconds;
                Debug.Log("[Voice] 중계 정보를 받았습니다");
                return cached;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Voice] 중계 정보를 받지 못해 직접 연결만 씁니다: " + e.Message);
            return StunOnly;
        }
    }

    // 로비 채팅 서버 주소(wss://…/lobby)에서 만든다. -lobbyChatUrl로 내 PC 서버를 쓰면 같이 따라간다
    private static string Url()
    {
        string lobby = LobbyChatClient.Url;
        if (string.IsNullOrEmpty(lobby) || !lobby.StartsWith("ws") || !lobby.EndsWith("/lobby")) return null;
        return "http" + lobby.Substring(2, lobby.Length - 2 - "/lobby".Length) + "/turn";
    }
}