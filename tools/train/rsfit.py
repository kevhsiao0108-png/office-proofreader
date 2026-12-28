import json,sys,numpy as np
from sklearn.linear_model import LogisticRegression as LR
from sklearn.ensemble import HistGradientBoostingClassifier as GB
from sklearn.model_selection import cross_val_predict,GroupKFold
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
FS=dict(R=['lo','d','res','n1','dup','DS','Am','Bm','C','Cg','D','DC'],S=['lo','d','res','g1','g2','M','T','Os','Ps','Pm','DS','Am','Bm','w','w0'],W=['g1','g2','T','M','Ps','Pm','Os','DS','Am','d','fw','fx'])
OLD=dict(R=['lo','d','res'],S=['lo','d','res'],W=['g1','g2','M'])
CL=dict(d=(-2,4),DS=(-10,20),g1=(-15,15),g2=(-15,15),M=(-15,25),T=(-20,0),Os=(-30,0),Ps=(-20,0),Pm=(-12,0),Am=(-12,0),Bm=(-15,0),C=(-15,0),Cg=(0,15),D=(-15,0),DC=(-12,12))
def load(f,k):
    D=json.load(open(f));X=[];y=[];g=[];ok=[];src={};S=[]
    for f_,s,b,t,C in D:
        i=src.setdefault(b or s,len(src))
        for c in C:
            if c['k']!=k or t not in(k,'K'): continue
            c={**c,**{a:min(max(c[a],l),h) for a,(l,h) in CL.items() if a in c}}
            X.append(c);S.append((s,b));g.append(i);ok.append(t=='K')
            y.append(t==k and (s[:c['i']]+(c['x'])+s[c['i']+c['l']:]==b))
    return D,X,np.array(y),np.array(g),np.array(ok),S,sum(d[3]==k for d in D)
def ev(nm,X,y,g,ok,NP,F,m,Ks=(2,4,6,10,15,20)):
    Z=np.array([[c[f] for f in F] for c in X]);s=cross_val_predict(m,Z,y,groups=g,cv=GroupKFold(5),method='decision_function')
    fp={}
    for v,k in zip(s[ok],g[ok]): fp[k]=max(fp.get(k,-99),v)
    L=sorted(fp.values(),reverse=True)+[-99]*40;print(nm,' '.join(f'誤{k}:{len(set(g[(s>L[k])&y]))/NP:.1%}({L[k]:.1f})' for k in Ks));return s
L=lambda:make_pipeline(StandardScaler(),LR(max_iter=4000))
if __name__=='__main__':
    for k in sys.argv[2]:
        D,X,y,g,ok,S,NP=load(sys.argv[1],k);print('==',k,'題',NP,'候選',len(y),'上限 %.1f%%'%(len(set(g[y]))/NP*100))
        ev('舊LR',X,y,g,ok,NP,OLD[k],L());s=ev('新LR',X,y,g,ok,NP,FS[k],L());ev('新GB',X,y,g,ok,NP,FS[k],GB(max_iter=200,max_depth=4,learning_rate=.05,l2_regularization=5,min_samples_leaf=20))
        sh=lambda i:(lambda c,a:a[max(0,c['i']-7):c['i']]+'['+a[c['i']:c['i']+c['l']]+'→'+c['x']+']'+a[c['i']+c['l']:c['i']+c['l']+6]+' %.1f'%s[i])(X[i],S[i][0])
        print(' 正確文章被標：','；'.join(sh(i) for i in np.argsort(-np.where(ok,s,-99))[:20]))
        r=np.random.default_rng(1);bad=[i for i in np.where(y)[0] if s[i]<1];print(' 漏抓：','；'.join(sh(i) for i in r.permutation(bad)[:24]))
