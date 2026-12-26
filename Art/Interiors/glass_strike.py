"""Print a 3.48 s stereo encounter cue. Run from the project root (NumPy, SciPy)."""
from pathlib import Path
import numpy as np
from scipy import signal
from scipy.io import wavfile

base = Path('Assets/EchoSound/Audio')
rate = 44100
rng = np.random.default_rng(133)
clock = np.arange(round(rate*3.48))/rate
t = clock-.15
n = len(t)
mix = np.zeros((n, 2))


def band(a, low, high):
    return signal.sosfilt(signal.butter(3, [low, high], btype='bandpass', fs=rate, output='sos'),a)


def rms(a):
    return np.sqrt(np.mean(a*a))


def noise(lo, hi):
    raw = band(rng.normal(size=n),lo,hi)
    return raw/rms(raw)


def phase(f):
    return 2*np.pi*np.cumsum(f)/rate


def env(at, rise, decay):
    u = np.maximum(0,t-at)
    return -np.expm1(-u/rise)*np.exp(-u/decay)


def add(layer, pan=0.):
    mix[:,0] += layer*np.sqrt(1-pan)
    mix[:,1] += layer*np.sqrt(1+pan)


def foley(name, delay, pitch, volume, pan, lo, hi, decay):
    hz, a = wavfile.read(base/(name+'.wav'))
    a = a.astype(float)
    if a.ndim > 1:
        a = a.mean(axis=1)
    a = a[np.argmax(np.abs(a)>.05*np.max(np.abs(a))):]
    b = np.interp((t-delay)*pitch*hz,np.arange(len(a)),a,left=0,right=0)
    b = band(b,lo,hi)
    add(b*env(delay,.001,decay)*volume/np.max(np.abs(b)),pan)


# No warning pings. A short pressure displacement peaks with the glass impact.
z = np.maximum(t,0)
add(.021*noise(80,740)*np.exp(-((t+.018)/.023)**2))
add(env(0,.0012,.237)*(.66*np.sin(phase(39+126*np.exp(-25*z)))+.209*noise(46,125)))
add(.29*noise(158,1520)*env(.001,.0006,.040))
add(.16*noise(1460,7910)*env(-.003,.00025,.011))
foley('RoomChallenges/Ballast crash',.004,1.31,.31,-.17,100,4870,.326)
foley('Creatures/Slime_DropSlam',.02,.68,.44,.28,60,1590,.71)
foley('Creatures/TeethAndCrunch',.084,.78,.35,.19,210,6120,.36)
foley('Creatures/Slime_WetSnap',.302,.78,.394,-.46,182,5110,.36)
foley('Creatures/TeethAndTear',.348,.67,.374,.47,95,4320,.58)
foley('Creatures/Slime_RipForward',.855,.51,.21,-.37,180,2540,.6)
# Stress propagates into the side panels as short, inharmonic fractures.
for k,delay in enumerate([0,.007,.018,.036,.079,.13,.255,.32,.346,.75,1.29,1.69]):
    f = rng.uniform(830,2150)
    crack = .54*noise(780,8040)+np.sin(phase(f+53*noise(18,37)))
    crack += .51*np.sin(phase(f*1.73+83*noise(16,54)))
    add(.107*crack*env(delay,.00024,rng.uniform(.012,.049))/(1+k*.22),rng.uniform(-.88,.88))
# Irregular paired vocal folds excite several broad resonances. The second
# constriction arrives when the jaws snap shut and the skull rolls sideways.
for j,(pan,base_hz) in enumerate([(-.31,73),(.32,113)]):
    glide = np.interp(t,[0,.037,.139,.256,.337,.49,.59,.78,1.07,1.5],
                     [1.73,2.4,1.36,.71,1.8,1.33,1.46,.83,.44,.23])
    f = base_hz*glide*(1+.118*noise(4,27)+.063*noise(32,94))
    p = phase(f)
    air = noise(112,5960)
    mod = .63*np.sin(p*.493)+.31*noise(71,113)
    breath = np.tanh(2.4*(np.sin(p+mod)+np.sin(.513*p)*.42+.139*air))
    cords = band(breath,165,475)+.81*band(breath,655,914)+.625*band(breath,1190,1710)
    rasp = band(air,420,2900)*(.24+.54*np.maximum(0,np.cos(p)))
    scream = np.tanh(2.39*cords+.52*rasp)
    phrase = env(-.018+.006*j,.013,.21)+.793*env(.294,.046,.262)+.31*env(.69,.111,.276)
    add(.408*scream*phrase*(1+.23*noise(4,23)),pan)
# A second smaller air sac is forced open by the bite. The two sides
# of the syrinx drift apart under pressure, then fall rapidly out of register.
for j,pan in enumerate((-.24,.34)):
    f = np.interp(t,[0,.034,.088,.156,.232,.311,.416,.617,.906,1.18],
                  [237,371,591,524,465,374,507,392,214,119])
    f *= (1+j*.0701)*(1+.036*noise(13,62)+.025*noise(31,170)+.031*np.sin(91*t+j))
    u = phase(f)
    gate = .28+.72*(np.sin(phase(.28*f))*.5+.5)
    grit = np.sin(u + 1.94*np.sin(.516*u)+.33*noise(140,321))
    reed = band(grit+.49*np.sin(u*1.516)+.286*noise(375,3640),354,2660)
    cry = np.tanh(.94*reed+band(reed,830,1394)*1.46)
    note = env(-.018,.027,.378)+.74*env(.251,.058,.259)+.29*env(.541,.12,.194)
    add(.512*cry*note*(.37+.63*gate),pan)
# Water rushing back into the cavity and short, decorrelated steel room reflections.
add(.137*env(.73,.18,.61)*noise(41,271))
for channel in range(2):
    imp = rng.normal(size=round(.98*rate))
    times = np.arange(len(imp))/rate
    imp *= np.exp(-times*6.8)*(times>.032)
    imp /= np.linalg.norm(imp)
    for lag,gain in [(.028,.193),(.072,.116),(.109,.092),(.187,.065)]:
        imp[round(rate*lag*(1+.085*channel))] += gain
    mix[:,channel] += .28*band(signal.fftconvolve(mix[:,channel],imp)[:n],71,4210)
    mix[:,channel] = band(mix[:,channel],31,10900)
mix = np.tanh(mix*1.07)*np.clip((3.47-clock)*4,0,1)[:,None]
mix *= .842 / np.max(np.abs(mix))
print('peak',abs(mix).max(),'impact RMS',rms(mix[(t>=0)&(t<.27)]),'tail RMS',rms(mix[t>1.5]))
wavfile.write(base/'Glass Strike.wav',rate,(mix*32767).astype('<i2'))
