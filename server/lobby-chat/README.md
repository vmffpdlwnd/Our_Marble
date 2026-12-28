# 로비 채팅 서버

로비 전체 채팅(v1.4.0)과 음성 중계 접속 정보 발급(v1.4.1)을 맡는 Cloudflare Worker입니다. 규칙과 구조는 [`docs/기획서.md`](../../docs/기획서.md)의 "대화 시스템 (v1.4 계획)"에 있습니다.

- Worker(`src/index.js`의 `fetch`)가 `/lobby` WebSocket 연결을 받아 Durable Object 채팅방 하나(`LobbyChatRoom`)에 넘깁니다.
- 채팅방은 받은 메시지를 지금 로비에 있는 사람 모두에게 뿌리기만 합니다. 글자 수(60자), 도배 제한, 욕설 가리기(`src/filter.js`)는 여기서 합니다.
- **채팅은 저장하지 않습니다.** 지난 대화는 각자의 게임 메모리에만 있고, 로그인하면 비워집니다.
- 클라이언트는 로그인한 뒤 온라인인 동안(로비, 대기실, 인게임) 연결을 유지하고, 지금 로비에 있는지를 알려 줍니다. 대기실과 인게임에 있는 사람에게는 채팅을 보내지 않고, 로비 인원과 온라인 인원만 보냅니다.
- 닉네임은 클라이언트가 보낸 값이 아니라, 클라이언트가 보낸 PlayFab 세션 티켓으로 서버가 PlayFab에 물어 받습니다(사칭 방지). 온라인 차단(4~7단계) 중인 계정은 받지 않습니다.
- 이 서버가 꺼져도 게임은 그대로 됩니다. 클라이언트는 로비 채팅만 끕니다.

## 주고받는 글

연결 주소는 `wss://<Worker 주소>/lobby`입니다. 글은 JSON 한 줄이고 `t`가 종류입니다.

| 방향 | 글 | 설명 |
| --- | --- | --- |
| 클라이언트 → 서버 | `{ "t": "auth", "ticket": "...", "lobby": true }` | 연결하자마자 한 번. 10초 안에 안 보내면 끊습니다. `lobby`는 지금 로비에 있는지 |
| 클라이언트 → 서버 | `{ "t": "where", "lobby": false }` | 로비에 들어오거나 나갈 때 (대기실, 인게임으로 가면 `false`) |
| 클라이언트 → 서버 | `{ "t": "chat", "text": "..." }` | 채팅. 로비에 있을 때만 받습니다 |
| 서버 → 클라이언트 | `{ "t": "ready", "pid": "...", "name": "..." }` | 계정 확인 끝 |
| 서버 → 클라이언트 | `{ "t": "count", "lobby": 3, "online": 12 }` | 로비 인원과 온라인 인원. 사람이 들어오고 나가거나 자리를 옮길 때마다 |
| 서버 → 클라이언트 | `{ "t": "chat", "pid", "name", "text", "time", "mine" }` | 채팅 (로비에 있는 사람에게만). `mine`은 내가 보낸 글인지 |
| 서버 → 클라이언트 | `{ "t": "error", "code": "rate" \| "muted" \| "auth", "wait": 3000 }` | 너무 빠름(1초에 한 번), 도배로 30초 막힘(10초에 5번 넘음), 계정 확인 전 |

끊는 코드: `4001` 같은 계정이 다른 곳에서 접속, `4003` 계정 확인 실패, `4004` 온라인 차단, `4008` 계정 확인 시간 초과

## 음성 중계(TURN)

대기방과 인게임 음성은 서로 직접 연결하고, 직접 연결이 막히는 네트워크만 Cloudflare Realtime TURN이 중계합니다. 클라이언트(`Voice/VoiceIce`)가 음성에 참여할 때 `POST /turn`을 `X-Authorization: <PlayFab 세션 티켓>` 헤더로 부르면, Worker가 계정을 확인하고 4시간짜리 접속 정보(`{ "iceServers": [...] }`)를 돌려줍니다. 계정마다 1분에 5번까지입니다. 받지 못하면 클라이언트는 직접 연결만 씁니다.

**음성을 닫을 때**는 두 곳을 바꿉니다.

1. PlayFab Title Data의 `GameLive`에 `"voice": false`를 넣습니다. v1.4.2부터의 게임은 다음 로비 연결 때 음성 버튼을 숨기고 연결하지 않습니다.
2. `wrangler.jsonc`의 `VOICE_OFF`를 `"1"`로 바꾸고 `npx wrangler deploy`를 합니다. 중계를 아무에게도 주지 않아 옛 빌드도 중계를 쓰지 못합니다. (옛 빌드끼리 직접 연결되는 음성은 막지 못합니다)

처음 한 번 TURN 키를 만들어 Worker의 비밀 값으로 넣습니다.

1. Cloudflare 대시보드 → Realtime → TURN Server → TURN 키를 만듭니다. 키 ID와 API 토큰이 나오고, 토큰은 이때만 보입니다.
2. 이 폴더에서 `npx wrangler secret put TURN_KEY_ID`, `npx wrangler secret put TURN_KEY_API_TOKEN`을 실행해 값을 붙여 넣습니다.
3. `npx wrangler deploy`

키와 토큰은 저장소에 두지 않습니다. 내 PC에서 시험할 때는 `.dev.vars`에 `TURN_KEY_ID=...`, `TURN_KEY_API_TOKEN=...`을 넣습니다. TURN은 매달 1,000GB까지 무료이고 넘으면 GB당 요금이 있습니다(바뀔 수 있으니 대시보드에서 확인).

## 처음 한 번

1. [Node.js](https://nodejs.org/) 20 이상을 설치합니다.
2. 이 폴더(`server/lobby-chat`)에서 `npm install`
3. `npx wrangler login` (브라우저에서 Cloudflare 계정으로 로그인)

Cloudflare 키나 토큰은 저장소에 두지 않습니다. `wrangler login`이 내 PC에만 저장합니다.

## 내 PC에서 시험하기

1. 이 폴더에 `.dev.vars` 파일을 만들고 `DEV_SKIP_AUTH=1` 한 줄을 넣습니다. (저장소에 올라가지 않습니다)
2. `npm run dev` → `ws://127.0.0.1:8787/lobby`에 서버가 뜹니다.
3. `DEV_SKIP_AUTH`가 켜져 있으면 `auth`의 `ticket` 자리에 아무 닉네임이나 넣어도 그 이름으로 들어갑니다. 진짜 티켓 확인을 건너뛰므로 PlayFab 없이 시험할 수 있습니다. 이 값은 `localhost`로 들어온 연결에서만 먹히고, 배포된 서버에서는 무시됩니다.

욕설 필터만 확인할 때는 `npm test`

## 배포

지금 배포된 주소는 `https://our-marble-lobby-chat.azzu305.workers.dev`이고(2026-12-12 첫 배포), 클라이언트는 `wss://our-marble-lobby-chat.azzu305.workers.dev/lobby`로 연결합니다(`LobbyChatClient.ServerUrl`). 이 주소를 브라우저로 열면 `Not found`가 나오는 것이 정상입니다(`/lobby` WebSocket만 받습니다).

서버 코드(`src/`, `wrangler.jsonc`)를 바꾸면 그 버전의 마지막 할 일("배포 전 서버 적용과 확인")에서 다시 배포합니다. (기획서 "서버 쪽을 바꾸는 규칙") 이미 배포된 서버는 지금 나가 있는 게임에 영향이 없습니다(로비 채팅이 없는 빌드는 연결하지 않습니다).

```
npx wrangler deploy
```

배포가 바뀌어도 주소는 그대로입니다. Worker 이름(`wrangler.jsonc`의 `name`)이나 Cloudflare 계정을 바꾸면 주소가 바뀌므로 `LobbyChatClient.ServerUrl`도 같이 고칩니다.

## 무료 범위

Workers Free 플랜에서 돌아갑니다. Durable Object는 무료 플랜에서 SQLite 저장소로만 만들 수 있어서 `wrangler.jsonc`의 `new_sqlite_classes`로 만들었습니다. 요청은 하루 10만 번까지이고(받는 WebSocket 메시지는 20개를 요청 1번으로 셉니다), 넘으면 그날은 연결이 실패하고 UTC 0시에 풀립니다. 아무도 말하지 않을 때는 채팅방이 잠들어(WebSocket Hibernation) 시간 비용이 들지 않습니다. 대기실과 인게임에서도 연결을 유지하지만, 그동안 오가는 글은 자리를 옮길 때의 `where`와 인원 알림뿐이라 요청이 거의 늘지 않습니다. 무료 범위는 바뀔 수 있으므로 배포 전에 Cloudflare 대시보드와 문서에서 확인합니다.