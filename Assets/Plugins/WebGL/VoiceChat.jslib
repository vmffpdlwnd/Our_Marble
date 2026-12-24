// 웹(WebGL) 빌드의 음성 채팅 (v1.4.1 2번). 마이크를 잡고, 방 사람마다 브라우저 WebRTC로 직접 연결한다.
// Unity 공식 WebRTC 패키지와 Unity의 Microphone은 웹에서 쓸 수 없어서 브라우저 API를 직접 쓴다.
// 상대에게 보낼 연결 정보(offer, answer, ice)와 연결 상태는 여기 쌓아 두고, C#(VoiceRtc.cs)이 매 프레임 VoiceWeb_Next로 꺼내 간다.
// (브라우저에서 C#을 직접 부르지 않으므로 콜백 등록이 필요 없다. LobbyChatSocket.jslib와 같은 방식)
// 상대는 Photon 연결 번호(peer)로 구분한다.
// Assets/Plugins/WebGL/ 에 있어야 웹 빌드에만 들어가고 exe에는 안 들어간다.
mergeInto(LibraryManager.library, {

  $VoiceWeb: {
    state: 0,        // 0 꺼짐, 1 마이크 허용을 기다리는 중, 2 켜짐, 3 마이크를 쓸 수 없음
    session: 0,      // 켤 때마다 올린다. 끈 뒤에 늦게 온 결과를 버리려고
    stream: null,
    mic: true,
    config: null,
    peers: {},       // 연결 번호 → { pc, audio, pending(상대 설명을 받기 전에 온 ice), muted }
    queue: [],
    unlock: null,

    push: function (peer, kind, data) {
      VoiceWeb.queue.push(JSON.stringify({ peer: peer, kind: kind, data: data || '' }));
    },

    // 브라우저가 소리 자동 재생을 막으면 다음에 화면을 누를 때 다시 재생한다
    play: function (audio) {
      var result = audio.play();
      if (result && result.catch) result.catch(function () { });
    },

    close: function (peer) {
      var entry = VoiceWeb.peers[peer];
      if (!entry) return;
      delete VoiceWeb.peers[peer];
      entry.pc.onicecandidate = null;
      entry.pc.ontrack = null;
      entry.pc.onconnectionstatechange = null;
      try { entry.pc.close(); } catch (err) { }
      if (entry.audio) {
        entry.audio.srcObject = null;
        if (entry.audio.parentNode) entry.audio.parentNode.removeChild(entry.audio);
      }
    },

    create: function (peer) {
      var previous = VoiceWeb.peers[peer];
      var muted = previous ? previous.muted : false;
      VoiceWeb.close(peer);

      var pc = new RTCPeerConnection(VoiceWeb.config);
      var entry = { pc: pc, audio: null, pending: [], muted: muted };
      VoiceWeb.peers[peer] = entry;

      if (VoiceWeb.stream) {
        VoiceWeb.stream.getTracks().forEach(function (track) { pc.addTrack(track, VoiceWeb.stream); });
      }
      pc.onicecandidate = function (event) {
        if (event.candidate) VoiceWeb.push(peer, 'ice', JSON.stringify(event.candidate));
      };
      pc.ontrack = function (event) {
        if (!entry.audio) {
          entry.audio = document.createElement('audio');
          entry.audio.autoplay = true;
          entry.audio.setAttribute('playsinline', '');
          document.body.appendChild(entry.audio);
        }
        entry.audio.srcObject = event.streams[0] || new MediaStream([event.track]);
        entry.audio.muted = entry.muted;
        VoiceWeb.play(entry.audio);
      };
      pc.onconnectionstatechange = function () {
        VoiceWeb.push(peer, 'state', pc.connectionState);
      };
      return entry;
    },

    // 상대 설명(offer, answer)을 받기 전에 온 ice는 모아 두었다가 넣는다
    flush: function (entry) {
      var list = entry.pending;
      entry.pending = [];
      list.forEach(function (candidate) { entry.pc.addIceCandidate(candidate).catch(function () { }); });
    },

    fail: function (peer, err) {
      console.warn('[Voice] ' + peer + '번과 연결하지 못했습니다: ' + err);
      VoiceWeb.push(peer, 'state', 'failed');
    }
  },

  // 마이크를 잡는다. 결과는 VoiceWeb_State로 확인한다. iceJson은 RTCPeerConnection의 iceServers 배열
  VoiceWeb_Start__deps: ['$VoiceWeb'],
  VoiceWeb_Start: function (iceJson) {
    VoiceWeb.config = { iceServers: JSON.parse(UTF8ToString(iceJson)) };
    VoiceWeb.queue = [];
    VoiceWeb.mic = true;
    var session = ++VoiceWeb.session;

    if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || typeof RTCPeerConnection === 'undefined') {
      VoiceWeb.state = 3;
      return;
    }
    VoiceWeb.state = 1;

    if (!VoiceWeb.unlock) {
      VoiceWeb.unlock = function () {
        Object.keys(VoiceWeb.peers).forEach(function (key) {
          var audio = VoiceWeb.peers[key].audio;
          if (audio && audio.paused) VoiceWeb.play(audio);
        });
      };
      document.addEventListener('pointerdown', VoiceWeb.unlock, true);
    }

    navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true, autoGainControl: true }, video: false })
      .then(function (stream) {
        if (session !== VoiceWeb.session) { // 허용하기 전에 껐다
          stream.getTracks().forEach(function (track) { track.stop(); });
          return;
        }
        VoiceWeb.stream = stream;
        stream.getAudioTracks().forEach(function (track) { track.enabled = VoiceWeb.mic; });
        VoiceWeb.state = 2;
      })
      .catch(function (err) {
        if (session !== VoiceWeb.session) return;
        console.warn('[Voice] 마이크를 쓸 수 없습니다: ' + err);
        VoiceWeb.state = 3;
      });
  },

  VoiceWeb_State__deps: ['$VoiceWeb'],
  VoiceWeb_State: function () {
    return VoiceWeb.state;
  },

  VoiceWeb_SetMic__deps: ['$VoiceWeb'],
  VoiceWeb_SetMic: function (on) {
    VoiceWeb.mic = !!on;
    if (VoiceWeb.stream) VoiceWeb.stream.getAudioTracks().forEach(function (track) { track.enabled = VoiceWeb.mic; });
  },

  // 이 사람에게 연결을 건다 (offer를 만든다)
  VoiceWeb_Offer__deps: ['$VoiceWeb'],
  VoiceWeb_Offer: function (peer) {
    if (VoiceWeb.state !== 2) return;
    var pc = VoiceWeb.create(peer).pc;
    pc.createOffer()
      .then(function (offer) { return pc.setLocalDescription(offer); })
      .then(function () { VoiceWeb.push(peer, 'offer', JSON.stringify(pc.localDescription)); })
      .catch(function (err) { VoiceWeb.fail(peer, err); });
  },

  // 상대가 보낸 연결 정보를 넣는다
  VoiceWeb_Signal__deps: ['$VoiceWeb'],
  VoiceWeb_Signal: function (peer, kindPtr, dataPtr) {
    if (VoiceWeb.state !== 2) return;
    var kind = UTF8ToString(kindPtr);
    var data;
    try { data = JSON.parse(UTF8ToString(dataPtr)); } catch (err) { return; }

    if (kind === 'offer') {
      var entry = VoiceWeb.create(peer);
      var pc = entry.pc;
      pc.setRemoteDescription(data)
        .then(function () { VoiceWeb.flush(entry); return pc.createAnswer(); })
        .then(function (answer) { return pc.setLocalDescription(answer); })
        .then(function () { VoiceWeb.push(peer, 'answer', JSON.stringify(pc.localDescription)); })
        .catch(function (err) { VoiceWeb.fail(peer, err); });
      return;
    }

    var current = VoiceWeb.peers[peer];
    if (!current) return;
    if (kind === 'answer') {
      current.pc.setRemoteDescription(data)
        .then(function () { VoiceWeb.flush(current); })
        .catch(function (err) { VoiceWeb.fail(peer, err); });
    } else if (kind === 'ice') {
      if (current.pc.remoteDescription && current.pc.remoteDescription.type) current.pc.addIceCandidate(data).catch(function () { });
      else current.pending.push(data);
    }
  },

  // 내 쪽에서만 그 사람의 소리를 끈다
  VoiceWeb_Mute__deps: ['$VoiceWeb'],
  VoiceWeb_Mute: function (peer, muted) {
    var entry = VoiceWeb.peers[peer];
    if (!entry) return;
    entry.muted = !!muted;
    if (entry.audio) entry.audio.muted = entry.muted;
  },

  VoiceWeb_Close__deps: ['$VoiceWeb'],
  VoiceWeb_Close: function (peer) {
    VoiceWeb.close(peer);
  },

  // 쌓인 글 하나를 꺼낸다. 없으면 null
  VoiceWeb_Next__deps: ['$VoiceWeb'],
  VoiceWeb_Next: function () {
    if (VoiceWeb.queue.length === 0) return null;
    var text = VoiceWeb.queue.shift();
    var size = lengthBytesUTF8(text) + 1;
    var buffer = _malloc(size);
    stringToUTF8(text, buffer, size);
    return buffer;
  },

  // 음성을 끈다. 연결을 모두 닫고 마이크를 놓는다 (브라우저의 녹음 표시가 꺼진다)
  VoiceWeb_Stop__deps: ['$VoiceWeb'],
  VoiceWeb_Stop: function () {
    VoiceWeb.session++;
    Object.keys(VoiceWeb.peers).forEach(function (key) { VoiceWeb.close(key); });
    if (VoiceWeb.stream) VoiceWeb.stream.getTracks().forEach(function (track) { track.stop(); });
    VoiceWeb.stream = null;
    VoiceWeb.queue = [];
    VoiceWeb.state = 0;
    if (VoiceWeb.unlock) document.removeEventListener('pointerdown', VoiceWeb.unlock, true);
    VoiceWeb.unlock = null;
  }
});