import { CavalryFormationController } from './horseFormation';
import { chargeContact } from './charge';
import { angleDelta,horseTuning } from './cavalry';
import type { Hoof } from './gaits';
import { resolveImpact, type ImpactResult } from './defense';
import { protections, coatMaterial, type Armor } from '../rules/items';
import { loadout,weapons } from './weapons';
import { sweep } from './sweep';
import { clips } from './clips';
import { constrain, edge, Field, landmarks, Obstacle, waypoint } from './fields';
import { CampaignState, EnemyParty, getTotalTroops, Branch, Kind, roster, Roster, SquadOrder } from '../rules/gameState';
import { units } from '../rules/campaign';
import { specialty } from '../rules/officers';

import { BattleGrid } from './spatial';
import { Brain, choose, duelAttack, duelGuard, escapePoint, react, steer, faceToward } from './brain';
import { Siege } from './siege';
import { Motion, Direction, Cue, Impact, directions, opposite, crosses } from './exchange';
import { radii } from './atlas';

import { Mount } from './cavalry';
import { ranks, type Formation } from './formation';
export type { Formation } from './formation';
export type Point = { x: number; z: number };
export const distance = (a: Point, b: Point) => Math.hypot(a.x - b.x, a.z - b.z);
export const clamp = (v: number, max: number) => Math.max(-max, Math.min(max, v));

export class Fighter {
  hp: number;
  yaw = 0;
  phase = 0;
  fall=0;
  prevX=0;
  prevZ=0;
  prevYaw=0;
  pushX=0;
  pushZ=0;
  localDt=0;
  separated=false;
  motion = new Motion();
  brain = new Brain();
  mount = new Mount(this);
  shape:Formation='line';
  facing=0;
  flash = 0;
  cooldown = 0;
  stamina=100;
  armor:Armor='cloth';
  posture=100;
  maxPosture=100;
  settle=0;
  vx=0;
  vz=0;
  grounded=0;
  lastContact?:Fighter;
  contactDelay=0;
  crowd?:number[];
  heavy = false;
  moving = false;
  onHorse = true;
  routing = false;
  escaped = false;
  target?: Fighter;
  command: SquadOrder = 'charge';
  get active() { return this.hp > 0 && !this.escaped; }
  get radius() { return this.mounted ? radii.rider : radii.foot; }
  anchor: Point;
  constructor(public kind: Kind | 'hero', public ally: boolean, public x: number, public z: number,
    public max: number, public offset: Point) {
    this.hp = max;
    this.heavy=kind==='guard'||kind==='cataphract'||kind==='sentinel'||kind==='tiger';
    this.armor=this.heavy?'armor':kind==='infantry'||kind==='vanguard'?'plates':kind==='archer'?'cloth':'hide';
    this.anchor = { x, z };
    this.yaw = ally ? 0 : Math.PI;
  }
  get branch() { return this.kind==='hero' ? 'hero' : units[this.kind].branch; }
  get ranged() { return this.branch==='archer'; }
  get mounted() { return this.onHorse && (this.kind==='hero' || this.branch==='cavalry'); }
}

function deploy(roster: Roster, formation: Formation, army?: string) {
  const team: Fighter[] = [];
  const size = getTotalTroops({ troops: roster });
  const width = Math.min(size, Math.max(Math.ceil(size/15),
    formation === 'line' ? 15 : formation === 'box' ? 6 : 9));
  const formationOrder:Kind[]=['sentinel','guard','infantry','runner','vanguard','cavalry','cataphract','tiger','scout','archer','sharpshooter','ranger'];
  for (const kind of formationOrder) {
    for (let i = 0; i < roster[kind]; i++) {
      const rank = Math.floor(team.length / width);
      const x = (team.length % width - (Math.min(width, size - rank * width) - 1) / 2) * (size>100 ? 1.64 : 2.1);
      const z = 3 + rank * (size>100 ? 1.58 : 3) + (formation === 'wedge' ? Math.abs(x) * (size>100 ? .2 : .8) : 0);
      const bonus = army && units[kind].branch==='infantry' && specialty(army,'infantry') ? 12 : 0;
      team.push(new Fighter(kind, !!army, x, (army ? 1 : -1)*(size>100 ? 17 : 24) + (army ? z : -z), units[kind].hp + bonus, { x, z }));
    }
  }
  return team;
}

export function survivors(team: Fighter[]) {
  const troops=roster();
  for (const u of team) if (u.hp && u.kind !== 'hero') troops[u.kind]++;
  return troops;
}

export function nearest(u: Point, list: Fighter[]) {
  let best: Fighter | undefined;
  let range = Infinity;
  for (const other of list) {
    if (!other.active) continue;
    const d = distance(u, other);
    if (d < range) { range = d; best = other; }
  }
  return best;
}

type Shot = { start: Point; end: Point; ally:boolean; damage: number; t: number; duration: number };

export class Combat {
  readonly obstacles:Obstacle[];
  hero = new Fighter('hero', true, 0, 24, 120, { x: 0, z: 0 });
  allies: Fighter[];
  enemies: Fighter[];
  actors: Fighter[];
  shots: Shot[] = [];
  direction:Direction='right';
  effects:Impact[]=[];
  blocks=0;
  parries=0;
  counters=0;
  private buffer=0;
  private guardTap=0;
  get sparring() { return this.enemy.id==='spar'; }
  get stamina() {return this.hero.stamina;}
  set stamina(value:number) {this.hero.stamina=value;}
  assist=true;
  reduced=false;
  lock?:Fighter;
  private guardOverride=false;
  private manual=0;
  private queued?:Direction;
  private chain=0;
  private nextSide:Direction='right';
  get pending() { return this.buffer>0; }
  speed = 0;
  hooves:Hoof[]=[];
  private wings=[new CavalryFormationController(),new CavalryFormationController()];
  private wingTime=0;
  hit = 0;
  private think = 0;
  private cohort = -1;
  private contacts:{from:Fighter;to:Fighter;amount:number;point?:ImpactResult['point']}[]=[];
  private strategy = 0;
  private index=new BattleGrid();
  private scratch:number[]=[];
  private live: Fighter[] = [];
  private friendlyFront?: Fighter;
  private hostileFront?: Fighter;
  morale = 85;
  enemyMorale = 80;
  group: Branch | 'all' = 'all';
  tactic = '中军推进';
  blocked = 0;
  fallen = 0;
  slain = 0;
  siege?: Siege;
  get victory() { return this.siege ? this.siege.won : !this.enemies.some(u => u.active); }
  get command() {
    return this.allies.find(u=>u.active && !u.routing && (this.group==='all'||u.branch===this.group))?.command ?? this.state.squadOrder;
  }

  selected() {
    return this.allies.filter(u=>u.active && !u.routing && (this.group==='all'||u.branch===this.group));
  }

  positions(team:Fighter[],point:Point,yaw:number,width:number,shape:Formation) {
    const slots=ranks(team.length,shape,width);
    const sin=Math.sin(yaw),cos=Math.cos(yaw);
    return slots.map(({x,z},i)=>{
      const anchor={x:clamp(point.x+x*cos-z*sin,edge-2),z:clamp(point.z+x*sin+z*cos,edge-2)};
      if(this.siege && (!this.siege.open || Math.abs(anchor.z)<4))
        anchor.z=this.siege.open?(point.z<0?-4:4):Math.max(4,anchor.z);
      constrain(this.field,this.obstacles,anchor,team[i].radius);
      return anchor;
    });
  }

  rally(point:Point,yaw=0,width=0,shape?:Formation) {
    const team=this.selected();
    if(!team.length) return;
    const form=shape??team[0].shape;
    this.order('hold',form);
    const anchors=this.positions(team,point,yaw,width,form);
    team.forEach((u,i)=>{
      u.anchor=anchors[i];
      u.facing=yaw;
      u.brain.returning=true;
    });
  }

  reform(shape:Formation) {
    const team=this.selected();
    if(!team.length) return;
    if(team.every(u=>u.command==='follow')) return this.order('follow',shape);
    const center={x:0,z:0};
    for(const u of team) {
      const p=u.command==='hold'?u.anchor:u;
      center.x+=p.x/team.length;
      center.z+=p.z/team.length;
    }
    const yaw=team[0].command==='hold'?team[0].facing:this.hero.yaw;
    const depth=(ranks(team.length,shape).at(-1)?.z??0)/2;
    this.rally({x:center.x+Math.sin(yaw)*depth,z:center.z-Math.cos(yaw)*depth},yaw,0,shape);
  }

  toggleHorse() {
    if(this.sparring || this.hero.motion.stage!=='idle') return;
    if(this.hero.grounded>0 || this.hero.mounted && Math.abs(this.hero.mount.speed)>4) return;
    this.hero.onHorse = !this.hero.onHorse;
    this.hero.maxPosture+=this.hero.onHorse?14:-14;
    this.hero.posture=Math.min(this.hero.posture,this.hero.maxPosture);
    this.hero.mount.yaw=this.hero.yaw;
    this.hero.mount.stability=Math.max(40,this.hero.mount.stability);
    this.hero.mount.reset(true);
    this.hero.motion.profile=loadout(this.hero);
    this.speed = 0;
  }

  constructor(public state: CampaignState, public enemy: EnemyParty, formation: Formation, public field:Field) {
    this.obstacles=landmarks(field);
    this.hero.armor=coatMaterial[state.worn.armor as keyof typeof coatMaterial]??'cloth';
    this.hero.heavy=state.worn.armor==='scale';
    this.hero.hp=this.hero.max=120+(state.worn.armor==='coat'?24:0)+(state.worn.token==='jade'?16:0);
    this.morale = state.player.morale;
    this.allies = deploy(state.player.troops, formation, state.player.name);
    this.enemies = deploy(enemy.troops, 'line');
    if(this.sparring) {
      this.hero.onHorse=false;
      this.hero.z=2.2;
      const tutor=this.enemies[0];
      tutor.hp=tutor.max=180;
      tutor.z=-2.2;
      tutor.cooldown=1.15;
    }
    if (enemy.cityId) {
      this.siege = new Siege();
      this.siege.deploy(this.enemies);
    }
    if(this.allies.length>100) this.hero.z=17;
    this.actors = [this.hero, ...this.allies, ...this.enemies];
    this.actors.forEach((u,i)=>{
      u.brain.id=i;
      u.mount.yaw=u.yaw;
      u.maxPosture=u.posture=protections[u.armor].capacity+(u.mounted?14:u.kind==='sentinel'?18:0);
      u.motion.profile=loadout(u);
      if(!this.sparring && !this.siege) {
        const shift=this.allies.length+this.enemies.length>200?46:24;
        u.z+=u.ally?shift:-shift;
        constrain(field,this.obstacles,u,u.radius);
        u.anchor={x:u.x,z:u.z};
      }
    });
    this.order(formation === 'wedge' ? 'charge' : formation === 'line' ? 'hold' : 'follow',formation);
  }

  order(order: SquadOrder,shape?:Formation) {
    const team=this.selected();
    if(!team.length) return;
    this.state.squadOrder=order;
    const form=shape??team[0].shape;
    const slots=ranks(team.length,form);
    team.forEach((u,i)=>{
      u.shape=form;
      u.offset={x:slots[i].x,z:slots[i].z+4};
      u.command=order;
      u.mount.reset();
      u.mount.slot=undefined;
      u.brain.evade=0;
      u.brain.sidestep=0;
      u.brain.returning=order==='follow';
      u.brain.defend=0;
      u.anchor={x:u.x,z:u.z};
      u.facing=u.yaw;
    });
  }

  private cue(cue:Cue,u:Fighter,amount=0,source=u,ambient=false,result?:ImpactResult) {
    if(ambient && (this.effects.length>=5 || distance(u,this.hero)>9)) return;
    const m=source.motion;
    const strength=cue==='break'||cue==='parry'?1.42:cue==='block'||cue==='deflect'?.72:1;
    this.effects.push({cue,amount,result,x:result?.point.x??u.x,z:result?.point.z??u.z,height:result?.point.y??(u.mounted?2.18:1.36),ambient,
      power:result?Math.min(1.7,result.intensity*strength):cue==='shot'?.72:Math.min(1.65,m.force*strength*(source.mount.speed>10?1.2:1)),side:m.dir==='left'?-1:m.dir==='right'?1:0});
  }

  selectDirection(dir:Direction) {
    this.direction=dir;
    this.manual=.65;
    if(this.pending) this.queued=dir;
    else if(this.hero.motion.stage==='windup' && this.hero.motion.dir!==dir) {
      const m=this.hero.motion;
      if(m.progress>.55) {
        if(this.stamina<6) return;
        this.stamina-=6;
        m.elapsed=m.duration*.45;
        m.charge=0;
      }
      m.dir=dir;
    }
  }

  pressAttack() {
    this.buffer=.32;
    this.guardTap=0;
    this.guardOverride=true;
    this.queued=!this.assist||this.manual>0?this.direction:this.chain>0?this.nextSide:'right';
  }

  pressGuard() {
    this.buffer=0;
    this.queued=undefined;
    this.guardOverride=false;
    this.guardTap=.21;
  }

  threat(frontOnly=false) {
    const h=this.hero;
    let first:Fighter|undefined,soonest=Infinity;
    for(const t of this.enemies) {
      const m=t.motion;
      if(!t.active || t.ranged || t.target!==h || m.contact ||
         (m.stage!=='windup' && m.stage!=='active')) continue;
      const d=distance(h,t);
      if(d>4 || (this.siege && !this.siege.clear(h,t))) continue;
      if(frontOnly && (t.x-h.x)*Math.sin(h.yaw)-(t.z-h.z)*Math.cos(h.yaw)<=d*(h.heavy?.1:.36)) continue;
      const remaining=m.stage==='active'?-m.elapsed:m.duration-m.elapsed;
      if(remaining<soonest) {first=t;soonest=remaining;}
    }
    return first;
  }

  private angleTo(t:Fighter) {
    const h=this.hero,a=Math.atan2(t.x-h.x,h.z-t.z)-h.yaw;
    return Math.atan2(Math.sin(a),Math.cos(a));
  }

  private focus(max:number,arc:number,skip?:Fighter) {
    let best:Fighter|undefined,score=Infinity;
    for(const t of this.enemies) {
      if(!t.active || t===skip || t.routing) continue;
      const d=distance(this.hero,t);
      if(d>max) continue;
      const a=Math.abs(this.angleTo(t));
      if(a>arc || d+a*4>=score || (this.siege && !this.siege.clear(this.hero,t))) continue;
      best=t;
      score=d+a*4;
    }
    return best;
  }

  toggleLock(cycle=false) {
    if(this.lock&&!cycle) this.lock=undefined;
    else this.lock=this.focus(15,cycle?Math.PI:1.45,this.lock)??this.lock;
  }

  releaseInput() {
    this.guardTap=this.buffer=this.manual=this.chain=0;
    this.queued=undefined;
    this.guardOverride=false;
    this.lock=undefined;
    const m=this.hero.motion;
    if(m.stage==='windup') m.enter('idle');
    m.guarding=false;
  }

  turn(angle:number) {
    if(!angle || this.hero.motion.pause>0) return;
    if(this.lock && Math.abs(angle)<.009) return;
    this.lock=undefined;
    const h=this.hero;
    h.yaw+=angle*(h.motion.stage==='active'?.22:1);
    if(h.mounted) h.yaw=h.mount.yaw+clamp(angleDelta(h.yaw-h.mount.yaw),horseTuning.aim);
  }

  private impact(u:Fighter,amount:number,source:Point,attacker?:Fighter,body=false,point?:ImpactResult['point']) {
    if(!u.active) return;
    const r=resolveImpact(u,amount,source,attacker,this.sparring,body,point);
    const m=u.motion, player=u===this.hero, mine=attacker===this.hero;
    const profile=attacker?.motion.weapon??weapons.bow;
    const {x:nx,z:nz}=r.normal;
    const side=nx*Math.cos(u.yaw)+nz*Math.sin(u.yaw);
    const front=nx*Math.sin(u.yaw)-nz*Math.cos(u.yaw);
    const reaction=Math.abs(side)>.55?(side>0?'hit_right':'hit_left'):front>0?'hit_up':'hit_down';
    let cue:Cue=!attacker?'shot':m.guarding?(front<.15?'exposed':'wrong'):'hurt';
    u.stamina-=r.cost;
    u.posture-=r.loss;
    u.settle=1.1;
    u.hp-=r.damage;
    if(attacker?.mounted) {attacker.lastContact=u;attacker.contactDelay=.32;}
    if((mine||player) && !this.reduced) {
      const stop=Math.min(.085,profile.stop*r.intensity*(r.parried?1.4:r.blocked?.55:1));
      m.pause=Math.max(m.pause,stop);
      if(attacker) attacker.motion.pause=Math.max(attacker.motion.pause,stop);
    }
    const metal=r.surface==='armor'||r.surface==='iron'||r.surface==='steel'||r.surface==='plates';
    if(!this.reduced) {
      u.flash=metal?.16:.055;
      m.impulse=r.intensity/protections[u.armor].mass;
      m.twist=side;
    }
    if(r.blocked) {
      cue=r.parried?'parry':r.glance?'glance':'block';
      m.guardAge=1;
      m.recoil=clips.rebound.duration;
      if(player) {this.blocks++;this.blocked=.28;}
      if(r.parried && attacker) {
        if(player) this.parries++;
        m.counter=.62;
        u.cooldown=0;
        u.brain.defend=0;
      }
    }
    if(r.bounce && attacker) {
      attacker.motion.reaction='rebound';
      attacker.motion.enter('stagger',r.parried?(mine?.32:.55):.19);
      attacker.pushX+=nx*.18;
      attacker.pushZ+=nz*.18;
    }
    if(r.broken) {
      cue='break';
      m.reaction='break';
      m.enter('stagger',r.down?1.17:clips.break.duration);
      m.knockdown=r.down;
    } else if(!r.blocked && !r.bounce && m.stage!=='active' && m.stage!=='stagger') {
      m.reaction=reaction;
      m.enter('stagger',Math.min(.43,profile.stun*r.intensity*(player?.87:1)));
    }
    const push=(body?.86:profile.push)*r.intensity*(r.blocked?.28:1)*(u.mounted?.42:1)/protections[u.armor].mass;
    u.pushX-=nx*push;
    u.pushZ-=nz*push;
    if(u.mounted && !r.blocked) {
      u.mount.jolt(r.broken);
      u.mount.stability=Math.max(0,u.mount.stability-r.loss*.48);
      if(u.hp && (r.down || u.mount.stability<=0)) this.unseat(u);
    }
    if(mine && attacker) {
      this.hit=.19;
      if(!body && attacker.motion.riposte && r.damage) this.counters++;
      if(!r.broken) cue=r.bounce?'deflect':!body && attacker.motion.riposte?'counter':'hit';
    }
    this.cue(cue,u,r.damage,attacker,!player&&!mine,r);
    if(!u.hp) {
      if(u.ally) this.fallen++;
      else this.slain++;
    }
    return r;
  }

  private strike(u:Fighter, from:number) {
    const m=u.motion;
    const player=u===this.hero;
    const near=player || (!u.ranged && (u.x-this.hero.x)**2+(u.z-this.hero.z)**2<=14*14);
    const reach=(player?(u.mounted?3.15:2.28):u.mounted?2.67:2.18)+(m.dir==='down'?.22:0);
    const sin=Math.sin(u.yaw),cos=Math.cos(u.yaw);
    let best:Fighter|undefined;
    let range=Infinity;
    let point:ImpactResult['point']|undefined;
    for(const i of this.index.within(u.x,u.z,near?5.6:reach,this.scratch)) {
      const t=this.live[i];
      if(!t.active || t.ally===u.ally || (u.contactDelay>0 && u.lastContact===t && u.mounted)) continue;
      const d=distance(u,t);
      const score=d-(player && this.lock===t?.36:0);
      if(score>=range) continue;
      if(near) {
        const start=Math.max(0,1-m.elapsed/u.localDt);
        const end=1-Math.max(0,m.elapsed-m.duration)/u.localDt;
        const contact=sweep(u,t,this.field,from,m.progress,start,end);
        if(!contact || (this.siege && !this.siege.clear(u,t))) continue;
        point=contact;
      } else {
        if(d>reach) continue;
        const x=t.x-u.x,z=t.z-u.z;
        const angle=Math.atan2(x*cos+z*sin,x*sin-z*cos);
        if(!crosses(m.dir,from,m.progress,angle)) continue;
      }
      if(this.siege && !this.siege.clear(u,t)) continue;
      best=t;
      range=score;
    }
    if(!best) return;
    m.contact=true;
    const base=(u.kind==='hero' ? (this.speed>10?36:24)
      : Math.round(units[u.kind].damage*(u.ally?.7+this.morale/250:1)))+(m.riposte?10:0);
    this.contacts.push({from:u,to:best,point,amount:Math.round(base*(1+.28*m.charge))});
  }

  private advance(u:Fighter,dt:number,held:boolean) {
    const m=u.motion;
    if(m.stage==='windup' && held && !m.riposte)
      m.charge=Math.min(1,Math.max(0,u.stamina-8)/14,Math.max(0,m.elapsed-m.duration)/m.weapon.chargeTime);
    if(m.stage==='windup' && m.progress===1 && (!held||m.riposte)) {
      const overshoot=m.elapsed>m.duration+dt?0:Math.min(dt,m.elapsed-m.duration);
      m.enter('active',m.weapon.active/m.rate);
      m.elapsed=overshoot;
      if(u===this.hero) m.recordStrike();
      if(!m.riposte) u.stamina=Math.max(0,u.stamina-8-14*m.charge);
      if(u.ranged && u.kind!=='hero') {
        m.contact=true;
        const t=u.target;
        if(t?.active && (!this.siege || this.siege.clear(u,t)) && distance(u,t)<=units[u.kind].reach+(u.ally && specialty(this.state.player.name,'archer')?5:0)) {
          const damage=Math.round(units[u.kind].damage*(u.ally?.7+this.morale/250:1));
          this.shots.push({start:{x:u.x,z:u.z},end:{x:t.x,z:t.z},ally:u.ally,
            damage,t:0,duration:Math.max(.12,distance(u,t)/34)});
        }
      } else if(u===this.hero) {
        this.manual=0;
        this.nextSide=m.dir==='right'?'left':'right';
        this.chain=.82;
        this.cue('swing',u);
      }
    }
    if(m.stage!=='active') return;
    if(!m.contact) this.strike(u,Math.max(0,(m.elapsed-dt)/m.duration));
    if(m.stage!=='active' || m.progress<1) return;
    if(!m.contact && u===this.hero) this.cue('miss',u);

    const exposed=!m.contact && !u.mounted && !u.ranged && (u===this.hero || u.target===this.hero);
    m.enter('recover',m.weapon.recovery*(m.contact?1:exposed?1.94:1.24)/m.rate);
  }

  private ride(dt: number, keys: Set<string>) {
    const u=this.hero, m=u.motion;
    const axis=Number(keys.has('KeyW'))-Number(keys.has('KeyS'));
    const pressed=keys.has('Space')||keys.has('MouseRight');
    if(this.lock && (!this.lock.active || this.lock.routing || distance(u,this.lock)>18 ||
      (this.siege&&!this.siege.clear(u,this.lock)))) this.lock=undefined;
    this.manual=Math.max(0,this.manual-dt);
    this.chain=Math.max(0,this.chain-dt);
    if(!pressed || (m.stage==='recover' && !this.pending)) this.guardOverride=false;
    const defend=(pressed || this.guardTap>0) && !this.guardOverride;
    if(defend) {
      if(m.stage==='windup') {
        this.stamina=Math.max(0,this.stamina-5);
        m.enter('idle');
      } else if(m.stage==='recover' && m.progress>(m.contact?.53:.86)) m.enter('idle');
      if(m.stage==='idle') {
        const threat=this.assist && !this.manual && !m.guarding?this.threat(true):undefined;
        m.guard(threat?opposite[threat.motion.dir]:this.manual?this.direction:m.guarding?m.dir:this.direction);
      }
    } else {
      m.guarding=false;
      if(m.stage==='idle' && this.pending) {
        const dir=this.queued??this.direction;
        this.buffer=0;
        this.queued=undefined;
        this.direction=dir;
        if(this.stamina>=8 || m.counter>0) m.prepare(dir);
        else {this.cue('tired',u);this.guardOverride=false;}
      }
    }
    this.guardTap=Math.max(0,this.guardTap-dt);
    this.buffer=Math.max(0,this.buffer-dt);
    if(!this.pending) this.queued=undefined;
    if(!this.pending && m.stage==='idle') this.guardOverride=false;
    const target=this.lock??(this.assist && m.stage==='windup'?this.focus(u.mounted?4:3,.48):undefined);
    if(target && m.stage!=='active') u.yaw+=clamp(this.angleTo(target),dt*(u.mounted?1.6:this.lock?7:2.5));
    const sprint=m.stage==='idle' && !m.guarding && axis>0 && keys.has('ShiftLeft') && (u.mounted?!u.mount.tired:this.stamina>1);
    const restore=m.guarding && m.guardAge>.55?-6:m.guarding || m.stage!=='idle'?0:this.state.worn.boots==='wraps'?21:15;
    this.stamina=Math.max(0,Math.min(100,this.stamina+dt*(sprint&&!u.mounted?-18:restore)));
    const gearBoost=u.mounted?this.state.worn.saddle==='saddle':this.state.worn.boots==='boots';
    const mobility=(gearBoost?1.15:1)*(u.heavy?.8:1)*(m.stage==='stagger'?.22:m.guarding?.66:1);
    const steer=Number(keys.has('KeyD'))-Number(keys.has('KeyA'));
    if(u.mounted) {
      const target=axis<0?(u.mount.speed>.15?0:-2.6):axis*(sprint?16:8.6);
      u.mount.move(u,target*mobility,steer,dt);
      u.yaw=u.mount.yaw+clamp(angleDelta(u.yaw-u.mount.yaw),horseTuning.aim);
      this.speed=u.mount.speed;
      return;
    }
    const desired=axis<0?-4:axis*(sprint?6:3.6);
    this.speed+=clamp(desired*mobility-this.speed,dt*22);
    u.mount.tick(dt);
    const side=steer*5*mobility;
    const sin=Math.sin(u.yaw),cos=Math.cos(u.yaw);
    u.x+=dt*(sin*this.speed+cos*side);
    u.z+=dt*(-cos*this.speed+sin*side);
    u.moving=Math.abs(this.speed)+Math.abs(side)>.15;

  }

  private act(u:Fighter,dt:number) {
    const m=u.motion, b=u.brain;
    u.moving=false;
    b.tick(dt);
    if(u.routing) {
      b.intent='溃逃';
      m.enter('idle');
      const dir=this.siege || this.field==='bridge' ? (u.z>=0?1:-1) : u.ally?1:-1;
      steer(u,{x:u.x,z:dir*(edge+1)},u.mounted?9:5,dt);
      if(Math.abs(u.z)>=edge-.3) u.escaped=true;
      return;
    }
    if(u.kind==='hero') return;
    const center=u.ally?this.hostileFront:this.friendlyFront;
    const front=center?.active?center:u.target;
    if(u.mounted && !this.siege && u.command==='charge' && front && front.active) {
      const pace=units[u.kind].speed/28*(u.ally && specialty(this.state.player.name,'cavalry')?1.25:1);
      if(u.mount.run(u,front,pace,this.field,this.obstacles,dt)) {
        m.guarding=false;
        return;
      }
    }
    if(m.stage!=='idle') {
      if(m.stage==='windup' && u.target?.active && !this.sparring) {
        const t=u.target,d=distance(u,t);
        if(d>units[u.kind].reach*.92 && d<units[u.kind].reach+1.3 && !u.ranged && (!this.siege || this.siege.clear(u,t)))
          steer(u,t,u.mounted?3.4:1.45,dt);
      }
      return;
    }
    const t=u.target?.active?u.target:undefined;
    const stats=units[u.kind], h=this.hero, siege=this.siege;
    const trained=u.ally && specialty(this.state.player.name,stats.branch);
    const speed=stats.speed/28*(u.mounted && trained?1.25:1);
    const reach=u.ranged?stats.reach+(trained?5:0):Math.min(stats.reach,u.mounted?2.38:1.94);
    const d=t?distance(u,t):Infinity;
    const visible=t && (!siege || siege.clear(u,t));
    const charge=u.command==='charge';
    const post=u.command==='follow'?{
      x:clamp(h.x+u.offset.x*Math.cos(h.yaw)-u.offset.z*Math.sin(h.yaw),edge-2),
      z:clamp(h.z+u.offset.x*Math.sin(h.yaw)+u.offset.z*Math.cos(h.yaw),edge-2),
    }:u.anchor;
    if(u.command==='follow') constrain(this.field,this.obstacles,post,u.radius);
    const leash=u.command==='hold'?4:6;
    b.returning=!charge && distance(u,post)>(b.returning?1.6:leash);
    const advance=siege && charge && u.ally && distance(u,siege.objective)>siege.objective.radius && d>6;
    const moveTo=(goal:Point,watch?:Fighter)=>{
      steer(u,siege?siege.waypoint(u,goal):waypoint(this.field,this.obstacles,u,goal),watch?speed*.82:speed,dt,watch);
    };
    if(b.returning && d>1.7) {
      b.intent='归队';
      m.guarding=false;
      moveTo(post);
      return;
    }
    const duel=t===h && visible && !u.ranged && !u.mounted && !b.returning && !advance;
    if(duel && this.sparring && d<2.65 && u.stamina<24 && !m.counter) {
      b.intent='拉距';
      m.guarding=false;
      steer(u,{x:u.x+(u.x-h.x),z:u.z+(u.z-h.z)},2.15,dt,h);
      return;
    }
    if(!m.counter && t && visible && (duel?duelGuard(u,h,d,this.sparring):react(u,t,d))) {
      b.intent='格挡';
      faceToward(u,t,dt);
      return;
    }
    m.guarding=false;
    if(t && visible && !advance && !this.sparring && !b.returning) {
      if(u.ranged && d<5.4 && b.rest<=0 && (charge || distance(u,post)<2)) {
        b.exit=escapePoint(u,t);
        b.evade=.96;
        b.rest=2.4;
      }
      if(b.evade>0 && b.exit && (!siege || siege.clear(u,b.exit,u.radius)) &&
          distance(u,b.exit)>.5 && (!u.ranged || d<8)) {
        b.intent=u.ranged?'拉距':'脱离';
        moveTo(b.exit,u.ranged?t:undefined);
        return;
      }
    }
    if(t && visible && d<=reach && !advance) {
      b.intent=u.ranged?'远攻':'接敌';
      const opening=duel && h.motion.stage==='recover' && !h.motion.contact;
      if(!m.counter && ((!opening && u.cooldown>0) || u.stamina<8)) {
        if(!this.sparring && !u.ranged && !u.mounted && d<1.8 && !b.returning && b.pressure<3) {
          const side=b.id%2?1:-1;
          const x=u.x-t.x,z=u.z-t.z;
          steer(u,{x:u.x+x*.35-z*side*.7,z:u.z+z*.35+x*side*.7},1.24,dt,t);
        } else faceToward(u,t,dt);
        return;
      }
      if(!faceToward(u,t,dt)) return;
      if(duel) return duelAttack(u,h,this.sparring);
      const seed=b.id;
      const dir=directions[(m.sequence+seed+Math.floor(m.sequence/3)+Math.floor(seed/5))%4];
      const tempo=u.ranged?1:1.38+.075*(seed%5)+(t===h?.33:0);
      m.prepare(u.ranged?'right':dir,tempo);
      u.cooldown=m.duration+m.weapon.active+m.weapon.recovery+stats.interval*.42;
      return;
    }
    if(!charge) {
      const engage=t && visible && d<3.6 && distance(t,post)<leash;
      b.intent=engage?'接敌':'列阵';
      if(!engage && distance(u,post)<.42) {
        const yaw=u.command==='follow'?h.yaw:u.facing;
        faceToward(u,{x:u.x+Math.sin(yaw),z:u.z-Math.cos(yaw)},dt);

      } else moveTo(engage?t:post);
      return;
    }
    if(siege) {
      const engage=t && visible && d<(u.ally?5:10);
      b.intent=engage?'接敌':'争旗';
      moveTo(engage?t:siege.assignment(u));
      return;
    }
    const goal=t??(front?.active?front:undefined);
    if(!goal) return;
    b.intent='接敌';
    if(!t && !this.sparring) {
      // Preserve the front's width until a local target is visible.
      moveTo({x:clamp(goal.x+clamp(u.offset.x*.5,7),edge-3),z:goal.z});
    } else moveTo(goal);
  }

  private plan() {
    const friends=this.live.filter(u=>u.ally);
    const foes=this.live.filter(u=>!u.ally);
    const center=(units:Fighter[])=>{
      const mean={x:0,z:0};
      for(const u of units){mean.x+=u.x;mean.z+=u.z;}
      mean.x/=units.length||1; mean.z/=units.length||1;
      return nearest(mean,units);
    };
    this.friendlyFront=center(friends);
    this.hostileFront=center(foes);
    this.morale=Math.max(0,this.state.player.morale-70*this.fallen/Math.max(1,this.allies.length));
    this.enemyMorale=Math.max(0,80-88*this.slain/Math.max(1,this.enemies.length));
    this.tactic=foes.length<friends.length*.6?'集中突进':foes.some(u=>u.mounted)?'两翼包抄':'中军推进';
    if(this.field==='bridge') this.tactic='争夺桥头';
    if (this.siege) {
      this.tactic = !this.siege.breached ? '分守双营' : this.siege.keep.friendly ? '回援府旗' : '固守关门';
      if (this.siege.breached) this.enemyMorale=Math.max(0,this.enemyMorale-12);
    }
    for (const u of this.live) {
      if (u===this.hero) continue;
      const resolve=u.ally?this.morale:this.enemyMorale;
      if (resolve<14 && u.hp<=u.max*.8) u.routing=true;
    }
  }

  private unseat(u:Fighter) {
    u.onHorse=false;
    u.maxPosture-=14;
    u.posture=Math.min(u.posture,u.maxPosture);
    u.grounded=4;
    u.mount.reset(true);
    u.motion.profile=loadout(u);
    u.motion.enter('stagger',1.28);
    u.motion.knockdown=true;
    u.motion.reaction='break';
    if(u===this.hero) this.speed=0;
  }

  private bound(u:Fighter) {
    u.x=clamp(u.x,edge);
    u.z=clamp(u.z,edge);
    this.siege?.collide(u);
    constrain(this.field,this.obstacles,u,u.radius);
  }

  ageFalls(dt:number) {
    for(const u of this.actors) if(!u.hp && u.fall<1.6) u.fall+=dt;
  }


  step(dt: number, keys: Set<string>, attack: boolean) {
    this.hit = Math.max(0, this.hit - dt);
    this.blocked=Math.max(0,this.blocked-dt);
    this.think-=dt;
    this.strategy-=dt;
    const live=this.live=this.actors.filter(u=>u.active);
    this.hooves.length=0;
    this.wingTime+=dt;
    if(!this.siege && this.field!=='bridge' && !this.sparring && this.wingTime>=.25) {
      const blue=live.filter(u=>u.ally),red=live.filter(u=>!u.ally);
      this.wings[0].update(blue,red,this.wingTime);
      this.wings[1].update(red,blue,this.wingTime);
      this.wingTime=0;
    }
    this.ageFalls(dt);
    if(this.strategy<=0){this.plan();this.strategy=.75;}
    for (const u of live) {
      u.prevX=u.x;u.prevZ=u.z;u.prevYaw=u.yaw;
      const tick=u.localDt=Math.max(0,dt-u.motion.pause);
      u.motion.pause=Math.max(0,u.motion.pause-dt);
      if(!tick) {u.vx=u.vz=0;continue;}
      u.cooldown-=tick;
      u.flash=Math.max(0,u.flash-tick);
      u.contactDelay=Math.max(0,u.contactDelay-tick);
      u.grounded=Math.max(0,u.grounded-tick);
      if(u.settle>0) u.settle-=tick;
      else if(u.posture<u.maxPosture && u.motion.stage==='idle')
        u.posture=Math.min(u.maxPosture,u.posture+protections[u.armor].regen*tick*(u.motion.guarding?.35:1));
      u.motion.balance=Math.max(0,1-u.posture/u.maxPosture*2);
      u.motion.tick(tick);
      if(u.mounted) u.mount.tick(tick);
      if(u===this.hero) this.ride(tick,keys);
      else {
        if(u.motion.stage==='idle' && !u.motion.guarding) u.stamina=Math.min(100,u.stamina+15*tick);
        this.act(u,tick);
        if(u.mounted && !u.mount.driven) u.mount.move(u,0,0,tick);
      }
      if(Math.abs(u.pushX)+Math.abs(u.pushZ)>.0005) {
        const decay=1-Math.exp(-14*tick);
        u.x+=u.pushX*decay;u.z+=u.pushZ*decay;
        u.pushX*=1-decay;u.pushZ*=1-decay;
      }
      this.bound(u);
      u.vx=(u.x-u.prevX)/tick;
      u.vz=(u.z-u.prevZ)/tick;
      if(u.mounted) {
        const m=u.mount;
        if(m.speed>3 && u.vx*u.vx+u.vz*u.vz<m.speed*m.speed*.08) {
          m.speed*=Math.exp(-10*tick);
          m.blocked=.12;
          m.reset();
        }
        m.updatePose(u,this.field,tick,u===this.hero || (u.x-this.hero.x)**2+(u.z-this.hero.z)**2<32**2,this.hooves);
        u.phase=m.phase;
        m.avoidX=m.avoidZ=0;
      } else if(u.moving) {
        const dx=u.x-u.prevX,dz=u.z-u.prevZ;
        const sign=u===this.hero && this.speed<0?-1:1;
        u.phase+=sign*Math.sqrt(dx*dx+dz*dz)/1.83;
      }
    }
    const index=this.index;
    index.rebuild(live);
    // Perception for the next tick and contacts share the same post-movement snapshot.
    if(this.think<=0) {
      const first=this.cohort<0;
      this.cohort=(this.cohort+1)%4;
      for(const u of live) u.brain.pressure=0;
      for(const u of live) {
        if(u.target?.active && !u.routing) u.target.brain.pressure++;
      }
      for(const u of live) {
        if(u===this.hero || u.routing || u.motion.stage==='windup' || u.motion.stage==='active') continue;
        if(!first && u.brain.id%4!==this.cohort) continue;
        if(u.target?.active) u.target.brain.pressure--;
        u.target=choose(u,index.within(u.x,u.z,u.ranged?36:12,this.scratch,Number(u.ally)),live,this.siege);
        if(u.target) u.target.brain.pressure++;
      }
      this.think+=.033;
      if(this.think<0) this.think=0;
    }

    for(const u of live) {
      if(u.active && !u.routing && u.localDt>0) this.advance(u,u.localDt,u===this.hero && attack);
    }
    // Both sides commit contacts before damage. A same-frame trade survives either actor order.
    for(const hit of this.contacts) this.impact(hit.to,hit.amount,hit.from,hit.from,false,hit.point);
    this.contacts.length=0;
    for(const shot of this.shots) {
      shot.t+=dt/shot.duration;
      if(shot.t<1) continue;
      let victim:Fighter|undefined, closest=Infinity;
      for(const i of index.within(shot.end.x,shot.end.z,2.8)) {
        const t=live[i];
        if(!t.active || t.ally===shot.ally) continue;
        const d=distance(t,shot.end);
        if(d>t.radius+.54 || d>=closest || (this.siege && !this.siege.clear(shot.start,t))) continue;
        closest=d;
        victim=t;
      }
      if(victim) this.impact(victim,shot.damage,shot.start);
    }
    this.shots = this.shots.filter(s => s.t < 1);
    for(const rider of live) {
      if(!rider.mounted || !rider.active || rider.mount.speed<6 || rider.contactDelay>0) continue;
      rider.crowd=index.within(rider.x,rider.z,2.6);
      for(const i of rider.crowd) {
        const t=live[i];
        if(!t.active || t.ally===rider.ally || distance(rider,t)>rider.radius+t.radius+.33 ||
            (this.siege&&!this.siege.clear(rider,t))) continue;
        const neighbors=index.within(t.x,t.z,2.45).filter(j=>live[j]!==t&&live[j].active&&live[j].ally===t.ally).length;
        const hit=chargeContact(rider,t,neighbors);
        if(!hit) continue;
        this.impact(t,hit.damage,rider,rider,true);
        if(hit.unseat) this.unseat(rider);
        if(rider===this.hero) this.speed=rider.mounted?rider.mount.speed:0;
        break;
      }
    }
    for (let i = 0; i < live.length; i++) {
      const a = live[i];
      if(!a.active) continue;
      const nearby=a.crowd??index.within(a.x,a.z,2.6,this.scratch,-1,i);
      a.crowd=undefined;
      for (const j of nearby) {
        if(j<=i) continue;
        const b = live[j];
        if(!b.active) continue;
        const square=(a.x-b.x)**2+(a.z-b.z)**2;
        const gap=a.radius+b.radius;
        if(square>=gap*gap && !(a.ally===b.ally && (a.mounted||b.mounted))) continue;
        const d=Math.sqrt(square);
        if(d>0 && a.ally===b.ally && (a.mounted||b.mounted)) {
          const ax=(a.x-b.x)/d,az=(a.z-b.z)/d;
          const avoid=Math.max(0,2.6-d)*1.6;
          if(a.mounted) {a.mount.avoidX+=ax*avoid+b.vx*.1; a.mount.avoidZ+=az*avoid+b.vz*.1;}
          if(b.mounted) {b.mount.avoidX-=ax*avoid-a.vx*.1; b.mount.avoidZ-=az*avoid-a.vz*.1;}
        }
        if (d >= gap) continue;
        const dx = d ? (a.x-b.x)/d : 1, dz = d ? (a.z-b.z)/d : 0;
        if(a.ally===b.ally) {
          if(a.moving && !a.brain.sidestep && !a.routing) a.brain.sidestep=.34;
          if(b.moving && !b.brain.sidestep && !b.routing) b.brain.sidestep=.34;
        }
        a.separated=b.separated=true;
        const push = (gap-d) * .5;
        a.x += dx*push; a.z += dz*push;
        b.x -= dx*push; b.z -= dz*push;
      }
      if(a.separated) {this.bound(a);a.separated=false;}
    }
    this.siege?.step(live,dt);
  }
}
