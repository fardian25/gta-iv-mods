import struct,collections
from cars import g,s,joaat,index
from snd import sndindex
o,_,_=sndindex(); gi,_,_=index(g); H={joaat(n):n for n in o}
cars=[n for n,(a,z) in gi.items() if z==353]
def obj(n): a,z=gi[n]; return g[8+a:8+a+z]
def fam(n):
    d=obj(n); return tuple(H.get(struct.unpack_from('<I',d,i)[0],'?') for i in (18,22,26,30,34,146,150,206))
if __name__=='__main__':
    m=collections.defaultdict(list)
    for c in cars: m[fam(c)].append(c)
    for f,l in sorted(m.items()): print(f[0].replace('STREAMED_VEHICLES_',''),'| start',f[7].replace('STREAMED_VEHICLES_',''),'->',l)
    def diff(a,b):
        x,y=obj(a),obj(b); return [i for i in range(353) if x[i]!=y[i]]
    for a,b in [('INFERNUS','COMET'),('SULTAN','SULTANRS')]: print(a,b,diff(a,b))
    print(len(cars))
