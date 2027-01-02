# 우리의 주사위 여행 (Our Dice Trip)

저장소 이름은 `Our_Marble`입니다. 전 이름은 "우리의 마블 포지"입니다.

> [Our-Marble/our-marble-client](https://github.com/Our-Marble/our-marble-client)를 포크한 프로젝트입니다.
> 원본의 화면·연출·규칙을 바탕으로, **별도 서버 없이 방장이 게임 규칙을 돌리는 멀티플레이**(Photon Fusion Shared 모드)로 개조했습니다. 계정과 전적은 PlayFab을 씁니다.

**[지금 플레이하기 (itch.io)](https://vmffpdlwnd35.itch.io/our-dice-trip)** · 브라우저에서 바로 실행되고, Windows(.exe)용도 내려받을 수 있습니다.

## 소개

"모두의 마블"을 모티브로 한 **2~4인 온라인 보드게임**입니다. 서버 프로그램 없이 게임 파일 하나만 켜서 친구와 바로 플레이하는 것이 목표입니다. 닉네임만 입력해 바로 시작할 수 있고, 원하면 이메일 계정으로 올려 다른 기기에서도 같은 계정을 쓸 수 있습니다.

## 원본과 달라지는 점

| 항목 | 원본 | 이 프로젝트 |
| --- | --- | --- |
| 구조 | Java/Spring 전용 서버가 판정 | 방장(마스터 클라이언트)이 판정 |
| 멀티 | WebSocket 직접 구현 | Photon Fusion (Shared 모드) |
| 로그인 | JWT, 이메일 인증 | 닉네임만 입력해 바로 시작 (PlayFab 익명 계정), 원하면 이메일 계정 (가입은 메일에서 비밀번호를 정하는 2단계, 인증 코드는 없음) |
| 전적 | 서버 DB | PlayFab 통계 (플레이 횟수, 승리 횟수) |
| 방 저장소 | Redis | Photon 세션 (방 코드 8자리) |
| 규칙 코드 | 서버(Java) | C#으로 복귀 |
| 맵 | 도시 탐험 1개 | 도시 탐험, 프랜차이즈 거리 (가상의 가게로 채운 2맵) |

## 문서

- [기획서](docs/기획서.md): 목표, 범위, 구조, 게임 규칙, 작업 순서
- [작업 규칙](docs/작업규칙.md): 깃 규칙과 작업 방식 (AI와 함께 작업할 때 먼저 읽는다)
- [작업 현황](docs/작업현황.md): 진행 중인 작업, 브랜치, 할 일
- [CLAUDE.md](CLAUDE.md): AI가 작업 전에 읽는 안내서 (기능이 어느 파일에 있는지 지도)

## 현재 상태

**itch.io에는 v1.4.2가 배포돼 있습니다 (웹 브라우저, Windows .exe).** 친구와 함께 하는 멀티플레이, PlayFab 계정과 전적, 한국어와 영어 전환, 파산 신청, 보관형 황금열쇠, 새 스테이지 **프랜차이즈 거리**(방을 만들 때 맵을 고릅니다), 순위 보정, 뉴비 옵션, 봇 성향, 방 비밀번호, 자리 비움 버튼, 보드 정보 표시(기부금 수령 칸에 쌓인 금액, 무인도에 남은 턴), 서버가 확인하는 전적(호스트 보고와 맞대조, 봇전은 기록하지 않음), 한 기기 로그인과 다른 기기 이어하기, 이메일 변경, 경고와 제재 단계, 로비 전체 채팅과 게임 중 텍스트 채팅, 플레이어 신고, 문의하기와 계정 번호 복사, 구버전 업데이트 안내, 대기방과 게임 중 음성 채팅, 규칙 안내, 내 정보 창(닉네임 변경, 업적, 계정에 저장되는 친구와 차단), 플레이어 정보 창과 차단, 화면 설정(Windows), 캐릭터 꾸미기(무료 옷, 피부색, 머리 색), 처음 하는 사람을 위한 따라 하기 안내, 결과 화면 우승 연출을 쓸 수 있습니다. 서버 점검 중이거나 온라인을 할 수 없는 구버전이면 혼자 하기로 시작하고, 로비나 대기방에 있는 동안 점검이 시작돼도 알려 줍니다. (점검 중에는 새 게임을 시작할 수 없고, 하던 게임은 끝까지 할 수 있습니다) 배포 내용은 itch.io 페이지의 Changelog에, 진행 중인 작업과 할 일은 [작업 현황](docs/작업현황.md)에 있습니다. Photon이나 PlayFab에 연결하지 못하면 자동으로 혼자 하기(오프라인)로 전환됩니다.

## 기술 스택

Unity 6 (6000.3), C#, URP 2D, uGUI, TextMesh Pro, DOTween, Newtonsoft.Json

멀티플레이는 Photon Fusion 2.1(Shared 모드), 계정과 전적은 PlayFab(REST 호출, SDK 없음)을 씁니다. 웹(WebGL)에서는 Photon이 Shared 모드를 권장해서 정했습니다.

## 멀티플레이 설정 (개발자용)

코드만 받아서는 온라인이 켜지지 않습니다. 처음 한 번 아래를 해 둡니다. (연결되지 않으면 혼자 하기로 동작하므로, 설정 전에도 게임은 열립니다)

| 어디 | 설정 |
| --- | --- |
| 이 PC의 Unity | Fusion Hub에서 Photon **AppId**를 입력합니다. 이 값이 든 `PhotonAppSettings.asset`은 `.gitignore`에 들어 있어 저장소에 올라가지 않으므로 **PC마다 한 번** 입력해야 합니다. |
| Photon 대시보드 (Fusion 앱 > Authentication) | `Custom Server`를 선택하고 인증 주소를 `https://{TitleId}.playfabapi.com/photon/authenticate`로 지정합니다. (Photon 문서는 익명 접속 허용을 끄기를 권합니다) |
| PlayFab Game Manager > Add-ons | **Photon 애드온**을 설치합니다. Realtime App ID에는 Fusion 앱의 AppId를, Chat App ID에는 Chat 타입으로 만든 앱의 ID를 넣습니다. (입력칸이 필수로 요구하며 채팅 기능은 쓰지 않습니다) |
| PlayFab Game Manager > Settings > API Features | `Disable Player Creation`의 Custom ID 항목을 **해제**하고(익명 계정 자동 생성), `Allow client to post player statistics`를 **켭니다**(전적 기록). |
| PlayFab 통계 | `Games`, `Wins`는 **미리 만들지 않습니다.** 집계 방식은 기본값(Last)을 그대로 둡니다. `Sum`으로 바꾸면 코드가 더한 합계를 쓰므로 두 번 더해집니다. |

- PlayFab Title ID는 `PlayFabConfig.cs`에 들어 있습니다. 공개돼도 되는 값입니다.
- **PlayFab Secret Key와 Photon의 secret 값은 코드, 설정 파일, 저장소 어디에도 넣지 않습니다.**

### 여러 클라이언트로 시험하기

- 같은 PC에서 빌드를 여러 개 띄우면 저장 공간을 같이 써서 같은 계정이 됩니다. 두 번째부터는 실행 인자로 번호를 줍니다. 예: `Our_Marble.exe -userSlot 2` (에디터는 저장 공간이 따로라 필요 없습니다)
- `F2`: 개발용 테스트 창 (에디터와 개발 빌드에서만). 연결 상태, PlayFab 로그인, **끊김 흉내**와 **연결 실패 흉내**(인터넷을 끄지 않고 끊김 처리와 혼자 하기 전환을 확인. 연결 실패 흉내는 처음 연결 기준으로 약 12초 뒤에 혼자 하기로 바뀝니다), 이메일 계정 시험이 들어 있습니다.
- 한 PC에서 에디터와 웹으로 시험할 때는 **서로 다른 계정**이어야 합니다. (같은 PlayFab 계정은 한 번에 한 곳에서만 방에 들어갈 수 있습니다. 웹은 시크릿 창이나 다른 브라우저로 구분합니다)
- 방 목록이 서로 보이려면 두 빌드의 **네트워크 버전**이 같아야 합니다. (`PhotonConnection.NetworkVersion`) 방을 다루는 방식이 바뀌면 올려서 옛 빌드와 섞이지 않게 합니다.

### 알려진 한계

- 웹(WebGL)에서는 브라우저가 뒤로 간 탭의 실행을 멈추고 Photon이 약 10초 넘게 신호가 없으면 연결을 끊습니다. 탭이 돌아오면 대기방과 게임 중 모두 같은 방에 자동으로 다시 들어가지만, 방장이 혼자 있는 방은 사라져 돌아올 수 없습니다. 방장은 게임 탭을 앞에 두거나, 창이 뒤로 가도 계속 실행되는 Windows(.exe)를 쓰세요.
- 웹(WebGL)의 한글 입력은 입력칸 위에 투명한 HTML 입력칸을 겹쳐 브라우저가 한글 조합(IME)을 처리하게 하는 방식입니다. (`WebIMEInput`) 화면의 커서는 Unity 입력칸의 것이라 글자 중간을 고칠 때 위치가 맞지 않을 수 있습니다. 모바일 브라우저는 이 방식을 쓰지 않으며 확인하지 않았습니다. Windows 빌드는 원래대로입니다.
- 웹에서 대기방의 방 코드 복사는 브라우저에 직접 복사를 시키는 방식입니다. (`WebClipboard.jslib`) 웹 빌드에서 확인했고, Safari와 모바일 브라우저는 확인하지 않았습니다. 브라우저가 막으면 복사 대신 코드가 화면에 보입니다.
- 사람이 혼자(봇만) 있는 방은 그 사람이 끊기면 방이 사라져 돌아올 수 없습니다. (사람이 없는 방을 살려 둘 이유가 없어서 의도한 동작입니다)
- 파산한 사람은 게임에서 나가거나 연결이 끊기면 그 게임에 다시 들어올 수 없습니다. (관전만 하던 사람이라 의도한 동작입니다)
- 진행 중인 게임을 다른 기기에서 이어서 할 수는 없습니다. (이어하기는 그 기기에 저장된 방 코드를 씁니다)
- 전적은 클라이언트가 올리는 방식이라 조작할 수 있습니다.
- 이메일 가입은 메일에서 비밀번호를 정해야 끝나므로 없는 주소로는 가입을 끝낼 수 없습니다. 다만 한 번 연결한 이메일은 바꿀 수 없어서, 잘못 넣었다면 "새 계정으로 시작"해야 하고 그 계정의 기록은 이 기기에서 사라집니다. 이미 쓰는 이메일로 가입(1단계)을 시도하면 막지 않고 비밀번호를 정하는 메일을 보내 로그인으로 이어 줍니다. (가입 기다림은 그 기기에만 저장되므로, 다른 기기에서 이어 갈 때도 이 방법을 씁니다)

## 원작 팀

이 프로젝트는 아래 팀이 만든 "우리의 마블"을 바탕으로 합니다.

| 이름 | 담당 |
| --- | --- |
| 김건욱 | 클라이언트 코어·네트워크, 배포 |
| 한수정 | 서버 네트워크·로비, Redis·다중 서버 |
| 이근희 | 서버 게임 로직, 봇, 타이머 |
| 김현규 | 클라이언트 UI·연출, 대기방 채팅 |
| 김희정 | 서버 인증·전적, 보드·캐릭터 비주얼 |

## 개발 시 주의

- 처음 연 뒤 `.meta` 생성과 컴파일 에러를 확인하고 커밋합니다.
- 웹 전용 코드(`Assets/Plugins/WebGL/*.jslib`와 C#의 `#if UNITY_WEBGL && !UNITY_EDITOR`)는 Windows(.exe)와 에디터에 영향을 주지 않도록 분리합니다. 웹은 빌드해서 확인합니다.
- 화면에 보이는 한국어 글은 번역할 수 있게 씁니다. 코드에서는 `Loc.T("문장")`, 씬과 프리팹에 적은 글은 자동으로 묶이고, 영어는 `Assets/Resources/Localization/en.txt`에 "한국어 문장, 탭, 영어 문장"으로 추가합니다. 빠진 글은 `python3 tools/check_translations.py`(PyYAML 필요)로 찾습니다.
- 아래 파일은 Unity가 자동으로 바꾸므로 커밋에서 제외합니다.
  - `Packages/packages-lock.json`
- TextMeshPro 폰트(`Maplestory Bold`, `Maplestory Light`, `Pretendard`)는 **Static**이라 `Assets/Editor/FontChars.txt`에 있는 글자만 들어 있습니다. 이 목록은 `Tools > Font > Extract Used Chars`가 만들며, 기본 ASCII, `Assets/Editor/FontCharsBase.txt`(Maplestory가 실제로 그려 주는 한글 음절 2,479자와 자모 93자 전부), 프로젝트에 쓰인 한글을 합칩니다. 씬, 프리팹, 에셋 파일은 한글을 `\uD1B5`처럼 이스케이프로 저장하므로 도구가 풀어서 읽습니다.
  - `Maplestory`는 한글 11,172자 중 2,479자만 그려져 있고 나머지 8,693자(아주 드문 글자 대부분)는 **빈 그림이라 보이지 않습니다.** 그 글자는 **동적 대체 글꼴**(`Pretendard Dynamic SDF`, TMP Settings의 Fallback Font Assets에 등록)이 실행 중에 그려 줍니다. 처음 한 번 `Tools > Font > Create Dynamic Fallback Font`로 만들고 등록합니다. (`Pretendard`는 11,172자를 모두 그립니다.)
  - 정적 글꼴을 다시 만들 때는 Font Asset Creator에서 같은 원본 글꼴로 Atlas Population Mode: Static, Render Mode: SDFAA, Character Set: Characters from File(`FontChars.txt`)로 만듭니다. 권장 값은 `Maplestory Bold`가 샘플링 64, 여백 6, 4096×4096이고 `Maplestory Light`가 샘플링 56, 여백 5, 4096×4096입니다. 생성이 끝나면 **Characters Packed가 전체 글자 수와 같은지** 확인하고, 모자라면 샘플링을 낮춥니다.
  - 대체 글꼴은 에디터에서 실행하거나 빌드하면 그린 글자(방 목록의 `·`, 게임 중의 `●` 같은 기호)가 에셋에 저장되어 파일이 바뀐 것으로 잡힙니다. 그래서 **에디터에서 플레이를 멈출 때, Unity에서 다른 프로그램(Fork 등)으로 넘어갈 때, 에디터를 종료할 때 글자판을 자동으로 비웁니다.** (`FallbackFontTools`) 빌드에는 영향이 없습니다. 에디터가 비정상으로 종료됐거나 이 기능을 넣기 전에 쌓인 글자는 `Tools > Font > Reset Dynamic Fallback Font Data`로 비웁니다.
- 같은 파일이 계속 잡히면 `git update-index --skip-worktree <경로>`로 숨깁니다.

## 빌드와 배포 (웹, Windows)

배포는 에디터의 **배포 창(`Tools > 배포`)**으로 합니다. 버튼 하나로 웹(WebGL)과 Windows를 차례로 빌드하고, itch.io 공식 업로드 도구 **butler**로 두 채널(`vmffpdlwnd35/our-dice-trip:html5`, `vmffpdlwnd35/our-dice-trip:windows`)에 올립니다. zip은 만들지 않습니다.

**처음 한 번 PC마다**

- [butler](https://itch.io/docs/butler/)를 설치하고 PATH에 넣습니다. PATH에 없으면 배포 창의 "찾기..."로 butler 위치를 고릅니다. (이 PC의 `EditorPrefs`에만 저장됩니다)
- 명령 프롬프트에서 `butler login`을 한 번 합니다. 로그인 키는 butler가 PC에 보관하므로 저장소에는 두지 않습니다.
- Fusion Hub에서 Photon AppId를 넣어 둡니다. (위 "개발 설정". AppId가 비어 있으면 배포 창이 빌드하지 않습니다)
- itch.io 웹 채널은 처음 올린 뒤 한 번만 "브라우저에서 실행(This file will be played in the browser)"을 체크합니다. 같은 채널로 올리면 설정이 유지됩니다.

**배포할 때**

1. 배포 창에서 Version을 올리고 "적용"합니다. (`Edit > Project Settings > Player > Other Settings`의 Version이 바뀝니다. "+1"은 마지막 자리를 하나 올립니다) itch.io에 보이는 버전도 이 값으로 맞춰집니다(`--userversion`).
2. 네트워크 버전(`PhotonConnection.NetworkVersion`)은 코드에서만 바꾸고, 창에는 지금 값만 보입니다. 올린 배포라면 새 빌드를 올린 뒤 PlayFab Title Data `Maintenance`의 `minNetworkVersion`을 바꿉니다.
3. "웹 + Windows 빌드하고 올리기"를 누릅니다. 웹만, Windows만 하는 버튼과 "빌드만 하고 올리지 않기"(확인용 빌드)도 있습니다.
   - 대상마다 활성 플랫폼을 바꾸고, Unity가 다시 컴파일한 뒤 이어서 빌드합니다. 지금 플랫폼을 먼저 빌드해서 전환은 한 번이고, 끝나면 마지막에 빌드한 플랫폼이 활성으로 남습니다. 전환할 때 몇 분 걸리니 그동안 다른 작업은 하지 않습니다. 멈추려면 "빌드 멈추기"를 누릅니다.
   - 배포 빌드는 위쪽 "플랫폼" 프로필로 합니다. 따로 만든 빌드 프로필이 활성이면 창이 빌드하지 않습니다.
4. 올리기가 끝나면 itch.io가 처리(processing)한 뒤 페이지에 반영됩니다. Changelog(데브로그)는 사람이 씁니다.

**배포 창이 확인하는 것**

- Photon AppId가 비어 있으면 빌드하지 않습니다. (`PhotonAppSettings.asset`이 저장소에 없어서, 새 PC에서 넣지 않고 빌드하면 온라인이 안 되는 빌드가 올라가기 때문입니다)
- Development Build가 켜져 있으면 끄고 빌드할지 묻습니다. (개발용 창 F1, F2와 상태 비교 로그는 에디터와 개발 빌드에서만 나옵니다)
- 웹 빌드는 **Name Files As Hashes를 켜고** 압축(Compression Format)은 **Brotli**로 둡니다(itch.io와 크레이지게임 모두). 꺼져 있거나 다르면 창이 맞추고, 바뀐 `ProjectSettings.asset`은 커밋합니다. (파일 이름이 빌드마다 달라져서 브라우저가 옛 파일을 쓰지 않습니다)
- 웹 배포 빌드는 코드도 **용량 우선**으로 맞춥니다(IL2CPP Optimize Size, Code Optimization의 Disk Size with LTO). 내려받는 크기가 줄고 빌드는 더 오래 걸립니다. 개발 빌드는 Code Optimization을 바꾸지 않습니다.
- 웹 빌드가 끝나면 기록에 **첫 내려받기 용량**(파일 종류별)과 필요할 때 받는 배경음 용량을 적습니다. 버전마다 비교해 갑자기 늘지 않았는지 봅니다.
- butler가 없거나 로그인하지 않았으면 빌드만 하고 올리기 전에 멈춥니다.
- 둘 중 하나라도 빌드가 실패하면 아무것도 올리지 않습니다. (웹과 Windows 버전이 엇갈리지 않게)
- Development Build는 빌드를 시작할 때 정한 값을 웹과 Windows에 똑같이 씁니다. (Unity 6은 플랫폼마다 값이 따로라서, 두 번째 플랫폼에서 개발 빌드가 섞이지 않게)
- 활성 플랫폼(Unity 제목 줄)과 빌드 대상이 다르면 빌드하지 않습니다. 플랫폼은 창이 바꿉니다.

**그 밖에**

- Build Settings에 씬을 `LoginScene`, `LobbyScene`, `GameScene` 순서로 등록해 둡니다. (`SceneFlow`가 등록된 씬만 불러오고, 씬 이름이 아니라 **경로**로 구분합니다. 씬 파일을 옮기거나 이름을 바꾸면 `SceneFlow`의 경로도 같이 고칩니다)
- 결과는 `Builds/v{버전}/Web`, `Builds/v{버전}/Windows`에 만듭니다. (`Builds/`는 `.gitignore`에 포함) 빌드할 때마다 그 폴더를 비우고 새로 만듭니다.
- 빌드 대상을 오가면 Unity가 `ProjectSettings/UnityConnectSettings.asset`을 바꿉니다. 의미 없는 변경이라 커밋에서 제외합니다. (창은 지금 열린 대상을 마지막에 빌드해서, 끝나면 원래 대상으로 돌아와 있습니다)
- 웹 빌드에서도 Photon과 PlayFab 요청이 막히지 않는 것을 v1.1에서 확인했습니다. 배포 환경이나 브라우저가 바뀌면 다시 확인합니다.
- Windows는 itch.io 앱(itch app)으로 설치한 사람에게 새 버전이 자동으로 받아집니다. 직접 받은 .exe는 다시 받아야 합니다. 서명하지 않은 exe는 처음 실행할 때 Windows 보호(SmartScreen) 경고가 뜨며, "추가 정보 → 실행"으로 넘어갑니다.