"""Adds the game's fire (Code/Environment/FireFlames.cs) to a viewer page: the same layers - glow, core, flames, licks,
embers - with the same sizes, timing and colours, drawn from the game's own flame sprite flipbooks
(Assets/materials/environment/shared/fire). Settings are the held torch's (Code/Player/PlayerAnimation.HeldLight.cs:
flame size 0.1 m -> height 0.34 m, bed 0.08 m wide, 1 core, 4 flames, 3 licks, 3 embers rising 0.6 m, 0.5 s flames).
No wind in the viewer, so the flames stand straight."""
import base64, json, os

HERE = os.path.dirname(os.path.abspath(__file__))
FIRE_DIR = os.path.join(HERE, "..", "..", "Assets", "materials", "environment", "shared", "fire")


def _url(name):
	with open(os.path.join(FIRE_DIR, name + ".png"), "rb") as f:
		return "data:image/png;base64," + base64.b64encode(f.read()).decode()


JS = r"""
<script>
(function(){
const FS_ALL=__FIRE__, S=__SPRITES__;let F=FS_ALL[0];
const FVS='attribute vec3 p;attribute vec2 t;uniform mat4 P;varying vec2 vt;void main(){vt=t;gl_Position=P*vec4(p,1.0);}';
const FFS='precision mediump float;varying vec2 vt;uniform sampler2D tex;uniform vec4 col;void main(){vec4 c=texture2D(tex,vt);gl_FragColor=vec4(min(c.rgb*col.rgb,vec3(1.0)),c.a*col.a);}';
function sh(t,s){const o=gl.createShader(t);gl.shaderSource(o,s);gl.compileShader(o);return o}
const fp=gl.createProgram();gl.attachShader(fp,sh(gl.VERTEX_SHADER,FVS));gl.attachShader(fp,sh(gl.FRAGMENT_SHADER,FFS));gl.linkProgram(fp);
const fl={p:gl.getAttribLocation(fp,'p'),t:gl.getAttribLocation(fp,'t'),P:gl.getUniformLocation(fp,'P'),tex:gl.getUniformLocation(fp,'tex'),col:gl.getUniformLocation(fp,'col')};
const fb=gl.createBuffer();
function texOf(url){const tx=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,tx);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([0,0,0,0]));
  const im=new Image();im.onload=()=>{gl.bindTexture(gl.TEXTURE_2D,tx);gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,false);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,im);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE)};im.src=url;return tx}
const T={glow:texOf(S.glow),spark:texOf(S.spark),body:S.body.map(texOf),core:S.core.map(texOf),lick:S.lick.map(texOf)};
const CORE=[1,0.92,0.65],FLAME=[1,0.52,0.14],LICK=[0.9,0.24,0.05],EMBER=[1,0.78,0.35];
const lerp=(a,b,t)=>a.map((v,i)=>v+(b[i]-v)*t);
const hash=(a,b)=>{const x=Math.sin(a*12.9898+b*78.233)*43758.5453;return x-Math.floor(x)};
const t0=performance.now();
function cyc(seed,life,spot){const per=life*(0.8+0.4*hash(seed,1)),tt=(clock/per)+hash(seed,2),k=Math.floor(tt),t=tt-k;
  const a=hash(seed,k+0.5)*Math.PI*2,r=Math.sqrt(hash(seed+7,k+0.5))*0.5*F.width*spot;return [t,[0,Math.cos(a)*r,Math.sin(a)*r]]}
let clock=0;
function sprites(){const h=F.height,out=[],O=[F.bed,0,0],up=(v,s)=>[v[0]+s,v[1],v[2]],side=(v,s)=>[v[0],v[1]+s,v[2]],add=(a,b,k)=>[a[0]+b[0]*k,a[1]+b[1]*k,a[2]+b[2]*k];
  const flick=0.5*Math.sin(clock*5.3)+0.3*Math.sin(clock*8.1+1.3)+0.2*Math.sin(clock*12.7+0.4);
  const fr=s=>Math.floor(clock*F.fps+s*7.3)%6;
  out.push({tex:T.glow,add:true,pos:up(O,h*0.1),m:Math.max(F.width*1.8,h*0.6),a:F.glow*(0.8+0.2*flick),c:FLAME});
  for(let i=0;i<(F.flames||4);i++){const s=10+i*1.618,[t,sp]=cyc(s,F.life,0.8),sw=Math.min(1,t/0.15),m=h*0.7*(0.8+0.4*hash(s,5))*sw*(1-0.45*t);
    let p=add(O,sp,1-0.35*t);p=up(p,m*0.42+0.3*h*Math.pow(t,1.1));p=side(p,0.04*h*t*Math.sin(clock*9+s));
    out.push({tex:T.body[fr(s)],add:false,pos:p,m:m,a:0.9*sw*Math.pow(1-t,1.3),c:lerp(FLAME,LICK,0.6*t)})}
  {const s=20.5,own=Math.sin(clock*6+s),m=h*0.62*(0.85+0.3*hash(s,3))*(1+0.1*flick+0.06*own);
    out.push({tex:T.core[fr(s)],add:true,pos:side(up(O,m*0.44),0.04*h*Math.sin(clock*4.1+s)),m:m,a:0.8,c:CORE})}
  for(let i=0;i<(F.licks===undefined?3:F.licks);i++){const s=30+i*1.618,[t,sp]=cyc(s,F.life*0.8,0.55),ap=Math.min(1,t/0.12),m=h*0.38*(0.7+0.6*hash(s,7))*ap*(1-0.6*t),st=h*(0.3+0.15*hash(s,11));
    let p=add(O,sp,1-0.4*t);p=up(p,st+(h-st)*t);p=side(p,0.07*h*t*Math.sin(clock*7+s));
    out.push({tex:T.lick[fr(s)],add:true,pos:p,m:m,a:ap*Math.pow(1-t,1.2),c:lerp(FLAME,LICK,0.35+0.65*t)})}
  for(let i=0;i<F.embers;i++){const s=40+i*1.618,[t,sp]=cyc(s,F.life*3,0.7),m=Math.max(0.012,h*0.035)*(0.7+0.6*hash(s,13)),sw=(0.1*h+0.25*F.rise*t)*t,a=clock*(1.5+hash(s,17))+s;
    let p=add(O,sp,1);p=up(p,h*0.2+F.rise*t);p=[p[0],p[1]+Math.cos(a)*sw,p[2]+Math.sin(a)*sw];
    out.push({tex:T.spark,add:true,pos:p,m:m*0.7,a:0.6*Math.min(1,t/0.05)*(1-t)*(0.7+0.3*Math.sin(clock*7+s)),c:lerp(EMBER,LICK,t),b:0.8})}
  return out}
window.drawFire=function(Vm,Mm,w,h){const hit=FS_ALL.find(c=>c.idx===cur);if(!hit)return;F=hit;clock=(performance.now()-t0)/1000;
  const mul=(M,v)=>[M[0]*v[0]+M[4]*v[1]+M[8]*v[2]+M[12],M[1]*v[0]+M[5]*v[1]+M[9]*v[2]+M[13],M[2]*v[0]+M[6]*v[1]+M[10]*v[2]+M[14]];
  gl.useProgram(fp);for(let k=0;k<8;k++)gl.disableVertexAttribArray(k);
  gl.uniformMatrix4fv(fl.P,false,persp(0.6,w/h,0.005,20));gl.uniform1i(fl.tex,0);gl.activeTexture(gl.TEXTURE0);
  gl.enable(gl.BLEND);gl.depthMask(false);if(F.front)gl.disable(gl.DEPTH_TEST);gl.bindBuffer(gl.ARRAY_BUFFER,fb);
  gl.enableVertexAttribArray(fl.p);gl.enableVertexAttribArray(fl.t);
  for(const s of sprites()){if(s.m<=0||s.a<=0.002)continue;const c=mul(Vm,mul(Mm,s.pos)),r=s.m/2,b=(s.b||1)*F.bright;
    const d=new Float32Array([c[0]-r,c[1]-r,c[2],0,1, c[0]+r,c[1]-r,c[2],1,1, c[0]+r,c[1]+r,c[2],1,0, c[0]-r,c[1]-r,c[2],0,1, c[0]+r,c[1]+r,c[2],1,0, c[0]-r,c[1]+r,c[2],0,0]);
    gl.bufferData(gl.ARRAY_BUFFER,d,gl.DYNAMIC_DRAW);gl.vertexAttribPointer(fl.p,3,gl.FLOAT,false,20,0);gl.vertexAttribPointer(fl.t,2,gl.FLOAT,false,20,12);
    if(s.add)gl.blendFunc(gl.SRC_ALPHA,gl.ONE);else gl.blendFunc(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA);
    gl.bindTexture(gl.TEXTURE_2D,s.tex);gl.uniform4f(fl.col,s.c[0]*b,s.c[1]*b,s.c[2]*b,Math.min(1,s.a));gl.drawArrays(gl.TRIANGLES,0,6)}
  gl.disableVertexAttribArray(fl.p);gl.disableVertexAttribArray(fl.t);gl.depthMask(true);gl.enable(gl.DEPTH_TEST);gl.disable(gl.BLEND);gl.useProgram(pr)};
(function loop(){if(FS_ALL.some(c=>c.idx===cur))draw();requestAnimationFrame(loop)})();
})();
</script>
"""


def add_fire(html_path, fires):
	"""fires: list of dicts, each with idx (the model button it burns on), bed (m, viewer frame), height, width and any of
	life, fps, embers, flames, licks, front (draw over the model)."""
	cfgs = []
	for f in fires:
		c = dict(life=0.85, bright=1.6, glow=0.35, rise=0.6, fps=6, embers=1, flames=4, licks=3, front=False); c.update(f); cfgs.append(c)
	spr = dict(glow=_url("fire_glow"), spark=_url("fire_spark"), body=[_url(f"flame_body_{k}") for k in range(6)],
			   core=[_url(f"flame_core_{k}") for k in range(6)], lick=[_url(f"flame_lick_{k}") for k in range(6)])
	s = open(html_path, encoding="utf-8").read()
	hook = "  const er=gl.getError();"
	assert s.count(hook) == 1
	s = s.replace(hook, "  if(window.drawFire)window.drawFire(Vm,Mm,w,h);\n" + hook)
	s = s.replace("</body></html>", JS.replace("__FIRE__", json.dumps(cfgs)).replace("__SPRITES__", json.dumps(spr)) + "</body></html>")
	with open(html_path, "w", encoding="utf-8") as f:
		f.write(s)
