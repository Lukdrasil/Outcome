"""Rewrites code from Lukdrasil.Error/Result to Lukdrasil.Outcome 3.

Run it in the root of a clean checkout: python3 migrate.py [own error types]
Example: python3 migrate.py OrderError
The own error types are the ones you use as the second type argument of Result. Turn them into
records that derive from a library error first, see MIGRATION.md.
It does the mechanical part; the compiler shows the rest. It drops State from results, and
lists every failure whose state decided the HTTP status: build those errors with
Error.NotFound, Error.Conflict and the others.
"""
import re,sys,glob,os,collections
left=collections.Counter()
OWN={'Error',*sys.argv[1:]}
def close(text,start,opening,closing):
    """The index of the bracket that closes the one at start, skipping string literals."""
    depth=0
    quote=None
    i=start
    while i<len(text):
        ch=text[i]
        if quote:
            if ch=='\\': i+=1
            elif ch==quote: quote=None
        elif ch=='"': quote='"'
        elif ch==opening: depth+=1
        elif ch==closing:
            depth-=1
            if depth==0: return i
        i+=1
    raise ValueError
def args(text):
    """The comma-separated arguments of text, ignoring commas inside brackets and string literals."""
    parts=[]
    depth=0
    quote=None
    current=''
    i=0
    while i<len(text):
        ch=text[i]
        if quote:
            current+=ch
            if ch=='\\':
                i+=1
                current+=text[i]
            elif ch==quote: quote=None
        elif ch=='"':
            quote=ch
            current+=ch
        elif ch in '([{<':
            depth+=1
            current+=ch
        elif ch in ')]}' or (ch=='>' and text[i-1]!='='):
            depth-=1
            current+=ch
        elif ch==',' and depth==0:
            parts.append(current.strip())
            current=''
        else: current+=ch
        i+=1
    if current.strip(): parts.append(current.strip())
    return parts
KIND={'Warning':'Error.Invalid(','Info':'Error.Invalid('}
FAILURE='Error.Failure('
def generics(s):
    # Result<X, Error> -> Result<X>, Result<VoidResult, Error> -> Result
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
            if len(a)==2 and a[1].split('.')[-1] in OWN:
                new='' if a[0].split('.')[-1] in('VoidResult','Unit') else '<'+a[0]+'>'
                s=s[:j]+new+s[k+1:]
                i=m.start()+6; continue
            if a==['Error']: s=s[:j]+s[k+1:]
        i=m.end()-1
def builder(s):
    while True:
        m=re.search(r'new ErrorBuilder\(\)',s)
        if not m: return s
        i=m.end(); code='""';kind=FAILURE;desc='""';da=[]
        while True:
            n=re.compile(r'\s*\.(\w+)\(').match(s,i)
            if not n: break
            e=close(s,n.end()-1,'(',')'); a=args(s[n.end():e]); i=e+1
            if n[1]=='WithCode': code=a[0]
            elif n[1]=='WithSeverity': kind=KIND.get(a[0].split('.')[-1],FAILURE)
            elif n[1] in('WithDescription','WithDescriptionText'): desc=a[0]; da=a[1:]
            elif n[1]=='Build':
                da=a or da; break
        if da:
            it=iter(da)
            def rep(mm):
                k=mm[1]; return '{'+(da[int(k)] if k.isdigit() else next(it))+'}'
            if desc.startswith('"'): desc='$'+re.sub(r'\{(\w+)\}',rep,desc)
            else: left['builder-args']+=1
        s=s[:m.start()]+f'{kind}{code}, {desc})'+s[i:]
def errors(s):
    return re.sub(r'\bnew(?: (?:Lukdrasil\.Error\.)?Error)?\((\s*)((?:[^(),"]|"(?:[^"\\]|\\.)*"|\([^()]*\))+?),(\s*)(?:Lukdrasil\.Error\.)?ErrorSeverity\.(\w+),\s*',
        lambda m:f'{KIND.get(m[4],FAILURE)}{m[1]}{m[2]},{m[3]}',s)
# Every state but the successes and State.Error decided the status of a failure.
DECIDING='Forbidden|Unauthorized|Invalid|NotFound|CriticalError|Unavailable'
for root,ds,fs in os.walk('.'):
    ds[:]=[d for d in ds if d not in('bin','obj','.git','artifacts')]
    for f in fs:
        if not f.endswith(('.cs','.csproj','.razor')): continue
        p=os.path.join(root,f); raw=open(p,'rb').read(); s=raw.decode('utf-8-sig'); o=s
        if not re.search(r'Lukdrasil\.(Error|Result|Validation|Outcome)\b|\bValidation\.(Error|Fluent)\b|\b(Result<|ErrorBuilder|ErrorSeverity|VoidResult)',s): continue
        nl='\r\n' if '\r\n' in s else '\n'; s=s.replace('\r\n','\n')
        if f.endswith('.csproj'):
            for tag in 'PackageReference','Using':
                # The first of the old packages becomes the new one, the others go.
                first=iter([True])
                s=re.sub(rf'.*<{tag} Include="(?:Lukdrasil\.(?:Error|Result|Validation(?:\.Fluent)?)|Validation\.(?:Error|Fluent))"[^>]*/>\n',
                    lambda m:re.sub(r'Include="[^"]+"','Include="Lukdrasil.Outcome"',m[0]) if next(first,False) else '',s)
        else:
            s=builder(s); s=errors(s)
            s=re.sub(r'\bResult<T, Error>\.Success',r'Result<T, Error>.Success',s)
            s=re.sub(r'\bValidationResult<',r'Result<',s)
            s=generics(s)
            s=re.sub(r'cref="Result\{(\w+), ?\w+\}',r'cref="Result{\1}',s)
            for n,line in enumerate(s.split('\n'),1):
                if re.search(rf'\bState\.({DECIDING})\b',line): print(f'{p}:{n}: {line.strip()}')
            s=re.sub(rf',\s*(?:Lukdrasil\.Result\.)?State\.(Ok|OkWithContent|Created|NoContent|Error|{DECIDING})\b(?=\s*\))','',s)
            s=re.sub(r'(?<=Success\()State\.(Ok|OkWithContent|Created|NoContent)\b(?=\))','',s)
            s=re.sub(r'\bLukdrasil\.(Result|Error)\.(?=[A-Z])','Lukdrasil.Outcome.',s)
            first=iter([True])
            s=re.sub(r'(?m)^using (?:Lukdrasil\.(?:Error|Result)|Validation\.(?:Error|Fluent));\n',
                lambda m:'using Lukdrasil.Outcome;\n' if next(first,False) else '',s)
            s=re.sub(r'\bVoidResult\b','Unit',s)
            s=re.sub(r'\bResult\.Success\(new (?:[\w.]+\.)?(?:VoidResult|Unit)\(\)\)','Result.Success()',s)
        if s!=o.replace('\r\n','\n'): open(p,'wb').write((b'\xef\xbb\xbf' if raw.startswith(b'\xef\xbb\xbf') else b'')+s.replace('\n',nl).encode())
if left: print('Error descriptions whose arguments need a manual rewrite:',left['builder-args'])
