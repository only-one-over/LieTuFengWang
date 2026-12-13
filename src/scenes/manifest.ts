import type { CampaignState, CityData, Shipment } from '../rules/gameState';
import { available, level } from '../rules/building';
import { fulfill, needed, offers, sign } from '../rules/shipments';
import { hold, load, quote, specialty, trade, wares } from '../rules/trade';
import { distance, eta } from '../rules/travel';

function node<T extends keyof HTMLElementTagNameMap>(tag:T,text='') {
  const el=document.createElement(tag);
  el.textContent=text;
  return el;
}
function button(label:string,run:()=>void,disabled=false) {
  const el=node('button',label);
  el.disabled=disabled;
  el.onclick=run;
  return el;
}

export function manifest(panel:HTMLDialogElement,c:CampaignState,city:CityData|undefined,
  save:()=>void,close:()=>void,go:(target:CityData)=>void) {
  panel.className='dispatch manifest';
  const lookup=(id:string)=>c.cities.find(t=>t.id===id)!;
  const detail=(job:Shipment)=>{
    const dest=lookup(job.dest),from=lookup(job.source),goods=wares[job.good];
    const card=node('article');
    card.append(node('small',from.name+'　→　'+dest.name+'　·　'+Math.round(distance(from,dest))+' 里'),
      node('h3',goods.name+' × '+job.count+'　｜　'+job.payment+' 军资'),
      node('div','货重 '+goods.weight*job.count+'　声望 +1　灯帖 +1'),
      node('div',c.day<=job.due?'第 '+job.due+' 日结束前另得营木 × '+job.wood:'已过奖励期限，仍可全额收款'));
    return card;
  };
  function update(message:string) {
    save();
    draw(message);
  }
  function draw(message='') {
    const job=c.shipment;
    const back=button('返回　Esc',close);
    back.className='exit';
    panel.replaceChildren(back,node('h2',city?city.name+' · 商旅会馆':'天下商路'),
      node('p','第 '+c.day+' 日　军资 '+c.player.gold+'　载重 '+load(c)+' / '+hold(c)+'　已履约 '+c.deliveries+' 次　灯帖 '+c.invitations+'　买卖盈亏 '+c.profit));
    if(message) panel.append(node('aside',message));
    if(job) {
      const dest=lookup(job.dest),source=lookup(job.source),need=needed(c,job);
      const card=detail(job);
      card.append(node('strong',need?'还缺 '+wares[job.good].name+' × '+need+'，可在各城采购。':'货物齐备，送至'+dest.name+'会馆。'));
      if(city && need) {
        const q=quote(c,city,job.good,true,need);
        card.append(button(q.quantity?'补购 '+q.quantity+' 件 · '+q.total:'库存、载重或军资不足',()=>update(trade(c,city,job.good,true,need)),!q.quantity));
      }
      if(city===dest) card.append(button('交付货物',()=>update(fulfill(c,dest)),!!need));
      else if(available(c,dest)) card.append(button('前往'+dest.name+' · '+eta(c,dest).toFixed(1)+' 秒',()=>go(dest)));
      else card.append(node('div',dest.name+'已关闭，可等待局势变化或解除货契。'));
      if(need && city!==source && available(c,source)) card.append(button('返回'+source.name+'采购',()=>go(source)));
      const cancel=button('解约',()=>{
        cancel.textContent='确认解约 · 保留货物';
        cancel.onclick=()=>{delete c.shipment;update('已解除货契，货物保留在货舱。');};
      });
      cancel.className='cancel';
      card.append(cancel);
      panel.append(card);
    } else if(city) {
      const list=node('section');
      list.className='consignments';
      const orders=offers(c,city);
      if(!orders.length) panel.append(node('aside',(city.nextOrder??0)>c.day?
        '本城第 '+city.nextOrder+' 日再发货单，可到别城接单。':'目前没有开放的异产城池。'));
      for(const o of orders) {
        const card=detail(o),n=needed(c,o),q=quote(c,city,o.good,true,n);
        card.append(node('strong',n?'已有 '+(o.count-n)+' 件，需补购 '+n+' 件':'现有货物足以交付'));
        if(n) card.append(button(q.quantity===n?'采购并接单 · '+q.total:'无法一次购齐',()=>update(sign(c,city,o.dest,true)),q.quantity!==n));
        card.append(button(n?'接单 · 自备货物':'使用现货接单',()=>update(sign(c,city,o.dest,false))));
        list.append(card);
      }
      panel.append(list,node('footer','交货后，去营建司的「民生」用灯帖举办灯市。同时可持一份货契，接单后本城隔两日再发单。商会每级多付 15 军资，按期再多奖 1 营木。'));
    } else {
      panel.append(node('aside','点击出发地前往会馆接单。货价与委托以到达时为准。'));
      const table=node('table');
      const header=table.insertRow();
      for(const h of ['出发地','特产','近程送达','货款','商会','预计路程']) header.insertCell().textContent=h;
      for(const t of [...c.cities].sort((a,b)=>distance(a,c.player)-distance(b,c.player))) {
        if(!available(c,t)) continue;
        const first=offers(c,t)[0],row=table.insertRow();
        row.insertCell().append(button(t.name,()=>go(t)));
        row.insertCell().textContent=wares[specialty(t)].name;
        row.insertCell().textContent=first?lookup(first.dest).name:(t.nextOrder??0)>c.day?'第 '+t.nextOrder+' 日再发':'暂无';
        row.insertCell().textContent=first?String(first.payment):'—';
        row.insertCell().textContent=String(level(t,'guild'));
        row.insertCell().textContent=eta(c,t).toFixed(1)+' 秒';
      }
      panel.append(table);
    }
    if(!panel.open) panel.showModal();
  }
  draw();
}
