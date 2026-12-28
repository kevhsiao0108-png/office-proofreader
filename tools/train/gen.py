from common import *
import random,gzip,hashlib
D='../../src/Core/Data/'
read={a:b.split(' ') for a,b in (l.rstrip('\n').split('\t')[:2] for l in gzip.open(D+'zh_readings.tsv.gz','rt',encoding='utf8'))}
W={}
for l in gzip.open(D+'zh_words.tsv.gz','rt',encoding='utf8'):
    a,b=l.rstrip('\n').split('\t')[:2]; W[a]=float(b)
ch=collections.Counter()
for w,n in W.items():
    for c in w: ch[c]+=n if len(w)==1 else 0
# 同音詞（注音輸入法選錯詞）；只收常見詞
snd=collections.defaultdict(list)
for w,n in W.items():
    if len(w)==2 and n>=20 and all(c in read for c in w): snd[tuple(read[c][0] for c in w)].append((w,n))
homo={}
for v in snd.values():
    for w,_ in v:
        o=[(x,n**.5) for x,n in v if x!=w and all(b in conf.get(a,{}) for a,b in zip(w,x) if a!=b)]
        if o: homo[w]=o
PAIRS=['的得地','那哪','在再','做作','須需','以已','份分','帶戴','像象','因應','旦但','即既','與予','反返','克剋','消削','副付','採彩','拌伴','待代','到道','度渡','坐座','只指','由尤']
pair=collections.defaultdict(list)
for g in PAIRS:
    for a in g: pair[a]+=[b for b in g if b!=a]
lk=['己已巳','未末','侯候','辦辨辯瓣','拔撥','治冶','住往','因困','代伐','析折拆','貨貸','崇祟','栽裁載','遣遺','緣綠','師帥','績積','燥躁操','幣弊蔽','復複覆','晴睛','狠很','徒徙','興與','買賣','末未','日曰','士土','千干','人入']
look=collections.defaultdict(list)
for g in lk:
    for a in g: look[a]+=[b for b in g if b!=a]
byp={}
for a in conf:
    d=collections.defaultdict(list)
    for b,p in conf[a].items():
        if ch[b]>=30: d[p].append((b,ch[b]**.4))
    byp[a]=d
def pick(r,o): return r.choices([x for x,_ in o],[y for _,y in o])[0]
def corrupt(s,r,k):
    t=list(s); used=set()
    for _ in range(k):
        for _try in range(12):
            z=r.random()
            if z<.18:
                P=[i for i,c in enumerate(s) if c in pair and i not in used]
                if P: i=r.choice(P); t[i]=r.choice(pair[s[i]]); used.add(i); break
            elif z<.40:
                P=[i for i in range(len(s)-1) if s[i:i+2] in homo and i not in used and i+1 not in used]
                if P: i=r.choice(P); t[i:i+2]=pick(r,homo[s[i:i+2]]); used|={i,i+1}; break
            elif z<.44:
                P=[i for i,c in enumerate(s) if c in look and i not in used]
                if P: i=r.choice(P); t[i]=r.choice(look[s[i]]); used.add(i); break
            else:
                p=0.0 if z<.85 else 1.5 if z<.94 else 2.5
                P=[i for i,c in enumerate(s) if byp.get(c,{}).get(p) and i not in used]
                if P: i=r.choice(P); t[i]=pick(r,byp[s[i]][p]); used.add(i); break
    return ''.join(t)
if __name__=='__main__':
    r=random.Random(11)
    # 排除測試文章：任何 10 字片段重複就不用
    import pyarrow.parquet as pq
    from huggingface_hub import hf_hub_download as h
    par={x['paragraph'] for x in pq.read_table(h('MediaTek-Research/TCEval-v2','drcd/test-00000-of-00001.parquet',repo_type='dataset',local_files_only=True)).to_pylist()}
    ban={p[i:i+10] for p in par for i in range(len(p)-9)}
    for n in('office','officeok','s13','s14','s15'):
        for x in load(n)[0]: ban|={x[i:i+10] for i in range(len(x)-9)}
    part=lambda d:int(hashlib.md5(d.encode()).hexdigest(),16)%20
    tr=[];ho=[];dv=[];b=0
    for src in('ly','wiki'):
        for s,d in json.load(open(f'tr/{src}.json',encoding='utf8')).items():
            if any(s[i:i+10] in ban for i in range(len(s)-9)): b+=1; continue
            p=part(d); (ho if p==0 else dv if p==1 else tr).append((src,s))
    print('訓練',len(tr),'開發',len(dv),'保留',len(ho),'排除',b)
    r.shuffle(tr); open('tr/train.txt','w',encoding='utf8').write('\n'.join(s for _,s in tr))
    def wr(n,X,Y):
        G=[[(i,b) for i,(a,b) in enumerate(zip(x,y)) if a!=b] for x,y in zip(X,Y)]
        open(f'd/{n}.txt','w',encoding='utf8').write('\n'.join(X)+'\n'); json.dump(G,open(f'd/{n}.json','w')); print(n,len(X),sum(map(len,G)))
    for tag,S in(('dev',dv),('test',ho)):
        ly=[s for a,s in S if a=='ly']; r.shuffle(ly); c=ly[:600]; wr('ly'+tag,c,c)
        e=ly[600:1100]; wr('lysyn'+tag,[corrupt(s,r,1) for s in e],e)
        al=[s for _,s in S]; r.shuffle(al); X=[];Y=[]
        for g in('的得','得的','那哪','哪那','在再','再在','做作','作做'):
            q=[s for s in al if g[0] in s and s not in Y][:45]
            for s in q:
                i=r.choice([i for i,c in enumerate(s) if c==g[0]]); X.append(s[:i]+g[1]+s[i+1:]); Y.append(s)
        wr('pair'+tag,X,Y)
