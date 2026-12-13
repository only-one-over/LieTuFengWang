import { collect } from './items';
import { trainingGain } from './building';
import { CampaignState, CityData, EnemyParty, getTotalTroops, Branch, kinds, horses, Roster } from './gameState';

import { dayMs, moveLords } from './travel';
import { resolveFront, retreatCity, simulate } from './world';

export const units = {
  infantry: { branch:'infantry', name:'步卒', cost:24, wage:1, hp:44, speed:115, reach:2, damage:9, interval:.8 },
  cavalry: { branch:'cavalry', name:'轻骑', cost:58, wage:2, hp:38, speed:224, reach:2.55, damage:13, interval:.95 },
  archer: { branch:'archer', name:'弓手', cost:38, wage:1, hp:24, speed:108, reach:22, damage:7, interval:1.5 },
  guard: { branch:'infantry', name:'盾卫', cost:30, wage:2, hp:65, speed:96, reach:2, damage:11, interval:.86 },
  runner: { branch:'infantry', name:'先登', cost:26, wage:2, hp:49, speed:148, reach:2, damage:14, interval:.58 },
  cataphract: { branch:'cavalry', name:'甲骑', cost:55, wage:4, hp:62, speed:198, reach:2.55, damage:19, interval:.98 },
  sharpshooter: { branch:'archer', name:'神射', cost:36, wage:2, hp:32, speed:109, reach:27, damage:10, interval:1.3 },
  sentinel: { branch:'infantry', name:'白毦卫', cost:60, wage:3, hp:86, speed:99, reach:2, damage:15, interval:.78 },
  vanguard: { branch:'infantry', name:'陷阵锐士', cost:56, wage:3, hp:60, speed:159, reach:2, damage:18, interval:.54 },
  scout: { branch:'cavalry', name:'游骑', cost:40, wage:3, hp:46, speed:262, reach:2.55, damage:16, interval:.85 },
  tiger: { branch:'cavalry', name:'虎豹骑', cost:95, wage:6, hp:80, speed:213, reach:2.55, damage:24, interval:.9 },
  ranger: { branch:'archer', name:'飞羽卫', cost:65, wage:4, hp:40, speed:120, reach:31, damage:12, interval:1.15 },
} as const;

export const paths = [
  {from:'infantry',to:'guard',points:2,trait:'重甲减伤，适合坚守'},
  {from:'infantry',to:'runner',points:2,trait:'移动快，出手间隔短'},
  {from:'cavalry',to:'cataphract',points:4,trait:'重甲骑乘，体力较高'},
  {from:'archer',to:'sharpshooter',points:3,trait:'射程更远，伤害提高'},
  {from:'cavalry',to:'scout',points:3,trait:'轻装快马，行军加速'},
  {from:'guard',to:'sentinel',points:5,trait:'精锐重甲，生命 86'},
  {from:'runner',to:'vanguard',points:5,trait:'疾行，连续出手'},
  {from:'cataphract',to:'tiger',points:7,trait:'重装精骑，生命 80'},
  {from:'sharpshooter',to:'ranger',points:6,trait:'射程 31，间隔更短'},
] as const;

export function promote(c:CampaignState,path:typeof paths[number]) {
  const p=c.player, u=units[path.to];
  if(!p.troops[path.from]) return '缺少可晋升的'+units[path.from].name;
  if(c.training<path.points) return '历练不足，可参加训练或实战。';
  if(p.gold<u.cost) return '军资不足。';
  c.training-=path.points;
  p.gold-=u.cost;
  p.troops[path.from]--;
  p.troops[path.to]++;
  return units[path.from].name+'一人晋升为'+u.name+'。';
}

export function train(c:CampaignState,city:CityData) {
  if(!getTotalTroops(c.player)) return '请先招募士兵。';
  const cost=dailyCost(c,false);
  if(c.player.gold<cost.gold+30 || c.player.food<cost.food) return '军资或粮草不足以训练一日。';
  c.player.gold-=30;
  advanceDay(c,false);
  const gain=trainingGain(city);
  c.training+=gain;
  return '操练一日，全军历练 +'+gain+'。';
}

export function capacity(c:CampaignState) { return Math.min(500,36+c.renown*4+(c.pledge?40:0)); }
export const bounty = 180;

export function dailyCost(c: CampaignState, marching = true) {
  const n = getTotalTroops(c.player);
  const t=c.player.troops;
  const forage=marching?Math.ceil(horses(t)/4):0;
  return { food: 1 + Math.floor(n / 5) + forage, gold: kinds.reduce((sum,k)=>sum+t[k]*units[k].wage,0) };
}

export function advanceDay(c: CampaignState, marching = true) {
  if(!marching) moveLords(c,dayMs);
  c.day++;
  const p = c.player;
  const cost = dailyCost(c, marching);
  const shortage = p.food < cost.food || p.gold < cost.gold;
  p.food = Math.max(0, p.food - cost.food);
  p.gold = Math.max(0, p.gold - cost.gold);
  p.morale = Math.max(0, Math.min(100, p.morale + (shortage ? -12 : 1)));
  simulate(c);
  return shortage ? '粮饷不足，士气下降。' : '';
}

export function recruit(c: CampaignState, city: CityData, kind: Branch) {
  const p = c.player;
  const unit = units[kind];
  if (getTotalTroops(p) >= capacity(c)) return '编制已满';
  if (city.garrison <= 60) return '守军需留守六十人';
  if (p.gold < unit.cost) return '军资不足';
  city.garrison--;
  p.gold -= unit.cost;
  p.troops[kind]++;
  return unit.name + '一人入伍';
}

export function supply(c: CampaignState, rest: boolean) {
  const p = c.player;
  const price = rest ? 15 : 30;
  if (p.gold < price) return '军资不足';
  p.gold -= price;
  if (!rest) {
    p.food += 20;
    return '补入粮草二十份';
  }
  const warning = advanceDay(c, false);
  if (!warning) p.morale = Math.min(100, p.morale + 14);
  return warning || '休整一日，士气恢复';
}

export function nearestParty(c: CampaignState, origin: { x: number; y: number }) {
  let best: EnemyParty | null = null;
  let distance = Infinity;
  for (const enemy of c.enemies) {
    const d = Math.hypot(enemy.x - origin.x, enemy.y - origin.y);
    if (d < distance) {
      best = enemy;
      distance = d;
    }
  }
  return best;
}

export type Result = '胜利' | '败退' | '撤军';

export function settle(c: CampaignState, enemy: EnemyParty, result: Result, allies: Roster, foes: Roster) {
  const p = c.player;
  const losses = getTotalTroops(p) - getTotalTroops({ troops: allies });
  const kills = getTotalTroops(enemy) - getTotalTroops({ troops: foes });
  p.troops = allies;
  enemy.troops = foes;
  const fieldBattle=!!(enemy.lordId||enemy.cityId);
  resolveFront(c,enemy,result==='胜利');
  const lines = [enemy.name + ' · ' + result, '我军损失 ' + losses + ' 人，歼敌 ' + kills + ' 人'];
  const xp=Math.min(36,kills+(result==='胜利'?5:0));
  c.training+=xp;
  if(xp) lines.push('全军历练 +'+xp+'，可在城中军营晋升。');
  if (result === '胜利') {
    lines.push(collect(c,enemy,kills));
    const bonus = c.contract?.id === enemy.id ? bounty : 0;
    if (bonus) c.contract = null;
    c.enemies = c.enemies.filter(e => e !== enemy);
    if (!fieldBattle) c.victories++;
    c.renown+=enemy.cityId?12:enemy.lordId?6:3;
    if (enemy.cityId) lines.push('城池易主，声望 +12');
    else lines.push('声望 +'+(fieldBattle?6:3));
    const reward = 80 + kills * 10 + bonus;
    p.gold += reward;
    p.food += 12;
    p.morale = Math.min(100, p.morale + 8);
    lines.push('军资 +' + reward + '，粮草 +12' + (bonus ? '（含悬赏 ' + bonus + '）' : ''));
    if (!fieldBattle && !c.enemies.length) lines.push('三路匪患已平。可投军夺城，继续沙盒征途。');
  } else {
    const penalty = result === '败退' ? Math.floor(p.gold / 5) : 0;
    p.gold -= penalty;
    p.morale = Math.max(0, p.morale - (penalty ? 15 : 5));
    const city = retreatCity(c);
    p.x = city.x;
    p.y = city.y;
    lines.push('退至' + city.name + '，损失军资 ' + penalty + '。敌军保留剩余兵力。');
  }
  c.report = lines.join('\n');
}
