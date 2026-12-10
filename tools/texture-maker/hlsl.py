# GLSL text -> HLSL text.
import re,sys,json,os
WORDS={'line':'line_','point':'point_','sample':'sample_','triangle':'triangle_','pass':'pass_','texture':'texture_','half':'half_','linear':'linear_','noise':'noise_','vector':'vector_','matrix':'matrix_','technique':'technique_','string':'string_','compile':'compile_','centroid':'centroid_'}
def strip(t):
    t=re.sub(r'/\*.*?\*/','',t,flags=re.S); return re.sub(r'//[^\n]*','',t)
def close(t,i,o='(',c=')'):
    d=0
    while i<len(t):
        if t[i]==o: d+=1
        elif t[i]==c:
            d-=1
            if d==0: return i+1
        i+=1
    return len(t)
def right(t,i):  # end of the unary expression that starts at i
    while i<len(t) and t[i] in ' \t\n-+!': i+=1
    s=i
    if i<len(t) and t[i]=='(': i=close(t,i)
    else:
        m=re.match(r'[\w.]+',t[i:]); i+=m.end() if m else 1
    while i<len(t):
        if t[i]=='(' : i=close(t,i)
        elif t[i]=='[': i=close(t,i,'[',']')
        elif t[i]=='.' : i+=re.match(r'\.\w*',t[i:]).end()
        else: break
    return i
def left(t,i):   # start of the primary expression that ends at i
    while i>0 and t[i-1] in ' \t\n': i-=1
    while i>0:
        ch=t[i-1]
        if ch in ')]':
            d=0;o='([' [ch==']']
            while i>0:
                i-=1
                if t[i]==ch:d+=1
                elif t[i]==o:
                    d-=1
                    if d==0:break
            if i>0 and (t[i-1].isalnum() or t[i-1] in '_)].'): continue
            break
        elif ch.isalnum() or ch in '_.':
            while i>0 and (t[i-1].isalnum() or t[i-1] in '_.'): i-=1
            if i>0 and t[i-1] in ')]' and t[i]=='.': continue
            break
        else: break
    return i
def muls(t,vars):
    names=r'\b(?:m2|m3|m4|rotate2d|lookat|setCamera|'+'|'.join(map(re.escape,sorted(vars)) or ['zzz'])+r')\b'
    def ismat(e):
        e=e.strip()
        m=re.match(names,e)
        if not m: return False
        r=e[m.end():].strip()
        if r.startswith('('): r=r[close(r,0):].strip()
        return r==''
    i=0
    while True:
        i=t.find('*',i)
        if i<0: return t
        if t[i+1:i+2]=='=':
            e=right(t,i+2); r=t[i+2:e]
            if ismat(r):
                l=left(t,i); L=t[l:i].strip(); t=t[:l]+f'{L} = mul({r.strip()}, {L})'+t[e:]
        else:
            e=right(t,i+1); r=t[i+1:e]; l=left(t,i); L=t[l:i]
            if ismat(L) or ismat(r): t=t[:l]+f'mul({r.strip()}, {L.strip()})'+t[e:]; i=l; continue
        i+=1
def conv(t,vars,top=True):
    t=strip(t)
    t=re.sub(r'^\s*precision .*$','',t,flags=re.M); t=re.sub(r'\b(highp|mediump|lowp)\b','',t)
    t=re.sub(r'#ifndef saturate.*?#endif','',t,flags=re.S); t=re.sub(r'#extension.*','',t)
    t=re.sub(r'\bconst in\b','in',t); t=re.sub(r'\bin const\b','in',t)
    t=re.sub(r'\bfloat\s*\[\s*\d*\s*\]\s*\(','FLOATARRAY(',t)
    for a,b in WORDS.items(): t=re.sub(r'(?<![.\w])%s\b'%a,b,t)
    for n in '234':
        t=re.sub(r'\bvec%s\s*\('%n,'v%s('%n,t); t=re.sub(r'\bivec%s\s*\('%n,'i%s('%n,t); t=re.sub(r'\bmat%s\s*\('%n,'m%s('%n,t)
        t=re.sub(r'\bvec%s\b'%n,'float'+n,t); t=re.sub(r'\bivec%s\b'%n,'int'+n,t); t=re.sub(r'\bbvec%s\b'%n,'bool'+n,t); t=re.sub(r'\bmat%s\b'%n,'float%sx%s'%(n,n),t)
    t=re.sub(r'\bmod\s*\(','gmod(',t); t=re.sub(r'\bmix\s*\(','lerp(',t); t=re.sub(r'\bfract\s*\(','frac(',t); t=re.sub(r'\batan\s*\(','gatan(',t)
    t=re.sub(r'\binversesqrt\s*\(','rsqrt(',t); t=re.sub(r'\bdFdx\s*\(','ddx(',t); t=re.sub(r'\bdFdy\s*\(','-ddy(',t)
    t=re.sub(r'\btexture2D\s*\(\s*(\w+)\s*,',r'SAMPLE(\1,',t); t=re.sub(r'\blessThan\s*\(','less(',t)
    t=re.sub(r'\bgl_FragColor\b','Out',t); t=re.sub(r'\bgl_FragCoord\b','Frag',t)
    t=re.sub(r'SAMPLE\(tGrunge,','stain(',t); t=re.sub(r'uniform sampler2D (\w+);',r'Texture2D \1;',t)
    for m in list(re.finditer(r'struct\s+(\w+)\s*\{(.*?)\}\s*;',t,re.S)):  # GLSL makes structs by name
        n=m.group(1); f=[(a,b.strip()) for a,bs in re.findall(r'(\w+)\s+([^;]+);',m.group(2)) for b in bs.split(',')]
        u=re.sub(r'(?<!\w)%s\s*\('%n,'make_%s('%n,t)
        if u!=t: t=u.replace(m.group(0),m.group(0)+chr(10)+'%s make_%s(%s) { %s r; %s return r; }'%(n,n,', '.join('%s %s'%x for x in f),n,' '.join('r.%s = %s;'%(b,b) for a,b in f))+chr(10),1)
    for m in re.finditer(r'\bfloat[234]x[234]\s+(\w+)\s*(?=[=;,)])',t): vars.add(m.group(1))
    t=muls(t,vars)
    if top:  # plain globals are constants to HLSL unless static
        out=[];d=0
        for l in t.split('\n'):
            if d==0 and re.match(r'\s*(?!struct|uniform|return|static|Texture2D|#)(const\s+)?[A-Za-z_]\w*\s+\w+(\s*\[.*?\])?\s*(=|;|,)',l): l='static '+l.lstrip()
            d+=l.count('{')-l.count('}'); out.append(l)
        t='\n'.join(out)
    return re.sub(r'\n\s*\n+','\n',t).strip()+'\n'
