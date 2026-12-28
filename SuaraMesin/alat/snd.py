import struct,re
from cars import g,s,joaat,index,G
def sndindex():
    # walk backwards/forwards from a known entry, tolerant
    k=s.find(b'STREAMED_VEHICLES_SUPERCAR_2_SUPERCAR_2_EXHAUST_IDLE')-1
    out={}
    def ok(q):
        if q>=len(s): return None
        L=s[q]
        if L<1 or q+9+L>len(s): return None
        nm=s[q+1:q+1+L]
        if any(c<32 or c>126 for c in nm): return None
        o,z=struct.unpack_from('<II',s,q+1+L)
        if o>861571 or z>200000: return None
        return nm.decode(),o,z,q+9+L
    q=k
    while (r:=ok(q)): out[r[0]]=(r[1],r[2]); q=r[3]
    end=q
    # backwards: find start such that chain reaches k
    st=k
    while True:
        for L in range(1,200):
            p=st-9-L
            if p>0 and s[p]==L and (r:=ok(p)) and r[3]==st:
                out[r[0]]=(r[1],r[2]); st=p; break
        else: break
    return out,st,end
if __name__=='__main__':
    o,a,b=sndindex(); print(len(o),a,b,len(s)); print(s[b:b+60],s[a-40:a+20])
    gi,_,_=index(g)
    H={joaat(n):n for n in o}
    for n in ['INFERNUS','SUPER','COMET','TURISMO','BANSHEE','SULTANRS']:
        of,z=gi[n]; d=g[8+of:8+of+z]
        print(n,[(i,H[struct.unpack_from('<I',d,i)[0]]) for i in range(z-3) if struct.unpack_from('<I',d,i)[0] in H])
