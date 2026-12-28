"""Spring archipelago — render parallax layers, leaving Morning.png untouched."""
from pathlib import Path
from math import hypot, sin, cos, pi
from random import Random
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

W, H, SS = 2400, 780, 2
R = Random(13473)
rand, pick, rnd = R.random, R.choice, R.uniform
N = np.random.default_rng(5151)
y, x = np.mgrid[:H,:W].astype('f')


def smooth(t):
    t = np.clip(t,0,1)
    return t*t*(3-2*t)


def haze(a,b,w,h):
    return np.exp(-((x-a)/w)**2-((y-b)/h)**2)


def tint(t,c):
    return t[...,None]*np.asarray(c,dtype='f')


def bitmap(t):
    return Image.fromarray(np.uint8(np.clip(t,0,255)))


def cloud_noise(w,h):
    field = Image.fromarray(N.normal(size=(h,w)).astype('f'))
    return np.asarray(field.resize((W,H),Image.Resampling.BICUBIC))


# Translucent sky, high cirrus and the solar aureole.
sky=tint(np.ones_like(x),(89,191,246))+tint(smooth((y+50)/730),(135,54,9))
sky+=tint(haze(1330,195,520,320),(63,29,4))
filaments=cloud_noise(11,28)*.13+cloud_noise(20,65)*.06+cloud_noise(41,95)*.025
sky+=tint(np.maximum(0,filaments),(80,54,35))
sky+=tint(haze(1324,166,260,259),(61,36,0))+tint(haze(1324,166,106,108),(61,51,5))
page=bitmap(sky).resize((W*SS,H*SS),Image.Resampling.BICUBIC)
brush=ImageDraw.Draw(page,'RGBA')


def poly(vertices,c):
    brush.polygon([(round(a*SS),round(b*SS)) for a,b in vertices],c)


def rect(a,b,w,h,c):
    brush.rectangle((round(a*SS),round(b*SS),round((a+w)*SS),round((b+h)*SS)),c)


def line(vertices,c,w=1):
    brush.line([(round(a*SS),round(b*SS)) for a,b in vertices],c,max(1,round(w*SS)))


def disk(a,b,r,c):
    brush.ellipse(((a-r)*SS,(b-r)*SS,(a+r)*SS,(b+r)*SS),c)


def color(c,f=1,extra=(0,0,0)):
    return tuple(round(min(255,max(0,a*f+b))) for a,b in zip(c,extra))


def mix(c,d,f):
    return tuple(round(a*(1-f)+b*f) for a,b in zip(c,d))


for r in range(125,40,-2):
    disk(1324,166,r,(255,249,210,6))
disk(1324,166,48,(255,255,245))
for j in range(12):
    a=pi*.05+j*pi/6
    dx,dy=cos(a),sin(a)
    poly([(1324+dx*45,166+dy*45),(1324+dx*46+dy*14,166+dy*46-dx*14),(1324+dx*330,166+dy*330)],(255,251,210,20))


def cloud(a,b,w,h,strength):
    # Long flat bases and squared-off lobes keep distant clouds in the voxel world.
    for _ in range(28):
        u=rnd(-1,1)
        top=(1-abs(u)**1.7)*rnd(.4,1)*h
        dx=rnd(.08,.38)*w
        dy=rnd(1,10)
        rect(a+u*w-dx*.5,b-top,dx,top+dy,(244,253,255,int(strength*80)))
        rect(a+u*w-dx*.5,b-top,dx,min(9,top),(255,255,255,int(strength*65)))
    for _ in range(14):
        rect(a+rnd(-w,w),b+rnd(2,18),rnd(20,w*.95),rnd(1,6),(252,255,255,int(strength*92)))


for spec in [(1000,164,132,34,.5),(1540,104,114,27,.42),(2150,154,245,73,.68),(2350,80,150,26,.36),(1110,302,215,56,.74),(1340,338,115,43,.5),(1900,265,280,56,.56),(2270,392,236,66,.85)]:
    cloud(*spec)

# Three soft sea-of-clouds layers, each with a bright illuminated upper rim.
base=np.asarray(page.resize((W,H),Image.Resampling.LANCZOS)).astype('f')
for level in range(3):
    z=y-(385+level*111+67*np.sin(x/178+level*2.7)+37*np.sin(x/45+level))
    z+=cloud_noise(17,7)*41+cloud_noise(47,19)*17+cloud_noise(107,40)*6
    alpha=smooth((z+15)/72)*(.7+level*.118)
    bank=tint(np.ones_like(z),(249,254,255))-tint(smooth(z/200),(81,28,5))
    base=base*(1-alpha[...,None])+bank*alpha[...,None]
page=bitmap(base).resize((W*SS,H*SS),Image.Resampling.BICUBIC)
brush=ImageDraw.Draw(page,'RGBA')


# Sparse voxel model. Positive i,j point toward the viewer. Negative i is sunward.
def garden(cx,cy,scale,fog=0,main=False):
    world={}
    shadows={}
    petals=[]
    details=[]
    waterfall=[]

    def P(i,j,k):
        return cx+(18*i-12*j)*scale,cy+(5.2*i+7.8*j-19*k)*scale

    def paint(c):
        return mix(c,(204,239,255),fog)

    def face(i,j,k,w,d,h,n,c):
        if n==0:
            v=[(i,j,k+h),(i+w,j,k+h),(i+w,j+d,k+h),(i,j+d,k+h)]
        elif n==1:
            v=[(i,j+d,k),(i+w,j+d,k),(i+w,j+d,k+h),(i,j+d,k+h)]
        else:
            v=[(i+w,j,k),(i+w,j+d,k),(i+w,j+d,k+h),(i+w,j,k+h)]
        poly([P(*pt) for pt in v],paint(c))

    def block(i,j,k,w,d,h,c,edge=False):
        face(i,j,k,w,d,h,2,color(c,.69,(6,16,31)))
        face(i,j,k,w,d,h,1,color(c,.91,(10,6,3)))
        face(i,j,k,w,d,h,0,color(c,1.13,(18,15,7)))
        if edge:
            line([P(i,j+d,k+h),P(i+w,j+d,k+h)],paint(color(c,1.27,(16,19,15))),scale*.95)

    def put(i,j,k,c,material):
        world[i,j,k]=c,material

    def branch(a,b,width=1):
        steps=max(abs(q-r) for q,r in zip(a,b))
        for n in range(steps+1):
            i,j,k=[round(q+(r-q)*n/steps) for q,r in zip(a,b)]
            for u in range(width):
                for v in range(width):
                    put(i+u,j+v,k,pick([(156,91,69),(163,98,68),(144,85,66)]),'bark')

    def crown(a,b,z,r,rose):
        palette=([(249,150,172),(255,171,187),(255,193,201),(255,206,214),(246,133,164)] if rose else
                 [(48,180,121),(84,196,118),(92,198,130),(51,183,126),(135,207,112)])
        for i in range(-r,r+1):
            for j in range(-r,r+1):
                for k in range(-r,r+1):
                    s=(i/r)**2+(j/r)**2+(k/(r*.77))**2
                    if s>rnd(.74,1.29):
                        continue
                    c=pick(palette)
                    if rose and k>=0 and rand()<.28:
                        c=(255,220,224)
                    if k<0:
                        c=color(c,.94)
                    put(a+i,b+j,z+k,c,'bloom' if rose else 'leaves')
                    if main and s>.61 and rand()<.43:
                        petals.append((a+i+rand(),b+j+rand(),z+k+rnd(.2,1.6),rose))

    def tree(i,j,height,r,rose=True):
        ground=heights.get((i,j),0)
        branch((i,j,ground),(i,j,ground+height-1),2 if height>9 else 1)
        for di,dj,dz in [(-r,0,-1),(r-1,-1,0),(0,r-1,-1),(0,-1,1)]:
            end=(i+di,j+dj,height+ground+dz)
            branch((i,j,ground+height//2),end)
            crown(*end,r,rose)

    # A scalloped limestone shelf with warm ledges, turf and trailing plants.
    heights={}
    rx,ry=(17,12) if main else (10,7)
    for i in range(-rx-1,rx+1):
        for j in range(-ry-1,ry+1):
            s=hypot((i+.5)/rx,(j+.5)/ry)
            if s>1+.046*sin(i*1.3)+.033*sin(j*.8)+rnd(-.026,.026):
                continue
            heights[i,j]=0 if s<.76 else pick([-1,0,0,0,0,1])
            if j<0 and s>.68:
                heights[i,j]+=round(6*(s-.68))
    if main:
        for i in range(-10,-3):
            for j in range(-4,11):
                heights[i,j]=0
            for j in range(11,14):
                heights.pop((i,j),None)
        for i in range(-4,3):
            for j in range(3,12):
                heights[i,j]=0
    for (i,j),height in heights.items():
        s=hypot(i/rx,j/ry)
        river=main and ((-8<=i<=-6 and 0<=j<=10) or (i+7)**2+(j+2)**2<13)
        kind='water' if river else 'lawn'
        if main and -2<=i<=1 and j>1:
            kind='path'
        floor=-round(2+(1-s)*11+rnd(0,3)+1.2*sin(i*.88)*cos(j))
        for k in range(floor,height):
            c=pick([(136,185,194),(118,167,182),(151,185,194),(144,173,188),(166,191,189)])
            if k>=height-3:
                c=pick([(183,164,131),(208,183,137),(183,157,126),(193,179,149)])
            put(i,j,k,c,kind if k==height-1 else 'rock')
        if river and j==10:
            waterfall.append((i,j+1,height))
        if not river and s>.85 and rand()<.19:
            for n in range(R.randint(1,4)):
                details.append((i+rand(),j+1.02,height,rnd(1,4.7)))
    if main:
        for spec in [(-13,0,6,2,False),(-11,-4,8,3),(-5,-7,7,2,False),(0,-6,11,3),(7,-5,9,3),(11,-1,7,3),(12,4,4,2,False),(7,6,4,2)]:
            tree(*spec)
        branch((0,-3,0),(0,-3,10),2)
        branch((1,-3,3),(6,-3,10))
        branch((0,-3,3),(-4,-3,9))
        # Timber deck around the tree, supported by posts and a garden staircase.
        for i in range(-5,6):
            for j in range(-4,5):
                if abs(i)==4 and j in (-3,3):
                    for k in range(2):
                        put(i,j,k,(144,86,54),'bark')
                put(i,j,2,pick([(194,126,69),(204,142,78),(217,151,84)]),'deck')
                if (j==4 and abs(i)>1) or (i==5 and j<4):
                    put(i,j,3,(190,118,57),'rail')
        for i in range(-1,2):
            for j in range(5,11):
                k=(10-j)//2
                for step in range(k+1):
                    put(i,j,step,(212,152,91),'stair' if step==k else 'support')
        # Painted plaster gables, exposed wood and blue-green tiled roof.
        for i in range(-4,4):
            for j in range(-3,4):
                for k in range(3,7+min(i+4,3-i)):
                    trim=i in (-4,3) or j==-3 or k==6
                    m='beam' if trim else 'wall'
                    if j==3 and i in (-1,0) and k<=5:
                        m='door'
                    if j==3 and ((i in (-3,-2,1,2) and k in (4,5)) or (i in (-1,0) and k in (7,8))):
                        m='pane'
                    if i==3 and j in (-2,-1,1,2) and k in (4,5):
                        m='glass'
                    put(i,j,k,(174,98,56) if trim else (254,232,186),m)
        for i in range(-5,5):
            for j in range(-4,5):
                z=6+min(i+5,4-i)
                put(i,j,z,pick([(28,145,151),(32,154,158),(32,137,148),(40,165,162)]),'tile')
        for k in range(9,12):
            put(2,-2,k,(194,114,81),'brick')
    else:
        for spec in [(-5,0,6,2,False),(-1,-2,8,3),(4,1,5,2,False)]:
            tree(*spec)

    # Project the tree and roof canopy onto the turf in the sun's direction.
    for (i,j,k),(_,material) in world.items():
        if k>2 and material in ('leaves','bloom','tile'):
            shadows[i+round(.52*k),j-round(.21*k)]=True
    for (i,j,k),(c,m) in sorted(world.items(),key=lambda entry: (sum(entry[0]),entry[0][2])):
        top=(i,j,k+1) not in world
        front=(i,j+1,k) not in world
        side=(i+1,j,k) not in world
        if not (top or front or side) and m=='rock':
            continue
        if m in ('lawn','water','path'):
            block(i,j,k,1,1,.65,c)
            if m=='lawn':
                c=pick([(67,183,119),(75,195,123),(94,194,106),(105,199,111),(74,185,119)])
                if (i,j) in shadows:
                    c=color(c,.78,(0,3,18))
            elif m=='water':
                c=pick([(42,193,225),(40,191,225),(56,202,223)])
            else:
                c=pick([(229,185,122),(242,198,138),(223,179,128)])
            block(i,j,k+.64,1,1,.36,c,True)
            for _ in range(3):
                face(i+rand()*.65,j+rand()*.7,k+1,.29,.16,0,0,color(c,rnd(.98,1.33),(18,10,12)))
            if m=='lawn' and rand()<.33:
                for _ in range(3):
                    u,v=i+rand()*.82,j+rand()*.82
                    h=rnd(.15,.43)
                    block(u,v,k+1,.08,.08,h,(100,187,78))
                    if rand()<.65:
                        block(u-.045,v-.045,k+1+h,.17,.17,.16,pick([(255,255,245),(255,154,155),(255,192,50)]))
        elif m=='rail':
            block(i+.37,j+.35,k,.2,.2,1,c)
            if j==4:
                block(i,j+.31,k+.85,1,.28,.22,c,True)
            else:
                block(i+.33,j,k+.85,.26,1,.22,c,True)
        elif m=='stair':
            block(i,j,k,1,1,.52 if j%2==0 else 1,c,True)
        elif m=='tile':
            block(i,j,k,1,1,.55,(161,92,55) if j==4 else color(c,.82))
            block(i,j,k+.52,1,1,.5,c,True)
            face(i,j+.15,k+1.02,1,.06,0,0,color(c,1.28,(30,11,15)))
        elif m in ('glass','pane','door'):
            block(i,j,k,1,1,1,(159,85,48))
            glass=pick([(101,192,203),(91,182,196),(126,206,211)])
            if m=='glass':
                face(i,j+.08,k+.08,1,.84,.84,2,color(glass,.82,(1,0,12)))
            else:
                face(i+.08,j,k+.08,.84,1,.84,1,glass if m=='pane' or k==5 else (221,134,61))
                if m=='pane':
                    line([P(i+.13,j+1,k+.29),P(i+.55,j+1,k+.82)],(211,255,243),1.25)
                if m=='door' and k==4 and i==0:
                    block(i+.7,j+1,k+.12,.14,.12,.17,(255,209,59))
        else:
            block(i,j,k,1,1,1,c,m in ('deck','beam','brick'))
            if m in ('bloom','leaves'):
                for _ in range(3):
                    u,v=rand()*.76,rand()*.76
                    c1=color(c,rnd(.86,1.18),(12,8,6))
                    if front:
                        face(i+u,j,k+v,.2,1,.18,1,c1)
                    if top:
                        face(i+u,j+v,k,.22,.21,1,0,color(c1,1.04,(11,16,14)))
                if front and rand()<.46:
                    block(i+rand()*.75,j+1,k+rand()*.7,.22,.24,.25,color(c,1.09))
            elif m in ('brick','bark'):
                face(i,j,k+.1,1,1,.06,1,color(c,.79))
    for i,j,z,h in details:
        if (int(i),int(j)) in heights or j<0:
            continue
        for k in range(int(h*3)):
            d=.24*(1-k/h/4)
            block(i+rnd(-.1,.1),j,z-.22-k*.29,d,.12,.32,pick([(58,161,111),(77,184,121),(114,193,98)]))
    for i,j,z in waterfall:
        for n in range(16):
            a=i+n/16
            c=pick([(48,184,232),(68,203,243),(96,221,250),(58,194,238)])
            face(a,j,-23,.068,0,23,1,c)
            h=rnd(.11,.65)
            face(a,j,-h,.068,0,h,1,(220,255,255))
            for _ in range(7):
                face(a,j,-rnd(1,20),.068,0,rnd(.1,1.2),1,mix(c,(241,255,255),rand()*.7))
        line([P(i,j,0),P(i+1,j,0)],(255,255,255),2)
    for i,j,k,rose in petals:
        a,b=P(i,j,k)
        if 1640<a<1860 and b>192:
            continue
        rect(a,b,rnd(1.7,4.4),rnd(1,4.2),pick([(255,244,238),(255,197,200),(255,213,218)]) if rose else (184,235,134))


garden(1110,393,.44,.69)
garden(2318,333,.64,.65)
garden(1300,505,.23,.69)
garden(2070,234,.25,.77)
cloud(1080,473,203,38,.68)
cloud(2313,459,139,52,.51)
backdrop=page
page=Image.new('RGBA',backdrop.size)
brush=ImageDraw.Draw(page)
garden(1766,423,.965,0,True)
# Translucent spray and petals must composite over, not cut holes in, the island.
glints=Image.new('RGBA',page.size)
brush=ImageDraw.Draw(glints)
for _ in range(151):
    a,b=rnd(1200,2300),rnd(140,650)
    if 1630<a<1880 and 187<b<462:
        continue
    t=rnd(.6,3.8)
    poly([(a-t,b),(a+t,b-t*.86),(a+t*.4,b+t*.5),(a-t,b+t*.5)],pick([(255,253,247,205),(255,160,185,195),(255,192,195,214)]))
for _ in range(143):
    a,b=rnd(1478,1567),rnd(489,779)
    rect(a,b,rnd(.6,3.7),rnd(1,7),(255,255,255,196))
page.alpha_composite(glints)
del glints
brush=ImageDraw.Draw(backdrop,'RGBA')
for a,b,r in [(1192,239,9),(1240,216,6),(1165,215,5),(2140,190,7),(2160,202,4)]:
    poly([(a-r,b-3),(a-r*.35,b-2),(a,b),(a+r*.56,b-4),(a+r,b-4),(a,b+3)],(72,144,167,197))

# Grade both layers identically. Pillow downsamples RGBA in premultiplied space.
mist=smooth((y-489+cloud_noise(12,9)*15+cloud_noise(47,25)*9)/314)
mask=.10+.9*smooth((x-580)/811)
wash=tint(np.ones_like(x),(237,249,253))-tint(haze(650,86,830,379),(14,6,1))
light=tint(haze(1420,194,285,238),(12,9,3))+tint(haze(1510,515,118,123),(0,8,13))
light+=N.normal(0,.37,(H,W)).astype('f')[...,None]


def grade(layer):
    rgb=np.asarray(layer.convert('RGB')).astype('f')
    rgb=rgb*(1-.88*mist[...,None])+tint(.88*mist,(229,249,255))
    return bitmap(rgb*mask[...,None]+wash*(1-mask[...,None])+light)


out=Path(__file__).resolve().parents[1]/'Assets'
out.mkdir(exist_ok=True)
grade(backdrop.resize((W,H),Image.Resampling.LANCZOS)).save(out/'Sky.png',compress_level=8)
model=page.resize((W,H),Image.Resampling.LANCZOS)
island=grade(model)
# Only the falls and suspended spray reach the lower edge. Fade to true zero
# before the canvas ends so vertical parallax never exposes a cut-off edge.
opacity=np.asarray(model.getchannel('A'))*(1-smooth((y-624)/144))
island.putalpha(bitmap(opacity))
island.paste((0,0,0,0),mask=bitmap((opacity<1)*255))
island.save(out/'Island.png',compress_level=8)


def drifting_cloud():
    # A loose bank of voxel-shaped wisps with a luminous, soft lower veil.
    w,h=800,220
    rng=Random(1510)
    field=Image.new('RGB',(w*SS,h*SS))
    pen=ImageDraw.Draw(field,'RGBA')
    for cx,baseline,rise,radius in [(235,143,52,137),(421,141,99,162),(568,146,51,113)]:
        for _ in range(25):
            u=rng.uniform(-1,1)
            a=cx+u*radius
            half=rng.uniform(15,49)
            top=baseline-rise*(1-u*u)*rng.uniform(.45,1)
            bottom=baseline+rng.uniform(0,10)
            pen.rectangle(((a-half)*SS,top*SS,(a+half)*SS,bottom*SS),(255,255,255,12))
            pen.rectangle(((a-half)*SS,top*SS,(a+half)*SS,(top+5)*SS),(255,255,255,18))
    for _ in range(39):
        a=rng.uniform(40,658)
        b=rng.uniform(148,175)
        pen.rectangle((a*SS,b*SS,min(760,a+rng.uniform(25,174))*SS,(b+rng.uniform(1,6))*SS),(255,255,255,27))
    veil=field.getchannel('R').resize((w,h),Image.Resampling.LANCZOS)
    veil=Image.blend(veil,veil.filter(ImageFilter.GaussianBlur(10)),.45)
    sprite=Image.new('RGBA',(w,h),(250,254,255))
    sprite.putalpha(veil)
    return sprite


drifting_cloud().save(out/'Cloud.png',compress_level=8)
