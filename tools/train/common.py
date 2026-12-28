import json,math,collections,pickle,sys,os
def cjk(c): return '\u4e00'<=c<='\u9fff'
conf=collections.defaultdict(dict)
for l in open('conf.tsv',encoding='utf8'):
    a,b,p=l.rstrip('\n').split('\t'); conf[a][b]=float(p)
# 語言模型看得懂前後文，可多檢查這些原本視為同義的字組
for g in ('的得地','那哪','份分','象像','作做','帶戴','須需'):
    for a in g:
        for b in g:
            if a!=b: conf[a].setdefault(b,0.0)
t2s={}
for l in open('../data/cc/STCharacters.txt',encoding='utf8'):
    s,_,t=l.rstrip('\n').partition('\t')
    for x in t.split(' '):
        if x!=s: t2s.setdefault(x,s)
def simp(s): return ''.join(t2s.get(c,c) for c in s)
SETS='s13 s14 cleandev syndev s15 cleantest syntest'.split()
def load(n): return open(f'd/{n}.txt',encoding='utf8').read().rstrip('\n').split('\n'),[dict((i,c) for i,c in g) for g in json.load(open(f'd/{n}.json'))]
def engine(n):
    r=collections.defaultdict(dict)
    for l in open(f'd/{n}.txt.eng',encoding='utf8'):
        a,b,c=l.rstrip('\n').split('\t'); r[int(a)][int(b)]=c
    return r
