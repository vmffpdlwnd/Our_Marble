# CLAUDE.md

AI(Claude)가 이 저장소에서 작업하기 전에 가장 먼저 읽는 안내서입니다. 규칙과 "무엇이 어디에 있는지"만 짧게 적습니다. 자세한 내용은 아래 문서로 안내합니다.

## 먼저 할 일

1. 이 파일, [`docs/작업규칙.md`](docs/작업규칙.md), [`docs/작업현황.md`](docs/작업현황.md)를 읽는다.
2. `git log -10`으로 최신 커밋을 확인한다.
3. **사용자가 "다음 작업 하자"라고 말하기 전에는 작업을 시작하지 않는다.** 그 전은 의견을 나누는 것이다. ("todo"는 다음 작업을 정리해 보자는 뜻이고, 작업 시작이 아니다.)
4. **배포(빌드, 올리기, PlayFab 설정)를 맡은 방이면** [`docs/작업규칙.md`](docs/작업규칙.md)의 "배포 절차 (빌드 담당)"를 따른다. 작업현황에서 그 버전 마지막 할 일의 상태를 보고 남은 단계부터 이어서 안내한다.

## 프로젝트

- "모두의 마블"을 모티브로 한 2~4인 온라인 보드게임. 원본 [our-marble-client](https://github.com/Our-Marble/our-marble-client)를 포크해, 서버 없이 **방장이 규칙을 돌리는** 멀티플레이(Photon Fusion Shared 모드)로 바꿨다. 계정과 전적은 PlayFab(REST).
- Unity 6 (6000.3), C#, URP 2D, uGUI, TextMesh Pro, DOTween. **웹(WebGL)과 Windows(.exe)를 둘 다** 지원한다.
- 배포 버전과 할 일은 [`docs/작업현황.md`](docs/작업현황.md), 구조와 규칙은 [`docs/기획서.md`](docs/기획서.md), 개발 설정은 [`README.md`](README.md).

## 환경 제약 (Claude가 못 하는 것)

- Unity 에디터와 웹 빌드를 돌릴 수 없다. 코드는 쓸 수 있지만 **동작은 사용자가 에디터와 웹 빌드로 확인**한다. 확인하지 못한 것은 확인하지 못했다고 밝힌다.
- 씬(`.unity`)과 프리팹은 직접 고치지 않는다. 필요하면 에디터에서 할 일을 위치와 함께 안내한다.
- 새 파일은 사용자가 Unity에서 먼저 만들어야 `.meta`가 생긴다. 그래서 추가할 파일 목록을 작업 시작 때 먼저 알려 준다.
- `Pretendard Dynamic SDF.asset`(동적 글꼴)은 Unity가 자동으로 바꾸므로 가능하면 커밋에서 제외한다. (`FallbackFontTools`가 비워 준다)
- `ProjectSettings/UnityConnectSettings.asset`은 빌드 대상(Web, Windows)을 바꾸면 Unity가 `m_Enabled`를 자동으로 바꾸는 파일이다. 의미 없는 변경이라 커밋에서 제외한다.

## 코딩 규칙

- 주석과 설명은 한글로, 무엇을 하는지보다 **왜 그렇게 하는지**를 적는다. 기존 파일의 `/// <summary>` 스타일을 따른다.
- 웹 전용 코드는 `#if UNITY_WEBGL && !UNITY_EDITOR`와 `Assets/Plugins/WebGL/` 폴더로 분리해, Windows와 에디터 동작을 바꾸지 않는다.
- 수정 위치는 줄 번호가 아니라 **"~ 함수 밑에", "~ 주석 위에"**처럼 함수나 주석 이름으로 안내한다. (줄 번호는 금방 어긋난다)
- 사용자에게 보이는 새 한국어 글은 번역할 수 있게 쓴다. 코드가 글자를 넣을 때는 `Loc.Bind(label, "문장")`이나 `Loc.T("문장")`을 쓰고, 숫자나 이름이 들어가면 `Loc.T("{0}명", n)`처럼 자리표를 쓴다. 씬과 프리팹에 적힌 글은 자동으로 묶이니 번역표에만 추가한다. 번역표는 `Assets/Resources/Localization/en.txt`이고, 키는 코드와 씬의 글과 한 글자도 다르면 안 된다. 다른 화면이나 요청에 넘기거나 값을 찾는 데 쓰는 글(맵 이름 등)은 번역하지 않고 보여 줄 때만 번역한다. `Rules/`에서는 쓰지 않는다. 자리가 좁은 곳(보드 칸 이름 등)은 `Loc.TShort`를 쓰고 번역표에 `칸:한국어 문장`으로 짧은 영어를 따로 적는다. 사람이 정한 이름(닉네임, 방 이름)은 `Loc.TName`을 쓴다. 영어는 한국어보다 글자가 길어서, 새 글을 만들 때 칸 크기를 보고 짧게 쓴다.
- 호스트와 클라이언트가 같은 규칙 코드(`Rules/`)를 쓴다. 규칙은 화면(Unity 오브젝트)을 몰라야 한다.
- `PlayFab Secret Key`, Photon secret 값, Cloudflare API 토큰은 코드, 설정 파일, 저장소 어디에도 넣지 않는다.

## 문서 갱신

- 파일을 추가, 이동, 삭제하면 이 파일의 "코드 지도"도 같이 고쳐서 완성 파일에 포함한다.
- [`docs/작업현황.md`](docs/작업현황.md)는 작업 브랜치에서 고치지 않고, PR이 머지된 뒤 `dev`에서 갱신한다. (자세한 것은 `docs/작업규칙.md`의 "그 밖의 약속")
- README와 기획서를 고칠 때는 부분이 아니라 **풀버전**으로 올린다.
- 기획서에는 진행 상황을 적지 않는다. 배포 전에 작업 순서를 `완료`로 바꿀 때와, 작업 중 더 좋은 기획(불편했던 점 개선 등)이 추가될 때만 고친다. (자세한 것은 `docs/작업규칙.md`의 "그 밖의 약속")
- 영문화와 관련된 작업은 올리기 전에 `python3 tools/check_translations.py`(코드 글은 `--code`)로 번역표에 빠진 글이 없는지 확인한다. (PyYAML 필요)

## 코드 지도

씬은 `Assets/01.Scenes`의 `LoginScene`, `LobbyScene`, `GameScene` 순서로 이어진다. 씬 이동은 `SceneFlow`가 맡는다.

### 기능 → 파일

| 기능 | 어디 |
| --- | --- |
| 타이틀, 닉네임 입력, 시작 | `Manager/TitleManager` |
| 이메일 가입과 로그인 카드 | `Manager/AccountCards`, 규칙은 `Network/PlayFab/SignupRules` |
| 로비: 방 목록, 방 만들기, 방 이름 입력 | `Manager/LobbyManager`, 방 이름 규칙은 `State/RoomNames` |
| 방 코드로 입장 | `UI/Views/JoinByCodePopup`, 코드 규칙은 `Network/Photon/RoomCodeRules` |
| 방 코드 복사(칩을 눌렀을 때) | `LobbyManager`의 `CopyRoomCode` → `Util/ClipboardCopy` |
| 대기방 화면(준비, 설정, 채팅) | `UI/Views/RoomSetupView`, 채팅 창구는 `Chat/ChatService` (통로 `Room`은 대기방과 인게임, `Lobby`는 로비 전체 채팅). 방 채팅을 방 서버(LobbyNetwork의 CHAT_SEND, CHAT_BROADCAST)에 잇는 것은 `Chat/RoomChatBridge` (LobbyNetwork가 씬이 바뀌어도 남아서 게임 씬에서도 이어진다) |
| 설정창(배경음, 효과음, 언어 선택) | `UI/Views/Common/SettingsView` + `Canvas_Settings` 프리팹. 로비(`LobbyManager`), 게임(`UIManager`), 로그인(`TitleManager`, `Canvas_Login/SettingsButton`)이 같은 프리팹을 쓴다. 언어 선택 줄은 `SettingsView`가 코드로 만든다 |
| 화면 설정과 게임 종료 (v1.4.1 5번, Windows) | 설정창 오른쪽 열은 `SettingsView`의 `BuildScreenColumn`(전체 화면과 창 모드, 해상도, UI 크기, 게임 종료 버튼. 코드로 만듦). 적용은 `UI/Core/ScreenSettings`(UI 크기는 모든 `CanvasScaler`의 기준 해상도 1920x1080을 나눔. 코드로 캔버스를 만들면 `ScreenSettings.Apply`를 불러야 함), 고를 수 있는 해상도와 단계는 `UI/Core/ScreenRules` |
| 안드로이드 빌드 (v1.4.3 1번) | 뒤로 가기는 `UI/Core/AndroidBack` (위에 뜬 창부터 닫고, 게임 중에는 나가기 확인, 닫을 것이 없으면 두 번 눌러 종료. Esc를 읽는 곳은 `Input.GetKeyDown` 대신 `AndroidBack.Pressed`와 `Use`를 쓴다. 코드로 새 창을 만들면 `PopupCanvases`에 캔버스 이름을 더한다), 화면 맞춤은 `UI/Core/SafeAreaFitter` (긴 화면에서 잘리지 않게 모든 `CanvasScaler`를 Expand로 바꾸고, 노치 여백은 화면 전체를 덮는 것은 두고 나머지 앵커를 안전한 영역 안으로 옮김). 채팅은 키보드의 "완료"로 보낸 뒤 입력칸을 다시 켜지 않음, 휴대폰의 앱 이름은 `Assets/Editor/AndroidAppName` (Product Name은 그대로). 패키지 이름과 가로 고정은 Player Settings. 음성은 안드로이드용 코드가 없어 `VoiceRtc.Supported`가 false |
| 배경음과 효과음 | `Manager/SoundManager` (첫 씬에서 스스로 생김. 씬 이름으로 `StreamingAssets/Bgm/Bgm_이름.mp3`를 그 씬에 왔을 때 받아 튼다. Resources에 두면 웹의 첫 내려받기가 커진다. 곡이 있는 씬 목록은 `BgmNames`, 효과음 종류 `Sfx`와 파일 표 `SfxTable`, UI 클릭과 내 돈 소리는 자동). 볼륨은 `SettingsView.BgmVolume`, `SfxVolume`, `SoundChanged`. 효과음 파일은 `Assets/Resources/Audio/Sfx/`, 배경음 파일은 `Assets/StreamingAssets/Bgm/` |
| 한/영 전환(번역) | `Localization/Loc`(언어 저장, `Loc.T`, `Loc.Bind`, `Loc.TName`, `Loc.TShort`, `Loc.Rank`, 값이 끝에 붙은 글의 앞부분 번역, 씬이 열릴 때 한국어 글자 자동 묶기), `Localization/LocalizedText`(언어가 바뀌면 글자를 다시 번역). 번역표는 `Assets/Resources/Localization/en.txt` (한국어 문장이 키). 빠진 글 점검은 `tools/check_translations.py` |
| 게임 씬 진행(알림 받아 화면 연출) | `Manager/GameManager`, 화면 표시는 `Screen/GameScreen`, UI 진입점은 `Manager/UIManager` |
| 파산 신청 버튼과 확인 창 | `UI/Views/TopBarView`(나가기 버튼을 복사해 코드로 만든다), `UIManager`의 `RequestBankruptcy`와 `RefreshBankruptButton` → `GameManager.DeclareBankruptcy` |
| 자리 비움 버튼 (v1.3.2, 누르면 바로 AFK, 다시 누르거나 직접 고르면 풀림) | `UI/Views/TopBarView`(`SetAfkButton`, `SetAfkState`), `UIManager`의 `ToggleAfk`와 `RefreshAfkButton` → `GameManager.SetAfk` → 요청 `Network/DTO/Game/Send/SetAfkRequest`(`SET_AFK`) → `HostGameService.HandleSetAfk` |
| 게임 중 나가기 (방과 연결 정리, 이어하기 남김, 파산한 사람은 재접속 막기) | `UIManager.RequestExit` → `SceneFlow.LeaveGameToLobby` → `PhotonLobbyBridge.LeaveGame`, 재접속 막기는 `LocalLobbyHost.RejoinPlayingRoom` + `HostGameService.IsBankrupt` |
| 게임 규칙(구매, 통행료, 카드, 파산, 순위) | `Rules/` (`TradeRules`, `GameRules`, `CardRules`, `ArrivalRules`, `PropertyRules`, `RankingRules`, `TimeRules`) |
| 순위 보정(v1.3: 주사위 결과 판정, 1등 패널티, 꼴찌 보너스, v1.3.2 점수제) | `Rules/BalanceRules` (점수 상수는 파일 맨 위, `PreviewRoll`, `CompareRoll`, `TileScore`, `CardScore`, `PickCardId`, 두 후보와 고른 이유 `RollChoice`), 후보 로그(v1.3.2)는 `Host/BalanceRollLog` |
| 호스트가 하는 일(게임 진행, 로비 관리) | `Host/HostGameService`, `Host/LocalLobbyHost`, 봇과 제한 시간은 `Host/HostAutoPlayRunner` |
| 봇 | `Bot/` (`BasicBotStrategy`, 성향 값은 `BotSettings`) |
| Photon 연결, 재접속, 방장 승계 | `Network/Photon/` (`PhotonConnection`, `PhotonRejoinLoop`, `PlayerRegistry`) |
| 요청과 알림 메시지 | `Network/DTO/`, 보내고 받는 입구는 `Network/GameNetwork`, `Network/LobbyNetwork` |
| 계정과 전적(PlayFab) | `Network/PlayFab/` (`PlayFabIdentity`, `PlayFabProfile`, `PlayFabRest`, `GameRecord`) |
| 전적은 호스트가 관리 (v1.3.3, 봇전은 기록하지 않음: `GameRecord.IsRecorded`, 잠수 판정(라운드 기준, 절반 이상이면 탈주로 패배): `HostGameService.AwayRoundRatio`, `IsDeserted`, 기준 `RankingRules.DesertAwayRatio`, 승자 `RankingRules.FindWinner`, 끝날 때 알림 `GAME_SUMMARY`(`GameNetwork.LastSummary`, 결과 창 앞 토스트)) | `Network/PlayFab/GameReport` (방장이 게임 끝에 참가자 모두의 결과를 서버 함수 `reportGame`에 보고. `HostGameService.GameEnded`, 판 번호는 `GameState.GameKey`, 계정은 `PlayerRegistry.AccountIdOf`). 클라이언트는 전적을 받아 오기만 한다(`PlayFabProfile.SyncRecordAsync`) |
| 서버 함수 (PlayFab CloudScript, Legacy) | `cloudscript/cloudscript.js` (저장소 맨 위. `reportGame`, `reportResult`, `settleGame`, `moveAccount`, 경고와 제재 단계). Game Manager의 Revisions (Legacy)에 손으로 올리고, 버전 중간에는 Live로 바꾸지 않는다(그 버전의 마지막 "배포 전 서버 적용과 확인"에서 바꾼다). 비밀 키는 Title Internal Data `AdminSecretKey` |
| 로비 채팅 서버 (v1.4.0 2번, Cloudflare Workers + Durable Objects) | `server/lobby-chat/` (저장소 맨 위. `src/index.js`의 `LobbyChatRoom`이 WebSocket을 받아 지금 로비에 있는 사람에게만 뿌린다. 채팅은 저장하지 않는다. 클라이언트가 알려 주는 로비 여부(`where`)로 로비 인원과 온라인 인원(`count`)을 보낸다. 계정 확인은 세션 티켓으로 PlayFab Client API(`GetAccountInfo`, 온라인 차단은 `GetUserReadOnlyData`의 `Sanction`), 글자 수, 도배 제한, 욕설 가리기는 `src/filter.js`). 설정은 `wrangler.jsonc`, 주고받는 글과 시험, 배포는 `server/lobby-chat/README.md`. 서버 코드를 바꾸면 `npx wrangler deploy`. Cloudflare 키는 저장소에 두지 않는다 |
| 로비 채팅 연결 (v1.4.0 3번) | `Chat/LobbyChatClient` (씬이 바뀌어도 남는 싱글톤. 로그인을 마치고 온라인인 동안 로비, 대기실, 인게임에서 연결을 유지하고, 세션 티켓으로 계정 확인. 로비에 있는지(로비 씬이고 방 안이 아님)를 서버에 알리고, 로비에 있을 때만 채팅을 받아 `ChatService.Lobby`로. 채팅은 메모리에만 두고 로그인 화면에 오거나 계정이 바뀔 때만 비운다. 로비 인원과 온라인 인원은 `LobbyCount`, `OnlineCount`(로비의 "서버 연결됨" 옆에 표시). 끊기면 2초부터 최대 30초 간격으로 다시 연결, 4001과 4004는 다시 로그인할 때까지 쉼. 서버 주소는 `LobbyChatClient.ServerUrl`, 개발용 실행 인자 `-lobbyChatUrl`), 소켓은 `Chat/LobbyChatSocket` (Windows와 에디터는 `ClientWebSocket`, 웹은 `Plugins/WebGL/LobbyChatSocket.jslib`) |
| 로비 채팅 창 (v1.4.0 4번) | `UI/Views/LobbyChatView` (씬의 `Canvas_Lobby/LobbyChat`에 LobbyManager가 붙인다. 구조는 게임 씬 `InGameChat`과 같다(채팅 버튼으로 열고 닫는 창). 창 위치와 크기, 버튼 모양은 코드가 맞춘다. 로비 채팅을 안 쓰는 때는 버튼까지 CanvasGroup으로 숨기고, 연결 중에는 입력을 막는다. 서버가 거절한 글은 토스트) |
| 인게임 채팅 창 (v1.4.0 5번) | `UI/Views/InGameChatView` (게임 씬의 `InGameChat` 오브젝트에 붙인다. 자식은 `ChatButton/Dot`과 대기방 `ChatPanel`을 복사한 `ChatPanel`. `ChatService.Room`을 그대로 써서 대기방 대화가 이어 보인다. 닫혀 있을 때 남의 글이 오면 점. 남의 이름을 누르면 플레이어 정보) |
| 방 채팅 욕설 필터 (v1.4.2 4번) | `Chat/ChatFilter` (`RoomChatBridge`가 받은 글을 가린다. 목록과 규칙은 로비 채팅 서버의 `src/filter.js`와 같아야 하므로 고치면 둘 다 고친다) |
| 결과 창의 승리 연출 (v1.4.2 4번) | `UI/Views/ResultDecor` (왕관, 빛살, 월계수, 반짝이, 트로피. 그림은 `05.Art/UI/UI_Result*`이고 `Canvas_GameResult` 프리팹의 `GameResultView`에 연결) |
| 채팅 버튼의 새 글 점 | 두 채팅 창(`InGameChatView`, `LobbyChatView`)의 `StyleDot`이 버튼 오른쪽 위의 빨간 동그라미로 맞춘다. 그림은 코드로 그린 `UI/Helpers/CircleSprite` (씬에서 그림을 연결하지 않아도 된다) |
| 음성 채팅 (v1.4.1 2번, 웹과 Windows. 대기방과 인게임) | `Voice/VoiceChat` (씬이 바뀌어도 남는 싱글톤. 참여, 마이크, 음소거. 시그널링은 `PhotonMessenger.DomainVoice`로 참가자 → 방장 → 상대. 방장은 음성에 참여하지 않아도 전달한다. 옛 빌드는 이 영역을 무시해 네트워크 버전은 그대로), 소리는 `Voice/VoiceRtc` → 웹은 `Plugins/WebGL/VoiceChat.jslib` (브라우저 WebRTC), Windows와 에디터(빌드 대상 Windows)는 `Voice/VoiceNative` (`com.unity.webrtc` 패키지. 주고받는 글이 브라우저와 같아야 함. 에코 제거 없음. 보내는 마이크 소리는 `Voice/VoiceMicGain`이 자동으로 키움). 서버 목록은 `Voice/VoiceIce`가 로비 채팅 Worker의 `/turn`에서 받는다. 직접 연결이 막히면 Cloudflare TURN 중계, 받지 못하면 STUN만. 끄기는 Title Data `GameLive`의 `voice`(`VoiceChat.Available`이 본다)와 Worker의 `VOICE_OFF` (v1.4.2 4번). 중계 시험은 `Tools > 음성 중계(TURN)만 쓰기`, 버튼과 창은 `UI/Views/VoicePanel` (버튼은 글자 대신 코드로 그린 마이크 아이콘 `UI/Helpers/MicIcon`의 정사각형이고 상태는 참여 전, 마이크 켜짐, 마이크 꺼짐(사선) 3가지. 대기방 방 코드 칩 왼쪽, 게임 화면 채팅 버튼 높이를 한 변으로 해서 맞은편에 둔다. 화면 가운데를 기준으로 거울 위치라 주사위 버튼과 플레이어 카드를 가리지 않는다) |
| 이메일 연결 안내 (v1.4.1 3번, Windows의 익명 계정) | 띄우는 조건은 `Network/PlayFab/EmailNoticeRules` (전적이 있고 이메일이 없을 때 하루 한 번, "다시 보지 않기"는 PlayerPrefs), 창은 `UI/Views/EmailNoticePopup`(`ReportPopup`의 만드는 도우미를 같이 씀), 띄우는 곳은 `LobbyManager`의 `PollEmailNotice` (로비 목록에서만). "이메일 연결"은 `SceneFlow.ToEmailSignup` → 타이틀의 `AccountCards`가 가입 카드를 바로 연다 |
| 규칙 안내 (v1.4.1 7번, 모든 씬) | 창은 `UI/Views/RulesGuidePopup`(씬을 고치지 않고 코드로 만든다. 탭 5개(기본, 땅과 돈, 특수 칸, 황금열쇠, 도움 장치)와 안내 글은 파일 아래쪽 `Tabs`에 있고, 규칙 숫자는 기획서 "6. 게임 규칙"과 같아야 한다. 줄마다 `Loc.Bind`라 열어 둔 채 언어를 바꿔도 따라 바뀐다. 모양은 `ReportPopup`의 도우미를 같이 쓴다). 여는 버튼은 `SettingsView`의 `BuildRulesButton`(설정창 아래, 닫기 버튼 옆. 웹은 닫기와 나란히, Windows는 닫기와 게임 종료 사이). 번역은 `en.txt`의 "규칙 안내" 구역 |
| 업적 베이스 (v1.4.1 8번) | 목록과 계산은 `Network/PlayFab/AchievementRules`(`All`에 한 줄을 더하면 업적이 늘어난다. 이름, 설명, 올리는 일 `AchievementEvent`, 목표 횟수. 이미 저장된 업적의 `Id`와 `Target`은 바꾸지 않는다. 지금 목록은 시험용 3개: 첫 판 끝내기, 첫 승리, 다섯 판 끝내기. Unity 기능을 쓰지 않는다), 읽고 쓰기는 `Network/PlayFab/AchievementService`(`PhotonConnection.Achievements`. 진행도는 PlayFab 플레이어 데이터 키 `Achievements`에 `{"업적 이름": 횟수}` JSON으로 담고, 로비 연결 때 읽는다. 읽지 못했거나 저장된 글이 깨졌으면 올리지도 쓰지도 않는다. 구조는 `PlayingRoom`과 같다). 한 판을 알리는 곳은 `UIManager.ShowGameResultPopup`(끝까지 했고 잠수 탈주가 아니면 한 판, 승자면 승리도. 봇전도 센다), 달성 토스트는 `UI/Views/AchievementToast`(`AchievementService.Unlocked`에 이어 둔다). 목록 화면은 v1.4.2 |
| 내 정보 창 (v1.4.1 9번, 로비) | 창은 `UI/Views/MyInfoPopup`(씬을 고치지 않고 코드로 만든다. 로비 프로필 초상화를 누르면 `LobbyManager.OpenMyInfo`가 연다. 방 안이면 열지 않는다. 탭: 프로필(내 캐릭터, 닉네임 변경, 계정 줄), 꾸미기(`CosmeticPanel`), 업적(`AchievementService`의 `Loaded`, `ProgressOf`, `IsUnlocked`로 목록), 친구(`FriendService`의 친구와 차단 목록. 삭제는 두 번 눌러야 하고 차단 해제는 바로. 풀네임이나 계정 번호로 추가는 `AddFriendByInput` → `FriendRemote.FindAsync`), 상점(준비 중 안내)). 닉네임 저장, 로그아웃, 이메일 카드 이동은 로비가 `MyInfoPopup.Actions`로 넘긴다: `LobbyManager.ChangeNickname`(저장값 `TitleManager.SavedNicknameKey`, `LocalPlayer`, 프로필 카드에 바로 적용 → `PlayFabProfile.SyncNicknameAsync` → 성공하면 `LobbyChatClient.Reconnect`. 채팅 서버가 연결할 때 닉네임을 읽기 때문), `LogoutToLogin`(이메일 계정만 버튼이 보인다. 타이틀로 간 뒤 `ResetIdentity`), `GoToEmailSignup`. 풀네임은 PlayFab 표시 이름(`닉네임#꼬리`)이고 프로필과 친구 탭에만 보인다. 타이틀은 닉네임을 정한 적이 있으면 닉네임 칸을 숨기고 인사만 보인다(`TitleManager.RefreshNicknameMode`, 이메일 로그인으로 닉네임이 바뀌면 `AccountCards.NicknameLoaded`) |
| 캐릭터 꾸미기 (v1.4.2 5번) | 상품 목록과 색은 `Cosmetic/CosmeticCatalog`, 고른 모습은 `Cosmetic/Loadout`(모르는 상품은 기본 옷으로. 고르지 않은 사람과 봇은 `DefaultFor`로 자리마다 다른 모습), 그림 불러오기는 `Cosmetic/CosmeticArt`(`StreamingAssets/Cosmetics`의 PNG와 자르는 자리 `index.json`. 로비에서 미리 받는다. 불러오는 코드는 여기에만 둔다). 판 위의 말은 `Board/PlayerPawn`이 동작과 프레임을 정하고 `Board/PawnLayers`가 부위별로 겹쳐 그린다. 그림을 받지 못하면 옛 그림(`Resources/Player`)으로 보인다. 고르는 화면은 내 정보 창의 꾸미기 탭 `UI/Views/CosmeticPanel`이고, UI 안의 캐릭터는 `UI/Helpers/CharacterImage`가 그린다. 고른 모습은 `Cosmetic/CosmeticService`(`PhotonConnection.Cosmetics`. 플레이어 데이터 `Loadout`과 이 기기의 `Loadout.Local.<계정 번호>`. 로비 연결 때 읽고, 탭을 옮기거나 창을 닫을 때 쓴다). 방 사람들에게는 `PhotonLobbyBridge.SendHello`의 `loadout` → `LocalLobbyHost.RegisterPlayer` → `PlayerSnapshot.loadout` → `PlayerState.Loadout` → `GameScreen.LookOf` → `PlayerPawn.SetCharacter`로 간다. 고르지 않은 사람과 봇은 보내지 않는다. 프로필 그림은 `Cosmetic/CharacterPortrait.For(모습, 자리)`가 상반신 조각(`StreamingAssets/Cosmetics/Portraits`)을 한 장으로 합쳐 Sprite로 준다(그림을 받기 전에 돌려준 Sprite도 받은 뒤 저절로 채워진다). 봇만 로봇 그림 `PortraitLibrary.Bot`이다 |
| 플레이어 정보와 친구, 차단 (v1.4.1 9번) | 창은 `UI/Views/PlayerInfoPopup`(코드로 만든다. 다른 사람의 이름이나 초상화를 누르면 연다: 로비 채팅 `LobbyChatView.AddLine`은 `ShowAccount`(글의 `AccountId`), 대기방 자리 `RoomSetupView.Slot.OnOpenInfo`(LobbyManager가 채운다)와 대기방 채팅 `RoomSetupView.AddChatLine`은 `ShowRoomPlayer`(게임 번호 → `LobbyBridge.AccountIdOf`. 게임 화면의 플레이어 카드와 결과 카드는 `UIManager.OpenInfoActionOf`, 인게임 채팅은 `InGameChatView.AddLine`이 같은 함수를 부른다. 방 채팅 글의 게임 번호는 `ChatMessage.PlayerId`, `RoomChatBridge`가 넣는다). 누르기는 `PlayerInfoPopup.SetClick`. 봇과 나는 열지 않는다). 풀네임은 `PlayerInfoPopup.FullName`(계정 번호 끝 4글자)로 먼저 보여 주고 `FriendRemote.FullNameOfAsync`로 정확한 값으로 바꾼다. 신고는 방 안이면 `ReportPopup.Request`(게임 번호), 로비 채팅이면 `ReportPopup.RequestAccount`(`PlayerReport.TryGetAccountTarget`, 방 자리에 "로비 채팅"). 친구와 차단 목록은 `Network/PlayFab/FriendService`(`PhotonConnection.Friends`. Unity 없이 시험할 수 있는 로직, 이 기기의 저장은 `IStore`(PlayerPrefs `Social.Local.<계정 번호>`), 계정의 저장은 `IRemote`(`Network/PlayFab/FriendRemote`, `PhotonConnection.People`. 플레이어 데이터 `Friends`, `Blocked`. 사람 찾기와 풀네임 묻기도 여기). 로비에 연결할 때 `LoadAsync`로 읽고, 바꾸면 뒤에서 쓰고, 못 쓰면 다음 연결 때 다시 쓴다. 차단하면 친구에서 빠지고 차단한 사람은 친구로 못 넣는다. 100명까지). 이메일을 바꿀 때는 `PlayFabIdentity.SaveBeforeMove`가 못 쓴 것을 먼저 쓰고, 서버 함수 `moveAccount`가 `MOVED_DATA_KEYS`의 데이터를 새 계정에 옮긴다. 계정에 저장하는 데이터가 늘면 그 목록에도 넣는다. 차단 효과(9-2): 채팅은 `ChatService.HideRule`(PhotonConnection이 단다)로 `ChatChannel`이 거른다. 받은 글은 다 가지고 있고 `History`와 `MessageReceived`에서만 빼서, 차단을 풀면 지난 글이 다시 보인다(`Friends.Changed` → `ChatService.RefreshHidden` → `HistoryChanged`로 화면이 다시 그린다). 방 채팅 글의 계정 번호는 `RoomChatBridge`가 채운다. 음성은 `VoiceChat.CheckBlocks`가 0.5초마다 보고 `Peer.Blocked`로 끈다(직접 누른 음소거 `Muted`와 따로). 내 화면에서만 막는 것이라 차단한 사람에게는 내 글과 소리가 간다. 대기방 자리에는 신고 버튼이 없고 플레이어 정보에서 신고한다. |
| 따라 하기 안내 (v1.4.2 6번) | 화면은 `Guide/GuideOverlay`(어둡게 덮고 안내하는 곳만 눌리게 한다. 코드로 만든다), 한 단계는 `Guide/GuideStep`, 봤는지는 `Guide/GuideProgress`(이 기기의 PlayerPrefs). 켜는 곳은 `TitleManager.TryStart`(처음 닉네임을 정한 사람)와 `RulesGuidePopup`의 "따라 하며 배우기" 버튼. 로비의 순서와 글은 `LobbyManager.LobbyGuideSteps`, 게임 창의 안내는 `UIManager.AddGameGuide`에 있고 `Guide/GameGuide`가 창이 처음 열릴 때 한 번씩 띄운다. 게임 안내는 순서가 저장되는 번호라 뒤에만 더한다. 안내하던 곳이 사라지면 안내도 저절로 끝난다. 버튼 자리를 옮기거나 창을 없애면 여기도 본다 |
| 플레이어 신고 (v1.4.0 7번) | 규칙과 전송은 `Network/PlayFab/PlayerReport` (PlayFab `Client/ReportPlayer`, 항목 `Categories`, 같은 판에서 같은 사람은 한 번, 하루 5번), 창은 `UI/Views/ReportPopup` (코드로 만들고 씬이 바뀌어도 남음). 신고는 플레이어 정보 창(`PlayerInfoPopup`)에서만 한다. 플레이어 카드(`PlayerInfoView.SetOpenInfo`)와 결과 카드(`GameResultView.Entry.OnOpenInfo`)에는 그 창을 여는 "정보" 버튼이 있다(`ReportPopup.SetInfoButton`, v1.4.2 4번). 상대 계정은 `PhotonLobbyBridge.AccountIdOf`(방장이 나눠 준 사람 기록). 자기 자신과 봇은 버튼 없음 |
| 문의하기, 계정 번호 복사, 구버전 안내 (v1.4.0 7번) | 주소와 복사는 `Network/PlayFab/AppLinks` (게시판 주소 `BoardUrl`, 업데이트 주소는 Title Data `UpdateLinks`의 `url`). "문의하기"와 "계정 번호 복사"는 `SettingsView`의 문의 줄(코드로 만듦), 내 계정 카드의 복사 버튼은 `AccountCards`. 구버전 안내 창은 `UI/Views/UpdatePopup`(`ReportPopup`의 만드는 도우미를 같이 씀), 띄우는 곳은 `LobbyManager`의 `PollUpdateNotice` (연결 표시를 눌러도 열림) |
| 오류 수집 (v1.4.1 4번, 예외와 연결 실패) | `Network/PlayFab/ErrorLog` (예외는 Unity 로그에서 저절로, 연결 실패는 `PhotonConnection`이 `ErrorLog.Connection`으로. `PhotonConnection.Update`의 `ErrorLog.Tick`이 로그인돼 있을 때 PlayFab `Client/WritePlayerEvent`의 `client_error` 이벤트로 보냄. 못 보낸 것은 PlayerPrefs에 남김), 개인정보 가리기와 한도는 `Network/PlayFab/ErrorLogRules`. 보는 곳은 Game Manager의 Data Explorer (`events.all`, `FullName_Name == "client_error"`) |
| 신고 관리 창 (v1.4.1 1번, 에디터 전용) | `Tools > 신고 관리`: 창은 `Assets/Editor/ReportAdminWindow`, 신고 읽기(일일 보고서, CSV)와 제재, 밴은 `Assets/Editor/ReportAdminTasks`. Secret Key는 그 PC의 EditorPrefs에만 저장. 신고로 건 제재는 `Sanction`의 `reason`이 `report` (`SanctionRules.ReportReason`), 안내 글은 `PhotonLobbyBridge`. 단계별 시간은 `cloudscript.js`의 `BAN_MS`와 같아야 함 |
| 경고와 제재 단계 (v1.3.3 11번, 0~3단계 방 생성 불가, 4~7단계 온라인 차단) | 단계는 서버 함수가 맞대조를 확정할 때 정해 읽기 전용 데이터 `Sanction`에 쓴다(`cloudscript.js`의 "경고와 제재 단계"). 판단은 `Network/PlayFab/SanctionRules`, 읽기는 `PhotonConnection.CheckSanctionAsync`(값 `Sanction`, 온라인 차단이면 `Blocked`가 `MaintenanceBlock.Banned`), 방 만들기 막기와 안내는 `PhotonLobbyBridge.CreateRoomFlow`(`RoomBanMessage`, `BannedMessage`). 탈주 구별은 `HostGameService.DeclaredBankruptcy` → `GameReport`의 `deserted` |
| 개발용 점검 무시 (v1.3.3 11번, 서버를 닫아 둔 채 확인) | F2 창(`PhotonDebugPanel`)의 "점검 무시" → `PhotonConnection.IgnoreMaintenance` (에디터와 개발 빌드만, 점검만 무시) |
| 로그인은 한 기기에서만 (v1.3.3 접속 규칙 1, 나중에 로그인한 기기가 이김) | `Network/PlayFab/LoginDevice` (기기 표시를 PlayFab 계정 데이터 `LoginDevice`에 기록하고 30초마다 확인). 기록과 확인은 `PhotonConnection.JoinLobby`의 `Device.ClaimOrVerifyAsync`, 주기 확인은 `PhotonConnection.Update`의 `Device.Tick`, 새 로그인은 `PhotonAutoStart`(로그인 씬)와 계정 변경 때 `Device.NewLogin`. 밀려나면 `PhotonLobbyBridge.LeaveForOtherDevice` → `SceneFlow.ToLogin` |
| 한 사람은 게임 하나에만 (v1.3.3 접속 규칙 2, 하던 게임 방을 계정에 기억) | `Network/PlayFab/PlayingRoom` (PlayFab 계정 데이터 `PlayingRoom`, 로비 연결 때 `PhotonConnection.JoinLobby`에서 읽음). 기억하고 지우는 곳은 `PhotonLobbyBridge.LastGameRoom`, 다른 방 만들기와 입장 막기는 `PhotonLobbyBridge.BlockedByOtherGame` (`CreateRoomFlow`, `EnterRoomFlow`) |
| 점검과 구버전 혼자 하기 (v1.3.1) | 판단은 `Network/PlayFab/MaintenanceRules` (PlayFab Title Data `Maintenance`), 읽기는 `PhotonConnection.JoinLobby`의 `CheckMaintenanceAsync`(결과 `Blocked`), 안내는 `PhotonLobbyBridge.BlockedMessage`, 로비 헤더 사유는 `LobbyConnectionStatus.OfflineReason` → `LobbyManager.OfflineText`. 로비와 대기방에서 2분마다 다시 읽기(v1.3.2)는 `PhotonLobbyBridge.TickMaintenance` → `PhotonConnection.RecheckMaintenanceAsync`, 게임 시작 직전 확인은 `PhotonLobbyBridge.StartGameAfterCheck` → 막히면 `LocalLobbyHost.RejectStart`(방 모두에게 알림) |
| 게임 안 업데이트 (v1.4.1 6번, Title Data `GameLive`) | 읽고 적용하는 규칙은 `Network/PlayFab/GameLiveRules`(공지 `notice`, 점수 `balance`, 봇 성향 `bot`, 음성 끄기 `voice`. 값이 없거나 깨지면 기본값). 읽기는 `PhotonConnection.CheckMaintenanceAsync`가 `Maintenance`와 한 번에 받아 `LoadGameLive`가 `Live`에 담고 건다. 숫자는 호스트만 계산하는 것만 받는다: `BalanceRules.ApplyNumbers`(점수, 가중치, `ActivePercent`, `NewbieDoubleChance`는 const가 아니라 static), `BotSettings.SetOverrides`(`For`가 덮어씀). 공지 띠는 `UI/Views/NoticeBanner`(코드로 만듦. 로비 `PollNotice`가 부름, 닫은 번호는 PlayerPrefs `GameLive.ClosedNotice`). 모두가 같이 계산해야 하는 규칙 숫자는 방 메시지가 바뀌어 아직 넣지 않았다 |
| 방과 게임 상태 데이터 | `State/` (`GameState`, `PlayerState`, `RoomSnapshot`, `RoomSummary`) |
| 맵 고르기 (방의 맵으로 보드 정하기) | 맵 이름과 고를 수 있는 맵은 `LobbyManager.Maps`, `MapAvailable`(맵 번호 = 순서, 초상화 `mapSprites` = `05.Art/UI/UI_Map_*`). 게임 시작 알림 `GameStartedBroadcast.mapId` → `SceneFlow.ToGame(mapId)` → `BoardManager.SelectBoard`(`defaultBoard`, `otherBoards`) |
| 보드, 땅, 카드 데이터 | `Board/`, `Property/`, `Card/` (데이터는 `Assets/04.ScriptableObject`). 땅 가격표는 `Resources/Data/properties.json`(id = 맵 번호 × 100 + 칸 번호), 땅 그림은 `Resources/PropertyImages/property_{id}`, 보드는 맵마다 `Board/*BoardInfo.asset` |
| 맵별 스테이지 그림 (v1.4.2 2번) | 그림은 `05.Art/Board`, `05.Art/Card`에 두고 맵마다 `Board/*BoardInfo.asset`(`BoardData`의 "맵별 그림")에 연결한다. 비어 있으면 원래 그림. 배경은 `BoardManager`의 `ApplyBackground`, 특수 칸은 `BoardTile`의 `ApplyStageArt`, 황금열쇠 카드의 이름, 설명, 그림은 `Card/CardDisplay`(화면에 카드를 보여 줄 때는 `CardData`의 값을 바로 쓰지 않고 이것을 거침. 맵마다 다른 이름과 설명도 이 파일. 카드 규칙은 두 맵 공통). 특수 칸 그림의 위치는 `BoardData`의 `islandOffset`, `worldTravelOffset`. 프랜차이즈 거리에서 무인도를 영업정지, 세계여행을 배달 출장으로 부르는 것은 `Board/StageText`(칸 이름이 들어가는 글은 `Loc.T(StageText.Of("..."))`로 쓴다) |
| 기부금 수령 칸의 쌓인 금액 칩 (v1.3.2) | `Board/CharityChip` (코드로 그리는 둥근 배경과 금액 글씨) ← `BoardController.SetCharityAmount` ← `BoardManager.RefreshCharityAmounts` |
| 웹 한글 입력 | `UI/Components/WebIMEInput` + `Assets/Plugins/WebGL/WebIMEInput.jslib` |
| 웹 클립보드 복사 | `Util/ClipboardCopy` + `Assets/Plugins/WebGL/WebClipboard.jslib` |
| 글꼴 도구, 동적 대체 글꼴 자동 비우기 | `Assets/Editor/FallbackFontTools`, `ExtractUsedChars` |
| 배포 창 (v1.3.3, `Tools > 배포`: 웹과 Windows 빌드, butler로 itch.io `html5`, `windows` 채널에 올리기) | 창은 `Assets/Editor/DeployWindow`, 빌드 전 확인(AppId, 개발 빌드, Name Files As Hashes, Brotli, 용량 우선 코드), 빌드, butler 올리기는 `Assets/Editor/DeployTasks`. 웹 빌드가 끝나면 첫 내려받기 용량을 기록에 적는다(`LogWebSize`). 결과는 `Builds/v{버전}/Web`, `Windows` |
| 개발용 창(에디터와 개발 빌드에서만) | `F1`: `UI/Debug/UIDebugPanel`, `F2`: `Network/Photon/PhotonDebugPanel` |

### 폴더

| 폴더 (`Assets/02.Scripts/`) | 역할 |
| --- | --- |
| `Manager/` | 씬별 매니저(타이틀, 로비, 게임)와 씬 이동 |
| `Rules/` | 호스트와 클라가 같이 쓰는 게임 규칙. 화면을 모른다 |
| `Host/` | 예전에 서버가 하던 일(방장 PC에서 실행) |
| `Network/` | Photon, PlayFab, 요청과 알림(DTO) |
| `State/` | 게임과 방의 상태 데이터 |
| `UI/` | 뷰(`Views`), 공통 컴포넌트(`Components`), 색과 연출(`Core`), 개발용 창(`Debug`) |
| `Board`, `Property`, `Card`, `Bot`, `Chat`, `Portrait`, `Screen`, `Util` | 이름 그대로 |

### 저장소 맨 위 폴더

- `tools/check_translations.py`: 번역표에 빠진 글을 찾는 점검 스크립트 (Unity 프로젝트 밖이라 `.meta`가 없다)

### 참고

- 영문화(한/영 전환)는 v1.1.3으로 배포했다. (PR #27) 계획과 결정은 기획서 9.3.
- 네트워크 버전은 `PhotonConnection.NetworkVersion`(현재 6, v1.3.3 접속 규칙에서 올림. 배포 전 작업 중에만 올리고, 자주 올리지 않는다). 방을 다루는 방식이 바뀌면 올려서 옛 빌드와 섞이지 않게 한다.
- 호스트 권위 방식과 요청 검증 순서는 [`docs/기획서.md`](docs/기획서.md) 5장.
- 카드 에셋(ScriptableObject)은 인스펙터에서 고친 뒤 **File → Save Project**를 해야 파일에 저장된다. 안 하면 커밋에 빠진다.