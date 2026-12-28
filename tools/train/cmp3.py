from ev import *
import numpy as np,warnings; warnings.filterwarnings('ignore')
from sklearn.linear_model import LogisticRegression
import sys
def rd(S,m):
    X,_=load(S);R=[]
    for l in open(f'd/{S}.{m}',encoding='utf8'):
        i,j,c,s,f=l.rstrip('\n').split('\t'); R.append((int(i),int(j),c,float(s),list(map(float,f.split()))))
    return R
def tab(S,R,sc,T):
    X,_=load(S); q=[{} for _ in X]
    for r,s in zip(R,sc): q[r[0]][r[1]]=(r[2],s)
    return ev(S,q,T,False)
DEV=['s13','s14','cleandev','syndev','lydev','lysyndev','pairdev','govdev','govsyndev']
WT=dict(govdev=5,govsyndev=1.5,s13=.5,s14=.7,cleandev=5,syndev=1.5,lydev=5,lysyndev=1.5,pairdev=1.5)
TEST='lytest cleantest officeok govtest lysyntest syntest pairtest govsyntest office s15'.split()
def fit(m):
    D={S:rd(S,m) for S in DEV}; G={S:load(S)[1] for S in DEV}
    A=np.array([r[4] for S in DEV for r in D[S]]);y=np.array([G[S][r[0]].get(r[1])==r[2] for S in DEV for r in D[S]]);w=np.array([WT[S] for S in DEV for _ in D[S]])
    c=LogisticRegression(C=.3,max_iter=9000).fit(A,y,w); return c.coef_[0],c.intercept_[0]
def sc(R,W): return [float(np.dot(W[0],r[4])+W[1]) for r in R]
def fp(m,W,T): return [tab(S,rd(S,m),sc(rd(S,m),W),T)['cf'] for S in('cleandev','lydev','govdev')]
old=(np.array(list(map(float,open('lr.txt').read().split()[:8]))),float(open('lr.txt').read().split()[8]))
runs=[('0.5版','bert8',old,-.4)]; base=sum(fp('bert8',old,-.4)); print('0.5 開發集誤報句',fp('bert8',old,-.4))
for name,m in [('舊模型重配','bert8')]+[(x,x) for x in sys.argv[1:]]:
    W=fit(m)
    # 門檻：開發集誤報句數不超過 0.5 版
    T=next(t for t in np.arange(-4,8,.05) if sum(fp(m,W,t))<=base); runs.append((name,m,W,T)); print(name,'T=%.2f'%T,'誤報',fp(m,W,T),'權重',repr([round(float(x),5) for x in W[0]]),round(float(W[1]),5))
for S in TEST:
    print(f'{S:10}',' | '.join(f"{n}: "+(f"誤報 {r['cf']}/{r['n']}" if not r['R'] and r['n']==len(load(S)[0]) else f"召回{r['R']:.1%} 精確{r['P']:.1%} 改對{r['C']:.0%}"+(f" 誤報{r['cf']}/{r['n']}" if r['n'] else '')) for n,m,W,T in runs for r in [tab(S,rd(S,m),sc(rd(S,m),W),T)]))
if __name__=='__main__':
    print('--- 開發集（只用這裡選模型）')
    for S in DEV: print(f'{S:10}',' | '.join(f"{n}: 誤報{r['cf']} 召回{r['R']:.1%}" for n,m,W,T in runs for r in [tab(S,rd(S,m),sc(rd(S,m),W),T)]))
