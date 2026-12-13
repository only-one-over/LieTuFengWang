import { level, output, warehouse } from './building';
import { CampaignState, CityData, Good, goods, inventory, horses } from './gameState';

export const wares = {
  silk: {name:'蜀绢', weight:1, base:58, sources:['chengdu','chaisang','jiangzhou']},
  tea: {name:'春茶', weight:1, base:42, sources:['hanzhong','changsha','jiangling']},
  salt: {name:'海盐', weight:2, base:74, sources:['jianye','hefei','ye']},
  iron: {name:'精铁', weight:3, base:105, sources:['changan','luoyang','xuchang']},
};

export function specialty(city:CityData) {
  return goods.find(k=>wares[k].sources.includes(city.id))!;
}

export function load(c:CampaignState) {
  return goods.reduce((n,k)=>n+wares[k].weight*c.cargo[k],0);
}
export const hold=(c:CampaignState)=>24+Math.floor(horses(c.player.troops)/2)+(c.worn.saddle==='pannier'?12:0);

export function stores(city:CityData) {
  if(!city.stores) {
    city.stores=inventory();
    for(const k of goods) city.stores[k]=specialty(city)===k ? 70 : 18+(city.x+wares[k].base)%18;
  }
  return city.stores;
}

export function replenish(city:CityData) {
  const stock=stores(city);
  for(const k of goods) {
    const local=k===specialty(city);
    const change=local ? (stock[k]<74+level(city,'mill')*5?output(city):-1) : (stock[k]>14?-2:1);
    stock[k]=Math.min(warehouse(city),Math.max(0,stock[k]+change));
  }
}

export function market(city:CityData, k:Good, stock=stores(city)[k]) {
  const price=Math.round(wares[k].base*(1.52-Math.min(90,stock)*.013));
  return {stock,price,bid:price-Math.ceil(wares[k].base*.12)};
}

// Each item changes the next price, even for a single bulk order.
export function quote(c:CampaignState,city:CityData,k:Good,buy:boolean,count:number) {
  const stock=stores(city)[k];
  const limit=buy?Math.min(stock,Math.floor((hold(c)-load(c))/wares[k].weight)):Math.min(c.cargo[k],warehouse(city)-stock);
  let total=0,quantity=0;
  while(quantity<Math.min(count,limit)) {
    const m=market(city,k,stock+(buy?-quantity:quantity));
    const next=total+(buy?m.price:m.bid);
    if(buy && next>c.player.gold) break;
    quantity++;
    total=next;
  }
  return {quantity,total};
}

export function trade(c:CampaignState,city:CityData,k:Good,buy:boolean,count:number) {
  const {quantity,total}=quote(c,city,k,buy,count);
  if(!quantity) return buy?'库存、军资或剩余载重不足。':'无货可售或城中已满仓。';
  const delta=buy?quantity:-quantity;
  const cost=buy?0:Math.round(c.basis[k]*quantity/c.cargo[k]);
  c.basis[k]+=buy?total:-cost;
  c.cargo[k]+=delta;
  stores(city)[k]-=delta;
  c.player.gold+=buy?-total:total;
  if(!buy) c.profit+=total-cost;
  return (buy?'买入':'卖出')+wares[k].name+' × '+quantity+'　军资 '+(buy?'−':'+')+total+
    (buy?'':'　盈亏 '+(total-cost));
}
