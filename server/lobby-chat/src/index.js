// 로비 전체 채팅 서버 (v1.4.0 2번, 기획서 "대화 시스템 (v1.4 계획)")
//
// Photon Fusion 로비는 방 밖의 사람끼리 메시지를 보낼 수 없어서, 로비 채팅만 이 서버를 둔다.
// Cloudflare Worker가 WebSocket 연결을 받아 Durable Object 채팅방 하나(LobbyChatRoom)에 넘기고,
// 채팅방은 받은 메시지를 접속한 사람 모두에게 뿌리기만 한다. 이 서버가 꺼져도 게임은 그대로 된다.
//
// 주고받는 글 (JSON 한 줄, t가 종류)
//   클라이언트 → 서버
//     { "t": "auth", "ticket": "<PlayFab 세션 티켓>" }   연결하자마자 한 번. 10초 안에 안 보내면 끊는다
//     { "t": "chat", "text": "안녕하세요" }
//   서버 → 클라이언트
//     { "t": "ready", "pid": "...", "name": "철수" }      계정 확인 끝
//     { "t": "history", "items": [ chat, ... ] }         지난 메시지 (오래된 것부터)
//     { "t": "chat", "pid": "...", "name": "철수", "text": "...", "time": 1765262400000, "mine": true }
//     { "t": "error", "code": "rate" | "muted" | "auth", "wait": 3000 }
//   끊는 코드: 4001 다른 곳에서 같은 계정으로 접속, 4003 계정 확인 실패, 4004 온라인 차단, 4008 계정 확인 시간 초과

import { DurableObject } from "cloudflare:workers";
import { maskBadWords } from "./filter.js";

const MAX_LENGTH = 60;            // 한 번에 보낼 수 있는 글자 수. 클라이언트 ChatService.MaxLength와 같게 둔다
const MAX_FRAME = 2048;           // 받는 글 한 줄의 최대 길이. 이보다 길면 읽지 않고 버린다
const HISTORY_SIZE = 30;          // 새로 들어온 사람에게 보여 줄 지난 메시지 수
const AUTH_TIMEOUT_MS = 10_000;   // 연결 뒤 계정 확인을 기다리는 시간

// 도배 제한: 1초에 한 번까지, 10초에 5번을 넘기면 30초 동안 막는다
const MIN_INTERVAL_MS = 1_000;
const BURST_WINDOW_MS = 10_000;
const BURST_MAX = 5;
const MUTE_MS = 30_000;

// 온라인 차단 단계 (클라이언트 SanctionRules.FirstOnlineBanLevel과 같다)
const FIRST_ONLINE_BAN_LEVEL = 4;

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (url.pathname !== "/lobby") return new Response("Not found", { status: 404 });

    // WebSocket이 아닌 요청은 채팅방(요청마다 비용이 드는 Durable Object)에 넘기기 전에 돌려보낸다
    if (request.headers.get("Upgrade") !== "websocket") {
      return new Response("Expected WebSocket", { status: 426 });
    }

    // 로비 채팅방은 하나뿐이라 이름을 고정한다
    return env.LOBBY_CHAT.getByName("lobby").fetch(request);
  },
};

/**
 * 로비 채팅방. WebSocket Hibernation API를 써서, 아무도 말하지 않을 때는 잠들어 비용이 들지 않게 한다.
 * 잠들었다 깨면 생성자가 다시 돌므로, 연결마다의 정보(계정, 도배 기록)는 메모리가 아니라 소켓 첨부(attachment)에 둔다.
 */
export class LobbyChatRoom extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.history = [];
    // 지난 메시지는 저장소에 둔다. 잠들었다 깨도 새로 들어온 사람에게 보여 줄 수 있게
    ctx.blockConcurrencyWhile(async () => {
      this.history = (await ctx.storage.get("history")) ?? [];
    });
  }

  async fetch(request) {
    const [client, server] = Object.values(new WebSocketPair());
    this.ctx.acceptWebSocket(server);
    server.serializeAttachment({ joinedAt: Date.now(), local: isLocalRequest(request) });

    // 계정 확인을 보내지 않고 연결만 붙잡고 있는 소켓을 끊으려고 알람을 건다
    if ((await this.ctx.storage.getAlarm()) == null) {
      await this.ctx.storage.setAlarm(Date.now() + AUTH_TIMEOUT_MS);
    }
    return new Response(null, { status: 101, webSocket: client });
  }

  async webSocketMessage(ws, raw) {
    if (typeof raw !== "string" || raw.length > MAX_FRAME) return;

    let msg;
    try { msg = JSON.parse(raw); } catch { return; }
    if (msg == null || typeof msg !== "object") return;

    const state = ws.deserializeAttachment() ?? {};
    if (msg.t === "auth") return this.handleAuth(ws, state, msg.ticket);
    if (msg.t === "chat") return this.handleChat(ws, state, msg.text);
  }

  async webSocketClose(ws, code, reason) {
    // 끊는 인사를 마무리한다. 보낼 수 없는 코드(1005, 1006 등)는 코드 없이 닫는다
    try {
      if (code >= 1000 && code < 5000 && ![1004, 1005, 1006, 1015].includes(code)) ws.close(code, reason);
      else ws.close();
    } catch { /* 이미 닫혔으면 할 일이 없다 */ }
  }

  async webSocketError() { /* 끊긴 소켓은 getWebSockets에서 빠지므로 따로 정리할 것이 없다 */ }

  /** 계정 확인을 보내지 않은 채 시간이 지난 소켓을 끊는다. 아직 기다리는 소켓이 있으면 알람을 다시 건다. */
  async alarm() {
    const now = Date.now();
    let next = null;
    for (const ws of this.ctx.getWebSockets()) {
      const state = ws.deserializeAttachment() ?? {};
      if (state.pid) continue;
      // 알람은 정해진 시각보다 조금 일찍 울릴 수 있어서(Workers의 시계는 거칠다) 1초 여유를 둔다
      const deadline = (state.joinedAt ?? 0) + AUTH_TIMEOUT_MS;
      if (now >= deadline - 1_000) closeSafely(ws, 4008, "auth timeout");
      else next = next == null ? deadline : Math.min(next, deadline);
    }
    if (next != null) await this.ctx.storage.setAlarm(next);
  }

  // ───────────── 계정 확인 ─────────────

  async handleAuth(ws, state, ticket) {
    if (state.pid) return; // 이미 확인했다
    if (typeof ticket !== "string" || ticket.length === 0 || ticket.length > 1024) {
      return closeSafely(ws, 4003, "auth failed");
    }

    const account = await this.verify(ticket, state.local);
    if (account == null) return closeSafely(ws, 4003, "auth failed");
    if (account.banned) return closeSafely(ws, 4004, "banned");

    // 같은 계정은 연결 하나만 둔다 (로그인은 한 기기에서만과 같은 생각. 나중에 연결한 쪽이 이긴다)
    for (const other of this.ctx.getWebSockets()) {
      if (other === ws) continue;
      if ((other.deserializeAttachment() ?? {}).pid === account.pid) closeSafely(other, 4001, "replaced");
    }

    ws.serializeAttachment({ ...state, pid: account.pid, name: account.name, sends: [], mutedUntil: 0 });
    sendSafely(ws, { t: "ready", pid: account.pid, name: account.name });
    sendSafely(ws, { t: "history", items: this.history.map(item => ({ ...item, mine: item.pid === account.pid })) });
  }

  /**
   * 세션 티켓으로 PlayFab에 계정을 묻는다. 닉네임을 클라이언트가 보낸 값이 아니라 서버가 받은 값으로 쓰려고(사칭 방지).
   * Client API를 티켓으로 부르므로 Secret Key가 필요 없다.
   * 돌려주는 값: { pid, name, banned } 또는 확인 실패면 null
   */
  async verify(ticket, local) {
    // 내 PC에서 wrangler dev로 시험할 때만, 티켓 자리에 닉네임을 넣으면 그 이름으로 들어간다 (.dev.vars의 DEV_SKIP_AUTH)
    if (local && this.env.DEV_SKIP_AUTH === "1") {
      const name = ticket.slice(0, 16);
      return { pid: "dev-" + name, name, banned: false };
    }

    const info = await callPlayFab(this.env, "Client/GetAccountInfo", ticket, {});
    const pid = info?.AccountInfo?.PlayFabId;
    if (!pid) return null;
    const name = extractNickname(info.AccountInfo.TitleInfo?.DisplayName ?? "");

    // 온라인 차단(4~7단계) 중이면 받지 않는다. 읽지 못하거나 값이 깨졌으면 제재가 없는 것으로 본다(클라이언트 SanctionRules와 같다)
    const data = await callPlayFab(this.env, "Client/GetUserReadOnlyData", ticket, { Keys: ["Sanction"] });
    return { pid, name, banned: isOnlineBanned(data?.Data?.Sanction?.Value) };
  }

  // ───────────── 채팅 ─────────────

  async handleChat(ws, state, text) {
    if (!state.pid) return sendSafely(ws, { t: "error", code: "auth" });

    text = cleanText(text);
    if (text.length === 0) return;

    // 도배 제한
    const now = Date.now();
    if (now < (state.mutedUntil ?? 0)) {
      return sendSafely(ws, { t: "error", code: "muted", wait: state.mutedUntil - now });
    }
    const sends = (state.sends ?? []).filter(time => now - time < BURST_WINDOW_MS);
    const last = sends.length > 0 ? sends[sends.length - 1] : 0;
    if (now - last < MIN_INTERVAL_MS) {
      return sendSafely(ws, { t: "error", code: "rate", wait: MIN_INTERVAL_MS - (now - last) });
    }
    sends.push(now);
    if (sends.length > BURST_MAX) {
      ws.serializeAttachment({ ...state, sends: [], mutedUntil: now + MUTE_MS });
      return sendSafely(ws, { t: "error", code: "muted", wait: MUTE_MS });
    }
    ws.serializeAttachment({ ...state, sends });

    const item = { pid: state.pid, name: state.name, text: maskBadWords(text), time: now };
    this.history.push(item);
    if (this.history.length > HISTORY_SIZE) this.history.splice(0, this.history.length - HISTORY_SIZE);
    await this.ctx.storage.put("history", this.history);

    // 계정 확인이 끝난 사람에게만 뿌린다. 내가 보낸 글인지(mine)는 받는 사람마다 다르다
    for (const other of this.ctx.getWebSockets()) {
      const otherPid = (other.deserializeAttachment() ?? {}).pid;
      if (!otherPid) continue;
      sendSafely(other, { t: "chat", ...item, mine: otherPid === item.pid });
    }
  }
}

// ───────────── 도우미 ─────────────

/** PlayFab Client API를 세션 티켓으로 부른다. 실패하면 null. */
async function callPlayFab(env, path, ticket, body) {
  try {
    const res = await fetch(`https://${env.PLAYFAB_TITLE_ID}.playfabapi.com/${path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Authorization": ticket },
      body: JSON.stringify(body),
    });
    if (!res.ok) return null;
    const json = await res.json();
    return json?.data ?? null;
  } catch {
    return null;
  }
}

/** 표시 이름에서 닉네임만 꺼낸다. (철수#C2A9 → 철수) 클라이언트 PlayFabProfile.ExtractNickname과 같다 */
function extractNickname(displayName) {
  const index = displayName.lastIndexOf("#");
  return index > 0 ? displayName.substring(0, index) : displayName;
}

/** 읽기 전용 데이터 Sanction(JSON)이 지금 온라인 차단 중인지. 예: { "level": 4, "until": 1765262400000 } */
function isOnlineBanned(json) {
  if (typeof json !== "string" || json.trim() === "") return false;
  try {
    const value = JSON.parse(json);
    const level = Number(value?.level);
    const until = Number(value?.until);
    return Number.isFinite(level) && level >= FIRST_ONLINE_BAN_LEVEL && Number.isFinite(until) && Date.now() < until;
  } catch {
    return false;
  }
}

/** 줄바꿈과 보이지 않는 글자를 빼고, 앞뒤 공백을 지우고, 글자 수를 자른다. */
function cleanText(text) {
  if (typeof text !== "string") return "";
  text = text.replace(/[\u0000-\u001F\u007F\u200B-\u200F\u2028-\u202E\u2060-\u206F\uFEFF]/g, " ").trim();
  return text.length > MAX_LENGTH ? text.substring(0, MAX_LENGTH) : text;
}

/** wrangler dev로 내 PC에서 띄운 서버에 들어온 요청인지. (시험용 계정 확인 건너뛰기를 배포된 서버에서 막으려고) */
function isLocalRequest(request) {
  const host = new URL(request.url).hostname;
  return host === "localhost" || host === "127.0.0.1" || host === "[::1]";
}

function sendSafely(ws, message) {
  try { ws.send(JSON.stringify(message)); } catch { /* 끊기는 중인 소켓 */ }
}

function closeSafely(ws, code, reason) {
  try { ws.close(code, reason); } catch { /* 이미 닫혔다 */ }
}