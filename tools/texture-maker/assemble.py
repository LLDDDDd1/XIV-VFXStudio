# Reads the generator's sources as text and puts each effect's shader together. Runs nothing from them.
import re,sys,os,json
root,out=sys.argv[1:3]
C=os.path.join(root,'src','fxgen','ShaderChunk')
read=lambda p:open(p,encoding='utf-8').read()
fx=read(os.path.join(root,'src','fxgen','FxgenShader.js')); ui=read(os.path.join(root,'samples','fxgen.js'))
frag=fx[fx.index('generateFragmentShader()'):fx.index('createMaterial(')]
pars,body=frag.split("void main() {",1)
call=re.compile(r"^\s*this\.addCode\( codes, \[ ?(.*?) ?\], '(\w+)' \)",re.M)
uni=re.compile(r"^\s*this\.addUniform\( uniforms, \[ ?(.*?) ?\], '(\w+)' \)",re.M)
keys=lambda t:re.findall(r"'([^']+)'",t)
def ok(need,on):
    plus=[k for k in need if k[0]=='+']
    return all((k[1:] not in on) if k[0]=='-' else (k in on) for k in need if k[0]!='+') and (not plus or any(k[1:] in on for k in plus))
chunk=lambda n:read(os.path.join(C,n+'.glsl')) if os.path.exists(os.path.join(C,n+'.glsl')) else ''
def uniforms(on):
    r={}
    for k,n in uni.findall(fx):
        p=os.path.join(C,n+'.js')
        if ok(keys(k),on) and os.path.exists(p):
            for a,v in re.findall(r"^\s*(\w+): \{ value: (.*?) \},?\s*$",read(p),re.M): r[a]=v
    return r
def make(on):
    f=[c for t in (pars,) for k,n in call.findall(t) if ok(keys(k),on) for c in [chunk(n)]]
    m=[chunk(n) for k,n in call.findall(body) if ok(keys(k),on)]
    return dict(pars='\n'.join(f),main='\n'.join(m),uniforms=uniforms(on))
t=ui.index("'type', ["); types=re.findall(r"^\s*'(\w+)',\s*$",ui[t:ui.index('] ).onChange',t)],re.M)

def block(start):
    i=ui.index('{',ui.index(start)); d=0; k=i
    while True:
        d+=(ui[k]=='{')-(ui[k]=='}'); k+=1
        if d==0: return ui[i+1:k-1]
def entries(b): return {n:{k:v.strip().strip("'") for k,v in re.findall(r"(\w+):\s*('[^']*'|[^,\s}]+)",x)} for n,x in re.findall(r"(\w+): \{([^{}]*)\}",b)}
items=entries(block('let items = {'))
over={}
for m in re.finditer(r"(\w+): \{((?:[^{}]|\{[^{}]*\})*)\}",block('let overrideItems = {') if 'let overrideItems' in ui else block('overrideItems = {')): over[m.group(1)]=entries(m.group(2))
table={n:re.findall(r"'(\w+)'",x) for n,x in re.findall(r"(\w+): \[(.*?)\]",block('parsTable = {'),re.S)}
o=dict(types={x:make([x.upper(),'TOON']) for x in types},extra={x:make([x]) for x in ['POLARCONVERSION','COLORBALANCE','TILING','HEIGHT2NORMALSOBEL']},items=items,over=over,table=table)
json.dump(o,open(out,'w',encoding='utf-8'),ensure_ascii=False)
print(len(types),len(items)); print(o['types']['Fire']['uniforms']); print(o['types']['Fire']['main'][:300])
print('shadertoy credits',sum('shadertoy' in read(os.path.join(C,f)).lower() for f in os.listdir(C)))
for x in types:
    if not o['types'][x]['main'].strip(): print('empty',x)
