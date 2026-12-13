import { CampaignState, CityData, Shipment, goods } from './gameState';
import { available, level, neighborhood } from './building';
import { quote, specialty, trade, wares } from './trade';
import { distance } from './travel';

export function offers(c:CampaignState,from:CityData):Shipment[] {
  if(!available(c,from) || c.shipment || (from.nextOrder??0)>c.day) return [];
  const good=specialty(from), guild=level(from,'guild');
  const candidates=c.cities.filter(t=>t!==from && specialty(t)!==good && available(c,t))
    .sort((a,b)=>distance(a,from)-distance(b,from));
  if(!candidates.length) return [];
  const routes=[candidates[0]];
  if(candidates.length>1) routes.push(candidates[1+Math.floor((c.day+from.x)/2)%(candidates.length-1)]);
  return routes.map((dest,i)=>{
    const miles=distance(from,dest);
    const count=3+i*2+Math.min(2,Math.floor(neighborhood(dest).families/4));
    const payment=Math.round(wares[good].base*count*1.13+20+miles*.13+guild*15);
    return {source:from.id,dest:dest.id,good,count,payment,due:c.day+1+Math.ceil(miles/170),wood:1+i+guild};
  });
}

export function needed(c:CampaignState,order:Shipment) {
  return Math.max(0,order.count-c.cargo[order.good]);
}

export function sign(c:CampaignState,from:CityData,dest:string,buy:boolean) {
  const job=offers(c,from).find(o=>o.dest===dest);
  if(!job) return '该货单已失效。';
  const n=needed(c,job);
  if(buy && n) {
    const q=quote(c,from,job.good,true,n);
    if(q.quantity<n) return '军资、库存或载重不足，可先接单，再自行备货。';
    trade(c,from,job.good,true,n);
  }
  from.nextOrder=c.day+2;
  c.shipment=job;
  return needed(c,job)?'已立契，可在任一西市补货。':'货物已备齐，可启程。';
}

export function fulfill(c:CampaignState,city:CityData) {
  const job=c.shipment;
  if(!job || job.dest!==city.id || !available(c,city)) return '请在约定的城池交货。';
  if(needed(c,job)) return '货物未备齐。';
  const {good,count,payment}=job;
  const cost=Math.round(c.basis[good]*count/c.cargo[good]);
  c.cargo[good]-=count;
  c.basis[good]-=cost;
  c.player.gold+=payment;
  c.profit+=payment-cost;
  c.deliveries++;
  c.invitations++;
  c.renown++;
  const timber=c.day<=job.due?job.wood:0;
  c.bag.timber+=timber;
  delete c.shipment;
  const message=city.name+'签收'+wares[good].name+' × '+count+'　军资 +'+payment+
    '　盈亏 '+(payment-cost)+'　声望 +1　灯帖 +1'+(timber?'　营木 +'+timber:'　迟交，无营木奖励');
  c.news.unshift('第'+c.day+'日　'+message);
  c.news.length=Math.min(c.news.length,8);
  return message;
}

export function restoreShipment(c:CampaignState) {
  if(!Number.isSafeInteger(c.deliveries)||c.deliveries<0) c.deliveries=0;
  if(!Number.isSafeInteger(c.invitations)||c.invitations<0||c.invitations>c.deliveries) c.invitations=0;
  const j=c.shipment;
  if(!j) return;
  const from=c.cities.find(t=>t.id===j.source);
  if(!from || !goods.includes(j.good) || specialty(from)!==j.good || !c.cities.some(t=>t.id===j.dest&&t!==from) ||
    ![j.due,j.count,j.payment,j.wood].every(n=>Number.isSafeInteger(n)&&n>0) ||
    j.count>7 || j.wood>5 || j.payment>1500) delete c.shipment;
}
