// 웹(WebGL) 빌드에서 로비 채팅 서버와 이어지는 브라우저 WebSocket (v1.4.0 3번).
// Unity 웹 빌드는 .NET ClientWebSocket을 쓸 수 없어서, 브라우저의 WebSocket을 직접 쓴다.
// 받은 글은 여기 쌓아 두고, C#(LobbyChatSocket.cs)이 매 프레임 LobbyChatWS_Next로 꺼내 간다.
// (브라우저에서 C#을 직접 부르지 않으므로 콜백 등록이 필요 없다)
// 이름은 Photon의 WebSocket.jslib와 겹치지 않게 LobbyChatWS_로 시작한다.
// Assets/Plugins/WebGL/ 에 있어야 웹 빌드에만 들어가고 exe에는 안 들어간다.
mergeInto(LibraryManager.library, {

  $LobbyChatWS: { next: 1, sockets: {} },

  // 연결을 시작하고 번호를 돌려준다. 만들지 못하면 0
  LobbyChatWS_Open__deps: ['$LobbyChatWS'],
  LobbyChatWS_Open: function (urlPtr) {
    var url = UTF8ToString(urlPtr);
    var id = LobbyChatWS.next++;
    var entry = { ws: null, queue: [], closeCode: 0 };
    try {
      entry.ws = new WebSocket(url);
    } catch (err) {
      return 0;
    }
    entry.ws.onmessage = function (event) {
      if (typeof event.data === 'string') entry.queue.push(event.data);
    };
    entry.ws.onclose = function (event) {
      entry.closeCode = event.code || 1006;
    };
    LobbyChatWS.sockets[id] = entry;
    return id;
  },

  // 0 연결 중, 1 열림, 2 닫는 중, 3 닫힘 (브라우저 WebSocket.readyState와 같다). 없는 번호면 3
  LobbyChatWS_State__deps: ['$LobbyChatWS'],
  LobbyChatWS_State: function (id) {
    var entry = LobbyChatWS.sockets[id];
    return entry && entry.ws ? entry.ws.readyState : 3;
  },

  // 닫힐 때 받은 코드. 아직 닫히지 않았으면 0
  LobbyChatWS_CloseCode__deps: ['$LobbyChatWS'],
  LobbyChatWS_CloseCode: function (id) {
    var entry = LobbyChatWS.sockets[id];
    return entry ? entry.closeCode : 1006;
  },

  LobbyChatWS_Send__deps: ['$LobbyChatWS'],
  LobbyChatWS_Send: function (id, textPtr) {
    var entry = LobbyChatWS.sockets[id];
    if (!entry || !entry.ws || entry.ws.readyState !== 1) return;
    try { entry.ws.send(UTF8ToString(textPtr)); } catch (err) { }
  },

  // 쌓인 글 하나를 꺼낸다. 없으면 null
  LobbyChatWS_Next__deps: ['$LobbyChatWS'],
  LobbyChatWS_Next: function (id) {
    var entry = LobbyChatWS.sockets[id];
    if (!entry || entry.queue.length === 0) return null;
    var text = entry.queue.shift();
    // C#에 문자열을 돌려줄 때는 이렇게 메모리를 잡아서 넘긴다 (C# 쪽이 다 쓰면 풀어 준다)
    var size = lengthBytesUTF8(text) + 1;
    var buffer = _malloc(size);
    stringToUTF8(text, buffer, size);
    return buffer;
  },

  LobbyChatWS_Close__deps: ['$LobbyChatWS'],
  LobbyChatWS_Close: function (id) {
    var entry = LobbyChatWS.sockets[id];
    if (!entry || !entry.ws) return;
    try { if (entry.ws.readyState <= 1) entry.ws.close(1000, 'bye'); } catch (err) { }
  },

  LobbyChatWS_Free__deps: ['$LobbyChatWS'],
  LobbyChatWS_Free: function (id) {
    var entry = LobbyChatWS.sockets[id];
    if (!entry) return;
    if (entry.ws) {
      entry.ws.onmessage = null;
      entry.ws.onclose = null;
    }
    delete LobbyChatWS.sockets[id];
  }
});
