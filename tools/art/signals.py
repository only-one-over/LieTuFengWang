"""Original mono battlefield signals. Run with any standard Python 3."""
from array import array
from math import exp, pi, sin
from pathlib import Path
from random import Random
import wave

folder = Path(__file__).resolve().parents[2] / 'src' / 'art'
rng=Random(802)
rate=22050

def drum(t, f):
    sweep=f*t+.9*(1-exp(-t*38))
    return (.64*sin(2*pi*sweep)+.24*sin(2*pi*sweep*1.57))*exp(-t*9)+rng.uniform(-.25,.25)*exp(-t*84)

def chime(t, f):
    return (.45*sin(2*pi*f*t)+.2*sin(2*pi*f*2.72*t)+.11*sin(2*pi*f*4.1*t))*exp(-t*5.4)

def horn(t, f):
    a=2*pi*(f*t-.17*(1-exp(-t*39))+.005*sin(t*29))
    return (.42*sin(a)+.21*sin(2*a)+.115*sin(3*a)+.055*sin(4*a))*min(1,t*22)*exp(-t*3)

def write(name, events):
    length=int(rate*(events[-1][0]+1.35))
    track=[0.]*length
    for start,fn,pitch in events:
        offset=int(rate*start)
        for i in range(length-offset):
            track[i+offset]+=fn(i/rate,pitch)
    with wave.open(str(folder/(name+'.wav')),'wb') as out:
        out.setparams((1,2,rate,length,'NONE','not compressed'))
        out.writeframes(array('h',(int(max(-1,min(1,v*.72))*32000) for v in track)).tobytes())

write('command',[(0,drum,95),(.145,drum,80)])
write('clang',[(0,chime,660),(0,drum,159)])
write('breach',[(0,drum,72),(.21,drum,88),(.39,drum,67),(.42,horn,196),(.77,horn,294)])
write('victory',[(0,drum,85),(.015,horn,196),(.27,horn,247),(.49,horn,294),(.74,drum,84),(.77,horn,392)])
write('return',[(0,horn,220),(.28,horn,165),(.54,drum,72)])

def air(t, f):
    pulse=max(0,1-abs(t-.087)/.087)**2
    return pulse*(.24*sin(2*pi*t*(f-t*480))+.43*rng.uniform(-1,1))

def thud(t, f):
    return drum(t,f)*.89+.32*rng.uniform(-1,1)*exp(-t*32)

write('swish',[(0,air,197)])
write('impact',[(0,thud,103),(.018,thud,61)])
write('parry',[(0,thud,170),(0,chime,896),(.05,chime,1344)])
write('fracture',[(0,thud,121),(.037,thud,82),(.091,thud,49)])

def tap(t,f):
    return (.68*sin(2*pi*f*t)+.4*rng.uniform(-1,1))*exp(-t*49)

def wind(t,f):
    return .33*rng.uniform(-1,1)*(.7+.3*sin(2*pi*t/1.35))

write('cloth',[(0,thud,73),(.025,tap,155)])
write('hide',[(0,drum,92),(.019,tap,246)])
write('plates',[(0,tap,312),(.021,chime,571),(.06,tap,760)])
write('armor',[(0,drum,89),(.007,chime,322),(.034,chime,458)])
write('shield',[(0,thud,131),(.009,tap,366),(.042,tap,195)])
write('iron',[(0,drum,107),(0,chime,725),(.02,chime,463)])
write('wind',[(0,wind,0)])
for surface,f in [('grass',68),('earth',112),('stone',307),('planks',182),('water',47)]:
    write(surface,[(0,tap,f),(.027,tap,f*.72)]+([(.038,air,170)] if surface=='water' else []))
