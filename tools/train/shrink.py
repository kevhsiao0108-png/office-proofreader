import torch,onnx,numpy as np,random,sys,time,copy
from onnx import numpy_helper as H
from transformers import AutoModelForMaskedLM
from gen3 import *
torch.set_num_threads(4);torch.manual_seed(0)
OUT=sys.argv[1];LO=int(sys.argv[2]);HI=int(sys.argv[3]);TG=int(sys.argv[4]);EM=int(sys.argv[5]);NS=int(sys.argv[6])
O=onnx.load('zh-model-08.onnx');I={i.name:i for i in O.graph.initializer};N={}
for n in O.graph.node:
    if n.op_type=='MatMulInteger' and n.input[1] in I and len(I[n.input[1]].raw_data)>3e5: N[n.name]=n.input[1]
m=AutoModelForMaskedLM.from_pretrained('m/ft2-mix').eval().float()
for p in m.parameters(): p.requires_grad=False
K=8;L=m.bert.encoder.layer;top=copy.deepcopy(L[K:]);top.load_state_dict(torch.load('m/tag.pt')['top'])
V={w.rstrip('\n'):i for i,w in enumerate(open('m/bert-base-chinese/vocab.txt',encoding='utf8'))}
S=[s for s in open('tr/train2.txt',encoding='utf8').read().split('\n') if 12<len(s)<100];r=random.Random(11);S=r.sample(S,NS);X=[]
for s in S:
    z=r.random();q=struct(s,r,r.choice('RSM')) if z<.45 else None
    x=q[0] if q else corrupt(s,r,1) if z<.7 else s
    e=[101]+[V.get(c.lower(),100) for c in x]+[102]
    if r.random()<.6:
        for _ in range(r.choice((1,1,2,3))): e[r.randrange(1,len(e)-1)]=103
    X.append(e)
X.sort(key=len);B=[]
for q in range(0,NS,32):
    b=X[q:q+32];M=max(map(len,b));t=torch.zeros(len(b),M,dtype=torch.long)
    for k,e in enumerate(b): t[k,:len(e)]=torch.tensor(e)
    B.append(t)
masks=[(1.-(t>0)[:,None,None,:].float())*-1e4 for t in B];keep=[(t>0) for t in B]
def fwd(l,hs):
    o=[]
    for h,a in zip(hs,masks): y=l(h,a);o.append(y[0] if isinstance(y,tuple) else y)
    return o
def quant(lin,G,s,k):
    W=lin.weight.data.clone();d=W.shape[1];g=s*k;mx=(127//k)*g
    dead=G.diag()==0;G[dead,dead]=1
    p=torch.argsort(G.diag(),descending=True);W=W[:,p];G=G[p][:,p];G+=torch.eye(d)*.01*G.diag().mean()
    U=torch.linalg.cholesky(torch.cholesky_inverse(torch.linalg.cholesky(G)),upper=True);Q=torch.zeros_like(W);bs=128
    for a in range(0,d,bs):
        b=min(a+bs,d);E=torch.zeros(W.shape[0],b-a)
        for i in range(a,b):
            w=W[:,i];q=torch.minimum(torch.maximum(torch.round(w/g)*g,-mx),mx);Q[:,i]=q;e=(w-q)/U[i,i];E[:,i-a]=e
            if i+1<b: W[:,i+1:b]-=e[:,None]*U[i,i+1:b][None]
        if b<d: W[:,b:]-=E@U[a:b,b:]
    return Q[:,torch.argsort(p)]
def layer(l,hs,pre,k):
    lin=[(n,x) for n,x in l.named_modules() if isinstance(x,torch.nn.Linear)]
    for grp in(('query','key','value'),('attention.output.dense',),('intermediate.dense',),('OUT',)):
        sel=[(n,x) for n,x in lin if (n=='output.dense' if grp==('OUT',) else any(n.endswith(g) for g in grp))]
        G=[0.]; cur=[0]
        def hook(mod,inp,out): y=inp[0][keep[cur[0]]];G[0]=G[0]+y.T@y;cur[0]+=1
        hd=sel[0][1].register_forward_hook(hook);fwd(l,hs);hd.remove()
        for n,x in sel:
            nm=[a for a in N if a.startswith(pre+n.replace('.','/')+'/MatMul')];assert len(nm)==1,(pre,n,nm)
            w=N[nm[0]];s=torch.tensor(H.to_array(I[w.replace('_quantized','_scale')]).astype(np.float32));assert len(s)==x.weight.shape[0]
            Q=quant(x,G[0].clone(),s[:,None][:,0],k);x.weight.data=Q
            z=torch.round(Q/s[:,None]).clamp(-127,127).to(torch.int8).T.contiguous().numpy();assert list(z.shape)==list(I[w].dims);I[w].raw_data=z.tobytes()
    return fwd(l,hs)
t0=time.time()
with torch.no_grad():
    for i in O.graph.initializer:
        if EM>1 and ('word_embeddings' in i.name or i.name=='w_quantized') and len(i.raw_data)>5e5:
            a=H.to_array(i);zn=i.name.replace('_quantized','_zero_point');zp=int(H.to_array(I[zn]).flat[0]);b=np.round((a.astype(np.float32)-zp)/EM)*EM+zp
            lo,hi=(0,255) if a.dtype==np.uint8 else (-128,127);b=np.where(b>hi,b-EM,np.where(b<lo,b+EM,b));i.raw_data=b.astype(a.dtype).tobytes()
    hs=[m.bert.embeddings(t) for t in B]
    for j in range(12):
        if j==K: mid=hs
        hs=layer(L[j],hs,f'/b/encoder/layer.{j}/',LO if j<K else HI);print(j,round(time.time()-t0),flush=True)
    hs=mid
    for j in range(4): hs=layer(top[j],hs,[a for a in N if a.startswith('T/') and f'top.{j}/' in a][0].split(f'top.{j}/')[0]+f'top.{j}/',TG)
onnx.save(O,OUT);print('存',OUT,round(time.time()-t0))
