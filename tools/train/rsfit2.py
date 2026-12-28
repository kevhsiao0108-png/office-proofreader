from rsfit import *
# 便宜線索先篩；最後的權重
CH=dict(S=['lo','d','g1','g2','w','w0'],R=['lo','d','n1','dup'])
FF=dict(R=['lo','d','res','n1','dup','DS','Am','Bm','C','Cg','D'],S=['lo','d','res','g1','g2','M','T','Os','Ps','DS','Am','Bm','w','w0'])
for k in 'RS':
    D,X,y,g,ok,S,NP=load('rs1.json',k)
    print('==',k);[ev(n,X,y,g,ok,NP,F,L()) for n,F in(('全部',FS[k]),('用',FF[k]))]
    for drop in FF[k]: ev('  去'+drop,X,y,g,ok,NP,[a for a in FF[k] if a!=drop],L(),(4,6,10,15))
    Z=lambda F:np.array([[c[f] for f in F] for c in X])
    b=cross_val_predict(L(),Z(CH[k]),y,groups=g,cv=GroupKFold(5),method='decision_function');a=cross_val_predict(L(),Z(FF[k]),y,groups=g,cv=GroupKFold(5),method='decision_function')
    for cut in(-7,-6,-5,-4,-3.5,-3,-2.5,-2,-1.5,-1): print(cut,'正確句每句細看%.2f'%(sum(ok&(b>cut))/len(set(g[ok]))),'保留 %.1f%%'%(len(set(g[(b>cut)&y&(a>.5)]))/NP*100),'全部 %.1f%%'%(len(set(g[y&(a>.5)]))/NP*100))
    for F in(CH[k],FF[k]):
        m=L().fit(Z(F),y);w=m[-1].coef_[0]/m[0].scale_;print({a:float(b) for a,b in zip(F,w.round(4))},round(float(m[-1].intercept_[0]-(w*m[0].mean_).sum()),4))
