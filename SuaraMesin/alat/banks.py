import struct,re,collections
from cars import g,s,joaat,index
from snd import sndindex
o,_,_=sndindex(); gi,_,_=index(g); H={joaat(n):n for n in o}
banks=[b.decode() for b in re.findall(rb'(STREAMED_VEHICLES\\[A-Z0-9_]+)\x00',s)]
for t in ('STREAMED_VEHICLES\\FAST_4','STREAMED_VEHICLES/FAST_4','FAST_4'): print(t,'%08x'%joaat(t))
bh={joaat(b.replace("\\","/")):b for b in banks}
# sounds by bank
use=collections.defaultdict(list)
dl=struct.unpack_from('<I',s,4)[0]
for n,(a,z) in o.items():
    d=s[8+a:8+a+z]
    for i in range(0,len(d)-3):
        h=struct.unpack_from('<I',d,i)[0]
        if h in bh: use[bh[h]].append(n)
# count references of each sound anywhere in game.dat (raw hash) and sounds.dat data region
def refs(n):
    k=struct.pack('<I',joaat(n)); return len(re.findall(re.escape(k),g)), len(re.findall(re.escape(k),s))
for b in banks:
    l=use[b]; r=[(n.split('_')[-1],refs(n)) for n in l]
    print(b.split('\\')[1],len(l),'game.dat refs',sum(x[1][0] for x in r),'sounds.dat refs',sum(x[1][1] for x in r), l[:1])
