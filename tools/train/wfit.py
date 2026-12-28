from rsfit import *
D,X,y,g,ok,S,NP=load('wp2.json','W')
no=sum(d[3]=='K' for d in D)
for c in X: c['g']=c['g1']+c['g2']
for gc in(-26,-22,-20,-18,-14):
    print(gc,'每句多看(過關者) %.2f'%(sum(ok&(np.array([c['g'] for c in X])>gc))/no),'保留 %.1f%%'%(len(set(g[y&(np.array([c['g'] for c in X])>gc)]))/NP*100))
F=['g','T','M','fw','fx','d'];ev('簡',X,y,g,ok,NP,F,L());ev('M,T',X,y,g,ok,NP,['g','T','M'],L())
F=['g','T','M','DS','Am','fw','fx','d'];ev('中',X,y,g,ok,NP,F,L())
F=['g','T','M'];Z=np.array([[c[f] for f in F] for c in X]);m=L().fit(Z,y);w=m[-1].coef_[0]/m[0].scale_;print('權重',dict(zip(F,w.round(4).tolist())),(m[-1].intercept_[0]-(w*m[0].mean_).sum()).round(4))
