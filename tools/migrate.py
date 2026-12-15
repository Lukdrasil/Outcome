"""Rewrites code from Lukdrasil.Error/Result to Lukdrasil.Results 3.

Run it in the root of a clean checkout: python3 migrate.py
It does the mechanical part; the compiler shows the rest. It drops State from results, and
lists every failure whose state decided the HTTP status: give those errors an ErrorKind.
"""
import re,sys,glob,os,collections
left=collections.Counter()
def close(s,i,o,c):
    d=0; q=None
    while i<len(s):
        ch=s[i]
        if q:
            if ch=='\\': i+=1
            elif ch==q: q=None
        elif ch=='"': q='"'
        elif ch==o: d+=1
        elif ch==c:
            d-=1
            if d==0: return i
        i+=1
    raise ValueError
def args(t):
    out=[];d=0;q=None;cur=''
    i=0
    while i<len(t):
        ch=t[i]
        if q:
            cur+=ch
            if ch=='\\': i+=1; cur+=t[i]
            elif ch==q: q=None
        elif ch=='"': q=ch;cur+=ch
        elif ch in '([{<': d+=1;cur+=ch
        elif ch in ')]}' or (ch=='>' and t[i-1]!='='): d-=1;cur+=ch
        elif ch==',' and d==0: out.append(cur.strip());cur=''
        else: cur+=ch
        i+=1
    if cur.strip(): out.append(cur.strip())
    return out
KIND={'Warning':', ErrorKind.Invalid','Info':', ErrorKind.Invalid','Error':''}
def generics(s):
    # Result<X, Error> -> Result<X>
    i=0
    while True:
        m=re.compile(r'\bResult<').search(s,i)
        if not m: return s
        j=m.end()-1; d=0;k=j
        while True:
            if s[k]=='<': d+=1
            elif s[k]=='>' : 
                d-=1
                if d==0: break
            elif s[k] in ';{': k=-1;break
            k+=1
        if k>0:
            a=args(s[j+1:k])
            if len(a)==2 and a[1]=='Error':
                new='' if a[0]=='VoidResult' else '<'+a[0]+'>'
                s=s[:j]+new+s[k+1:]
                i=m.start()+6; continue
            if a==['Error']: s=s[:j]+s[k+1:]
        i=m.end()-1
def builder(s):
    while True:
        m=re.search(r'new ErrorBuilder\(\)',s)
        if not m: return s
        i=m.end(); code='""';kind='';desc='""';da=[]
        while True:
            n=re.compile(r'\s*\.(\w+)\(').match(s,i)
            if not n: break
            e=close(s,n.end()-1,'(',')'); a=args(s[n.end():e]); i=e+1
            if n[1]=='WithCode': code=a[0]
            elif n[1]=='WithSeverity': kind=KIND.get(a[0].split('.')[-1],'')
            elif n[1] in('WithDescription','WithDescriptionText'): desc=a[0]; da=a[1:]
            elif n[1]=='Build':
                da=a or da; break
        if da:
            it=iter(da)
            def rep(mm):
                k=mm[1]; return '{'+(da[int(k)] if k.isdigit() else next(it))+'}'
            if desc.startswith('"'): desc='$'+re.sub(r'\{(\w+)\}',rep,desc)
            else: left['builder-args']+=1
        s=s[:m.start()]+f'new Error({code}, {desc}{kind})'+s[i:]
def errors(s):
    return re.sub(r'((?:new(?: (?:Lukdrasil\.Error\.)?Error)?)\(\s*)((?:[^(),"]|"(?:[^"\\]|\\.)*"|\([^()]*\))+?),(\s*)(?:Lukdrasil\.Error\.)?ErrorSeverity\.(\w+),(\s*)',lambda m:f'{m[1]}{m[2]},{m[5]}\0{m[4]}\0',s)
def finish(s):
    while '\0' in s:
        a=s.index('\0'); b=s.index('\0',a+1); kind=s[a+1:b]; s=s[:a]+s[b+1:]
        d=1;i=a;q=None
        while True:
            ch=s[i]
            if q:
                if ch=='\\': i+=1
                elif ch==q:q=None
            elif ch=='"':q=ch
            elif ch=='(':d+=1
            elif ch==')':
                d-=1
                if d==0:break
            i+=1
        s=s[:i]+KIND[kind]+s[i:]
    return s
for root,ds,fs in os.walk('.'):
    ds[:]=[d for d in ds if d not in('bin','obj','.git','artifacts')]
    for f in fs:
        if not f.endswith(('.cs','.csproj','.razor')): continue
        p=os.path.join(root,f); raw=open(p,'rb').read(); s=raw.decode('utf-8-sig'); o=s
        if not re.search(r'Lukdrasil\.(Error|Result|Validation)\b|\b(Result<|ErrorBuilder|ErrorSeverity|VoidResult)',s): continue
        nl='\r\n' if '\r\n' in s else '\n'; s=s.replace('\r\n','\n')
        if f.endswith('.csproj'):
            s=re.sub(r'.*<PackageReference Include="Lukdrasil\.Error" />\n','',s) if 'Include="Lukdrasil.Result"' in s else s.replace('Lukdrasil.Error','Lukdrasil.Results')
            s=re.sub(r'.*<Using Include="Lukdrasil\.Error" />\n','',s)
            s=s.replace('"Lukdrasil.Result"','"Lukdrasil.Results"')
        else:
            s=builder(s); s=finish(errors(s))
            s=re.sub(r'\bResult<T, Error>\.Success',r'Result<T, Error>.Success',s)
            s=generics(s)
            for n,line in enumerate(s.split('\n'),1):
                if re.search(r'\bState\.(NotFound|Invalid|CriticalError)\b',line): print(f'{p}:{n}: {line.strip()}')
            s=re.sub(r',\s*(?:Lukdrasil\.Result\.)?State\.(Ok|OkWithContent|Created|Error|CriticalError|NotFound|Invalid|NoContent)\b(?=\s*\))','',s)
            s=re.sub(r'(?<=Success\()State\.(Ok|OkWithContent|Created|NoContent)\b(?=\))','',s)
            s=re.sub(r'\bLukdrasil\.(Result|Error)\.(?=[A-Z])','Lukdrasil.Results.',s)
            s=s.replace('using Lukdrasil.Error;\n','using Lukdrasil.Results;\n' if 'using Lukdrasil.Result;' not in s else '')
            s=s.replace('using Lukdrasil.Result;','using Lukdrasil.Results;')
            s=re.sub(r'\bVoidResult\b','Unit',s)
        if s!=o.replace('\r\n','\n'): open(p,'wb').write((b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+s.replace('\n',nl).encode())
if left: print('Error descriptions whose arguments need a manual rewrite:',left['builder-args'])
