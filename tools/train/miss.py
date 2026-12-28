import json,random,sys,math,numpy as np,onnxruntime as ort,time
from concurrent.futures import ThreadPoolExecutor
from gen3 import struct
from fit3 import cost_all,seg
MODEL=sys.argv[1] if len(sys.argv)>1 else '../zh-model-081.onnx'
VS=[l.rstrip('\n') for l in open('vocab_small.txt',encoding='utf8')];I={w:i for i,w in enumerate(VS)};MK=I['[MASK]'];UN=I['[UNK]']
cj=np.array([len(w)==1 and '\u4e00'<=w<='\u9fff' for w in VS])
o=ort.SessionOptions();o.intra_op_num_threads=1;S=ort.InferenceSession(MODEL,o)
enc=lambda s,m=():[I['[CLS]']]+[MK if k in m else I.get(c.lower(),UN) for k,c in enumerate(s)]+[I['[SEP]']]
def run(rows,sel,out):
    x=np.array(rows,dtype=np.int64);return S.run(out,dict(ids=x,att=np.ones_like(x),sel=np.array(sel,dtype=np.int64)))
def pll(s,ks):
    """ks 各字遮住後的對數機率"""
    n=len(s)+2;lp=run([enc(s,(k,)) for k in ks],[a*n+k+1 for a,k in enumerate(ks)],['lp'])[0]
    return [float(lp[a,I.get(s[k].lower(),UN)]) for a,k in enumerate(ks)]
def cands(s,gate):
    t=run([enc(s)],[1],['tag'])[0][0][1:-1];R=[]
    for i in range(1,len(s)):
        p=float(t[i,3])
        if p<=gate: continue
        g=run([enc(s[:i]+'□'+s[i:],(i,))],[i+1],['lp'])[0][0];ix=np.argsort(-g)[:3]
        if not cj[ix[0]]: continue
        w=VS[ix[0]];b=s[:i]+w+s[i:]
        L=[k for k in(i-2,i-1) if k>=0];Rr=[k for k in(i,i+1) if k<len(s)]
        B=pll(s,L+Rr);A=pll(b,L+[k+1 for k in Rr]);nl=len(L)
        ta=run([enc(b)],[1],['tag'])[0][0][1:-1];res=1-float(ta[max(0,i-2):i+3,0].min())
        a=max(0,i-6);x=s[a:i+6];y=s[a:i]+w+s[i:i+6];k=i-a
        inw=float(any(u<=k<v and v-u>1 for u,v in seg(y)))
        R.append(dict(i=i,w=w,lo=math.log(max(p,1e-4)/max(1-p,1e-4)),q=float(g[ix[0]]),q2=float(g[ix[1]]),d=(cost_all(x)-cost_all(y))/10,inw=inw,res=res,
          Bl=B[nl-1],Al=A[nl-1],Br=B[nl],Ar=A[nl],Bs=sum(B),As=sum(A),end=float(i>=len(s)-1),
          nb=float(sum(float(t[j,3]) for j in(i-1,i+1) if 0<=j<len(s))),sw=float(max(t[max(0,i-2):i+2,1].max(),t[max(0,i-2):i+2,2].max()))))
    return R
if __name__=='__main__':
    r=random.Random(77);J=[]
    for f in('gov','ly','clean'):
        for l in open(f'd/{f}dev.txt',encoding='utf8').read().split('\n'):
            l=l[:118]
            if len(l)<10: continue
            J.append((f,l,None))
            for _ in range(1):
                q=struct(l,r,'M')
                if q: J.append((f,q[0],l))
    t0=time.time()
    with ThreadPoolExecutor(4) as ex: C=list(ex.map(lambda j:cands(j[1],.05),J))
    json.dump([(*j,c) for j,c in zip(J,C)],open(sys.argv[2],'w'),ensure_ascii=False);print(len(J),sum(map(len,C)),round(time.time()-t0),'s')
