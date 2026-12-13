import command from '../art/command.wav?inline';
import clang from '../art/clang.wav?inline';
import breach from '../art/breach.wav?inline';
import victory from '../art/victory.wav?inline';
import retreat from '../art/return.wav?inline';

import swish from '../art/swish.wav?inline';
import impact from '../art/impact.wav?inline';
import parry from '../art/parry.wav?inline';
import fracture from '../art/fracture.wav?inline';

const clips = { command, clang, breach, victory, retreat, swish, impact, parry, fracture };
const voices = new Map<keyof typeof clips, HTMLAudioElement>();
export let muted = false;

export function signal(key: keyof typeof clips) {
  if (muted) return;
  let voice = voices.get(key);
  if (!voice) {
    voice = new Audio(clips[key]);
    voice.volume = key === 'clang' ? .18 : .32;
    voices.set(key,voice);
  }
  voice.currentTime = 0;
  void voice.play().catch(()=>{ /* Playback may require a browser gesture. */ });
}

export function toggleSound() {
  muted = !muted;
  if (muted) for(const voice of voices.values()) voice.pause();
  else signal('command');
}
