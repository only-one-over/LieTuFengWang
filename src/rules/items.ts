import type { CampaignState, EnemyParty } from './gameState';

export const slots={armor:'衣甲',boots:'足履',saddle:'马具',token:'佩饰'};
export const equipment={
  tunic:{name:'青布行衣',slot:'armor',price:0,detail:'轻装，起手较快'},
  scale:{name:'玄鳞重甲',slot:'armor',price:0,detail:'铁盾与重甲，抗冲击，移动慢 20%'},
  coat:{name:'锦纹战袍',slot:'armor',price:175,detail:'轻装，生命上限 +24'},
  shoes:{name:'麻履',slot:'boots',price:0,detail:'普通步行'},
  boots:{name:'踏云靴',slot:'boots',price:82,detail:'步战移动 +15%'},
  wraps:{name:'轻捷绑腿',slot:'boots',price:108,detail:'体力回复每秒 +6'},
  plain:{name:'布鞍',slot:'saddle',price:0,detail:'普通马具'},
  saddle:{name:'锦鞍',slot:'saddle',price:128,detail:'骑乘移动 +15%'},
  pannier:{name:'双挂驮袋',slot:'saddle',price:95,detail:'商队载重 +12'},
  knot:{name:'平安结',slot:'token',price:0,detail:'结绳纪念'},
  seal:{name:'行商印',slot:'token',price:130,detail:'大地图行军 +10%'},
  jade:{name:'白玉环',slot:'token',price:155,detail:'生命上限 +16'},
} as const;
export const spoils={
  timber:{name:'营木',price:14,detail:'营建时每份抵 20 军资'},
  manual:{name:'操练札记',price:32,detail:'全军历练 +4'},
  herbs:{name:'药草包',price:18,detail:'士气恢复 8 点'},
  ration:{name:'干粮袋',price:12,detail:'补入粮草 12 份'},
  bronze:{name:'错金铜器',price:75,detail:'可在西市换取军资'},
  gem:{name:'夜光珠',price:160,detail:'可在西市换取军资'},
} as const;
export type Gear=keyof typeof equipment;
export type Spoil=keyof typeof spoils;
export const gearList=Object.keys(equipment) as Gear[];
export const lootList=Object.keys(spoils) as Spoil[];
export const wornDefaults={armor:'tunic',boots:'shoes',saddle:'plain',token:'knot'} as const;
export type Outfit=Record<keyof typeof slots,Gear>;
export function newBag() {
  const bag={} as Record<Gear|Spoil,number>;
  for(const k of gearList) bag[k]=equipment[k].price?0:1;
  for(const k of lootList) bag[k]=0;
  return bag;
}

export function recoverItems(c:CampaignState,oldHeavy:boolean) {
  const bag=newBag();
  for(const k of [...gearList,...lootList]) {
    const amount=c.bag?.[k];
    if(Number.isSafeInteger(amount)) bag[k]=Math.max(bag[k],amount);
  }
  c.bag=bag;
  const outfit:Outfit={...wornDefaults};
  if(oldHeavy) outfit.armor='scale';
  for(const slot of Object.keys(slots) as (keyof Outfit)[]) {
    const item=c.worn?.[slot];
    if(item && equipment[item]?.slot===slot && bag[item]) outfit[slot]=item;
  }
  c.worn=outfit;
}

export function collect(c:CampaignState,enemy:EnemyParty,kills:number) {
  const drops:string[]=[];
  const add=(id:Gear|Spoil,n=1)=>{
    c.bag[id]+=n;
    drops.push((id in equipment?equipment[id as Gear]:spoils[id as Spoil]).name+' ×'+n);
  };
  add('timber',1+Math.floor(kills/12));
  add(enemy.cityId?'gem':enemy.lordId?'bronze':enemy.id==='river'?'herbs':'ration',1+Math.floor(kills/20));
  add('manual',1+Math.floor(kills/35));
  const gear:Gear[]=enemy.cityId?['coat','jade']:enemy.lordId?['saddle','seal','wraps']:
    enemy.id==='black'?['saddle']:enemy.id==='river'?['pannier']:['boots'];
  add(gear[(c.day+kills)%gear.length]);
  return '缴获　'+drops.join('、')+'。按 K 管理行囊。';
}

export function useLoot(c:CampaignState,k:Spoil) {
  if(!c.bag[k]) return '没有该物品。';
  if(k==='manual') c.training+=4;
  else if(k==='ration') c.player.food+=12;
  else if(k==='herbs') {
    if(c.player.morale>=100) return '士气已满。';
    c.player.morale=Math.min(100,c.player.morale+8);
  } else return spoils[k].detail;
  c.bag[k]--;
  return '已使用'+spoils[k].name+'。';
}

// Resistance order follows slash, pierce, blunt and ranged game damage.
export const protections={
  cloth:{resist:[.04,.02,.02,.03],capacity:82,regen:24,mass:1},
  hide:{resist:[.19,.12,.09,.14],capacity:96,regen:21,mass:1.1},
  plates:{resist:[.36,.26,.17,.31],capacity:113,regen:19,mass:1.26},
  armor:{resist:[.54,.4,.28,.47],capacity:134,regen:16,mass:1.45}
};
export type Armor=keyof typeof protections;
export const coatMaterial={tunic:'cloth',coat:'hide',scale:'armor'} as const;
