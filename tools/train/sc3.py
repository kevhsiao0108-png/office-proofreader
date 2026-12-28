import json,sys,bisect
def sc(f,ext,verbose=False,only=None):
    X=json.load(open(f'd3_{f}.json'));st=[0]
    for x in X: st.append(st[-1]+len(x[1])+1)
    E={}
    for l in open(f'd3_{f}.{ext}',encoding='utf8'):
        p=l.rstrip('\n').split('\t')
        if len(p)>2 and p[1]=='中文錯字':
            a,b=p[2][1:-1].split('」→「'); k=int(p[0]); i=bisect.bisect_right(st,k)-1; E.setdefault(i,[]).append((k-st[i],a,b))
    r={}
    for i,(t,bad,good) in enumerate(X):
        fx=False
        for k,a,b in E.get(i,[]): fx|=bad[:k]+b+bad[k+len(a):]==good
        q=r.setdefault(t,[0,0,0]);q[2]+=1;q[0]+=fx if t!='K' else 0;q[1]+=i in E
        if verbose and (t=='K' and i in E or t!='K' and not fx): print(t,bad,E.get(i,''))
    print(f,ext,' '.join(f"{t}:改對{a}/標{b}/{n}" for t,(a,b,n) in r.items()))
if __name__=='__main__':
    for f in sys.argv[2].split(','): sc(f,sys.argv[1],len(sys.argv)>3)
