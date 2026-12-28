import torch,time,random,sys,math
from gen2 import *
from transformers import AutoModelForMaskedLM
torch.set_num_threads(4); torch.manual_seed(5); STEPS=int(sys.argv[1]); BS=32
N='m/bert-base-chinese'; m=AutoModelForMaskedLM.from_pretrained('m/ft').train()
V={w.rstrip('\n'):i for i,w in enumerate(open(N+'/vocab.txt',encoding='utf8'))}
for p in m.bert.embeddings.parameters(): p.requires_grad=False
P=[p for p in m.parameters() if p.requires_grad]
o=torch.optim.AdamW([{'params':[p for p in P if p.ndim>1],'weight_decay':.01},{'params':[p for p in P if p.ndim==1],'weight_decay':0}],lr=2.5e-5)
sch=torch.optim.lr_scheduler.LambdaLR(o,lambda s:min((s+1)/80,max(0.05,1-s/STEPS)))
S=open('tr/train2.txt',encoding='utf8').read().split('\n'); r=random.Random(77); t0=time.time(); av=None; step=0
enc=lambda s:[101]+[V.get(c.lower(),100) for c in s]+[102]
while step<STEPS:
    r.shuffle(S); 
    for q in range(0,len(S)-BS*50,BS*50):
        blk=sorted(S[q:q+BS*50],key=len); bs=[blk[i:i+BS] for i in range(0,len(blk),BS)]; r.shuffle(bs)
        for B in bs:
            X=[];sel=[];Y=[];wt=[]; L=max(map(len,B))+2
            for k,s in enumerate(B):
                z=r.random(); nerr=0 if z<.3 else 1 if z<.7 else 2 if z<.87 else 3 if z<.95 else 5
                x=corrupt(s,r,nerr); e=enc(x); g=enc(s); C=[i for i,c in enumerate(s) if cjk(c)]
                bad={i for i in C if x[i]!=s[i]}
                if r.random()<.2:
                    mk=set(r.sample(C,min(3,len(C)))); 
                    for i in mk: e[i+1]=103
                    use=mk|bad
                else: use=bad|set(r.sample(C,min(10,len(C))))|{i for i in C if s[i] in '的得那哪在再做作'}
                for i in use: sel.append(k*L+i+1);Y.append(g[i+1]);wt.append(2. if i in bad else 1.)
                X.append(e+[0]*(L-len(e)))
            ids=torch.tensor(X); 
            with torch.autocast('cpu',dtype=torch.bfloat16):
                h=m.bert(ids,attention_mask=(ids>0).long()).last_hidden_state.reshape(-1,768)[torch.tensor(sel)]; lg=m.cls(h)
            w=torch.tensor(wt); l=(torch.nn.functional.cross_entropy(lg.float(),torch.tensor(Y),reduction='none')*w).sum()/w.sum()
            l.backward(); torch.nn.utils.clip_grad_norm_(P,1.); o.step(); o.zero_grad(); sch.step(); step+=1
            av=l.item() if av is None else .98*av+.02*l.item()
            if step%50==0: print(step,f'{av:.4f} {time.time()-t0:.0f}s',flush=True)
            if step in(STEPS//2,STEPS): m.save_pretrained('m/ft2' if step==STEPS else 'm/ft2-half')
            if step>=STEPS: break
        if step>=STEPS: break
print('完成',flush=True)
