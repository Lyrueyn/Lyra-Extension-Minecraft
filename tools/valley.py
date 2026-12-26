"""Paint the Valley launcher banner offline. Run with Python, Pillow and NumPy."""
import math
from pathlib import Path
import random

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H, S = 1920, 650, 2
rng = random.Random(8041)
rand, pick, uniform = rng.random, rng.choice, rng.uniform
noise = np.random.default_rng(954)
y, x = np.mgrid[0:H, 0:W].astype('f')


def smooth(t):
    t = np.clip(t, 0, 1)
    return t*t*(3-2*t)


def glow(cx, cy, rx, ry):
    return np.exp(-((x-cx)/rx)**2-((y-cy)/ry)**2)


def field(w, h):
    im = Image.fromarray(noise.normal(size=(h,w)).astype('f'))
    return np.asarray(im.resize((W,H), Image.Resampling.BICUBIC))


def tint(a, c):
    return a[..., None] * np.array(c, dtype='f')


def raster(rgb):
    return Image.fromarray(np.uint8(np.clip(rgb, 0, 255)))


# Atmospheric scattering and folded bands of high-altitude light.
sky = tint(np.ones_like(x), (8,13,44)) + tint(smooth(y/490), (26,55,120))
sky += tint(glow(1370,380,520,260), (32,115,82))
sky += tint(glow(1850,350,330,210), (74,43,47))
sky += tint(glow(890,205,390,185), (19,21,65))
sky += tint(field(9,5)*4+field(38,18)*1.5+field(120,50)*.6, (.3,.6,1))
for i in range(3):
    u = x + y*(.45-.00048*x) + 35*i
    edge = 148+68*np.sin(u/165+1.6)+35*np.sin(u/81+2.6)+.14*(1200-u)
    d = edge - y - 53*i + 24*np.cos(u/96+i*1.7)
    rays = np.interp(u, np.arange(-500,2501,3), noise.uniform(.55,1,1001))
    rays *= np.interp(u, np.arange(-500,2501,19), noise.uniform(.5,1.1,158))
    veil = np.exp(-np.abs(d)/(80-i*10))*smooth((d+26)/45)
    band = np.exp(-(d/12)**2)*.19 + np.exp(-(d/36)**2)*.36
    light = (veil*(.5+rays*.85)+band)*smooth((x-650)/440)
    light *= (.72+.27*np.sin(u/55+i*.6)) * [1,.62,.34][i]
    sky += tint(light, [(0,111,85),(2,69,105),(48,24,80)][i])
mx,my = 1200,154
sky += tint(glow(mx,my,150,150), (24,55,61)) + tint(glow(mx,my,66,66), (75,68,66))
canvas = raster(sky).resize((W*S,H*S), Image.Resampling.BICUBIC)
pen = ImageDraw.Draw(canvas, 'RGBA')


def col(c, k=1, add=(0,0,0)):
    return tuple(max(0,min(255,round(a*k+b))) for a,b in zip(c,add))


def poly(points, c):
    pen.polygon([(round(a*S),round(b*S)) for a,b in points], c)


def line(points, c, w=1):
    pen.line([(round(a*S),round(b*S)) for a,b in points], c, max(1,round(w*S)))


def rect(a,b,w,h,c):
    pen.rectangle((round(a*S),round(b*S),round((a+w)*S),round((b+h)*S)), c)


def disk(a,b,r,c):
    pen.ellipse(((a-r)*S,(b-r)*S,(a+r)*S,(b+r)*S), c)


def star(a,b,r,c):
    for dx,dy in [(r,0),(0,1.4*r)]:
        line([(a-dx,b-dy),(a+dx,b+dy)], c, .7)
    disk(a,b,r*.26,c)


for _ in range(1620):
    a,b = rand()*W,rand()*385
    r = .26+rand()**7*1.2
    c = (198,249,255,int(uniform(65,235)))
    if rand() < .045:
        star(a,b,r*3.1,c)
    else:
        rect(a,b,r,r,c)
for a,b,length in [(986,180,156),(1053,185,76),(1640,97,96)]:
    for j in range(60):
        t = length*j/60
        line([(a+t,b-t*.52),(a+t+length/60,b-(t+length/60)*.52)],(210,255,255,int(240*(1-j/60)**2)),1.6-j*.021)
    star(a,b,3,(255,255,255))

# A round moon with softly stepped, low-contrast basalt plains.
disk(mx,my,51,(198,255,249))
disk(mx-2,my-2,48,(236,255,245))
for a,b,r in [(13,-19,20),(25,1,14),(-17,21,9),(-26,-6,8),(9,29,6)]:
    for _ in range(23):
        dx,dy = round((a+uniform(-r,r))/4)*4,round((b+uniform(-r,r))/4)*4
        if dx*dx+dy*dy<43**2 and (dx-a)**2+(dy-b)**2<r*r:
            rect(mx+dx,my+dy,7,5,(91,203,220,35))
for a,b,w in [(1170,189,90),(1242,202,79),(1764,232,133),(902,225,98),(1546,137,64)]:
    for _ in range(13):
        dx=uniform(-w,w)
        rect(a+dx,b+pick([-8,-4,0,4]),uniform(10,55),pick([1,2,4]),(177,247,255,35))


def fir(a,b,h,c):
    rect(a-h*.027,b-h*.65,h*.054,h*.65,c)
    for j in range(5):
        base=b-h*(.71-j*.15)
        r=h*(.065+j*.029)
        poly([(a-r,base),(a,base-h*(.29+j*.01)),(a+r,base)],c)


# Serrated distant peaks, split into light and shadow planes.
for row in range(3):
    xx = np.arange(0,W+9,4)
    ridge = np.zeros_like(xx,dtype=float)+480+row*42
    peaks = [(810,285,1.1),(1102,244,1.02),(1281,285,.96),(1670,295,1.25),(1815,201,1.13),(1910,259,1.1)]
    for a,b,slope in peaks:
        a += row*68
        b += row*68
        ridge = np.minimum(ridge,b+np.abs(xx-a)*slope)
    for stride,amp in [(50,14),(12,5),(4,3)]:
        anchors=np.arange(0,W+stride*2,stride)
        ridge+=np.interp(xx,anchors,noise.normal(size=len(anchors)))*amp
    base=[(45,99,157),(29,73,133),(19,49,101)][row]
    for j,(a,b) in enumerate(zip(xx,ridge)):
        value=.94+.15*np.sin(a/37)+.15*np.cos(a/20)
        rect(a,b,4,H-b,col(base,value,(2,11,16)))
        if row==0:
            depth = max(0,320-b+uniform(-20,12))
            rect(a,b,4,depth*.37,(110,206,227,100))
            if rand()<.4:
                poly([(a,b),(a+7,b+3),(a-22,b+depth)],(92,184,222,75))
        elif rand()<.92:
            fir(a,b+3,uniform(7,22)*row,col(base,.86))
    fog = Image.new('RGBA',canvas.size)
    fp = ImageDraw.Draw(fog)
    for j in range(105):
        b=(310+row*74+j*2)*S
        fp.line([(0,b),(W*S,b)],fill=(94,186,239,int(135*math.sin(math.pi*j/105)**2)),width=2*S)
    canvas.paste(fog,(0,0),fog)
for _ in range(480):
    a,b=uniform(380,2000),uniform(375,650)
    rect(a,b,uniform(6,140),uniform(1,6),(137,212,255,rng.randint(3,19)))

# Orthographic voxel scenery. The three visible faces take different light.
lights=[]

def island(ox,oy,scale,hero=False):
    def p(i,j,z):
        return ox+(16*i-11*j)*scale,oy+(5*i+7.25*j-17*z)*scale

    def face(i,j,z,w,d,h,c,side):
        if side==0:
            coords=[(i,j,z+h),(i+w,j,z+h),(i+w,j+d,z+h),(i,j+d,z+h)]
        elif side==1:
            coords=[(i,j+d,z),(i+w,j+d,z),(i+w,j+d,z+h),(i,j+d,z+h)]
        else:
            coords=[(i+w,j,z),(i+w,j+d,z),(i+w,j+d,z+h),(i+w,j,z+h)]
        poly([p(*pt) for pt in coords],c)

    def box(i,j,z,w,d,h,c,rim=False):
        face(i,j,z,w,d,h,col(c,.59,(1,1,11)),2)
        face(i,j,z,w,d,h,col(c,.85,(2,3,7)),1)
        face(i,j,z,w,d,h,col(c,1.25,(2,13,16)),0)
        if rim:
            line([p(i,j+d,z+h),p(i+w,j+d,z+h)],col(c,1.47,(8,20,23)),scale*.82)

    def lamp(i,j,z,sz):
        box(i,j,z,.32,.32,.47,(255,175,40))
        face(i,j,z+.08,.28,.33,.31,(255,250,156),1)
        lights.append((*p(i+.2,j+.2,z+.24),sz*scale))

    # Each column holds a ground height and optional superstructure.
    radii=(13,9) if hero else (10,7)
    land={}
    for i in range(-radii[0]-1,radii[0]+2):
        for j in range(-radii[1]-1,radii[1]+2):
            r=math.hypot((i+.5)/radii[0],(j+.5)/radii[1])
            if r>uniform(.91,1.07):
                continue
            ht=0 if r<.72 else pick([-1,0,0,0,1])
            if j<0 and r>.57:
                ht+=round((r-.55)*6)
            if hero and -7<=i<=-4 and j>=-2:
                ht=0
            land[i,j]=(ht,-round(2+(1-r)*10+uniform(0,3)))
    if hero:
        # A continuous lip keeps the two columns of falling water joined.
        for i in (-6,-5):
            for j in range(8,11):
                land.pop((i,j),None)
            land[i,7]=(0,-7)
        for j in range(8,11):
            land.pop((-4,j),None)
        for i in range(-2,2):
            for j in range(4,9):
                land[i,j]=(0,-6)
            land.pop((i,9),None)
    trees=[(-10,-1,10),(-7,-5,9),(-3,-6,7),(2,-6,10),(6,-4,14),(9,-1,10),(10,2,7),(7,4,5),(-10,3,5)] if hero else [(-6,-1,8),(-3,2,6),(1,-2,12),(4,1,8),(6,-2,6)]
    foliage={}
    for ti,tj,height in trees:
        floor=land.get((ti,tj),(0,0))[0]
        for k in range(height):
            r=0 if k<height*.2 else int((height-k)*.28+.5) - (k%3==0)
            for i in range(ti-max(r,0),ti+max(r,0)+1):
                for j in range(tj-max(r,0),tj+max(r,0)+1):
                    if abs(i-ti)+abs(j-tj)>max(0,r*1.61):
                        continue
                    bark=i==ti and j==tj and k<height*.36
                    foliage.setdefault((i,j),[]).append((k+floor,bark,k/height))
    for i,j in sorted(set(land)|set(foliage),key=lambda q:(sum(q),q)):
        ht,bt=land.get((i,j),(0,0))
        river=hero and j>=-2 and i in (-6,-5)
        path=hero and -2<=i<=1 and j>2
        for k in range(bt,ht):
            if (i+1,j) in land and (i,j+1) in land and k<min(land[i+1,j][0],land[i,j+1][0],ht)-1:
                continue
            c=pick([(27,48,88),(32,53,92),(34,57,98),(22,41,74),(21,39,73)])
            if k>ht-4:
                c=pick([(44,64,99),(44,60,92),(48,70,111),(54,72,109)])
            box(i,j,k,1,1,1,col(c,uniform(.83,1.1)))
            if k!=ht-1:
                continue
            c=pick([(36,151,134),(37,139,133),(36,132,132),(31,119,124)])
            if path:
                c=pick([(143,117,91),(135,105,82),(117,97,90)])
            if river:
                c=pick([(48,171,226),(32,159,223),(57,190,224)])
            box(i,j,ht-.32,1,1,.32,c,True)
            for _ in range(3):
                face(i+rand()*.75,j+rand()*.78,ht,.21,.17,0,col(c,uniform(1,1.6),(10,14,24)),0)
        if river and (i,j) in land and (i,j+1) not in land:
            for n in range(12):
                u=i+n/12
                c=pick([(64,189,255),(39,159,232),(93,223,248),(121,238,255)])
                face(u,j+1,-22,.09,0,22,c,1)
                foam=uniform(.12,.6)
                face(u,j+1,-foam,.09,0,foam,(198,255,255),1)
                for _ in range(10):
                    z=-uniform(1,22)
                    face(u,j+1,z,.1,0,uniform(.18,.95),col(c,uniform(.72,1.3)),1)
            line([p(i,j+1,0),p(i+1,j+1,0)],(206,255,255),2*scale)
        if (i,j) in land and not river and not path and (abs(i)>4 or j>3) and rand()<.34:
            for _ in range(3):
                a,b=i+rand()*.84,j+rand()*.8
                h=uniform(.12,.48)
                box(a,b,ht,.09,.13,h,(42,172,140))
                if rand()<.3:
                    box(a,b,ht+h,.15,.15,.14,pick([(255,176,35),(235,97,88),(208,217,248)]))
        if hero and (i,j) in [(-3,5),(2,6),(5,3),(-8,4),(-2,8),(1,8)]:
            box(i+.3,j+.3,ht,.22,.22,1.33,(99,64,62))
            lamp(i+.25,j+.25,ht+1.33,26)
            box(i+.21,j+.21,ht+1.8,.4,.4,.12,(61,42,51))
        if hero and -4<=i<=3 and -4<=j<=2:
            for z in range(4+min(i+4,3-i)):
                c=pick([(159,84,47),(143,76,45),(160,95,58)])
                if i in (-4,3) or j==-4 or z==3:
                    c=(90,49,43)
                box(i,j,z,1,1,1,c)
                for m in range(2):
                    face(i,j,z+m*.5,1,1,.06,(79,43,43),1)
                front=j==2 and ((i in (-3,-2,1,2) and z in (1,2)) or (i in (-1,0) and z in (4,5)))
                side=i==3 and j in (-3,-2,0,1) and z in (1,2)
                if front or side:
                    f=1 if front else 2
                    face(i,j,z,1,1,1,(86,45,33),f)
                    face(i+(.065 if front else 0),j+(0 if front else .065),z+.066,.87 if front else 1,1 if front else .87,.87,pick([(255,204,86),(255,235,143),(255,170,57)]),f)
                    lights.append((*p(i+(.5 if front else 1),j+(1 if front else .5),z+.45),31))
                if j==2 and i in (-1,0) and z<3:
                    face(i,j,z,1,1,1,(93,46,37),1)
                    face(i+.08,j,z+.04,.82,1,.89,(132,67,37),1)
                    if z==2:
                        face(i+.12,j,z+.05,.76,1,.7,(255,197,72),1)
                    if i==0 and z==1:
                        face(i+.65,j,z+.15,.18,1,.18,(255,213,94),1)
        if hero and -5<=i<=4 and -5<=j<=3:
            z=3.45+min(i+5,4-i)
            c=pick([(46,62,107),(53,76,119),(49,70,112),(40,55,104)])
            if j==3:
                c=(88,44,41)
            box(i,j,z,1,1,1,c,True)
            box(i,j,z+.78,1,1,.22,pick([(86,154,183),(102,169,196),(95,162,200)]),True)
            if i==1 and j==-3:
                for k in range(7,10):
                    box(i,j,k,1,1,1,(106,66,69))
                box(i-.12,j-.12,10,1.24,1.24,.3,(148,164,188))
        for z,bark,q in sorted(foliage.get((i,j),[])):
            if bark:
                box(i+.24,j+.24,z,.52,.52,1,(79,53,55))
            else:
                c=col((12,84,91),uniform(.6,1.08)+q*.32)
                box(i,j,z,1,1,1,c)
                if rand()<.54:
                    face(i,j,z,1,1,1,col((40,151,150),uniform(.7,1.35)),0)


island(1005,369,.48)
island(1845,347,.59)
# Fade the smaller islets into the humid middle distance.
canvas=Image.blend(canvas,Image.new('RGB',canvas.size,(38,108,187)),.115)
pen=ImageDraw.Draw(canvas,'RGBA')
island(1460,343,1.1,True)
for _ in range(20):
    t=rand()
    r=uniform(4,11)*(1+t)
    rect(1514+t*60+9*math.sin(9*t),120-t*86,r,r,(167,230,252,int(55*(1-t))))

# Bloom, low-lying mist, atmospheric sparks and the quiet title-safe area.
rgb=np.asarray(canvas.resize((W,H),Image.Resampling.LANCZOS)).astype('f')
for a,b,r in lights:
    x0,x1=max(0,int(a-2*r)),min(W,int(a+2*r))
    y0,y1=max(0,int(b-2*r)),min(H,int(b+2*r))
    z=np.s_[y0:y1,x0:x1]
    rgb[z]+=tint(np.exp(-((x[z]-a)**2+(y[z]-b)**2)/r**2),(36,15,2))
rgb+=tint(glow(1270,522,95,155), (3,32,55))
mist=smooth((y-477+field(11,6)*22+field(55,20)*7)/195)
rgb=rgb*(1-.89*mist[...,None])+tint(.89*mist,(44,109,170))
canvas=raster(rgb).resize((W*S,H*S))
pen=ImageDraw.Draw(canvas,'RGBA')
for layer in range(2):
    for side in (0,1):
        for n in range(30):
            t=n/30
            a=1920-t*310 if side else 532+t*558
            height=uniform(135,330)*(1-t*.78) - 25*layer
            c=[(15,43,82),(8,25,55)][layer]
            fir(a,706,height,c)
            rect(a-height*.12,696-height*.25,height*.24,height*.29,c)
for _ in range(100):
    a,b=uniform(1237,1300),uniform(389,650)
    rect(a,b,uniform(.4,2),uniform(1,6),(163,255,255,145))
for _ in range(220):
    a,b=uniform(1000,1870),uniform(278,630)
    r=uniform(.3,1.6)
    if rand()<.33:
        disk(a,b,r*3,(255,179,73,29))
        rect(a,b,r,r,(255,211,95,235))
    else:
        rect(a,b,r,r,(140,244,255,185))
rgb=np.asarray(canvas.resize((W,H),Image.Resampling.LANCZOS)).astype('f')
haze=np.asarray(raster((rgb-155)*1.6).filter(ImageFilter.GaussianBlur(8))).astype('f')
rgb+=haze*.29
fade=.1+.9*smooth((x-380)/820)
rgb=rgb*fade[...,None]+tint(1-fade,(7,14,35))
rgb*=1-.19*((y[...,None]-304)/360)**2
rgb+=tint(noise.normal(0,.64,(H,W)).astype('f'),(1,1,1))
out=Path(__file__).resolve().parents[1]/'Assets'/'Valley.png'
out.parent.mkdir(exist_ok=True)
raster(rgb).save(out,compress_level=8)
