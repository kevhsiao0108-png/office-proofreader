import numpy as np,collections
from PIL import Image,ImageDraw,ImageFont
from scipy.ndimage import gaussian_filter
from gen import ch,read
from common import *
F=ImageFont.truetype('/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc',48)
V={w.rstrip('\n') for w in open('m/bert-base-chinese/vocab.txt',encoding='utf8')}
from gen import W
tot=collections.Counter()
for w,n in W.items():
    for c in w: tot[c]+=n
C=[c for c,_ in tot.most_common(5200) if cjk(c) and c in V]
def im(c):
    m=Image.new('L',(56,56)); ImageDraw.Draw(m).text((4,0),c,font=F,fill=255); a=gaussian_filter(np.asarray(m,float),1.3)
    return a
A=np.stack([im(c) for c in C])
def norm(x): x=x.reshape(len(x),-1); x=x-x.mean(1,keepdims=True); return (x/(np.linalg.norm(x,axis=1,keepdims=True)+1e-6)).astype('f4')
full=norm(A); parts=[norm(A[:,:,26:]),norm(A[:,:,:24]),norm(A[:,26:,:]),norm(A[:,:26,:])]
f=full@full.T; sc=f.copy()
# 右半（聲旁）或下半相同、整體也相近
for w,p in zip((1.0,.80,.95,.85),parts): sc=np.maximum(sc,w*(p@p.T)*.75+.25*f)
np.fill_diagonal(sc,-1)
idx=np.argsort(-sc,1); pos={c:i for i,c in enumerate(C)}
miss=collections.Counter()
for S in('s13','s14'):
    X,G=load(S)
    for x,g in zip(X,G):
        for j,c in g.items():
            if c not in conf.get(x[j],{}): miss[x[j]+c]+=1
M={k:n for k,n in miss.items() if k not in('他她','她他')}
rank={(a,b):int(np.where(idx[pos[a]]==pos[b])[0][0]) for a,b in M if a in pos and b in pos}
for K in(5,10,20,30,50): print('前',K,'補到',sum(n for k,n in M.items() if rank.get((k[0],k[1]),999)<K),'/',sum(M.values()))
for c in '偶佛聯待辦績拔貨': print(c,''.join(C[i] for i in idx[pos[c]][:10]),end='  ')
K=10; sim={C[i]:[C[j] for j in idx[i][:K]] for i in range(len(C))}
n=0
with open('conf3.tsv','w',encoding='utf8') as o:
    o.write(open('conf2.tsv',encoding='utf8').read().rstrip('\n')+'\n')
    have=set(l.split('\t')[0]+l.split('\t')[1] for l in open('conf2.tsv',encoding='utf8'))
    for a in sim:
        for b in sim[a]:
            if a+b not in have: o.write(f'{a}\t{b}\t2.5\n'); n+=1
json.dump(sim,open('sim.json','w'),ensure_ascii=False); print('\n新增',n)
