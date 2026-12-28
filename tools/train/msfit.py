"""漏字評分：讀 miss.py 產生的候選，以交叉驗證比較特徵並列出權重（SentenceModel.CheckMissing 使用）。"""
import json,sys,numpy as np
from sklearn.linear_model import LogisticRegression as LR
from sklearn.ensemble import HistGradientBoostingClassifier as GB
from sklearn.model_selection import cross_val_predict,GroupKFold
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
D=json.load(open(sys.argv[1]));X=[];y=[];g=[];ok=[];src={}
BASE=['lo','q','d','inw','res'];
for f,s,b,C in D:
    k=src.setdefault(b or s,len(src))
    for c in C:
        c['q']=np.log(np.exp(c['q'])+1e-3)
        X.append(c);y.append(b is not None and s[:c['i']]+c['w']+s[c['i']:]==b);g.append(k);ok.append(b is None)
y=np.array(y);g=np.array(g);ok=np.array(ok);NP=sum(b is not None for _,_,b,_ in D);NO=sum(b is None for _,_,b,_ in D)
for c in X:
    for a in 'lr': c['D'+a]=max(-3,min(12,c['A'+a]-c['B'+a]))
    c['DS']=max(-5,min(20,c['As']-c['Bs']));c['Bm']=max(-15,min(c['Bl'],c['Br']));c['Am']=max(-15,min(c['Al'],c['Ar']));c['dq']=min(6,c['q']-c['q2'])
def ev(name,F,m,show=False):
    Z=np.array([[c[f] for f in F] for c in X]);s=cross_val_predict(m,Z,y,groups=g,cv=GroupKFold(5),method='decision_function')
    fp={}
    for v,k in zip(s[ok],g[ok]): fp[k]=max(fp.get(k,-99),v)
    L=sorted(fp.values(),reverse=True)
    print(name,' '.join(f'誤{k}:{len(set(g[(s>L[k])&y&~ok]))/NP:.1%}' for k in(2,4,6,10,15,20,30)));return s
N=BASE+['Dl','Dr','DS','Bm','Am','dq']
print(NP,NO,'候選',len(y),'可改對上限',len(set(g[y]))/NP)
L=lambda:make_pipeline(StandardScaler(),LR(max_iter=3000))
ev('原特徵LR',BASE,L());s=ev('新特徵LR',N,L());ev('新特徵GB',N,GB(max_iter=150,max_depth=4,learning_rate=.06,l2_regularization=5,min_samples_leaf=30))
for i in np.argsort(-np.where(ok,s,-99))[:22]:
    c=X[i];S=[z for z in D if src[z[2] or z[1]]==g[i] and z[2] is None][0][1];print('  ',round(s[i],1),S[max(0,c['i']-10):c['i']]+'[+'+c['w']+']'+S[c['i']:c['i']+8])
m=L().fit(np.array([[c[f] for f in N] for c in X]),y);print(dict(zip(N,m[-1].coef_[0].round(2))))
C=['lo','q','d','inw','dq'] # 便宜線索，用來先篩
for F in(C,N):
    m=L().fit(np.array([[c[f] for f in F] for c in X]),y);w=m[-1].coef_[0]/m[0].scale_;print('原始尺度權重',dict(zip(F,w.round(4))),'常數',round(m[-1].intercept_[0]-(w*m[0].mean_).sum(),4))
