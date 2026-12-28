import sys; sys.argv=['x','ft28c3']
import io,contextlib
with contextlib.redirect_stdout(io.StringIO()): from cmp3 import *
n0,m0,W0,T0=runs[0]; n1,m1,W1,T1=runs[2]
def best(S,m,W,T):
    q={}
    for r,s in zip(rd(S,m),sc(rd(S,m),W)): q[(r[0],r[1])]=(r[2],round(s-T,2))
    return q
X,G=load('office'); a=best('office',m0,W0,T0); b=best('office',m1,W1,T1)
for i,g in enumerate(G):
    for j,c in g.items():
        u,v=a.get((i,j)),b.get((i,j)); f=lambda z:bool(z and z[1]>=0)
        if f(u)!=f(v): print('舊抓到' if f(u) else '新抓到',X[i].strip(),X[i][j],'→',c,'舊',u,'新',v)
for S in('lytest','officeok','cleantest'):
    X,_=load(S)
    for k,v in best(S,m1,W1,T1).items():
        o=a2.get(k) if (a2:=best(S,m0,W0,T0)) else None
        if v[1]>=0 and not(o and o[1]>=0): print('新誤報',S,X[k[0]][max(0,k[1]-8):k[1]+8].strip(),X[k[0]][k[1]],'→',v)
