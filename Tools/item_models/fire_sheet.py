"""Fire as a sheet (Mark 2026-12-10: the volume fire "looks SO bad ... Should basically be like a fabric that overlays the
wireframe we have on fire"). The flame is a mesh - four-sided panels, like everything else - wrapped round the burning
thing: it hugs the lower half of the rag (or torch head), then runs on past it as a sock of fire that narrows to tongues.
Two layers: an orange outer sheet and a smaller yellow-white core inside it. Its pattern is painted on in whole texels
(256 px/m, point-sampled like our textures), scrolling up the sheet and faster the higher it gets, eaten into tongues
at the top. Physics as the 3D flame (torch_flame_volume): it rises to the world's up, the air going past bends it (perMps
metres of push per m/s over its height, followed with a lag), and for a free flame it turns any way - a full 360 -
pivoting on the middle of the rag.
add_sheet_fire(html_path, [dict(idx, centre, half, radius, stick, height, fly=False, walk=False, maxBend=None)])
(centre/half/radius: the burning part as an ellipsoid on the model's x axis; stick: the shaft's radius, kept clear too)"""
import json

JS = r"""
<script>
(function(){
const CF=__CFG__;
const VS=`attribute vec3 a;uniform mat4 P,V,M;uniform vec3 C,D0,D1,E1,E2,AX;uniform float h,r,sr,H,T,off,pw;
varying float vs,vu,vang,vt,vrho,vlay;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float vnz(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x),f.y);}
// the burning part as a rounded solid on the shaft: |along/h|^pw + |out/r|^pw = 1 (pw 2: an egg, the rag; higher: a
// squarer drum, the torch head)
float shp(vec3 v){float al=dot(v,AX);float pr=length(v-al*AX);return pow(pow(abs(al)/h,pw)+pow(pr/r,pw),1.0/pw);}
float slice(vec3 p0,vec3 e){if(shp(p0)>=1.0)return 0.0;float lo=0.0,hi=2.5*max(h,r);
  for(int i=0;i<14;i++){float m=0.5*(lo+hi);if(shp(p0+e*m)<1.0)lo=m;else hi=m;}return lo;}
// how far a point is outside what burns: the rag and the shaft through it. The sheet is never allowed inside them.
float keep(vec3 p){vec3 v=p-C;float al=dot(v,AX);float pr=length(v-al*AX);
  return min((shp(v)-1.0)*min(h,r),pr-sr);}
vec3 pushOut(vec3 p,float m){for(int i=0;i<3;i++){float d=keep(p);if(d>=m)break;const float q=0.0008;
  vec3 g=vec3(keep(p+vec3(q,0,0))-keep(p-vec3(q,0,0)),keep(p+vec3(0,q,0))-keep(p-vec3(0,q,0)),keep(p+vec3(0,0,q))-keep(p-vec3(0,0,q)));
  float gl=length(g);if(gl<1e-6)break;p+=g/gl*(m-d);}return p;}
void main(){
  float s=a.x,ang=a.y,lay=a.z;                                  // s along the sheet, ang round it, lay 0 outer / 1 core
  float da=dot(D0,AX),ext=sqrt(h*h*da*da+r*r*(1.0-da*da));     // how far the rag reaches back along the flame's axis
  float sb=lay>0.5?0.0:0.40;                                    // the outer sheet's first 40% wraps the whole rag; the flames, and the core, rise from its top
  float Hl=H*(lay>0.5?0.58:1.0);
  float tw=ang+0.06*sin(T*0.9);                                 // tongues: each part of the sheet reaches its own height, and they come and go
  float tl=0.38+0.62*pow(vnz(vec2(tw*4.0,T*1.3)),1.4)*(0.75+0.25*vnz(vec2(tw*9.0+2.0,T*2.1)));
  float top=ext*0.85;
  float t=s<sb?mix(-ext*0.95,top,s/sb):top+Hl*tl*(s-sb)/(1.0-sb);
  float u=s<sb?0.0:(s-sb)/(1.0-sb);
  float A2=6.2831853*ang;vec3 e=cos(A2)*E1+sin(A2)*E2;
  float rho0=slice(vec3(0.0),e);
  float R;
  if(s<sb)R=slice(D0*t,e)+off;                                  // round the rag's lower half
  else{float widen=1.0+0.18*sin(min(u*2.2,1.0)*1.5707963)*(1.0-u);
    R=(rho0+off)*widen*pow(max(1.0-u,0.0),1.15)*(lay>0.5?0.5:1.0)*(0.55+0.45*tl);}
  float w1=vnz(vec2(ang*5.0,u*3.0-T*1.4)),w2=vnz(vec2(ang*9.0+3.1,u*5.0-T*2.6));
  R*=1.0+(w1-0.5)*0.55*u;
  // the flame's spine: leaves the rag along the quick direction, its tips following the slow one - so when it swings,
  // the tips lag behind and it bends
  float w=t>top?pow((t-top)/H,1.4):0.0;
  vec3 spine=C+D0*t*(1.0-w)+D1*t*w;
  vec3 p=spine+e*R+(E1*(w2-0.5)+E2*(w1-0.5))*0.028*u*u;
  p=pushOut(p,off*(lay>0.5?0.75:1.0));                           // never inside the rag or the shaft
  vs=s/max(sb,1e-4);vu=u*(0.6+0.4*tl);vang=ang;vt=t;vrho=max(rho0,0.004);vlay=lay;
  gl_Position=P*V*M*vec4(p,1.0);}`;
const FS=`precision highp float;varying float vs,vu,vang,vt,vrho,vlay;uniform float T;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float vnz(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x),f.y);}
void main(){
  bool core=vlay>0.5;
  // whole texels: round the sheet and along it, 256 to the metre, point-sampled like our textures
  float around=floor(vang*6.2831853*vrho*256.0+0.5),along=floor(vt*256.0);
  float rise=T*(0.55+1.6*vu);                                  // it climbs, faster the higher it is
  // tongues: the sheet split round into columns a few texels wide; each column licks up to its own height, which comes
  // and goes, and narrows to a point - so the flame's edge is a row of separate tongues, not a smooth cone
  float colW=core?7.0:5.0;
  float idx=floor(around/colW),x=(mod(around,colW)+0.5)/colW-0.5;
  float hi=0.30+0.70*vnz(vec2(idx*1.7,T*(1.6+0.4*fract(idx*0.37))+idx*3.1));
  hi*=core?0.75:1.0;
  float prof=1.0-pow(abs(x)*2.0,1.6);                          // the tongue's own shape: widest in its middle, a point at the top
  float m;
  if(!core&&vs<1.0){                                            // over the rag: some columns burn, the gaps show the rag
    float on=vnz(vec2(idx*2.3+5.0,T*0.8+idx));
    m=(on-(0.62-0.40*vs))*3.0*prof+0.15*(vnz(vec2(around/3.0,(along-rise*256.0)/12.0))-0.5);
  }else{m=(hi*prof-vu)*2.2;}
  float al=clamp(m*6.0,0.0,1.0);
  if(al<0.03)discard;
  float heat=clamp(core?0.55+m*1.8:(vs<1.0?0.25+m:0.2+m*1.6),0.0,1.0);
  vec3 c=mix(vec3(0.50,0.07,0.02),vec3(0.95,0.30,0.04),smoothstep(0.0,0.30,heat));
  c=mix(c,vec3(1.0,0.60,0.12),smoothstep(0.30,0.65,heat));c=mix(c,vec3(1.0,0.88,0.50),smoothstep(0.80,1.0,heat));
  c=floor(c*10.0+0.5)/10.0;al=floor(al*4.0+0.5)/4.0;            // a few flat bands, not smooth gradients
  gl_FragColor=vec4(c*al,al);}`;
function sh(t,s){const o=gl.createShader(t);gl.shaderSource(o,s);gl.compileShader(o);if(!gl.getShaderParameter(o,gl.COMPILE_STATUS))note='fire sheet: '+gl.getShaderInfoLog(o);return o}
const fp=gl.createProgram();gl.attachShader(fp,sh(gl.VERTEX_SHADER,VS));gl.attachShader(fp,sh(gl.FRAGMENT_SHADER,FS));gl.linkProgram(fp);
if(!gl.getProgramParameter(fp,gl.LINK_STATUS))note='fire sheet: '+gl.getProgramInfoLog(fp);
const U=n=>gl.getUniformLocation(fp,n),L={a:gl.getAttribLocation(fp,'a')};
for(const n of ['P','V','M','C','D0','D1','E1','E2','AX','h','r','sr','H','T','off','pw'])L[n]=U(n);
// the sheet: 15 rings along, 24 corners round, two layers - four-sided panels, as two triangles each
const NS=15,NA=24,v=[];
for(const lay of [0,1])for(let i=0;i<NS-1;i++)for(let j=0;j<NA;j++){const q=[[i,j],[i+1,j],[i+1,j+1],[i,j+1]].map(([a,b])=>[a/(NS-1),b/NA,lay]);
  for(const k of [0,1,2,0,2,3])v.push(...q[k])}
const buf=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(v),gl.STATIC_DRAW);const NV=v.length/3;
const t0=performance.now();
const hud=document.createElement('div');hud.style.cssText='position:fixed;right:10px;top:104px;font:12px system-ui;color:#ddd;background:rgba(0,0,0,.35);padding:4px 8px;border-radius:6px;display:none';document.body.appendChild(hud);
const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2],nrm=a=>{const m=Math.hypot(...a)||1;return a.map(x=>x/m)};
function basis(d){const a=Math.abs(d[0])<0.9?[1,0,0]:[0,1,0];const e1=nrm([d[1]*a[2]-d[2]*a[1],d[2]*a[0]-d[0]*a[2],d[0]*a[1]-d[1]*a[0]]);
  return [e1,[d[1]*e1[2]-d[2]*e1[1],d[2]*e1[0]-d[0]*e1[2],d[0]*e1[1]-d[1]*e1[0]]]}
function follow(cur,d,dt,lag){if(!cur)return d.slice();if(dot(cur,d)<-0.95){const e=basis(cur)[0];cur=cur.map((x,i)=>x+0.3*e[i])}
  const a=1-Math.exp(-dt/lag);return nrm(cur.map((x,i)=>x+(d[i]-x)*a))}
function walk(t){const sp=Math.max(0,3.6+3.4*Math.sin(t*0.55)+1.2*Math.sin(t*1.31)),th=t*0.42+0.9*Math.sin(t*0.27);return [sp*Math.cos(th),sp*Math.sin(th)]}
// Physics as the torch's 3D flame: the flame rises toward the world's up, the air going past pushes it (perMps metres per
// m/s over its height). A free flame (the arrow) turns any way at all; a capped one (the torch) bends at most maxBend.
function flow(F,Mm){const now=performance.now(),dt=Math.min(0.1,(now-(F._last||now))/1000);F._last=now;const ts=(now-t0)/1000;
  const up=[Mm[1],Mm[5],Mm[9]];                                              // the world's up, in the model's frame
  let v=[0,0,0],sp=0,txt='';
  if(F.fly){sp=45*Math.max(0,Math.sin(ts*0.5))**2;v=[sp,0,0];txt='arrow at '+sp.toFixed(0)+' m/s'}
  else if(F.walk){const w=walk(ts);const ex=[Mm[0],Mm[4],Mm[8]],ez=[Mm[2],Mm[6],Mm[10]];v=ex.map((x,i)=>x*w[0]+ez[i]*w[1]);sp=Math.hypot(...w);txt='carried at '+sp.toFixed(1)+' m/s'}
  const k=F.perMps/F.height;let push=v.map(x=>-x*k);
  if(F.maxBend){const along=dot(push,up);let lat=push.map((x,i)=>x-along*up[i]);const lm=Math.hypot(...lat),cap=F.maxBend/F.height;if(lm>cap)lat=lat.map(x=>x*cap/lm);push=lat}
  const d=nrm(up.map((x,i)=>x+push[i]));
  F._d0=follow(F._d0,d,dt,F.lagBase);F._d1=follow(F._d1,d,dt,F.lagTip);
  if(F.fly||F.walk){hud.style.display='block';hud.textContent=txt+' - flame '+(Math.acos(Math.max(-1,Math.min(1,dot(F._d0,up))))*57.3|0)+'° off straight up'}
  return [F._d0,F._d1]}
window.drawFire=function(Vm,Mm,w,h){const F=CF.find(c=>c.idx===cur);if(!F){hud.style.display='none';return}
  const [d0,d1]=flow(F,Mm),[e1,e2]=basis(d0);
  gl.useProgram(fp);for(let k=0;k<8;k++)gl.disableVertexAttribArray(k);
  gl.uniformMatrix4fv(L.P,false,persp(0.6,w/h,0.005,20));gl.uniformMatrix4fv(L.V,false,Vm);gl.uniformMatrix4fv(L.M,false,Mm);
  gl.uniform3f(L.C,...F.centre);gl.uniform1f(L.pw,F.pw);gl.uniform3f(L.D0,...d0);gl.uniform3f(L.D1,...d1);gl.uniform3f(L.E1,...e1);gl.uniform3f(L.E2,...e2);gl.uniform3f(L.AX,1,0,0);
  gl.uniform1f(L.h,F.half);gl.uniform1f(L.r,F.radius);gl.uniform1f(L.sr,F.stick);gl.uniform1f(L.H,F.height);gl.uniform1f(L.T,(performance.now()-t0)/1000);gl.uniform1f(L.off,F.off);
  gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.enableVertexAttribArray(L.a);gl.vertexAttribPointer(L.a,3,gl.FLOAT,false,12,0);
  gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);gl.depthMask(false);gl.disable(gl.CULL_FACE);
  gl.drawArrays(gl.TRIANGLES,NV/2,NV/2);                                    // the core first, then the outer sheet over it
  gl.drawArrays(gl.TRIANGLES,0,NV/2);
  gl.disableVertexAttribArray(L.a);gl.depthMask(true);gl.disable(gl.BLEND);gl.useProgram(pr)};
(function loop(){if(CF.some(c=>c.idx===cur))draw();requestAnimationFrame(loop)})();
})();
</script>
"""


def add_sheet_fire(html_path, fires):
	cfgs = []
	for f in fires:
		c = dict(height=0.26, perMps=0.0275, lagBase=0.10, lagTip=0.35, fly=False, walk=False, maxBend=None, off=0.0035, pw=2.0); c.update(f); cfgs.append(c)
	s = open(html_path, encoding="utf-8").read()
	hook = "  const er=gl.getError();"
	assert s.count(hook) == 1
	s = s.replace(hook, "  if(window.drawFire)window.drawFire(Vm,Mm,w,h);\n" + hook)
	s = s.replace("</body></html>", JS.replace("__CFG__", json.dumps(cfgs)) + "</body></html>")
	with open(html_path, "w", encoding="utf-8") as f:
		f.write(s)
