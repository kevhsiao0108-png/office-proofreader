from rsfit2 import FF
from rsfit import *
D,X,y,g,ok,S,NP=load('rs1.json','S');no=sum(d[3]=='K' for d in D)
Z=lambda F:np.array([[c[f] for f in F] for c in X]);cv=lambda F:cross_val_predict(L(),Z(F),y,groups=g,cv=GroupKFold(5),method='decision_function')
C1=['lo','d','g1','g2','w','w0'];C2=C1+['M','T'];b=cv(C1);c=cv(C2);a=cv(FF['S'])
for u in(-3.5,):
    for v in(-9,-4,-3,-2.5,-2,-1.5,-1,-.5): m=(b>u)&(c>v);print(u,v,'先看 %.3f 細看 %.3f'%(sum(ok&(b>u))/no,sum(ok&m)/no),'保留 %.1f%%'%(len(set(g[m&y&(a>.4)]))/NP*100))
m=L().fit(Z(C2),y);w=m[-1].coef_[0]/m[0].scale_;print(dict(zip(C2,w.round(4).tolist())),(m[-1].intercept_[0]-(w*m[0].mean_).sum()).round(4))
