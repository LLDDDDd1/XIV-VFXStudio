# Writes what the program reads: one HLSL file per generator and a list of them with their settings.
#   python -I assemble.py <pixy.js checkout> all.json ; python -I pack.py all.json ../../src/VfxEditor/Files/TextureMaker
import sys,os,re,json
sys.path.insert(0,os.path.dirname(os.path.abspath(__file__)))
from hlsl import conv
src,out=sys.argv[1:3]; o=json.load(open(src,encoding='utf-8')); here=os.path.dirname(os.path.abspath(__file__))
GROUPS=[('光效','Light','Circle:光点 Ring:光环 Flash:闪光 Flare:耀斑 Flare2:耀斑2 Flare3:耀斑3 LensFlare:镜头光晕 Light:柔光 Cross:十字星 Corona:日冕 Solar:太阳纹 Sun:太阳 Laser:激光 Laser2:激光2 Cone:光锥 WaveRing:波纹环 Gradation:放射渐变 GradationLine:直线渐变'),
('火与烟','Fire and smoke','Fire:火焰 Flame:烛火 FlameEye:火焰之眼 FlameLance:火焰喷射 Bonfire:篝火 Explosion:爆炸 Explosion2:爆炸2 Smoke:烟雾 Cloud:云 Cloud2:云2'),
('电与能量','Energy','Lightning:闪电 Electric:电弧 Spark:电火花 Energy:能量 SparkNoise:火花噪声 Particle:粒子喷发'),
('图案','Patterns','MagicCircle:魔法阵 Mandara:曼陀罗 Flower:花瓣 FlowerFun:花形 DiamondGear:齿轮 Pentagon:五角星 Checker:棋盘格 BinaryMatrix:二进制 Wood:木纹 Cell:细胞 Squiggles:曲线纹'),
('水与自然','Water and nature','Caustics:水下光斑 WaterTurbulence:水波 Bubbles:气泡 Snow:飘雪 BrushStroke:笔触 InkSplat:墨迹 Speckle:斑点 Grunge:污渍 Trabeculum:骨小梁'),
('噪声','Noise','CoherentNoise:综合噪声 PerlinNoise:柏林噪声 SeamlessNoise:无缝噪声 CellNoise:格子噪声 VoronoiNoise:泰森噪声 FbmNoise:分形噪声 FbmNoise2:分形噪声2 FbmNoise3:分形噪声3 TurbulentNoise:湍流噪声 MarbleNoise:大理石 TessNoise:镶嵌噪声 GradientNoise:渐变噪声 BooleanNoise:黑白噪声 RandomNoise:随机噪点')]
P=dict(x.split(':') for x in '''Alpha:不透明度|Ambient:环境光|Amplitude:振幅|Angle:角度|BallSpread:火球散布|Ballness:火球感|Beta:密度2|Bias:偏移校正|Bloom:泛光|Border:边框|CameraPan:镜头左右|CameraTilt:镜头上下|Color:颜色|Contrast:对比度|Count:数量|DelayRange:延迟范围|Delta:步长|Density:密度|Depth:深度|Direction X:方向X|Direction Y:方向Y|DownScale:缩小|Emission:自发光|Fade:淡出|Frequency:频率|Gain:锐化|GradientNoise:渐变噪声|Grain:颗粒|Gravity:重力|Growth:增长|Height:高度|Inner Width:内宽|InnerFade:内侧淡出|InnerRadius:内半径|InnerRadius2:内半径2|Intensity:强度|Invert:反相|Life Time:寿命|Light X:光照X|Light Y:光照Y|Light Z:光照Z|Lines:线条数|Mid:中段|NoiseAmplitude:噪声幅度|NoiseDepth:噪声深度|NoiseFrequency:噪声频率|NoiseLacunarity:噪声间隙|NoiseOctave:噪声层数|NoisePersistence:噪声持续度|NoiseScale:噪声缩放|NoiseSize:噪声大小|NoiseStrength:噪声强度|Offset:偏移|OuterFade:外侧淡出|Petals:花瓣数|Power:力度|PowerExponent:衰减指数|Radius:半径|Range:范围|Repeat:重复|Ridge:山脊|RidgeOffset:山脊偏移|RollingInitDamp:翻滚初始阻尼|RollingSpeed:翻滚速度|Scale:缩放|ScaleShift:数值平移|SimplexNoise:单形噪声|Size:大小|Smoothness:平滑|Smoothness Power:平滑指数|Speed:速度|Spot Step:墨点间距|Strength:强烈程度|Teeth:齿数|Thickness:厚度|Thickness Power:厚度指数|Threshold:阈值|Turbulence:湍流|ValueNoise:数值噪声|Variation:变体|Volume:体积|VoronoiCell:泰森格|VoronoiNoise:泰森噪声|Width:宽度|X1:起点X|X2:终点X|Y1:起点Y|Y2:终点Y'''.split('|'))
common=o['types']['Checker']; shared=common['pars'].split('uniform sampler2D tDiffuse;')[0]+'uniform sampler2D tDiffuse;\n'
assert all(e['pars'].startswith(shared) for e in o['types'].values())
mats=set(); head=open(os.path.join(here,'prelude.hlsl'),encoding='utf-8').read()+conv(shared,mats)
write=lambda n,t:open(os.path.join(out,n),'w',encoding='utf-8',newline='\n').write(t)
write('common.hlsl',head)
for x,e in {**o['types'],**o['extra']}.items():
    m=set(mats); p=conv(e['pars'][len(shared):],m)
    write(x+'.hlsl',p+'\nvoid effect() {\n'+conv(e['main'],m,False)+'}\n')
num=lambda v:{'true':1.0,'false':0.0}.get(v) if v in('true','false') else float(v.replace(' ',''))
lst=[]; named=set()
for zh,en,members in GROUPS:
    for part in members.split():
        t,name=part.split(':'); named.add(t); ps=[]
        for k in o['table'][t]:
            if k in('cNoiseSphereEnable','cNoiseGraphEnable'): continue
            u=o['types'][t]['uniforms']; i={**o['items'][k],**o['over'].get(t,{}).get(k,{})}
            d=i.get('defaultValue') or u.get(k) or {'cDirectionX':'0','cDirectionY':'1'}.get(k,i.get('minValue','0'))
            label=o['items'][k].get('name',k[1:]); ps.append(dict(key=k,zh=P[label],en=label,min=num(i.get('minValue','0')),max=num(i.get('maxValue','1')),value=num(d),step=num(i.get('step','0'))))
        lst.append(dict(id=t,zh=name,en=re.sub(r'(?<=[a-z])(?=[A-Z0-9])',' ',t),groupZh=zh,groupEn=en,settings=ps))
assert named==set(o['types']),set(o['types'])^named
write('list.json','[\n'+',\n'.join(json.dumps(x,ensure_ascii=False) for x in lst)+'\n]\n'); print(len(lst))
