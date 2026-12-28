import torch,time,random,sys,copy
from gen3 import *
from transformers import AutoModelForMaskedLM
torch.set_num_threads(4); torch.manual_seed(5); LIM=float(sys.argv[1]); STEPS=int(sys.argv[2]); BS=48; K=8
m=AutoModelForMaskedLM.from_pretrained('m/ft2-mix').eval()
for p in m.parameters(): p.requires_grad=False
low=m.bert.encoder.layer[:K]; top=copy.deepcopy(m.bert.encoder.layer[K:]).train(); head=torch.nn.Linear(768,4)
P=list(top.parameters())+list(head.parameters())
for p in P: p.requires_grad=True
o=torch.optim.AdamW([{'params':top.parameters(),'lr':5e-5},{'params':head.parameters(),'lr':1e-3}],weight_decay=.01)
sch=torch.optim.lr_scheduler.LambdaLR(o,lambda s:min((s+1)/60,max(.04,1-s/STEPS)))
V={w.rstrip('\n'):i for i,w in enumerate(open('m/bert-base-chinese/vocab.txt',encoding='utf8'))}
enc=lambda s:[101]+[V.get(c.lower(),100) for c in s]+[102]
S=open('tr/train2.txt',encoding='utf8').read().split('\n'); r=random.Random(3); r.shuffle(S)
# 排除測試與開發文章
ban=set()
for f in('gov','ly','clean'):
    for p in('dev','test'):
        for l in open(f'd/{f}{p}.txt',encoding='utf8'): l=l.strip(); ban|={l[i:i+10] for i in range(len(l)-9)}
n0=len(S); S=[s for s in S if len(s)>=10 and not any(s[i:i+10] in ban for i in range(len(s)-9))]; print('訓練句',n0,'→',len(S),flush=True)
def make(s):
    z=r.random(); T=[]
    if z<.4: return s,[]
    if z<.52: return corrupt(s,r,1),[]
    q=struct(s,r,r.choices('RSM',[.27,.33,.40])[0])
    if not q: return s,[]
    if r.random()<.12:
        x=corrupt(q[0],r,1)
        if all(x[k]==q[0][k] for k,_ in q[1]): return x,q[1]
    return q
t0=time.time();step=0;av=None;q=0
wt=torch.tensor([1.,3.,3.,3.])
def save(): torch.save({'top':top.state_dict(),'head':head.state_dict()},'m/tag.pt')
while step<STEPS and time.time()-t0<LIM:
    if q+BS*40>len(S): r.shuffle(S);q=0
    blk=sorted(S[q:q+BS*40],key=len);q+=BS*40;bs=[blk[i:i+BS] for i in range(0,len(blk),BS)];r.shuffle(bs)
    for B in bs:
        D=[make(s) for s in B];L=max(len(x) for x,_ in D)+2
        ids=torch.zeros(len(D),L,dtype=torch.long);y=torch.full((len(D),L),-100)
        for k,(x,t) in enumerate(D):
            e=enc(x);ids[k,:len(e)]=torch.tensor(e);y[k,1:len(e)-1]=0
            for i,c in t: y[k,i+1]=c
        a=(ids>0).long();ma=(1.-a[:,None,None,:].float())*-1e4
        with torch.autocast('cpu',dtype=torch.bfloat16):
            with torch.no_grad():
                h=m.bert.embeddings(ids)
                for l in low: h=l(h,ma); h=h[0] if isinstance(h,tuple) else h
            for l in top: h=l(h,ma); h=h[0] if isinstance(h,tuple) else h
            g=head(h)
        loss=torch.nn.functional.cross_entropy(g.float().view(-1,4),y.view(-1),weight=wt)
        loss.backward();torch.nn.utils.clip_grad_norm_(P,1.);o.step();o.zero_grad();sch.step();step+=1
        av=loss.item() if av is None else .97*av+.03*loss.item()
        if step%50==0: print(step,f'{av:.4f} {time.time()-t0:.0f}s',flush=True)
        if step%400==0: save()
        if step>=STEPS or time.time()-t0>LIM: break
save();print('完成',step,flush=True)
