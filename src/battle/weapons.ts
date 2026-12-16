import type { Fighter } from './combat';

export const weapons={
  sword:{name:'环首刀',chargeTime:.48,windup:.19,active:.18,recovery:.23,speed:1.08,push:.24,stun:.2,stop:.037,weight:.86},
  heavy:{name:'重刃',chargeTime:.7,windup:.27,active:.23,recovery:.33,speed:.94,push:.43,stun:.32,stop:.062,weight:1.19},
  cavalry:{name:'骑刀',chargeTime:.55,windup:.19,active:.21,recovery:.28,speed:1,push:.35,stun:.26,stop:.047,weight:1.02},
  bow:{name:'弓',chargeTime:.45,windup:.38,active:.16,recovery:.3,speed:1,push:.08,stun:.16,stop:.018,weight:.68}
};
export type Weapon=keyof typeof weapons;
export function loadout(u:Fighter):Weapon {
  return u.ranged?'bow':u.mounted?'cavalry':u.heavy?'heavy':'sword';
}
