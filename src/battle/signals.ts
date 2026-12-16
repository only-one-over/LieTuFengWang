import cloth from '../art/cloth.wav?inline';
import hide from '../art/hide.wav?inline';
import armor from '../art/armor.wav?inline';
import iron from '../art/iron.wav?inline';
import plates from '../art/plates.wav?inline';
import shield from '../art/shield.wav?inline';
import grass from '../art/grass.wav?inline';
import planks from '../art/planks.wav?inline';
import stone from '../art/stone.wav?inline';
import earth from '../art/earth.wav?inline';
import water from '../art/water.wav?inline';
import wind from '../art/wind.wav?inline';
import command from '../art/command.wav?inline';
import clang from '../art/clang.wav?inline';
import breach from '../art/breach.wav?inline';
import victory from '../art/victory.wav?inline';
import retreat from '../art/return.wav?inline';

import swish from '../art/swish.wav?inline';
import impact from '../art/impact.wav?inline';
import parry from '../art/parry.wav?inline';
import fracture from '../art/fracture.wav?inline';

const clips = {cloth,hide,armor,iron,plates,shield,grass,planks,stone,earth,water,wind,  command, clang, breach, victory, retreat, swish, impact, parry, fracture };
const voices = new Map<keyof typeof clips, HTMLAudioElement>();
export let muted = false;

export function signal(key: keyof typeof clips,power=1,ambient=false) {
  if (muted) return;
  let voice = voices.get(key);
  if (!voice) {
    voice = new Audio(clips[key]);
    voice.volume = key === 'clang' ? .18 : .32;
    voices.set(key,voice);
  }
  if(ambient && !voice.paused && voice.currentTime<.14) return;
  voice.volume=Math.min(.56,(key==='clang'?.18:.32)*power*(ambient?.29:1));
  voice.playbackRate=Math.max(.72,Math.min(1.23,1.32-power*.32));
  voice.currentTime = 0;
  void voice.play().catch(()=>{ /* Playback may require a browser gesture. */ });
}

export function toggleSound() {
  muted = !muted;
  if (muted) for(const voice of voices.values()) voice.pause();
  else signal('command');
}

export function rush(speed:number) {
  let voice=voices.get('wind');
  if(muted || speed<6) {
    if(voice && !voice.paused) voice.pause();
    return;
  }
  if(!voice) {
    voice=new Audio(wind);
    voice.loop=true;
    voices.set('wind',voice);
  }
  voice.volume=Math.min(.38,(speed-6)*.032);
  if(voice.paused) void voice.play().catch(()=>{});
}
