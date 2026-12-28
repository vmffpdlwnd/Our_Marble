// 로비 채팅 욕설 필터.
// 막지 않고 가린다(*). 글을 통째로 막으면 무엇이 문제인지 몰라 같은 글을 계속 보내게 되고,
// 가리면 나머지 말은 전해진다. 처벌은 하지 않고, 심한 경우는 신고(v1.4.0 6번)로 받는다.
//
// "씨 발", "씨.발", "씨1발"처럼 글자 사이에 공백, 문장부호, 숫자를 끼워 넣는 것도 잡는다.
// 목록은 시작용이다. 실제로 걸러지지 않는 말이 보이면 BAD_WORDS에 더한다. (긴 말을 앞에 두지 않아도 된다)
// 방 채팅(대기방, 인게임)은 게임이 가린다. 목록과 규칙이 같아야 하므로 고치면 Assets/02.Scripts/Chat/ChatFilter.cs도 고친다.

const BAD_WORDS = [
  // 한국어
  "씨발", "시발", "씨빨", "시빨", "씨팔", "시팔", "ㅅㅂ", "ㅆㅂ",
  "병신", "븅신", "ㅂㅅ",
  "개새끼", "개새기", "개색기", "개색끼", "새끼",
  "좆", "존나", "졸라", "ㅈㄴ",
  "지랄", "ㅈㄹ",
  "미친놈", "미친년", "미친새끼",
  "엿먹어", "꺼져",
  "느금마", "니애미", "니미", "애미", "애비",
  // 영어
  "fuck", "shit", "bitch", "asshole", "bastard", "motherfucker", "cunt",
];

// 글자 사이에 끼워 넣을 수 있는 것: 공백, 문장부호, 숫자
const GAP = "[\\s.,!?~*_\\-·ㆍ'\"`^0-9]*";

const PATTERN = new RegExp(
  BAD_WORDS
    .slice()
    .sort((a, b) => b.length - a.length) // 긴 말을 먼저 맞춰 본다 (미친새끼 > 새끼)
    .map(word => Array.from(word).map(escapeRegExp).join(GAP))
    .join("|"),
  "gi",
);

/** 욕설을 같은 길이의 *로 가린다. 끼워 넣은 공백과 숫자도 같이 가린다. */
export function maskBadWords(text) {
  return text.replace(PATTERN, match => "*".repeat(Array.from(match).length));
}

function escapeRegExp(text) {
  return text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}