import re,sys,subprocess
# Java lets a nested block declare a name that a later switch section declares at section level;
# C# switch sections share one scope. Rename the section-level declaration within its section.
def match(s,i,o,c):
    d=0
    while i<len(s):
        if s[i]==o: d+=1
        elif s[i]==c:
            d-=1
            if d==0: return i
        i+=1
def enclosing_open(s,pos):
    d=0;i=pos
    while i>0:
        i-=1
        if s[i]=='}': d+=1
        elif s[i]=='{':
            if d==0: return i
            d-=1
    return -1
def is_switch(s,o): return re.search(r'switch\s*\([^{;]*\)\s*$', s[max(0,o-300):o]) is not None
def section_end(s,pos,end):
    d=0;i=pos
    while i<end:
        ch=s[i]
        if ch=='{': d+=1
        elif ch=='}': d-=1
        elif d==0 and not re.match(r'\w',s[i-1]) and re.match(r'(case\b|default\s*:)',s[i:i+9]): return i
        i+=1
    return end
def section_start(s,pos,o):
    # last case/default label at depth 0 between o and pos
    d=0;i=pos;last=o+1
    j=o+1
    while j<pos:
        ch=s[j]
        if ch=='{': d+=1
        elif ch=='}': d-=1
        elif d==0 and not re.match(r'\w',s[j-1]) and re.match(r'(case\b|default\s*:)',s[j:j+9]): last=j
        j+=1
    return last
def mask(s):
    out=list(s); i=0; n=len(s)
    while i<n:
        c=s[i]
        if s.startswith('//',i):
            j=s.find('\n',i); j=n if j<0 else j
            for k in range(i,j): out[k]=' '
            i=j; continue
        if s.startswith('/*',i):
            j=s.find('*/',i+2); j=n if j<0 else j+2
            for k in range(i,j):
                if s[k]!='\n': out[k]=' '
            i=j; continue
        if c in '"\'':
            j=i+1
            while j<n and s[j]!=c:
                j+=2 if s[j]=='\\' else 1
            for k in range(i+1,j): out[k]=' '
            i=j+1; continue
        i+=1
    return ''.join(out)
def fix(path,line,name):
    orig=open(path).read(); s=mask(orig)
    L=sum(len(l)+1 for l in s.split('\n')[:line])-1
    for m in re.finditer(r'\b[\w.]+(?:<[^<>;()]*>)?(?:\[\])* (%s)\s*[=;]'%re.escape(name), s):
        D=m.start(1)
        o=enclosing_open(s,D)
        if o<0 or D<=L: continue
        e=match(s,o,'{','}')
        if not (o<L<e): continue
        if is_switch(s,o):
            st=section_start(s,D,o); en=section_end(s,D,e)
            if st<=L<en: continue
        else:
            st=D; en=e
        st=D
        n=1
        while re.search(r'\b%s_%d\b'%(name,n),s): n+=1
        new='%s_%d'%(name,n)
        seg=orig[st:en]; mseg=s[st:en]
        out=[]; last=0
        for mm in re.finditer(r'(?<![\w.])%s\b'%re.escape(name), mseg):
            out.append(seg[last:mm.start()]); out.append(new); last=mm.end()
        out.append(seg[last:])
        orig=orig[:st]+''.join(out)+orig[en:]
        open(path,'w').write(orig)
        print('renamed',path.split('/')[-1],'section decl of',name,'->',new,'for line',line)
        return True
    print('NOFIX',path,line,name); return False
for it in range(30):
    out=subprocess.run(['dotnet','build'],cwd=sys.argv[1],capture_output=True,text=True).stdout
    errs=sorted(set(re.findall(r'(\S+\.cs)\((\d+),\d+\): error CS0136: A local or parameter named \'(\w+)\'',out)))
    if not errs: break
    # a NOFIX for one error is often fixed by renaming the outer declaration for another
    if not any(fix(f,int(l),n) for f,l,n in sorted(errs,key=lambda e:(e[0],-int(e[1])))): break
print('\n'.join(l for l in out.split('\n') if ' error ' in l)[:2500])
