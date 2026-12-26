"""Rebuild both creatures in DryDock.blend. Run in Blender 4.5 in
background mode with -- <staging-directory>. The original kit stays untouched.
Coordinates below are metres, Y up, Z forward towards the observation window.
"""

from math import cos, sin, pi, tau, exp, sqrt
from pathlib import Path
import random
import sys
import bpy
from mathutils import Vector as V, noise
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
out = Path(sys.argv[sys.argv.index('--') + 1]).resolve()
if out == HERE or not out.is_dir():
    raise ValueError('Pass a separate staging directory after --')
bpy.ops.wm.open_mainfile(filepath=str(HERE / 'DryDock.blend'))
kit = bpy.data.collections['Dry Dock']
actor = kit.objects['Watcher']
rand = random.Random(12723).uniform
noise.seed_set(121)
verts, faces, params, pigments, slots = [], [], [], [], []
SKIN, RIDGE, VENTRAL, HOOK, EYE, WEB = range(6)
palette = ['243837', '35504c', '614d44', '817563', 'ff6f1e', '182627']


def clamp(x):
    return min(1., max(0., x))


def smooth(x):
    x = clamp(x)
    return x*x*(3-2*x)


def at(points, t):
    x = clamp(t)*(len(points)-1)
    i = min(int(x), len(points)-2)
    a, b = points[max(0, i-1)], points[i]
    c, d = points[i+1], points[min(i+2, len(points)-1)]
    f = x-i
    return b+.5*f*((c-a)+f*((2*a-5*b+4*c-d)+f*(3*(b-c)+d-a)))


def grid(rows, material, tag=0, caps=True, loop=True):
    # One motion coordinate per ring. All discs attached to a tentacle
    # inherit its coordinates, including the phase, along their entire rim.
    h, w = len(rows), len(rows[0])
    start = len(verts)
    for i, row in enumerate(rows):
        for p in row:
            verts.append(p)
            params.append((tag, i/(h-1)) if not isinstance(tag, tuple) else tag)
            pigments.append(material)
    for i in range(h-1):
        for j in range(w if loop else w-1):
            a = start+i*w+j
            b = start+i*w+(j+1)%w
            faces.append((a, b, b+w, a+w))
            slots.append(material)
    if caps:
        faces.extend([tuple(start+i for i in reversed(range(w))),
                      tuple(start+(h-1)*w+i for i in range(w))])
        slots.extend([material]*2)


def tube(points, radii, material=SKIN, rings=30, sides=12, bark=.04, tag=0, cups=False):
    path = list(map(V, points))
    rows = []
    u = None
    for i in range(rings+1):
        t = i/rings
        p = at(path, t)
        tangent = (at(path, t+.001)-at(path, t-.001)).normalized()
        if u is None:
            u = V((.36 if p.x < 0 else -.36, .12, 1))
            if abs(u.normalized().dot(tangent)) > .96:
                u = tangent.orthogonal()
        v = tangent.cross(u).normalized()
        u = v.cross(tangent).normalized()
        radius = max(.005, at(radii, t))
        row = []
        for j in range(sides):
            a = tau*j/sides
            d = u*cos(a)+v*sin(a)
            q = p+radius*d
            channels = .49*cos(8*a+1.93*sin(t*5))+.26*sin(15*a-8*t)
            crease = sin(161*t+1.93*sin(3*a+t*7))
            r = radius*(1+bark*(channels+.39*crease+noise.noise(q*3.4)+.47*noise.noise(q*7.9)))
            row.append(p+d*r)
        rows.append(row)
        if cups and i%3 == 2 and .16 < t < .74:
            for side in (-1, 1):
                a = .36*side+2.18+.91*sin(t*6.1+tag*1.89)
                n = u*cos(a)+v*sin(a)
                w = tangent.cross(n).normalized()
                s = radius*.228
                seat = p+radius*n*.94+tangent*s*side*.42
                ringset = []
                for r, height in [(1.26,-.36), (1.01,.26), (.88,.48), (.56,.41), (.35,.02)]:
                    ringset.append([seat+s*(height*n+r*(w*cos(k*tau/10)+tangent*sin(k*tau/10))) for k in range(10)])
                grid(ringset, VENTRAL, (tag,t), False)
    grid(rows, material, tag)


# A single swept-back mantle. The keel and eyelid folds rise from the same
# continuous surface, with recessed sockets on the sides of the rostrum.
sections = [
    (-2.32,.08,.51,.25),(-1.98,1.33,.88,1.56),(-1.21,1.97,.45,2.38),
    (-.48,2.21,.06,2.59),(.07,2.34,-.03,2.55),(.78,2.54,-.22,2.96),
    (1.51,2.53,-.54,3.04),(2.32,2.39,-1.08,3.15),(3.13,1.95,-1.81,2.75),
    (3.77,1.31,-2.61,2.14),(4.17,.71,-3.47,1.48),(4.32,.03,-4.21,.06)]
sections = list(map(V, sections))


def mantle(a, t):
    y, width, spine, depth = at(sections,t)
    x = width*sin(a)
    z = spine+depth*cos(a)
    line = abs(x)-1.05
    lid = y-.34*line
    front = smooth(cos(a)*1.6)
    socket = exp(-3.16*line**2-5.8*lid**2)
    brow = exp(-1.7*line**2-8.3*(lid-.48)**2)
    z += front*(.32*exp(-5*x*x-.38*y*y)-.54*socket+.367*brow)
    p = V((x,y,z))
    flow = a+.082*sin(6.7*t+.4*cos(6*a))+.026*cos(11*a+6*t)
    ridges = (abs(sin(9*flow))**.45-.64)+.16*cos(41*flow+3*t)
    relief = .126*ridges+.167*noise.fractal(p*1.81,.73,2,4)+.066*noise.noise(p*7)
    p += V((sin(a), .15, cos(a)))*relief*sin(pi*t)**.54*(1-socket)
    return p


# The angular and vertical directions are in right-handed order here.
grid([[mantle(i*tau/144,j/98) for i in range(144)] for j in range(99)], SKIN)
for side in [-1,1]:
    def pair(points, rs, *args, **kwargs):
        tube([(side*x,y,z) for x,y,z in points],rs,*args,**kwargs)

    # Narrow reflective cornea inside a heavy, oblique ridge. No whites.
    def orbit(u,v,d):
        return V((side*(1.218+u), .51+v+.21*u, 2.934+d-.454*u-.23*u*u))

    eye = []
    for j in range(31):
        u = j/15-1
        radius = max(.008,1-u*u)**.73
        eye.append([orbit(.342*u, .151*radius*cos(a*tau/20),
                          .133*radius*sin(a*tau/20)) for a in range(20)])
    grid(eye if side==1 else eye[::-1], EYE, 1)
    for k in range(3):
        for upper in [-1,1]:
            path = []
            for j in range(9):
                f = j/4-1
                path.append(orbit(f*(.336+.113*k),
                                  upper*((.179+.137*k)*(1-.697*f*f)+.018*k),
                                  -.026-.06*k-.243*f*f+.037*sin(15*f+k*2)))
            tube(path,[.02,.089,.092,.073,.018] if upper < 0 else [.047,.105,.113,.1,.041],
                 RIDGE if k==1 else SKIN,33,10,.066)
    pair([(.09,.27,2.751),(.62,.751,2.92),(1.2,.872,2.832),(1.82,1.18,2.34),
          (2.37,1.23,1.26),(2.64,1.67,.13),(2.63,2.25,-1.72),(2.04,2.92,-3.65)],
         [.031,.137,.161,.141,.231,.13,.118,.007], SKIN,62,13,.224)
    for j in range(5):
        d = j/5
        pair([(.37+d*.41,.16-d*.61,2.35),(.77+d*.34,-.41-d*.59,2.38-.49*d),
              (1.49,-.41-d*.76,2.042),(2.04,-.11-d*.81,1.65),(2.37,.17-d*.65,.82),
              (2.61,.39-d*.83,-.21),(2.71,1.26-d*1.91,-2.68)],
             [.023,.085,.118,.112,.155,.088,.009], RIDGE if j%3==0 else SKIN,36,9,.24)
    # Long broken flutes following the receding crest, eroded asymmetrically.
    for j in range(10):
        angle = .089+j*.152+rand(-.071,.054)
        run = [mantle(side*(angle+.18*sin(t*5.2+angle*3)), .449+.489*t)
               for t in (k/14 for k in range(15))]
        mass = rand(.022,.071)
        tube(run,[.012,mass*.61,mass,mass*.82,.006],SKIN,41,7,.28)
    # Calcified scars break up the brow and weathered upper mantle.
    for j in range(92):
        a = side*rand(.12,1.36)
        t = rand(.438,.757)
        root = mantle(a,t)
        size = rand(.021,.11)*(.84+.27*sin(a*12))
        outward = V((sin(a),.73,cos(a))).normalized()
        tail = V((side*.83,1.52,-.72))
        tube([root-outward*size, root+outward*size*.46, root+(outward+tail)*size],
             [size*.69,size,.006],RIDGE,5,7,.139)
    for j in range(8):
        f=j/8
        pair([(1.71,1.24-2*f,.9),(2.27,1.56-2.29*f,-.11),
              (2.52,1.84-2.21*f,-1.53),(2.31+rand(0,.37),2.71-2.85*f,-3.63),
              (2.09,3.27-3*f,-rand(4.1,5.51))],
             [.11,.24,.192,.076,.006],SKIN,29,9,.109)

# Thick roots cradling the muzzle, with individual arcs and tightening coils.
# The two longest arms describe different shapes in silhouette.
arms = [
    [(-.16,.68,2.55),(-.32,-.69,2.89),(-.36,-2.16,3.8),(.01,-3.39,4.38),
     (.99,-4.12,4.49),(1.72,-5.43,4.68),(1.04,-6.59,4.27),(-.18,-6.39,4.1),
     (-.39,-5.52,4.32),(.11,-5.33,4.67),(.31,-5.59,4.73)],
    [(.24,.52,2.575),(.39,-.64,2.93),(.58,-1.92,3.55),(1.37,-2.98,3.46),
     (2.84,-3.62,3.67),(3.37,-4.94,3.69),(2.93,-6.15,3.23),(2.29,-6.81,3.72),
     (2.64,-7.41,4.39),(3.32,-7.02,4.71)],
    [(-.63,-.43,2.18),(-1.07,-1.23,2.57),(-1.44,-2.48,3.03),(-1.39,-3.85,3.42),
     (-2.03,-4.94,3.96),(-3.48,-5.36,4.4),(-4.33,-6.43,4.1),(-3.84,-7.81,3.71),
     (-2.53,-8.13,3.16),(-1.96,-7.02,3.52),(-2.39,-6.59,3.67)],
    [(.73,-.51,2.12),(1.16,-1.19,2.51),(1.81,-2.16,2.88),(3.69,-2.31,3.21),
     (4.72,-1.56,3.49),(5.38,-.47,3.17),(6.37,-.39,2.81),(6.91,-1.14,2.87),
     (6.51,-1.58,3.38),(6.21,-1.32,3.53)],
    [(-1.25,-.53,1.93),(-1.82,-1.29,2.24),(-2.94,-2.13,2.75),(-4.27,-1.91,3.05),
     (-5.06,-.66,3.36),(-5.96,.07,2.87),(-6.84,-.36,2.4),(-6.72,-1.12,2.53)],
    [(1.48,-.64,1.79),(2.11,-1.19,2.01),(2.97,-1.43,1.89),(3.94,-.98,2.16),
     (3.99,.23,2.53),(3.55,.97,2.94),(3.85,1.45,3.06),(4.33,1.29,3.23)],
    [(-1.81,-.37,1.55),(-2.25,-.83,1.67),(-3.37,-.71,1.95),(-3.54,.18,2.18),
     (-3.15,1.34,2.06),(-3.58,2.15,1.72),(-4.24,2.32,1.69)],
    [(-.38,-1.06,1.66),(-.51,-2.33,2.48),(-.19,-3.47,2.84),(-.6,-4.81,2.36),
     (-1.52,-6.67,2.62),(-1.15,-7.49,2.93),(.29,-8.21,3.16),(.54,-9.41,3.17),(.11,-9.97,3.86)],
    [(.93,-1.29,1.31),(1.37,-2.35,1.42),(2.23,-3.67,1.87),(3.77,-4.13,1.6),
     (5.16,-3.76,1.15),(6.19,-4.62,.92),(6.08,-5.57,1.53),(5.31,-5.77,1.68)],
    [(-1.3,-1.27,1.46),(-1.9,-2.58,1.52),(-3.15,-3.17,1.86),(-4.71,-2.96,2.1),
     (-5.86,-3.63,2.28),(-6.04,-4.77,1.71),(-5.66,-5.55,1.45),(-5.91,-6.03,1.34)]]
for j,curve in enumerate(arms):
    # Keep the central gape clear. Two roots tuck in underneath the lower jaw.
    s = -1 if j in (0,2,4,6,7,9) else 1
    curve = [(s*(abs(x)+(.37 if j in (2,3,7,8) else .08)),y,z) for x,y,z in curve]
    curve = [(s*max(abs(x), (1.69+.22*(j%3))*(1-smooth((-y-3.13)/2.38))),
              y, z*.719+.209) for x,y,z in curve]
    curve[0] = (s*(1.31+.077*j),-.36-.156*j,1.41)
    if 3 <= j <= 6:
        # The outer arms trail underneath the cheeks before the tips curl up.
        curve = [(x*(1-.179*smooth(k/4)),y-(3.5 if j<5 else 2.71)*smooth(k/5),z-.61*smooth(k/5))
                 for k,(x,y,z) in enumerate(curve)]
    r = [.499,.484,.416,.398,.483,.444,.338,.406,.351,.32][j]
    tube(curve,[r*.42,r,r*.91,r*.75,r*.577,r*.42,r*.272,r*.143,.009],
         SKIN,100,21,.092,tag=2+j,cups=j in (0,1,2,3,4,9))
    if j in (3,4,8):
        path = [V(p) for p in curve]
        offset = V((rand(-.4,.4),rand(-.4,.5),-.76))
        strand = [p+offset+V((sin(i*1.35+j),cos(i*1.56),sin(i)))*(.23+.09*i)
                  for i,p in enumerate(path[:7])]
        tube(strand,[.15,.167,.112,.081,.05,.007],RIDGE,43,9,.044,tag=12+j)

# A recessed muscular throat. Jaw, gums and hooks share the same hinge
# deformation in the material. Broken recurved needles grow in staggered ranks.
def rim(a):
    s, c = sin(a), cos(a)
    w = 1.19+.106*s+.168*sin(3*a+.206)+.065*sin(9*a+.06)
    return V((w*c+.177*s, -1.97+1.419*s+.153*cos(2*a)+.069*sin(7*a),
              3.03-.31*c*c+.19*sin(a-.66)+.121*sin(6*a)))


def wall(a,t):
    p = rim(a)
    q = V((.12,-1.47,2.67))
    v = p.lerp(q,t)
    v.z += .14*sin(16*pi*t+sin(7*a))*(1-t)
    return v


grid([[wall(i*tau/128,j/32) for i in range(128)] for j in range(33)],WEB,21,False)
for j in range(6):
    band = []
    for i in range(81):
        a = i*tau/80
        p = rim(a)
        p.z += .21-.119*j
        p.x += cos(a)*(.091*j+.036*sin(24*a))
        p.y += sin(a)*(.054*j+.063*sin(12*a))
        band.append(p)
    tube(band,[.136+.031*j]*2,VENTRAL if j<3 else RIDGE,160,11,.263,tag=22 if j<3 else 0)
for j, count in enumerate([52,43,45]):
    for i in range(count):
        a = tau*(i+rand(-.19,.17))/count
        if j==0 and i in (0,9,10,17,29,44):
            continue
        p = rim(a)
        p.z += .182-.19*j
        d = V((-cos(a),-sin(a),0))
        p += d*(j*.113-.027)
        size = rand(.253,.782)*(1.07-.203*j)
        if sin(a)>.28 or sin(a)<-.51:
            size *= 1.234
        skew = V((rand(-.143,.143),rand(-.084,.084),0))
        tip = p+d*size+skew
        tip.z += rand(-.077,.15)
        tube([p-.118*d, p+.085*d+V((0,0,.137)), p.lerp(tip,.51)+V((0,0,.19)),
              tip], [rand(.045,.109),.061,.031,.003],HOOK,10,7,.097,tag=23)
for j in range(21):
    a = rand(.21,pi-.21)
    p = rim(a)
    p.z += .071
    length = rand(.27,1.71)
    tube([p,p+V((.042,-.37*length,.23)),p+V((.12,-length,.14))],
         [.031,.018,.006],VENTRAL,11,6,.086,tag=24)
for s in [-1,1]:
    for j in range(9):
        x = s*(1.56+.083*j)
        tube([(x,.07,1.59),(x,-.75,2.47-j*.106),(x+s*.21,-2.14,2.31-j*.111),
              (s*1.16,-3.28,2.63-j*.147),(s*.03,-3.63+.061*j,2.48-j*.29)],
             [.153,.37,.31,.217,.142],SKIN,32,12,.184,tag=0)

# Hunched swimming posture. Forearms are drawn forward as the chest rises.
tube([(0,-17.3,-10),(0,-14.31,-8),(0,-11,-6.27),(0,-8,-5.51),(0,-5.1,-4.89),
      (0,-2.74,-3.91),(0,-1.18,-2.7),(0,.75,-2.1)],
     [.18,2.94,3.16,4.03,4.81,4.67,3.74,2.46],SKIN,66,34,.078)
for side in [-1,1]:
    def pair(points, rs, *args, **kwargs):
        tube([(side*x,y,z) for x,y,z in points],rs,*args,**kwargs)
    pair([(.82,.19,-2.8),(3.77,-.32,-3.96),(6.52,-1.56,-4.17),(8.44,-3.56,-3.83),
          (10,-5.66,-2.8),(10.82,-7.98,-1.91),(10.64,-9.07,-.15),(9.46,-10.78,1.62),
          (8.64,-11.75,2.48),(8.07,-12.56,2.74)],
         [2.77,2.34,2.57,2.23,1.84,1.33,1.83,1.32,.89,1.1],SKIN,78,26,.093)
    for k in range(6):
        f = k/5
        pair([(.27,-3.31-2.94*f,-.87),(2.41,-2.81-2.63*f,-.11-f*.32),
              (4.62,-2.03-1.66*f,-1.53),(6.68,-1.44-1.8*f,-1.92),
              (8.93,-3.34-1.88*f,-2.26+f*.79),(10.46,-6.63,-1.52)],
             [.21,.51,.73,.47,.296,.049],SKIN,42,12,.126)
        pair([(9.31,-4.67,-2.92),(11.3,-7.71,-1.3),(10.19+1.54*f,-9.54,1.53),
              (8.45+1.62*f,-11.11,2.43),(8.21,-12.42,3.26)],
             [.32,.58,.41,.207,.04],RIDGE,30,9,.092)
        # Hanging strips of marine growth.
        x = rand(5.3,9.78)
        pair([(x,-1.98,-3.39),(x+.46,-4.47,-3.86),(x+.18,-7.15,-4.09),
              (x-.75,-rand(8.15,12.6),-6.03)], [.213,.174,.091,.012],WEB,23,7,.21)
    # The palm is continuous with the ulna and opens like a rake. The first
    # digit opposes the other four. Raised extensors run to each knuckle.
    pair([(9.17,-10.54,1.31),(8.64,-11.6,2.4),(8.14,-12.49,2.98),
          (7.94,-13.21,3.29),(7.81,-13.73,3.34)],
         [.88,1.19,1.37,1.27,.41],SKIN,23,16,.059)
    for k in range(4):
        d = (k-1.5)*.81
        x = 7.7+1.54*d
        y = -15.36-.61*cos(d*1.98)+.38*side*d
        z = 3.91-.28*d*d+side*.41*d
        pair([(9.83+.76*d,-10.41,2.27),(8.64+.69*d,-11.62,3.38),
              (8.14+.7*d,-12.51,4.02-.21*d*d),(7.94+.9*d,-13.16,4.23-.23*d*d),
              (x,-14.14,z+.26),(x-.39,y,z+.49),(x-.81,y-.66,z-.48)],
             [.08,.216,.33,.447,.369,.31,.16],SKIN,33,12,.092)
        pair([(x-.46,y-.21,z+.28),(x-.81,y-.66,z-.48),(x-1.05,y-.47,z-1.48)],
             [.274,.19,.007],HOOK,15,9)
    pair([(8.28,-11.61,2.71),(7.12,-11.65,2.69),(6.13,-12.36,3.24),
          (5.33,-12.64,4.09),(5.09,-13.42,4.17)],
         [.82,.68,.513,.301,.172],SKIN,28,12,.077)
    pair([(5.19,-13.12,4.22),(5.04,-13.68,4.17),(5.36,-14.39,3.76)],
         [.204,.142,.006],HOOK,13,9)
    # Serrated vanes on the outer edge of the forearm.
    for i in range(6):
        f = i/6
        pair([(10.26-f,-8.51-2.37*f,.43+1.61*f),
              (11.93-1.14*f,-8.68-f*2.35,.03+1.56*f),
              (13.61-1.97*f,-7.83-3.31*f,-1.47+2.01*f),
              (14.2-2.41*f,-6.49-4.81*f,-3.07+3.26*f)],
             [.61,.48,.21,.01],SKIN,23,10,.103)
    for i in range(6):
        f=i/5
        pair([(.13,-6.84-f*5.87,-1.36-f*1.47),(1.54,-6.19-f*5.42,-.97-f*1.98),
              (3.61-1.01*f,-5.27-f*5.43,-1.87-f*1.31),(4.68-1.87*f,-4.68-f*5.93,-3.72)],
             [.067,.51-.16*f,.48,.132],SKIN,26,10,.102)
    # Wing fingers fan out from a raised wrist into scalloped membranes.
    def wing(t,v):
        elbow = V((7.64,8.94,-10.82))
        wrist = V((10.62,11.37,-13.5))
        lead = at([V((2.29,.94,-5.36)),elbow,wrist,V((17.29,9.95,-15.47)),
                   V((21.86,7.37,-15.46)),V((26.9,1.41,-13.81))],t)
        edge = at([V((3.57,-9.83,-7.79)),V((6.98,-13.15,-13.76)),
                   V((12.31,-14.28,-17.2)),V((18.65,-11.47,-17.41)),
                   V((23.42,-6.45,-17.4)),V((26.9,1.41,-13.81))],t)
        ripple=abs(sin(t*pi*5))**.61
        q = lead.lerp(edge,v)
        q.y += 4.12*v*v*ripple
        wear = noise.noise(V((t*42.1,side*3,v*.3)))
        q.y += v**6*(.87*wear+2.14*max(0,sin(117*t+side*2))**12)*ripple
        q.x += .193*wear*v*v
        q.z += (.22*sin(t*49+v*1.6)-1.77*ripple)*sin(pi*v)
        q.x *= side
        return q
    grid([[wing(k/190,j/30) for k in range(191)] for j in range(31)],WEB,0,False,False)
    pair([(1.63,-1.84,-3.29),(4.72,2.07,-6.8),(7.24,8.06,-10.51),
          (9.18,10.88,-12.34),(9.84,14.22,-12.84)],[1.37,1.26,.84,.69,.01],SKIN,43,14,.102)
    tube([wing(k/30,0) for k in range(31)],[1.32,1.19,.942,.58,.24,.011],SKIN,78,13,.157)
    for k in range(1,5):
        tube([wing(k/5,j/16) for j in range(17)],[.54,.41,.31,.16,.012],RIDGE,38,10,.149)
    for k in range(12):
        t = .092+.069*k
        q = wing(t,1)
        tube([q+V((0,.49,0)),q,q+V((.28*side,-.93,-.62)),
              q+V((.24*side,-1.36-.89*sin(k*1.33),-2.39))],
             [.11,.106,.064,.006],WEB,13,6,.22)
    # Trailing lower limbs.
    pair([(1.32,-11.24,-6.92),(2.84,-14.08,-7.92),(4.61,-17.61,-6.43+side*1.84),
          (4.68,-19.11,-9.68+side*1.41),(4.31,-21.76,-12.51),(4.23,-24.86,-13.04)],
         [2.26,2.84,2.19,1.98,1.62,.93],SKIN,37,18,.086)
    for k in [-1,0,1]:
        pair([(4.24,-24.03,-13.04),(4.23+k*.82,-25.11,-12.13),
              (4.26+k*1.26,-25.8,-9.39)],[.84,.706,.01],SKIN,16,9)


# A common displacement field ties the surface of interleaving folds together.
# Leave the wet eye rims in place so they always cover the edges of the cornea.
for k,q in enumerate(verts):
    if pigments[k] == EYE or params[k][0] >= 21:
        continue
    x,y,z = q
    a = abs(x)-1.218
    mask = smooth((sqrt(a*a+(y-.51-.21*a)**2)-.18)/.77)
    weight = (1-.7*params[k][1] if params[k][0] >= 2 else 1)
    if params[k][0] >= 2:
        mask *= .67
    d = noise.noise_vector(q*.71)*.167 + noise.noise_vector(q*2.7)*.053
    d += noise.noise_vector(q*6.5)*.021
    d.x += .173*sin(.923*y+z*.31)
    d.y += .126*sin(x*1.32-.33*z)
    q += mask*weight*d

# Bake soft cavity shadows before exporting. Store them in alpha to preserve
# the pigment swatches in the workbench viewport. Flip winding for Blender's Z up.
def bake(actor):
    mesh = bpy.data.meshes.new("Bathyal")
    mesh.from_pydata([(x,z,y) for x,y,z in verts],[],[f[::-1] for f in faces])
    mesh.update()
    mesh.polygons.foreach_set('use_smooth', [True]*len(faces))
    mesh.uv_layers.new(name="Finish")
    col = mesh.color_attributes.new(name="Pigment", type="BYTE_COLOR", domain="CORNER")
    tints = []
    for i,hexcode in enumerate(palette):
        tint = [int(hexcode[k:k+2],16)/255 for k in (0,2,4)]
        tints.append(tint)
        name = 'Bathyal • '+['Mantle','Striae','Sucker','Horn','Cornea','Patagium'][i]
        mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
        mat.diffuse_color = tuple(x**2.2 for x in tint)+(1.,)
        mesh.materials.append(mat)
    mesh.polygons.foreach_set('material_index',slots)
    tree = BVHTree.FromPolygons([v.co.copy() for v in mesh.vertices],
                                [tuple(f.vertices) for f in mesh.polygons])
    occlusions = []
    for vertex in mesh.vertices:
        n = vertex.normal
        u = n.orthogonal().normalized()
        v = n.cross(u)
        origin = vertex.co+.012*n
        occlusion = 0.
        for i in range(10):
            az = 2.4*i
            c = sqrt((i+.5)/10)
            d = n*c+(u*cos(az)+v*sin(az))*sqrt(1-c*c)
            hit = tree.ray_cast(origin,d,2.1)[3]
            if hit is not None:
                occlusion += 1-hit/2.1
        occlusions.append(max(.09,1-.112*occlusion))
    uv = mesh.uv_layers['Finish']
    for loop in mesh.loops:
        k = loop.vertex_index
        col.data[loop.index].color_srgb = (*tints[pigments[k]], occlusions[k])
        uv.data[loop.index].uv = params[k]
    old = actor.data
    actor.data = mesh
    if old.users == 0:
        bpy.data.meshes.remove(old)
    mesh.name = actor.name
    print(actor.name, len(mesh.vertices), 'vertices,', len(mesh.loop_triangles), 'triangles')


bake(actor)

# The slow, distant swimmer is built around the centre of its visible eye.
# The lateral line follows the entire flank, including the tail's flexible tip.
verts.clear()
faces.clear()
params.clear()
pigments.clear()
slots.clear()
rand = random.Random(351).uniform
spine = list(map(V, [
    (-117, 5, .05, .05), (-102, 3, 2.6, 2.3), (-80, -1, 4.7, 4.8),
    (-61, 0, 7.7, 6), (-42, 3, 11.6, 10), (-26, 3, 15, 11.7),
    (-8, 1, 15.9, 12.21), (4, .4, 14.8, 12.1), (15, 0, 11.1, 9.9),
    (23, -1.7, 6.42, 7.1), (27, -2.31, .06, .06)]))


def flank(t, a):
    x, y, h, width = at(spine, t)
    h *= 1.37
    s = sin(a)
    z = -12.6+width*cos(a)
    p = V((x, y+h*s, z))
    wrinkle = .41*noise.fractal(p*.21,.65,2,4)+.29*sin(29*a+5*t)
    p += V((0,s,cos(a)))*wrinkle*min(1,width)
    p.z -= smooth((1-(x/10)**2-(p.y/8.4)**2)*1.5)*3.2
    return p


grid([[flank(t/192,k*tau/84) for k in range(84)] for t in range(193)], SKIN)
# A domed cornea surrounded by overlapping, asymmetric sclerotic plates.
def socket(a, t):
    x = (8.36+t*2.35)*cos(a)
    y = (6.51+t*3.08)*sin(a)*(.79+.21*abs(sin(a)))+.069*x+.242*sin(3*a+.32)
    z = 2.84-.012*x*x+.91*sin(t*pi)-4.5*t*t
    p = V((x,y,z))
    return p + noise.noise_vector(p*.72)*(.14+.34*t)


grid([[socket(i*tau/136,j/18) for i in range(136)] for j in range(19)],RIDGE,0,False)
for j in range(6):
    run = [socket(i*tau/71,j*.167) for i in range(72)]
    tube(run,[.294+.086*j]*2,SKIN,143,10,.126)
for j in range(29):
    a = j*tau/29
    p = socket(a,.84)
    length = rand(2.4,6.47)
    run = [p, p+V((cos(a),sin(a),.25)), p+V((cos(a)*length-2,sin(a)*length,-1.7)),
           p+V((cos(a)*length*1.3-4,sin(a)*length*1.24,-4.13))]
    tube(run,[.04,.59,.63,.03],RIDGE,15,7,.21)
cornea = []
for j in range(40):
    r = .001+1.018*j/39
    row = []
    for k in range(128):
        p = socket(k*tau/128,0)
        row.append(V((p.x*r,p.y*r,2.53+2.72*(1-r*r)-.012*r*r*p.x*p.x)))
    cornea.append(row)
grid(cornea,EYE,1,False)
# Gill arches, a slit between the jaws, and long sensory barbels.
for j in range(9):
    x = -10.6-2.23*j
    tube([(x-11,14,-7),(x-4,9,-2.16),(x,4,-.14),(x+.7,-2,-.54),
          (x-2,-7,-2.23),(x-8,-10,-6.11)],[.06,.77,1.14,1.23,.67,.03],RIDGE,39,11,.138)
for j in range(3):
    tube([(4,-8.13-j,-3),(10,-6.58-j,-1.73),(15,-5.57-.65*j,-3.18),
          (23,-3.79-.71*j,-5.86),(26.53,-3.16-.62*j,-12.36)],
         [.22,.81,.59,.529,.09],SKIN if j!=1 else WEB,55,12,.085)
for j in range(21):
    dx = rand(2,20)
    end = rand(17,58)
    tube([(dx,-5,-6),(dx-5,-10,-4),(dx-13,-15,-1),(dx-20,-17+rand(-4,3),2),
          (dx-22-end,-16+rand(-6,4),rand(-6,6))],
         [rand(.25,.72),.38,.22,.11,.015],WEB,44,7,.18)
for j in range(28):
    t = .19+j*.021
    p = flank(t,pi*.49)
    h = rand(1.7,4.2)+10*exp(-((t-.433)/.052)**2)
    tube([p+V((0,-2,0)),p,p+V((-h*.52,h*.81,-1)),p+V((-h*1.84,h,1))],
         [2.26,1.82,.85,.047],SKIN,18,8,.164)
# Tattered pectoral fin and flukes.
for start, bend, tip, reach in [
        ((-19,-4,-1),(-34,-8,8),(-71,-34,19),21),
        ((-85,1,-11),(-106,17,-8),(-134,28,-15),12),
        ((-85,1,-11),(-109,-14,-8),(-132,-21,-7),12)]:
    path = list(map(V,(start,bend,tip)))
    def vane(t,u):
        p = at(path,t)
        w = u*(sin(t*pi)**.66)*reach
        return p+V((-w,(.37*u-.11)*w,.113*w*cos(28*t)+.079*w*sin(15*u)))
    grid([[vane(i/70,j/13) for i in range(71)] for j in range(14)],WEB,0,False,False)
    tube([vane(i/12,0) for i in range(13)],[2.5,1.99,.74,.03],SKIN,46,12,.09)
    for j in range(9):
        tube([vane(.119+j*.092,i/7) for i in range(8)],[.46,.286,.018],RIDGE,14,7,.084)
drifter = kit.objects.get('Drifter')
if not drifter:
    drifter = bpy.data.objects.new('Drifter',bpy.data.meshes.new('Drifter'))
    kit.objects.link(drifter)
drifter.location = (58,92,19)
bake(drifter)

bpy.context.view_layer.objects.active = actor
actor.select_set(True)
for area in bpy.context.screen.areas:
    if area.type == 'VIEW_3D':
        space = area.spaces.active
        space.overlay.show_overlays = False
        space.shading.type = 'SOLID'
        space.shading.color_type = 'VERTEX'
        space.shading.show_cavity = True
        space.shading.cavity_type = 'BOTH'
        space.region_3d.view_location = actor.location+V((0,0,-2.16))
        space.region_3d.view_distance = 23.8
        space.region_3d.view_rotation = V((-.35,-1,.085)).to_track_quat('-Z','Y')
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=str(out/'DryDock.blend'),compress=True)
