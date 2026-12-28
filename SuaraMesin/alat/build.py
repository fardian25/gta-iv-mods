import struct,glob,os,re,sys,numpy as np
from cars import s,g,index,joaat
from snd import sndindex
from iv import load,NAMES
D='../'; OUT='../hasil/'
LIM=794624
o,_,_=sndindex(); gi,_,_=index(g); N2H=lambda n:joaat(n)
def bank(waves):
    # waves: list of (hash, headroom, rate, int16 array); same layout as the stock banks, wave data aligned to 2048
    waves=sorted(waves,key=lambda w:w[0]); n=len(waves); t=0x1c; end=t+16*n+32*n
    hd=bytearray(2048); struct.pack_into('<QQIII',hd,0,t,end,n,0,2048)
    data=bytearray()
    for k,(h,hr,rate,x) in enumerate(waves):
        pcm=x.astype('<i2').tobytes(); off=len(data)
        struct.pack_into('<QII',hd,t+16*k,32*k,h,32)
        struct.pack_into('<QIIIIHhI',hd,t+16*n+32*k,off,h,len(pcm),len(x),0,rate,hr,1)
        data+=pcm; data+=bytes(-len(data)%2048)
    b=bytes(hd)+bytes(data); assert len(b)<=LIM,len(b); return b
def get(p):
    return {NAMES[e['hash']]:(e['hash'],e['hr'],e['rate'],np.frombuffer(e['pcm'][:len(e['pcm'])//2*2],'<i2')) for e in load(p)[2]}
def loopcut(x,lo,hi,fade=256):
    # best length L in [lo,hi] where x[L:L+w] looks like x[0:w]; blend the end so the loop point is seamless
    w=4096; x=x.astype(float); a=x[:w]; best=(-2,0)
    c=np.concatenate([[0],np.cumsum(x**2)])
    F=np.fft.irfft(np.fft.rfft(x,2**19)*np.conj(np.fft.rfft(a,2**19)),2**19)
    for L in range(lo,min(hi,len(x)-w)):
        r=F[L]/np.sqrt((a**2).sum()*(c[L+w]-c[L])+1)
        if r>best[0]: best=(r,L)
    r,L=best; y=x[:L].copy(); k=np.linspace(0,1,fade)
    # tail fades into the material that precedes sample 0 seen from the matching point
    y[:fade]=x[:fade]*k+x[L:L+fade]*(1-k)
    return np.clip(np.round(y),-32768,32767).astype(np.int16),r,L
one=lambda pat:glob.glob(D+pat)[0]
pad=lambda b:b+bytes(-len(b)%2048)
banks={}
banks['SUPERCAR_2']=pad(open(one('dl/lambo/*.ivaud'),'rb').read())
banks['SUPERCAR_1']=pad(open(one('dl/ferrari458/x/*/*/*.ivaud'),'rb').read())
vi=get(one('dl/viper/*.ivaud')); st=get(D+'asli/FAST_1.ivaud')
for k in ('FAST_1_START','FAST_1_START_DIST'): vi[k]=st[k]
banks['FAST_4']=bank(list(vi.values()))
po=get(one('dl/porsche/*.ivaud')); st=get(D+'asli/FAST_2.ivaud')['FAST_2_START_DIST']
po['FAST_2_START_DIST']=(st[0],st[1],st[2]//2,st[3])   # -1200 cents baked in: the free 4X4 start object has no pitch field
banks['4X4']=bank(list(po.values()))
P='4_CYLINDER_SALOON_1_'
ev=get(one('dl/evo/x/*.ivaud')); st=get(D+'asli/SALOON_1.ivaud')
ev[P+'START']=st[P+'START']
h=ev[P+'EXHAUST_LOW']; ev[P+'EXHAUST_LOW']=(h[0],h[1],h[2],h[3][:44100])
h=ev[P+'ENGINE_HIGH']; y,r,L=loopcut(h[3],50000,75000); ev[P+'ENGINE_HIGH']=(h[0],h[1],h[2],y); print('evo ENGINE_HIGH loop',L,'corr %.3f'%r)
h=ev[P+'ENGINE_LOW']; x=h[3]; print('evo ENGINE_LOW samples',len(x))
banks['CHOPPER_3']=bank(list(ev.values()))
# --- sounds.dat15: point the free/own sound objects at the mod waves, same byte length
S=bytearray(s)
def rd(n):
    a,z=o[n]; d=s[8+a:8+a+z]; f1,f2=d[11],d[12]; p=15; v=pi=cat=None; pos={}
    if f1&1: v=struct.unpack_from('<h',d,p)[0]; pos['v']=p; p+=2
    if f1&4: pi=struct.unpack_from('<h',d,p)[0]; pos['p']=p; p+=2
    if f2&0x20: cat=struct.unpack_from('<I',d,p)[0]; pos['c']=p; p+=4
    assert f1&~5==0 and f2&~0xa0==0,(n,d.hex())
    if f2&0x80: p+=2
    assert z-p==13,(n,z,p)
    return dict(v=v or 0,p=pi or 0,c=cat,pos=pos,off=8+a,z=z,bank=struct.unpack_from('<I',d,z-8)[0],wave=struct.unpack_from('<I',d,z-4)[0])
def wr(dst,src,skip_pitch=False):
    d,q=rd(dst),rd(src); b=d['off']
    if 'v' in d['pos']: struct.pack_into('<h',S,b+d['pos']['v'],q['v'])
    else: assert q['v']==0
    if 'p' in d['pos']: struct.pack_into('<h',S,b+d['pos']['p'],q['p'])
    else: assert q['p']==0 or skip_pitch,(dst,src)
    if 'c' in d['pos'] and q['c']: struct.pack_into('<I',S,b+d['pos']['c'],q['c'])
    else: assert (d['c'] is None)==(q['c'] is None),(dst,src)
    struct.pack_into('<I',S,b+d['z']-4,q['wave'])
F1='VEHICLES_ENGINE_RESIDENT_FAST_1_';F2='VEHICLES_ENGINE_RESIDENT_FAST_2_';F4='VEHICLES_ENGINE_RESIDENT_FAST_4_';SA='VEHICLES_ENGINE_RESIDENT_4_CYLINDER_SALOON_1_'
X4='STREAMED_VEHICLES_4X4_4X4_';C3='STREAMED_VEHICLES_CHOPPER_3_CHOPPER_3_'
ORDER=['ENGINE_LOW','ENGINE_HIGH','EXHAUST_LOW','EXHAUST_HIGH','REVS_OFF','ENG_IDLE_LOOP','EX_IDLE_LOOP']; POS=[18,22,26,30,34,146,150]
plan={
 'BANSHEE':('FELTZER',[(F4+x,F1+x) for x in ORDER],('STREAMED_VEHICLES_FAST_4_FAST_4_START_DIST','STREAMED_VEHICLES_FAST_1_FAST_1_START_DIST')),
 'COMET':('SCHAFTER',list(zip([X4+x for x in ['ENGINE_LOW','START','EXHAUST_LOW','EXHAUST_HIGH','REVS_OFF','ENGINE_IDLE','EXHAUST_IDLE']],[F2+x for x in ORDER])),(X4+'ENGINE_HIGH','STREAMED_VEHICLES_FAST_2_FAST_2_START_DIST')),
 'SULTANRS':('LOKUS',list(zip([C3+x for x in ['ENG_LOW','ENG_HIGH','EX_LOW','EX_HIGH','REVS_OFF','ENG_IDLE','EX_IDLE']],[SA+x for x in ORDER])),(C3+'START',SA+'START')),
}
A=bytearray(g)
bn={'BANSHEE':'FAST_4','COMET':'4X4','SULTANRS':'CHOPPER_3'}
for car,(don,loops,start) in plan.items():
    c=8+gi[car][0]; d=8+gi[don][0]
    A[c+6:c+162]=g[d+6:d+162]            # engine tuning of the family the mod was made for
    for p,(dst,src) in list(zip(POS,loops))+[(206,start)]:
        assert struct.unpack_from('<I',g,d+p)[0]==joaat(src),(car,src)
        wr(dst,src,skip_pitch=(car=='COMET' and p==206))
        struct.pack_into('<I',A,c+p,joaat(dst))
        q=rd(dst); assert q['bank']==joaat('STREAMED_VEHICLES/'+bn[car])
        hs={struct.unpack_from('<I',banks[bn[car]],0x1c+16*k+8)[0] for k in range(struct.unpack_from('<I',banks[bn[car]],16)[0])}
        w=struct.unpack_from('<I',S,q['off']+q['z']-4)[0]; assert w in hs,(car,dst)
        print(car,p,dst,'->',NAMES[w])
assert len(S)==len(s) and len(A)==len(g)
for k,b in banks.items(): open(OUT+k+'.ivaud','wb').write(b); print(k,len(b),'ok' if len(b)<=LIM else 'TOO BIG')
open(OUT+'sounds.dat15','wb').write(S); open(OUT+'game.dat16','wb').write(A)
print('sounds bytes changed',sum(a!=b for a,b in zip(S,s)),'game bytes changed',sum(a!=b for a,b in zip(A,g)))
