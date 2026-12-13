import { newBag, wornDefaults, Outfit } from './items';
import type { Building, Local } from './building';
export type FactionId = 'wei' | 'shu' | 'wu' | 'bandit';

export type SquadOrder = 'charge' | 'follow' | 'hold';

export const branches = ['infantry', 'cavalry', 'archer'] as const;
export type Branch = typeof branches[number];
export const kinds = [...branches,'guard','runner','cataphract','sharpshooter','vanguard','sentinel','tiger','ranger','scout'] as const;
export const goods = ['silk','tea','salt','iron'] as const;
export type Good = typeof goods[number];
export type Inventory = Record<Good,number>;
export function inventory():Inventory { return {silk:0,tea:0,salt:0,iron:0}; }
export type Kind = typeof kinds[number];
export type Roster = Record<Kind, number>;
export function roster(infantry=0,cavalry=0,archer=0,elites:Partial<Roster>={}):Roster {
  return {infantry,cavalry,archer,guard:0,runner:0,cataphract:0,sharpshooter:0,vanguard:0,sentinel:0,tiger:0,ranger:0,scout:0,...elites};
}
export const horses=(t:Roster)=>t.cavalry+t.cataphract+t.tiger+t.scout;
export interface EnemyParty {
  id: string;
  name: string;
  x: number;
  y: number;
  troops: Roster;
  lordId?: string;
  cityId?: string;
}

export interface Lord extends EnemyParty {
  faction: FactionId;
  destination: string;
  recovery: number;
}

export interface CityData {
  id: string;
  name: string;
  faction: FactionId;
  x: number;
  y: number;
  garrison: number;
  stores?: Inventory;
  blocks?:Partial<Record<number,Local>>;
  families?:number;
  nextOrder?:number;
  festival?:number;
  plots?:Partial<Record<Building,number>>;
  buildings?: Partial<Record<Building,number>>;
  project?: {kind:Building;remaining:number;days:number};
  harvest?:number;
  revenue?:number;
}

export interface PartyState {
  name: string;
  x: number;
  y: number;
  gold: number;
  food: number;
  morale: number;
  troops: Roster;
}

export interface Shipment {
  source:string;
  dest:string;
  good:Good;
  count:number;
  payment:number;
  due:number;
  wood:number;
}

export interface CampaignState {
  shipment?:Shipment;
  deliveries:number;
  invitations:number;
  day: number;
  pledge: FactionId | null;
  renown: number;
  officers: Lord[];
  news: string[];
  cargo: Inventory;
  basis: Inventory;
  profit: number;
  training: number;
  bag: ReturnType<typeof newBag>;
  worn: Outfit;
  elapsed: number;
  enemies: EnemyParty[];
  contract: EnemyParty | null;
  victories: number;
  report: string;
  paused: boolean;
  mode: 'world' | 'battle';
  squadOrder: SquadOrder;
  player: PartyState;
  cities: CityData[];
}

export const FACTION_COLORS: Record<FactionId, number> = {
  wei: 0x3b82f6,
  shu: 0x22c55e,
  wu: 0xef4444,
  bandit: 0xf59e0b,
};

export function createInitialCampaign(): CampaignState {
  return {
    day: 1,
    pledge: null,
    renown: 0,
    cargo: inventory(),
    basis: inventory(),
    profit: 0,
    deliveries:0,
    invitations:0,
    training: 6,
    bag:newBag(),
    worn:{...wornDefaults},
    news: ['天下纷争。可在各城投军，或独立行商平匪。'],
    officers: [
      ['曹仁','wei',586,135,'jiangling'],['张辽','wei',940,235,'jianye'],
      ['魏延','shu',358,382,'changan'],['黄忠','shu',471,441,'jiangling'],
      ['陆逊','wu',968,465,'hefei'],['吕蒙','wu',655,533,'xuchang'],
    ].map(([name,faction,x,y,destination],i)=>({
      name:String(name), faction:faction as FactionId,x:Number(x),y:Number(y),
      id:'lord'+i, lordId:'lord'+i, recovery:0, destination:String(destination),
      troops:roster(32+i*2,8+i%3*4,15,{guard:3,runner:1,cataphract:1,sharpshooter:2,
        sentinel:1,tiger:1,ranger:1,vanguard:1,scout:2}),
    })),
    elapsed: 0,
    enemies: [
      { id: 'yellow', name: '黄巾散兵', x: 520, y: 310, troops: roster(8,0,2) },
      { id: 'black', name: '黑山游骑', x: 880, y: 155, troops: roster(7,5,3,{cataphract:1}) },
      { id: 'river', name: '江夏水寇', x: 773, y: 431, troops: roster(9,2,6,{runner:3,sharpshooter:2}) },
    ],
    contract: null,
    victories: 0,
    report: '',
    paused: false,
    mode: 'world',
    squadOrder: 'follow',
    player: {
      name: '无名义军',
      x: 640,
      y: 380,
      gold: 500,
      food: 60,
      morale: 85,
      troops: roster(8,4,4),
    },
    cities: [
      { id: 'luoyang', name: '洛阳', faction: 'wei', x: 606, y: 204, garrison: 105 },
      { id: 'hanzhong', name: '汉中', faction: 'shu', x: 391, y: 324, garrison: 80 },
      { id: 'chaisang', name: '柴桑', faction: 'wu', x: 878, y: 518, garrison: 90 },
      { id: 'xuchang', name: '许昌', faction: 'wei', x: 738, y: 265, garrison: 120 },
      { id: 'chengdu', name: '成都', faction: 'shu', x: 278, y: 452, garrison: 95 },
      { id: 'jianye', name: '建业', faction: 'wu', x: 1050, y: 405, garrison: 110 },
      { id: 'changan', name: '长安', faction: 'wei', x: 418, y: 174, garrison: 109 },
      { id: 'ye', name: '邺城', faction: 'wei', x: 737, y: 102, garrison: 138 },
      { id: 'jiangling', name: '江陵', faction: 'wu', x: 621, y: 469, garrison: 92 },
      { id: 'jiangzhou', name: '江州', faction: 'shu', x: 447, y: 511, garrison: 86 },
      { id: 'changsha', name: '长沙', faction: 'wu', x: 690, y: 595, garrison: 81 },
      { id: 'hefei', name: '合肥', faction: 'wei', x: 920, y: 306, garrison: 115 },
    ],
  };
}

export function getTotalTroops(party: { troops: Roster }): number {
  return kinds.reduce((n,k)=>n+party.troops[k],0);
}
