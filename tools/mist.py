"""Soft colour fields behind the translucent WinUI panels (generated offline)."""
from pathlib import Path
import numpy as np
from PIL import Image

y,x=np.mgrid[0:1:900j,0:1:1440j]
a=np.full((900,1440,3),[234,245,255],dtype=np.float64)
for u,v,s,t,c in [(0,.2,.34,.45,(170,230,252)),(.75,-.12,.36,.35,(181,230,255)),(.96,.43,.27,.25,(255,223,236)),(.21,.93,.35,.29,(166,233,229)),(.76,1,.33,.32,(197,207,255)),(.53,.58,.23,.28,(255,252,238))]:
    p=np.exp(-((x-u)/s)**2-((y-v)/t)**2)[...,None]
    a=a*(1-p)+p*c
for offset,amp in [(.80,.115),(.87,.098),(.98,.20)]:
    r=y-offset-amp*np.sin(6*x-.5)
    a+=(np.exp(-(r/.043)**2)*14-np.exp(-((r-.075)/.07)**2)*6)[...,None]
a+=np.random.default_rng(42).normal(0,.72,(900,1440,1))
Image.fromarray(np.uint8(a.clip(0,255))).save(Path(__file__).resolve().parents[1]/'Assets/Mist.jpg',quality=93,subsampling=0)
