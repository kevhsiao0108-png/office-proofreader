import torch,json,sys,copy,time
from transformers import AutoModelForMaskedLM
cjk=lambda c:'\u4e00'<=c<='\u9fff'
torch.set_num_threads(int(sys.argv[2]) if len(sys.argv)>2 else 4)
m=AutoModelForMaskedLM.from_pretrained('m/ft2-mix').eval();K=8
top=copy.deepcopy(m.bert.encoder.layer[K:]);head=torch.nn.Linear(768,4);d=torch.load('m/tag.pt');top.load_state_dict(d['top']);head.load_state_dict(d['head']);top.eval()
V=[w.rstrip('\n') for w in open('m/bert-base-chinese/vocab.txt',encoding='utf8')];I={w:i for i,w in enumerate(V)}
C=torch.tensor([len(w)==1 and cjk(w) for w in V])
enc=lambda s:[101]+[103 if c=='□' else I.get(c.lower(),100) for c in s]+[102]
@torch.no_grad()
def run(S,tag=True,mask=False):
    O=[None]*len(S);o=sorted(range(len(S)),key=lambda i:len(S[i]))
    for q in range(0,len(o),32):
        B=o[q:q+32];L=max(len(S[i]) for i in B)+2;x=torch.zeros(len(B),L,dtype=torch.long)
        for k,i in enumerate(B): e=enc(S[i]);x[k,:len(e)]=torch.tensor(e)
        ma=(1.-(x>0)[:,None,None,:].float())*-1e4
        with torch.autocast('cpu',dtype=torch.bfloat16):
            h=m.bert.embeddings(x)
            for l in m.bert.encoder.layer[:K]: h=l(h,ma);h=h[0] if isinstance(h,tuple) else h
            a=b=h
            if tag:
                for l in top: a=l(a,ma);a=a[0] if isinstance(a,tuple) else a
                t=head(a).float().softmax(-1)
            if mask:
                for l in m.bert.encoder.layer[K:]: b=l(b,ma);b=b[0] if isinstance(b,tuple) else b
        for k,i in enumerate(B):
            r=[t[k,1:len(S[i])+1] if tag else None]
            if mask:
                j=S[i].index('□')+1
                with torch.autocast('cpu',dtype=torch.bfloat16): g=m.cls(b[k,j:j+1])[0]
                r.append(g.float().softmax(-1))
            O[i]=r
    return O
def cands(S,lo=.1):
    """每句的候選：(類別,位置,長度,改成的字串,分數p,修好後該處殘餘可疑度,補字機率)"""
    T=[x[0] for x in run(S)];R=[[] for _ in S];jobs=[]
    for n,(s,t) in enumerate(zip(S,T)):
        for L in range(6,0,-1):
            for i in range(len(s)-2*L+1):
                if s[i:i+L]==s[i+L:i+2*L] and all(map(cjk,s[i:i+L])) and not any(k=='R' and a<i+2*L and i<a+l for k,a,l,*_ in R[n]):
                    p=max(t[i:i+L,1].mean(),t[i+L:i+2*L,1].mean()).item()
                    if p>lo: R[n].append(['R',i,2*L,s[i:i+L],p])
        for i in range(len(s)):
            p=t[i,2].item()
            if p>lo and i+1<len(s) and cjk(s[i]) and cjk(s[i+1]) and s[i]!=s[i+1]: R[n].append(['S',i,2,s[i+1]+s[i],p])
            p=t[i,3].item()
            if p>lo: R[n].append(['M',i,0,'',p]);jobs.append((n,len(R[n])-1,s[:i]+'□'+s[i:]))
    for (n,k,_),(_,g) in zip(jobs,run([j[2] for j in jobs],tag=False,mask=True)) if jobs else []:
        v,ix=g.topk(3);c=R[n][k];c[3]=V[ix[0]] if C[ix[0]] else '';c.append([(V[i],round(a.item(),3)) for a,i in zip(v,ix)])
    ch=[(n,k) for n,r in enumerate(R) for k,c in enumerate(r) if c[3]]
    for (n,k),(t,) in zip(ch,run([S[n][:R[n][k][1]]+R[n][k][3]+S[n][R[n][k][1]+R[n][k][2]:] for n,k in ch])) if ch else []:
        c=R[n][k];a=max(0,c[1]-2);b=c[1]+len(c[3])+2;res=1-t[a:b,0].min().item()
        if c[0]!='M': c.append(None)
        c.append(res)
    return [[c for c in r if c[3]] for r in R]
if __name__=='__main__':
    out={}
    for f in sys.argv[1].split(','):
        t0=time.time()
        if f.startswith('ok:'): S=[l for l in open(f'd/{f[3:]}.txt',encoding='utf8').read().split('\n') if l]
        else: S=[x[1] for x in json.load(open(f'd3_{f}.json'))]
        r=cands(S);json.dump(r,open(f'c3_{f.replace(":","_")}.json','w'),ensure_ascii=False);print(f,len(S),sum(map(len,r)),round(time.time()-t0),'s',flush=True)
