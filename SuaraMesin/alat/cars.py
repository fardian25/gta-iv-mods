import struct,re,sys,collections
G='C:/Program Files (x86)/Steam/steamapps/common/Grand Theft Auto IV/GTAIV/'
g=open(G+'pc/audio/config/game.dat16','rb').read()
s=open(G+'pc/audio/config/sounds.dat15','rb').read()
def joaat(x):
    h=0
    for c in x.lower().encode(): h=(h+c)&0xffffffff; h=(h+(h<<10))&0xffffffff; h^=h>>6
    h=(h+(h<<3))&0xffffffff; h^=h>>11; return (h+(h<<15))&0xffffffff
def index(d):
    dl=struct.unpack_from('<I',d,4)[0]; out={}
    # entries: len, name, offset, size ; locate start by scanning
    p=8+dl
    best=None
    for st in range(p,len(d)-20):
        q=st;n=0;tmp={}
        while q<len(d):
            L=d[q]
            nm=d[q+1:q+1+L]
            if L<2 or q+1+L+8>len(d) or not re.fullmatch(rb'[A-Za-z0-9_\-\. &\'/]+',nm): break
            o,sz=struct.unpack_from('<II',d,q+1+L)
            if o>dl+8 or sz>dl: break
            tmp[nm.decode()]=(o,sz); q+=L+9;n+=1
        if n>500: return tmp,st,q
    return best
if __name__=='__main__':
    gi,a,b=index(g); print('game',len(gi),a,b,len(g))
    r=index(s)
    if r: si,a2,b2=r; print('snd',len(si),a2,b2,len(s))
    H={joaat(n):n for n in si}; H.update({joaat(n):n for n in gi if joaat(n) not in H})
    cars=[n for n,(o,z) in gi.items() if z==353]; print(len(cars))
    def refs(n,base=8):
        o,z=gi[n]; d=g[base+o:base+o+z]; res=[]
        for i in range(0,z-3):
            h=struct.unpack_from('<I',d,i)[0]
            if h in H: res.append((i,H[h]))
        return res
    for n in ['INFERNUS','COMET','TURISMO','BANSHEE','SULTANRS']:
        print(n,refs(n))
    o,z=gi['INFERNUS']; print(g[8+o:8+o+z].hex())
