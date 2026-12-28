import struct,sys,os
def joaat(x):
    h=0
    for c in x.lower().encode(): h=(h+c)&0xffffffff; h=(h+(h<<10))&0xffffffff; h^=h>>6
    h=(h+(h<<3))&0xffffffff; h^=h>>11; return (h+(h<<15))&0xffffffff
NAMES={}
for f in ['FAST_1','FAST_2','FAST_3','FAST_4','SUPERCAR_1','SUPERCAR_2','4_CYLINDER_SALOON_1','RALLY_RACER','4_CYLINDER_SPORT_1']:
    for a in ['ENGINE_HIGH','ENGINE_LOW','EXHAUST_HIGH','EXHAUST_LOW','REVS_OFF','START','START_DIST','ENG_IDLE','EX_IDLE','ENG_IDLE_LOOP','EX_IDLE_LOOP','ENGINE_IDLE','EXHAUST_IDLE']:
        NAMES[joaat(f+'_'+a)]=f+'_'+a
def load(p):
    b=open(p,'rb').read(); t,_,_,_,n,_,data=struct.unpack_from('<7I',b,0); base=t+16*n; w=[]
    for k in range(n):
        of,h,sz=struct.unpack_from('<QII',b,t+16*k)
        d,h2,by,sm,x,rate,hr,fl=struct.unpack_from('<QIIIIHhI',b,base+of)
        assert h==h2
        w.append(dict(hash=h,off=d,bytes=by,samples=sm,x=x,rate=rate,hr=hr,flags=fl,pcm=b[data+d:data+d+by]))
    return b,data,w
if __name__=='__main__':
    for p in sys.argv[1:]:
        b,data,w=load(p); print(os.path.basename(p),len(b),'max',data+max(e['off']+e['bytes'] for e in w))
        for e in w: print('  %08x %-34s off %7d bytes %7d samp %6d need %7d x %d rate %d hr %d fl %d got %d'%(e['hash'],NAMES.get(e['hash'],'?'),e['off'],e['bytes'],e['samples'],e['samples']*2,e['x'],e['rate'],e['hr'],e['flags'],len(e['pcm'])))
