from gen import *
import gen
sim=json.load(open('sim.json',encoding='utf8'))
simw={a:[(b,max(ch[b],5)**.4) for b in v if b in ch or b in read] for a,v in sim.items()}
_old=gen.corrupt
def corrupt(s,r,k):
    for _ in range(k):
        if r.random()<.22:
            P=[i for i,c in enumerate(s) if simw.get(c)]
            if P: i=r.choice(P); s=s[:i]+pick(r,simw[s[i]])+s[i+1:]; continue
        s=_old(s,r,1)
    return s
if __name__=='__main__':
    r=random.Random(21)
    part=lambda d:int(hashlib.md5(d.encode()).hexdigest(),16)%20
    ban=set()
    for n in('office','officeok','s13','s14','s15','cleandev','cleantest','lydev','lytest','pairdev','pairtest'):
        for x in load(n)[0]: ban|={x[i:i+10] for i in range(len(x)-9)}
    from gen import json as _
    g=json.load(open('tr/gov.json',encoding='utf8')); dv=[s for s,d in g.items() if part(d)==1]; ho=[s for s,d in g.items() if part(d)==0]
    r.shuffle(dv); r.shuffle(ho)
    def wr(n,X,Y):
        G=[[(i,b) for i,(a,b) in enumerate(zip(x,y)) if a!=b] for x,y in zip(X,Y)]
        open(f'd/{n}.txt','w',encoding='utf8').write('\n'.join(X)+'\n'); json.dump(G,open(f'd/{n}.json','w')); print(n,len(X),sum(map(len,G)))
    for t,S in(('dev',dv),('test',ho)):
        S=[s for s in S if '\n' not in s]; wr('gov'+t,S[:500],S[:500]); e=S[500:900]; wr('govsyn'+t,[corrupt(s,r,1) for s in e],e)
        for x in S[:900]: ban|={x[i:i+10] for i in range(len(x)-9)}
    old=[s for s in open('tr/train.txt',encoding='utf8').read().split('\n')]; gv=[s for s,d in g.items() if part(d)>1]
    T=[s for s in old+gv if not any(s[i:i+10] in ban for i in range(len(s)-9))]
    r.shuffle(T); open('tr/train2.txt','w',encoding='utf8').write('\n'.join(T)); print('訓練',len(old),'+',len(gv),'→',len(T))
