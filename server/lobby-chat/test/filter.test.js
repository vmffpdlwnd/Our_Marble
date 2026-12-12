// 욕설 필터 확인: npm test
import assert from "node:assert/strict";
import { maskBadWords } from "../src/filter.js";

const cases = [
  ["안녕하세요", "안녕하세요"],
  ["씨발", "**"],
  ["씨 발 뭐야", "*** 뭐야"],
  ["씨1발", "***"],
  ["이 병신아", "이 **아"],
  ["미친새끼네", "****네"],
  ["FUCK you", "**** you"],
  ["Shit!", "****!"],
  ["존나 재밌다", "** 재밌다"],
  ["시발점", "**점"], // 알려진 한계: 정상 단어 안의 욕설도 가린다
];

for (const [input, expected] of cases) {
  assert.equal(maskBadWords(input), expected, `"${input}"`);
}
console.log(`filter: ${cases.length}개 통과`);