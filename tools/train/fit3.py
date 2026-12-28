import json,math,sys,numpy as np
from gen3 import W
_al={w:n for w,n in W.items() if len(w)==1}
for w,n in W.items():
    if len(w)==2:
        for c in set(w):
            if c in _al:_al[c]-=n
_c={w:(max(_al[w],n*.02) if len(w)==1 else n) for w,n in W.items()}
_t=math.log(sum(n+.5 for n in _c.values()));cost={w:_t-math.log(n+.5) for w,n in _c.items()};UNK=_t-math.log(.5)
def seg(s):
    n=len(s);b=[0]+[1e9]*n;p=[0]*(n+1)
    for i in range(1,n+1):
        for l in range(1,min(6,i)+1):
            c=cost.get(s[i-l:i],UNK if l==1 else 1e9)
            if b[i-l]+c<b[i]: b[i]=b[i-l]+c;p[i]=i-l
    o=[];i=n
    while i: o.append((p[i],i));i=p[i]
    return o[::-1]
D=['gov','ly','clean']
ap=lambda s,c:s[:c[1]]+c[3]+s[c[1]+c[2]:]
def lex(s,a,b): return sum(cost.get(s[u:v],UNK) for u,v in seg(s) if v>a and u<b)
def cost_all(s): return sum(cost.get(s[u:v],UNK) for u,v in seg(s))
def feat(s,c):
    a=max(0,c[1]-6);b=c[1]+c[2]+6; x=s[a:b]; y=s[a:c[1]]+c[3]+s[c[1]+c[2]:b]
    p=min(max(c[4],1e-4),1-1e-4); lo=math.log(p/(1-p)); d=(cost_all(x)-cost_all(y))/10
    q=c[5][0][1] if c[0]=='M' else 0
    single=0
    if c[0]=='M':  # 補上的字是否和鄰字成詞
        g=seg(y);k=c[1]-a;single=float(any(u<=k<v and v-u>1 for u,v in g))
    if c[0]=='S': single=float(s[c[1]:c[1]+2] in W)
    return [lo,d,c[6],math.log(q+1e-3) if c[0]=='M' else 0,single]
def load(sfx):
    E=[];O=[]
    for f in D:
        X=json.load(open(f'd3_{f}{sfx}.json'));c=json.load(open(f'c3_{f}{sfx}.json'));E+=[(t,a,b,r) for (t,a,b),r in zip(X,c)]
        S=[l for l in open(f'd/{f}{sfx}.txt',encoding='utf8').read().split('\n') if l];O+=list(zip(S,json.load(open(f'c3_ok_{f}{sfx}.json'))))
    return E,O
if __name__=='__main__':
    from sklearn.linear_model import LogisticRegression as LR
    from sklearn.model_selection import cross_val_predict,GroupKFold
    E,O=load('dev')
    for t in 'RSM':
        X=[];y=[];g=[];w=[]
        for i,(tt,a,b,r) in enumerate(E):
            for c in r:
                if c[0]==t: X.append(feat(a,c));y.append(ap(a,c)==b);g.append(i)
        n=len(E)
        for i,(s,r) in enumerate(O):
            for c in r:
                if c[0]==t: X.append(feat(s,c));y.append(False);g.append(n+i)
        X=np.array(X);y=np.array(y);g=np.array(g);m=LR(max_iter=2000);s=cross_val_predict(m,X,y,groups=g,cv=GroupKFold(5),method='decision_function');m.fit(X,y)
        T=sum(e[0]==t for e in E);print(t,'候選',len(y),'權重',[round(v,3) for v in m.coef_[0]],round(m.intercept_[0],3))
        for k in(0,2,4,6,10,15,20,30):
            fs={}
            for v,q in zip(s,g):
                if q>=n: fs[q]=max(fs.get(q,-99),v)
            L=sorted(fs.values(),reverse=True);th=L[k]+1e-6 if k<len(L) else -99
            print(f'   誤報{k}/2000: 改對 {len(set(g[(s>th)&y]))/T:.0%} 門檻{th:.2f}',end='')
        print()
        idx=np.argsort(-s); print('   ',[ (lambda ss,c:ss[max(0,c[1]-3):c[1]]+'['+ss[c[1]:c[1]+c[2]]+'→'+c[3]+']'+ss[c[1]+c[2]:c[1]+c[2]+3])(*[(q,c) for q,r in O for c in r if c[0]==t][j-sum(1 for z in g if z<n)]) for j in idx if g[j]>=n][:14])
