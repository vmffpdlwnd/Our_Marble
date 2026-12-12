using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

public class LobbyNetwork : Singleton<LobbyNetwork>
{
    protected override bool PersistAcrossScenes => true;
    
    private Queue<LobbyServerMessage> messageQueue = new Queue<LobbyServerMessage>();

    private bool isLobbySceneActive = false;

    protected override void OnAwake()
    {
        Application.runInBackground = true; // 창이 뒤로 가도 멈추지 않게 한다 (PC 두 대로 테스트할 때 필요).
    }
    
    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }
    
    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 씬이 로드될 딱 한 번만 검사해서 플래그를 켭니다.
        isLobbySceneActive = (scene.path == SceneFlow.LobbyScenePath); // 씬 이름이 아니라 경로로 확인한다
    }

    private void Update()
    {
        // 로비씬에서는 LobbyManager가 매 프레임 꺼낸다. 다른 씬(게임씬)에는 꺼내 주는 쪽이 없어서, 채팅만 여기서 꺼낸다. (v1.4.0 인게임 채팅)
        if (!isLobbySceneActive) TryDequeueMessage();
    }
    
    /// <summary>
    /// 요청을 받는 쪽. 정하지 않으면 이 PC 안의 로컬 호스트가 받는다.
    /// (Photon을 붙이면 방장은 로컬 호스트가, 참가자는 방장에게 보내는 쪽이 받게 바뀐다)
    /// </summary>
    public IHostRequestReceiver Host { get; set; }

    private void SendLobbyMessage(string message)
    {
        IHostRequestReceiver receiver = Host ?? LocalLobbyHost.Instance;
        receiver.OnRequest(LocalPlayer.Id, message);
    }
    /// <summary>쌓여 있는 서버 메시지를 모두 버린다. 로그아웃하거나 연결이 끊겼을 때, 지난 접속의 메시지가 다음 접속에 처리되지 않게 한다.</summary>
    public void ClearQueue()
    {
        lock (messageQueue) { messageQueue.Clear(); }
    }

    public void ReceiveLobbyMessage(LobbyMessageType parsedType, string json)
    {
        LobbyServerMessage serverMessage = new LobbyServerMessage
        {
            Type = parsedType,
            Json = json
        };

        lock (messageQueue) // 메인 스레드와 네트워크 스레드 충돌 대비 락 (네트워크 스레드가 Enqueue하는 동안에는 메인 스레드의 접근 차단)
        {
            messageQueue.Enqueue(serverMessage);
        }
        
        Debug.Log($"[LobbyNetwork] 메시지 큐 적재: {parsedType} (현재 큐 대기 수: {messageQueue.Count})");
    }
    
    // 게임씬에서 꺼낼 메시지(채팅) 중 가장 앞의 것 하나를 큐에서 빼낸다. 나머지 메시지의 순서는 그대로 둔다. (messageQueue를 잠근 채로 부른다)
    // 로비 에러는 꺼내지 않는다. 게임씬에는 받을 화면이 없어서, 지금처럼 로비로 돌아갔을 때 LobbyManager가 처리하게 남겨 둔다.
    private bool TryTakeForGameScene(out LobbyServerMessage taken)
    {
        taken = default;
        bool found = false;
        int count = messageQueue.Count;
        for (int i = 0; i < count; i++)
        {
            LobbyServerMessage message = messageQueue.Dequeue();
            bool usable = message.Type == LobbyMessageType.CHAT_BROADCAST;
            if (!found && usable)
            {
                taken = message;
                found = true;
                continue; // 꺼낸 것은 다시 넣지 않는다
            }
            messageQueue.Enqueue(message); // 한 바퀴 돌려 원래 순서대로 다시 넣는다
        }
        return found;
    }

    public void TryDequeueMessage()
    {
        LobbyServerMessage serverMessage;
        
        // 현재 씬이 로비이면 다 바로바로 꺼내면 된다.
        // 근데 현재 씬이 로비씬이 아니면? 채팅만 꺼낸다. (나머지는 로비로 돌아갔을 때 처리한다)
        lock (messageQueue)
        {
            if (messageQueue.Count == 0) return;

            if (isLobbySceneActive)
            {
                serverMessage = messageQueue.Dequeue();
            }
            else
            {
                // 게임씬에서는 채팅만 꺼낸다. 나머지(ROOM_UPDATED, LOBBY_ERROR 등)는 로비로 돌아갔을 때 쓰도록 순서대로 남겨 둔다.
                // 채팅(v1.4.0 인게임 채팅)은 게임 중에도 바로 보여야 한다. 앞에 남겨 둔 메시지가 있어도 그 뒤의 채팅을 꺼낼 수 있게 큐 전체에서 찾는다.
                if (!TryTakeForGameScene(out serverMessage)) return;
            }
            Debug.Log($"[LobbyNetwork] 메시지 디큐. type : {serverMessage.Type}");
        }

        LobbyMessageType type = serverMessage.Type;
        string json = serverMessage.Json;

        switch (type)
        {
            case LobbyMessageType.ROOM_ENTERED:
            {
                RoomEnteredResponse roomEnteredResponse =
                    JsonConvert.DeserializeObject<RoomEnteredResponse>(json);
                
                OnRoomEntered?.Invoke();
                break;
            }
            case LobbyMessageType.ROOM_LEFT:
            {
                RoomLeftResponse roomLeftResponse =
                    JsonConvert.DeserializeObject<RoomLeftResponse>(json);
                
                OnRoomLeft?.Invoke();
                break;
            }
            case LobbyMessageType.ROOM_LIST:
            {
                RoomListResponse roomListResponse =
                    JsonConvert.DeserializeObject<RoomListResponse>(json);
                
                List<RoomSummary> rooms = roomListResponse.rooms;
                
                OnRoomList?.Invoke(rooms);
                break;
            }
            case LobbyMessageType.ROOM_UPDATED:
            {
                RoomUpdatedBroadcast roomUpdatedBroadcast =
                    JsonConvert.DeserializeObject<RoomUpdatedBroadcast>(json);

                RoomSnapshot roomSnapshot = roomUpdatedBroadcast.room;
                
                OnRoomUpdated?.Invoke(roomSnapshot);
                break;
            }
            case LobbyMessageType.GAME_STARTED:
            {
                GameStartedBroadcast gameStartedBroadcast =
                    JsonConvert.DeserializeObject<GameStartedBroadcast>(json);

                string roomId = gameStartedBroadcast.roomId;
                int mapId = gameStartedBroadcast.mapId;
                
                OnGameStarted?.Invoke(roomId, mapId);
                break;
            }
            case LobbyMessageType.LOBBY_ERROR:
            {
                LobbyErrorResponse lobbyErrorResponse =
                    JsonConvert.DeserializeObject<LobbyErrorResponse>(json);

                string code = lobbyErrorResponse.code;
                string message = lobbyErrorResponse.message;
                
                Debug.LogError($"에러 메시지 수신. code: {code}, message: {message}");
                
                // 여기서 뭘해야하지..? 떠잇는 로딩 창 닫기?
                OnLobbyError?.Invoke(code, message);
                break;
            }
            case LobbyMessageType.CHAT_BROADCAST:
            {
                ChatBroadcast chatBroadcast =
                    JsonConvert.DeserializeObject<ChatBroadcast>(json);

                OnChatBroadcast?.Invoke(chatBroadcast.playerId, chatBroadcast.content);
                break;
            }
            default:
            {
                Debug.LogError($"식별할 수 없는 type입니다.: {type}");
                break;
            }
        }
    }
    
    public event Action<string> OnConnected;
    
    public void InvokeOnConnected(string localNickname)
    {
        OnConnected?.Invoke(localNickname);
    }

    public event Action OnRoomEntered;
    public event Action OnRoomLeft;
    public event Action<List<RoomSummary>> OnRoomList;
    public event Action<RoomSnapshot> OnRoomUpdated;
    public event Action<string, int> OnGameStarted; // 방 id, 맵 번호
    public event Action<string, string> OnLobbyError;
    public event Action<long, string> OnChatBroadcast; // 보낸 사람 playerId, 내용
   
    /// <param name="roomName">방 이름. 비우면 만든 사람의 이름으로 정해진다.</param>
    public void SendCreateRoomRequest(string roomName = null, string password = null)
    {
        Debug.Log("[Net] C");
        CreateRoomRequest message = new CreateRoomRequest
        {
            type = "CREATE_ROOM",
            roomName = roomName,
            password = password,
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    
    public void SendEnterRoomRequest(string roomId, string password = null, bool byCode = false)
    {
        EnterRoomRequest message = new EnterRoomRequest
        {
            type = "ENTER_ROOM",
            roomId = roomId,
            password = password,
            byCode = byCode,
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    
    public void SendLeaveRoomRequest()
    {
        LeaveRoomRequest message = new LeaveRoomRequest
        {
            type = "LEAVE_ROOM"
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    
    public void SendSetReadyRequest(bool ready)
    {
        SetReadyRequest message = new SetReadyRequest
        {
            type = "SET_READY",
            ready = ready
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    

    public void SendSetRoomInfoRequest(string roomName, string password)
    {
        SetRoomInfoRequest message = new SetRoomInfoRequest
        {
            type = "SET_ROOM_INFO",
            roomName = roomName,
            password = password,
        };

        SendLobbyMessage(JsonConvert.SerializeObject(message));
    }

    public void SendSetNewbieRequest(bool newbie)
    {
        SetNewbieRequest message = new SetNewbieRequest
        {
            type = "SET_NEWBIE",
            newbie = newbie
        };

        SendLobbyMessage(JsonConvert.SerializeObject(message));
    }

    public void SendSetPortraitRequest(int portraitId)
    {
        SetPortraitRequest message = new SetPortraitRequest
        {
            type = "SET_PORTRAIT",
            portraitId = portraitId
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }

    public void SendStartGameRequest()
    {
        StartGameRequest message = new StartGameRequest
        {
            type = "START_GAME"
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    
    public void SendChatRequest(string content)
    {
        ChatSendRequest message = new ChatSendRequest
        {
            type = "CHAT_SEND",
            content = content
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }

    public void SendRoomListRequest()
    {
        RoomListRequest message = new RoomListRequest
        {
            type = "ROOM_LIST_REQUEST"
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
    
    public void SendRoomConfigRequest(GameConfig config, int maxPlayers, int botCount)
    {
        RoomConfigRequest message = new RoomConfigRequest
        {
            type = "ROOM_CONFIG_REQUEST",
            config = config,
            maxPlayers = maxPlayers,
            botCount = botCount
        };

        string json = JsonConvert.SerializeObject(message);
        SendLobbyMessage(json);
    }
}

public class LobbyServerMessage
{
    public LobbyMessageType Type;
    public string Json;
}