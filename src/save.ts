import { restoreShipment } from './rules/shipments';
import { recoverItems } from './rules/items';
import { restoreTown, warehouse } from './rules/building';
import { CampaignState, createInitialCampaign, goods, kinds, roster } from './rules/gameState';

import { stores } from './rules/trade';

const key = 'sanguo.campaign.v1';

export function checkpoint(c: CampaignState): boolean {
  if (c.mode !== 'world') return false;
  const { contract, ...state } = c;
  try {
    localStorage.setItem(key, JSON.stringify({ ...state, contractId: contract?.id, paused: false }));
    return true;
  } catch {
    return false;
  }
}

export function resume(): CampaignState | null {
  try {
    const data = JSON.parse(localStorage.getItem(key) ?? 'null');
    if (!data || data.mode !== 'world' || !Array.isArray(data.cities) ||
        data.enemies.length + data.victories !== 3 || !Number.isInteger(data.day)) return null;
    const { contractId, silk, heavy, ...state } = data;
    const initial=createInitialCampaign();
    const c:CampaignState = { ...initial, ...state };
    if(!state.worn && heavy) c.worn.armor='scale';
    recoverItems(c,!!heavy);
    if(!state.cargo && Number.isInteger(silk)) c.cargo.silk=silk;
    if(!Number.isInteger(c.training)||c.training<0 || !Number.isInteger(c.profit) ||
       goods.some(k=>![c.cargo[k],c.basis[k]].every(v=>Number.isInteger(v)&&v>=0))) return null;
    for (const party of [c.player, ...c.enemies,...c.officers]) {
      if(!party.troops || !['infantry','cavalry','archer'].every(k=>Object.hasOwn(party.troops,k))) return null;
      party.troops={...roster(),...party.troops};
      if (!Number.isFinite(party.x) || !Number.isFinite(party.y) ||
          kinds.some(k => !Number.isInteger(party.troops[k]) || party.troops[k] < 0)) return null;
    }
    c.cities = initial.cities.map(city => {
      const existing = c.cities.find(old => old.id === city.id);
      const upgraded={...city,garrison:existing?.garrison??city.garrison,faction:existing?.faction??city.faction};
      if(existing) restoreTown(upgraded,existing);
      const stock=stores(upgraded);
      const old=existing as (typeof city & {stock?:number})|undefined;
      for(const k of goods) {
        const amount=old?.stores?.[k]??(k==='silk'?old?.stock:undefined);
        if(amount!==undefined && Number.isInteger(amount) && amount>=0 && amount<=warehouse(upgraded)) stock[k]=amount;
      }
      return upgraded;
    });
    for (const e of c.enemies) {
      if (e.id === 'river') Object.assign(e, { x: 773, y: 431 });
    }
    restoreShipment(c);
    c.contract = c.enemies.find(e => e.id === contractId) ?? null;
    return c;
  } catch {
    return null;
  }
}
