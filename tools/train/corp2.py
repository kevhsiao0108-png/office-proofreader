import sys,re,json,csv,io,tarfile,urllib.request as u,random,hashlib,time
H='https://huggingface.co/datasets/'; t0=time.time(); src=sys.argv[1]; N=int(sys.argv[2]); LIM=int(sys.argv[3])
csv.field_size_limit(10**8)
simp=set(); trad=set()
for l in open('../data/cc/STCharacters.txt',encoding='utf8'):
    s,_,t=l.rstrip('\n').partition('\t'); t=t.split(' ')
    if s not in t: simp.add(s)
def ok(s):
    if not 10<=len(s)<=110: return False
    c=sum('\u4e00'<=x<='\u9fff' for x in s)
    return c/len(s)>.75 and ('，' in s or s[-1] in '。！？') and not any(x in simp for x in s) and not re.search(r'https?:|\d{6}|[|<>{}\\]',s)
def sents(x): return [y.strip() for y in re.findall(r'[^。！？\n\r]+[。！？]?',re.sub(r'<[^>]+>','\n',x))]
out={}; docs=0
def add(doc,text,cap):
    global docs
    S=[s for s in dict.fromkeys(sents(text)) if ok(s)]
    if not S: return
    random.Random(doc).shuffle(S); docs+=1
    for s in S[:cap]: out.setdefault(s,doc)
def op(p): return u.urlopen(u.Request(H+p,headers={'User-Agent':'python'}),timeout=60)
try:
    if src=="gov":
        time.sleep(0)
        with tarfile.open(fileobj=op('aqweteddy/gov-tw-files/resolve/main/csv.tar.gz'),mode='r|gz') as t:
            for m in t:
                if not m.isfile() or m.size>5e6: continue
                b=t.extractfile(m).read()
                try: x=b.decode('utf-8-sig')
                except UnicodeDecodeError:
                    try: x=b.decode('cp950')
                    except UnicodeDecodeError: continue
                try: x='\n'.join(c for r in csv.reader(io.StringIO(x)) for c in r if len(c)>=12)
                except csv.Error: continue
                add(m.name,x,60)
                if len(out)>=N or time.time()-t0>LIM: break
    elif src=='wiki':
        for k in(3,17):
            r=op(f'yuhuanstudio/wikipedia-zh-tw/resolve/main/2023_05_not_clean/wiki_pretrain_dataset_{k}.json'); b=r.read(60_000_000).decode('utf8','ignore')
            if k==3: print(b[:300])
            for i,m in enumerate(re.finditer(r'"(?:text|content)"\s*:\s*"((?:[^"\\]|\\.)*)"',b)):
                try: add(f'w{k}-{i}',json.loads('"'+m[1]+'"'),6)
                except ValueError: pass
                if len(out)>=N: break
    else:
        fs=[s['rfilename'] for s in json.load(u.urlopen('https://huggingface.co/api/datasets/aigrant/taiwan-ly-law-research?blobs=true'))['siblings']]
        fs=[f for f in fs if not f.startswith('html/') and f.split('.')[-1] in('parquet','csv','jsonl')]; print(fs)
        import pyarrow.parquet as pq,pyarrow.csv as pc
        for f in fs:
            b=op('aigrant/taiwan-ly-law-research/resolve/main/'+f).read()
            rows=pq.read_table(io.BytesIO(b)).to_pylist() if f.endswith('parquet') else list(csv.DictReader(io.StringIO(b.decode('utf8')))) if f.endswith('csv') else [json.loads(l) for l in b.decode('utf8').splitlines()]
            for i,r in enumerate(rows): add(f'l{r.get("research_no",i)}',r.get('content') or '',60)
except Exception as e: print('stop',type(e).__name__,e)
json.dump(out,open(f'tr/{src}.json','w',encoding='utf8'),ensure_ascii=False); print(src,docs,'篇',len(out),'句',f'{time.time()-t0:.0f}s'); k=list(out); random.seed(3); print('\n'.join(random.sample(k,min(8,len(k)))))
