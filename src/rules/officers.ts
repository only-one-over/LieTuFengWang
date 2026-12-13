import { Kind } from './gameState';

export const officers = [
  { army: '中原义勇', name: '沈衡', trait: '坚壁', kind: 'infantry', bonus: '步卒体力 +12', bio: '颍川乡勇出身，曾率百姓固守孤城七日。', portrait: 0 },
  { army: '北地游骑', name: '韩朔', trait: '疾风', kind: 'cavalry', bonus: '轻骑移速 +25%', bio: '雁门牧马人，熟知塞外商道，千里来援。', portrait: 50 },
  { army: '荆楚弓营', name: '陆青蘅', trait: '望远', kind: 'archer', bonus: '弓手射程 +50', bio: '江陵船家之女，曾在云梦泽护送粮船。', portrait: 100 },
] as const;

export function officer(army: string) {
  return officers.find(o => o.army === army) ?? officers[0];
}

export function specialty(army: string, kind: Kind) {
  return officer(army).kind === kind;
}
