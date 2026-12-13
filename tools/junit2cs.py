#!/usr/bin/env python3
"""Translate a JUnit 4 test (already through j2cs_post) into xUnit form.
usage: junit2cs.py file.cs"""
import re,sys
sys.path.insert(0,'/home/claude/tools')
from j2cs import protect, restore

def split_args(s):
    out=[];d=0;cur=''
    for ch in s:
        if ch in '([{': d+=1
        if ch in ')]}': d-=1
        if ch==',' and d==0: out.append(cur); cur=''; continue
        cur+=ch
    out.append(cur)
    return [a.strip() for a in out]

def find_close(s,i):
    d=0
    while i<len(s):
        if s[i]=='(': d+=1
        elif s[i]==')':
            d-=1
            if d==0: return i
        i+=1
    raise Exception('unbalanced')

def conv(name, args):
    n=len(args)
    if name=='AssertEquals':
        if n==3: return 'Assert.Equal(%s, %s)'%(args[1],args[2])   # message dropped (xUnit has none)
        return 'Assert.Equal(%s, %s)'%(args[0],args[1])
    if name=='AssertArrayEquals':
        if n==3: args=args[1:]
        return 'Assert.Equal(%s, %s)'%(args[0],args[1])
    if name=='AssertNotEquals':
        if n==3: args=args[1:]
        return 'Assert.NotEqual(%s, %s)'%(args[0],args[1])
    if name in ('AssertTrue','AssertFalse'):
        x='True' if name=='AssertTrue' else 'False'
        if n==2: return 'Assert.%s(%s, %s)'%(x,args[1],args[0])
        return 'Assert.%s(%s)'%(x,args[0])
    if name in ('AssertNull','AssertNotNull'):
        x='Null' if name=='AssertNull' else 'NotNull'
        return 'Assert.%s(%s)'%(x,args[-1])
    if name in ('AssertSame','AssertNotSame'):
        x='Same' if name=='AssertSame' else 'NotSame'
        if n==3: args=args[1:]
        return 'Assert.%s(%s, %s)'%(x,args[0],args[1])
    if name=='Fail':
        return 'Assert.Fail(%s)'%(args[0] if n else '""')
    if name=='AssertThrows':
        if n==3: args=args[1:]
        t=re.sub(r'typeof\((.*)\)$',r'\1',args[0]); t=re.sub(r'\.class$','',t)
        lam=args[1].replace('->','=>')
        return 'Assert.ThrowsAny<%s>(%s)'%(t,lam)
    return None

def run(path):
    s=open(path).read()
    s,lits=protect(s)
    out='';i=0
    pat=re.compile(r'(?<![\w.])(?:Assert\.)?([aA]ssertEquals|[aA]ssertArrayEquals|[aA]ssertNotEquals|[aA]ssertTrue|[aA]ssertFalse|[aA]ssertNull|[aA]ssertNotNull|[aA]ssertSame|[aA]ssertNotSame|[fF]ail|[aA]ssertThrows)\(')
    while True:
        m=pat.search(s,i)
        if not m: out+=s[i:]; break
        o=m.end()-1; c=find_close(s,o)
        args=split_args(s[o+1:c]) if s[o+1:c].strip() else []
        r=conv(m.group(1)[0].upper()+m.group(1)[1:],args)
        out+=s[i:m.start()]+(r if r else s[m.start():c+1]); i=c+1
    s=out
    # using (A a = x; B b = y) -> using (A a = x) using (B b = y)
    def fixusing(m):
        decls=[d.strip() for d in m.group(1).split(';') if d.strip()]
        return ' '.join('using (%s)'%d for d in decls)+' {'
    s=re.sub(r'using\s*\(([^(){}]*(?:\([^()]*(?:\([^()]*\))?[^()]*\)[^(){}]*)*)\)\s*\{',fixusing,s)
    s=re.sub(r'\(\)\s*->','() =>',s)
    s=re.sub(r'@Test(\([^)]*\))?\s*\n(\s*)public void',r'[Fact]\n\2public void',s)
    s=re.sub(r'\[Fact\]\n(\s*)public void (\w+)',lambda m:'[Fact]\n%spublic void %s'%(m.group(1),m.group(2)[0].upper()+m.group(2)[1:]),s)
    s=s.replace('@Before\n','// @Before (called from the constructor)\n').replace('@After\n','// @After\n')
    s=re.sub(r'\s+throws [\w., ]+\{',' {',s)
    s=restore(s,lits)
    open(path,'w').write(s)
run(sys.argv[1])
