import type { Fighter, Point } from './combat';

export const passage = 6;
export const depth = 2;

export class Standard {
  progress = 0;
  friendly = 0;
  guards = 0;

  constructor(readonly name: string, readonly x: number, readonly z: number,
    readonly radius: number, readonly seconds: number) {}

  update(live: Fighter[], dt: number) {
    this.friendly = this.guards = 0;
    for (const u of live) {
      if (!u.active || u.routing || (u.x-this.x)**2+(u.z-this.z)**2 > this.radius**2) continue;
      if (u.ally) this.friendly += u.kind === 'hero' ? 3 : 1;
      else this.guards++;
    }
    const lead = this.friendly - this.guards;
    const rate = lead > 0 ? Math.min(1.65, .85 + lead*.15) : lead < 0 ? -.55 : 0;
    this.progress = Math.max(0, Math.min(1, this.progress + rate * dt / this.seconds));
  }
}

export class Siege {
  camps = [new Standard('西营',-18,13,6,6), new Standard('东营',18,13,6,6)];
  keep = new Standard('府旗',0,-24,8,10);
  breached?: Standard;
  lift = 0;
  focus = 0;
  get open() { return this.lift >= 1; }
  get won() { return this.keep.progress >= 1; }
  get objective() { return this.breached ? this.keep : this.camps[this.focus]; }

  deploy(defenders: Fighter[]) {
    // Keep part of every troop type in reserve behind the gate.
    const slots = [0,0,0];
    defenders.forEach((u,i)=>{
      const zone = i%5 < 2 ? i%5 : 2;
      const site = this.camps[zone] ?? this.keep;
      const slot = slots[zone]++;
      const columns = zone===2 ? 11 : 6;
      const x = (slot % columns - (columns-1)/2)*1.7;
      u.x = site.x + x;
      u.z = site.z + 3 - 1.85*Math.floor(slot/columns);
      u.anchor = {x:u.x,z:u.z};
    });
  }

  step(live:Fighter[], dt:number) {
    if (!this.breached) {
      for (const camp of this.camps) camp.update(live,dt);
      this.breached = this.camps.find(camp=>camp.progress>=1);
    } else if (!this.open) {
      this.lift = Math.min(1, this.lift + dt/1.8);
    } else {
      this.keep.update(live,dt);
    }
  }

  // Intersect the segment with both faces of the wall, including diagonal approaches.
  clear(a:Point,b:Point,margin=0) {
    const pad = depth + margin;
    if (Math.min(a.z,b.z)>pad || Math.max(a.z,b.z)<-pad) return true;
    if (!this.open) return false;
    const at = (z:number) => a.z===b.z ? a.x :
      a.x+(b.x-a.x)*Math.max(0,Math.min(1,(z-a.z)/(b.z-a.z)));
    const width = passage - margin;
    if (Math.abs(b.z)<=pad && Math.abs(b.x)>width) return false;
    return Math.abs(at(pad))<=width && Math.abs(at(-pad))<=width;
  }

  collide(u:Fighter) {
    const limit = depth+u.radius+.04;
    if (Math.abs(u.z)>=limit) return;
    if (this.open && Math.abs(u.x)<passage) {
      u.x = Math.max(-passage+u.radius, Math.min(passage-u.radius,u.x));
    } else {
      u.z = u.z>=0 ? limit : -limit;
    }
  }

  waypoint(u:Fighter, goal:Point):Point {
    if (this.clear(u,goal,u.radius)) return goal;
    const side = u.z<0 ? -1 : 1;
    const lane = Math.max(-4.5,Math.min(4.5,u.offset.x*.6));
    if (!this.open || Math.abs(u.x)>passage-u.radius)
      return {x:lane,z:side*3.6};
    if (side*goal.z>0) return {x:lane,z:side*4};
    return {x:lane,z:-side*4};
  }

  assignment(u:Fighter):Point {
    if (u.ally) return this.objective;
    if (!this.breached) return u.anchor;
    if (u.z>0) return this.keep;
    const lane = Math.max(-5,Math.min(5,u.offset.x*.6));
    if (this.keep.friendly || u.ranged) return {x:lane,z:this.keep.z};
    return {x:lane,z:-7};
  }
}
