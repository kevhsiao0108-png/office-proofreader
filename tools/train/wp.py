from rs import *
from gen2 import homo,W,ch
import gen2
H2={w:[(x,W[x]) for x,_ in o if x[0]!=w[0] and x[1]!=w[1]] for w,o in homo.items()};H2={w:o for w,o in H2.items() if o}
def wcands(s,lp):
    R=[]
    for i in range(len(s)-1):
        w=s[i:i+2]
        if w not in H2: continue
        G=[(float(lp[i,own(x[0])]-lp[i,own(w[0])]),float(lp[i+1,own(x[1])]-lp[i+1,own(w[1])]),x) for x,_ in H2[w]]
        g=max(max(a,-16)+max(b,-16) for a,b,_ in G)
        if g<-26: continue
        f=run([enc(s,(i,i+1))],[i+1,i+2],['lp'])[0]
        T,x=max((float(f[0,own(x[0])]+f[1,own(x[1])]),x) for a,b,x in G)
        O=float(f[0,own(w[0])]+f[1,own(w[1])]);g1,g2=[(a,b) for a,b,y in G if y==x][0]
        if T-O<-1: continue
        b=s[:i]+x+s[i+2:];ks=[k for k in(i-1,i+2) if 0<=k<len(s)];B=pll(s,ks) if ks else [];A=pll(b,ks) if ks else [];P=pll(b,[i,i+1]);Q=pll(s,[i,i+1])
        R.append(dict(k='W',i=i,l=2,x=x,g1=g1,g2=g2,T=T,M=T-O,Ps=sum(P),Pm=min(P),Os=sum(Q),DS=sum(A)-sum(B),Am=min(A,default=-3),d=segd(s,b,i,2,2),fw=math.log(W[w]+1),fx=math.log(W[x]+1)))
    return R
def one(s): return wcands(s,run([enc(s)],list(range(1,len(s)+1)),['lp'])[0])
if __name__=='__main__':
    split,out=sys.argv[2:4];r=random.Random(79);J=[]
    for f in('gov','ly','clean'):
        for l in open(f'd/{f}{split}.txt',encoding='utf8').read().split('\n'):
            l=l[:118]
            if len(l)<10: continue
            J.append((f,l,None,'K'))
            P=[i for i in range(len(l)-1) if l[i:i+2] in H2 and W[l[i:i+2]]>50]
            if P: i=r.choice(P);x=r.choices(*zip(*[(a,b**.5) for a,b in H2[l[i:i+2]]]))[0];J.append((f,l[:i]+x+l[i+2:],l,'W'))
    t0=time.time()
    with ThreadPoolExecutor(4) as ex: C=list(ex.map(lambda j:one(j[1]),J))
    json.dump([(*j,c) for j,c in zip(J,C)],open(out,'w'),ensure_ascii=False);print(len(J),sum(map(len,C)),round(time.time()-t0),'s')
