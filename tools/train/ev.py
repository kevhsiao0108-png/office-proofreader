from common import *
def ev(S,score,T,eng=True,detail=False):
    """score[i]={j:(字,分數)}；與現有引擎取聯集"""
    X,G=load(S);E=engine(S) if eng else {}
    tp=ok=fl=tot=cf=0
    for i,g in enumerate(G):
        h={j:c for j,(c,s) in score[i].items() if s>T} if score else {}
        h={**h,**E.get(i,{})} if eng else h
        tot+=len(g);fl+=len(h);t=[j for j in h if j in g];tp+=len(t);ok+=sum(h[j]==g[j] for j in t)
        if not g and h: cf+=1
    return dict(P=tp/max(fl,1),R=tp/max(tot,1),C=ok/max(tp,1),fl=fl,cf=cf,n=sum(not g for g in G))
def show(S,r): return f"{S}: 精確{r['P']:.0%} 召回{r['R']:.0%} 標{r['fl']} 誤報句{r['cf']}/{r['n']}"
