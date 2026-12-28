from gen2 import *
import math
tot=sum(W.values()); cost={w:math.log(tot)-math.log(n+.5) for w,n in W.items()}; UNK=math.log(tot)+1
al={c:W.get(c,0) for c in read}
for w,n in W.items():
    if len(w)==2:
        for c in set(w):
            if c in al: al[c]=max(al[c]-n,W.get(c,0)*.02)
def seg(s):
    n=len(s);b=[0]+[1e9]*n;p=[0]*(n+1)
    for i in range(1,n+1):
        for l in range(1,min(6,i)+1):
            w=s[i-l:i];c=cost.get(w,UNK if l==1 else 1e9)
            if b[i-l]+c<b[i]: b[i]=b[i-l]+c;p[i]=i-l
    o=[];i=n
    while i: o.append((p[i],i));i=p[i]
    return o[::-1]
SOFT=set('的了之等也都就而並且亦還即所又再更最其此該一個')
REDUP={w for w in W if len(w)==2 and w[0]==w[1]}
allc=lambda x:all(cjk(c) for c in x)
def struct(s,r,t):
    """傳回 (錯句, 標記[(位置,類別)])；類別 1 多出來的字(標在後一份) 2 與下一字顛倒 3 這個字前面少字"""
    g=seg(s); n=len(s)
    for _ in range(25):
        if t=='R':
            z=r.random()
            if z<.45: i=r.randrange(n);j=i+1
            elif z<.88:
                q=[(a,b) for a,b in g if b-a>=2]
                if not q: continue
                i,j=r.choice(q)
            else:
                k=r.randrange(len(g)); i=g[k][0]; j=g[min(k+1,len(g)-1)][1]
                if not 3<=j-i<=6: continue
            x=s[i:j]
            if not allc(x) or (j-i==1 and (x+x in REDUP or x in '一二三四五六七八九十零○百千')) or s[j:j+len(x)]==x or s[max(0,i-len(x)):i]==x: continue
            return s[:j]+x+s[j:],[(k,1) for k in range(j,j+len(x))]
        if t=='S':
            z=r.random()
            if z<.5:
                q=[(a,b) for a,b in g if b-a==2]
                if not q: continue
                i=r.choice(q)[0]
            else: i=r.randrange(n-1)
            x,y=s[i],s[i+1]
            if not allc(x+y) or x==y or W.get(y+x,0)>=20: continue
            # 「再也不」這類對調後仍成立的，以整段斷詞成本把關
            a=max(0,i-4);b=min(n,i+6);c0=sum(cost.get(s[a:b][u:v],UNK) for u,v in seg(s[a:b]));w=s[a:i]+y+x+s[i+2:b];c1=sum(cost.get(w[u:v],UNK) for u,v in seg(w))
            if c1<c0+1.5: continue
            return s[:i]+y+x+s[i+2:],[(i,2)]
        if t=='M':
            k=r.randrange(len(g)); a,b=g[k]; w=s[a:b]
            if not allc(w): continue
            if b-a==1:
                if w in SOFT or r.random()<.35: continue
                i=a
            else:
                i=r.randrange(a,b); left=s[a:i]+s[i+1:b]
                if b-a==2 and al.get(left,0)>=W[w]: continue
                if b-a>2 and W.get(left,0)*3>=W[w]: continue
            if i+1>=n: continue
            if s[i]==s[i-1:i] or s[i]==s[i+1]: continue
            return s[:i]+s[i+1:],[(i,3)]
    return None
if __name__=='__main__':
    r=random.Random(5)
    for f in('gov','ly','clean'):
        for p in('dev','test'):
            L=[l for l in open(f'd/{f}{p}.txt',encoding='utf8').read().split('\n') if len(l)>=10]; o=[]
            r.shuffle(L)
            for i,l in enumerate(L[:360]):
                t='RSM'[i%3]; q=struct(l,r,t)
                if q: o.append((t,q[0],l))
            json.dump(o,open(f'd3_{f}{p}.json','w'),ensure_ascii=False); open(f'd3_{f}{p}.txt','w').write('\n'.join(x[1] for x in o)+'\n')
            print(f,p,len(o)); 
            if p=='dev':
                for x in o[:9]: print('  ',x[0],x[1][:60])
