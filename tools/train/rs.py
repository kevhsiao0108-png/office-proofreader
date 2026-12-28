import re
from miss import *
from gen3 import W,struct
ZH=lambda c:'\u4e00'<=c<='\u9fff'
RD=re.compile(r"(?:好好|(.)一\1一下|([問聽看想說試走坐玩聊談查找等讀寫學吃跑動笑逛])\2|(.著)\3|(恭喜|謝謝|拜託|哈哈|加油)\4|(研究|討論|了解|瞭解|溝通|商量|考慮|參考|休息|認識|學習|活動|整理|檢查|打聽|關心|觀察|體驗|交流|練習|請教|確認|評估|反省|思考|收拾|準備|琢磨|熱鬧|放鬆)\5(?=$|[^\u4e00-\u9fff]|[再看吧後才就嗎]|一下))")
from fit3 import cost
def natural(s,at,n):
    if n<=2 and RD.match(s,at): return True
    w=lambda a,l:a>=0 and a+l<=len(s) and s[a+l-1] not in '的了是' and cost.get(s[a:a+l],99)<15.5
    r=w(at+n,n+1) or n==1 and w(at+n,3)
    return r and (n>1 or w(at-1,2) or w(at-2,3) or w(at-3,4))
lg=lambda p:math.log(min(max(p,1e-4),1-1e-4)/(1-min(max(p,1e-4),1-1e-4)))
def segd(s,b,i,l,m):
    a=max(0,i-6);return (cost_all(s[a:i+l+6])-cost_all(b[a:i+m+6]))/10
def tagres(b,lo,hi):
    t=run([enc(b)],[1],['tag'])[0][0][1:-1];return 1-float(t[max(0,lo):hi,0].min())
own=lambda c:I.get(c.lower(),UN)
def rcands(s,t):
    R=[];used=[0]*len(s)
    for n in range(min(6,len(s)//2),0,-1):
        for i in range(len(s)-2*n+1):
            x=s[i:i+n]
            if x!=s[i+n:i+2*n] or not all(map(ZH,x)) or any(used[i:i+2*n]): continue
            nat=natural(s,i,n)
            if nat: continue
            used[i:i+2*n]=[1]*(2*n);b=s[:i]+s[i+n:]
            p=max(float(t[i:i+n,1].mean()),float(t[i+n:i+2*n,1].mean()))
            L=[i-1] if i else [];Q=[i+2*n] if i+2*n<len(s) else []
            ks=L+Q;B=pll(s,ks) if ks else [];A=pll(b,[k if k<i else k-n for k in ks]) if ks else []
            # 重複的部分整段遮住：原句兩份中的一份，和改後的一份
            N=len(s)+2;f=run([enc(s,range(i+n,i+2*n))],[k+1 for k in range(i+n,i+2*n)],['lp'])[0];C=float(np.mean([f[a,own(c)] for a,c in enumerate(x)]))
            C2=float(np.mean([f[a].max() for a in range(n)]))
            f=run([enc(b,range(i,i+n))],[k+1 for k in range(i,i+n)],['lp'])[0];D=float(np.mean([f[a,own(c)] for a,c in enumerate(x)]))
            R.append(dict(k='R',i=i,l=2*n,x=x,lo=lg(p),d=segd(s,b,i,2*n,n),res=tagres(b,i-2,i+n+2),n1=float(n==1),dup=cost.get(x+x,20)/10,
              DS=sum(A)-sum(B),Am=min(A,default=-3),Bm=min(B,default=-3),C=C,Cg=C2-C,D=D,DC=D-C))
    return R
def scands(s,t,lp):
    R=[]
    for i in range(len(s)-1):
        u,v=s[i],s[i+1]
        if u==v or not(ZH(u) and ZH(v)): continue
        g1=float(lp[i,own(v)]-lp[i,own(u)]);g2=float(lp[i+1,own(u)]-lp[i+1,own(v)]);p=float(t[i,2]);b=s[:i]+v+u+s[i+2:];d=segd(s,b,i,2,2)
        if not(p>.03 or g1+g2>-3 or (d>.4 and p>.003)): continue
        L=[i-1] if i else [];Q=[i+2] if i+2<len(s) else [];ks=L+Q;B=pll(s,ks) if ks else [];A=pll(b,ks) if ks else []
        f=run([enc(s,(i,i+1))],[i+1,i+2],['lp'])[0]
        M=float(f[0,own(v)]+f[1,own(u)]-f[0,own(u)]-f[1,own(v)]);T=float(f[0,own(v)]+f[1,own(u)])
        O=pll(s,[i,i+1]);P=pll(b,[i,i+1])
        R.append(dict(k='S',i=i,l=2,x=v+u,lo=lg(p),d=d,res=tagres(b,i-2,i+4),g1=g1,g2=g2,M=M,T=T,Os=sum(O),Ps=sum(P),Pm=min(P),DS=sum(A)-sum(B),Am=min(A,default=-3),Bm=min(B,default=-3),
          w=float((v+u) in W),w0=float((u+v) in W)))
    return R
def both(s):
    o=run([enc(s)],list(range(1,len(s)+1)),['lp','tag']);t=o[1][0][1:-1];return rcands(s,t)+scands(s,t,o[0])
if __name__=='__main__':
    split,out=sys.argv[2:4];r=random.Random(78);J=[]
    for f in('gov','ly','clean'):
        for l in open(f'd/{f}{split}.txt',encoding='utf8').read().split('\n'):
            l=l[:118]
            if len(l)<10: continue
            J.append((f,l,None,'K'))
            for k in 'RS':
                q=struct(l,r,k)
                if q: J.append((f,q[0],l,k))
    t0=time.time()
    with ThreadPoolExecutor(4) as ex: C=list(ex.map(lambda j:both(j[1]),J))
    json.dump([(*j,c) for j,c in zip(J,C)],open(out,'w'),ensure_ascii=False);print(len(J),sum(map(len,C)),round(time.time()-t0),'s')
