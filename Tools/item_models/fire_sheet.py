"""Fire as a sheet (Mark 2026-12-10: the volume fire "looks SO bad ... Should basically be like a fabric that overlays the
wireframe we have on fire"). The flame is a mesh - four-sided panels, like everything else - wrapped round the burning
thing: it hugs the lower half of the rag (or torch head), then runs on past it as a sock of fire that narrows to tongues.
Two layers: an orange outer sheet and a smaller yellow-white core inside it. Its pattern is painted on in whole texels
(256 px/m, point-sampled like our textures), scrolling up the sheet and faster the higher it gets, eaten into tongues
at the top. Physics as the 3D flame (torch_flame_volume): it rises to the world's up, the air going past bends it (perMps
metres of push per m/s over its height, followed with a lag), and for a free flame it turns any way - a full 360 -
pivoting on the middle of the rag.
add_sheet_fire(html_path, [dict(idx, centre, half, radius, height, fly=False, vel3=None)])"""
import json

JS = r"""
<script>
(function(){
const CF=__CFG__;
const VS=`attribute vec3 a;uniform mat4 P,V,M;uniform vec3 C,D,E1,E2,AX;uniform float h,r,H,T,K,off;
varying float vs,vu,vang,vt,vrho;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float vnz(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x),f.y);}
float Q(vec3 v,vec3 w){float pa=dot(v,AX),qa=dot(w,AX);return pa*qa/(h*h)+(dot(v,w)-pa*qa)/(r*r);}   // the rag as an ellipsoid round the shaft
float slice(vec3 p0,vec3 e){float A=Q(e,e),B=2.0*Q(e,p0),Cc=Q(p0,p0)-1.0,d=B*B-4.0*A*Cc;return d>0.0?(-B+sqrt(d))/(2.0*A):0.0;}
void main(){
  float s=a.x,ang=a.y,lay=a.z;                                  // s along the sheet, ang round it, lay 0 outer / 1 core
  float da=dot(D,AX),ext=sqrt(h*h*da*da+r*r*(1.0-da*da));      // how far the rag reaches along the flame's axis
  float sb=0.30;                                                // the first 30% of the rings hug the rag's lower half
  float Hl=H*(lay>0.5?0.62:1.0);
  // tongues: each part of the sheet reaches its own height, and the heights come and go, so the top splits into licks
  float tw=ang+0.06*sin(T*0.9);
  float tl=0.38+0.62*pow(vnz(vec2(tw*4.0,T*1.3)),1.4)*(0.75+0.25*vnz(vec2(tw*9.0+2.0,T*2.1)));
  float t=s<sb?mix(-ext*0.92,0.0,s/sb):Hl*tl*(s-sb)/(1.0-sb);
  float u=s<sb?0.0:(s-sb)/(1.0-sb);                             // 0 at the rag's middle, 1 at the tips
  float A2=6.2831853*ang;vec3 e=cos(A2)*E1+sin(A2)*E2;
  float rho0=slice(vec3(0.0),e);
  float rho=s<sb?slice(D*t,e):rho0;
  float o=off*(lay>0.5?-0.25:1.0);
  float widen=1.0+0.18*sin(min(u*2.2,1.0)*1.5707963)*(1.0-u);  // it swells a little just above the rag
  float taper=pow(max(1.0-u,0.0),1.15);
  float R=s<sb?rho+o:(rho0+o)*widen*taper*(lay>0.5?0.55:1.0)*(0.55+0.45*tl);
  // the sheet licks: waves running up it, stronger toward the tips
  float w1=vnz(vec2(ang*5.0,u*3.0-T*1.4)),w2=vnz(vec2(ang*9.0+3.1,u*5.0-T*2.6));
  R*=1.0+(w1-0.5)*0.55*u;
  vec3 p=C+D*t+e*R+(E1*(w2-0.5)+E2*(w1-0.5))*0.028*u*u;
  vs=s;vu=u*(0.6+0.4*tl);vang=ang;vt=t;vrho=max(rho0,0.004);
  gl_Position=P*V*M*vec4(p,1.0);}`;
const FS=`precision highp float;varying float vs,vu,vang,vt,vrho;uniform float T,lay,H;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float vnz(vec2 p){vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);return mix(mix(hash(i),hash(i+vec2(1,0)),f.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),f.x),f.y);}
void main(){
  // whole texels: round the sheet and along it, 256 to the metre, so the fire is point-sampled like our textures
  float around=floor(vang*6.2831853*vrho*256.0+0.5),along=floor(vt*256.0);
  float rise=T*(0.55+1.6*vu);                                  // it climbs, faster the higher it is
  vec2 q=vec2(around/5.0,(along-rise*256.0)/30.0);                // tall cells: tongues run up the sheet
  float n=0.62*vnz(q)+0.38*vnz(q*2.3+vec2(4.0,1.0));
  float m=n+0.30-vu*1.15-(lay>0.5?0.12:0.0);                    // eaten into tongues toward the top
  float al=clamp(m*3.2,0.0,1.0)*smoothstep(0.0,0.06,vs)*(vs<0.30?0.6:0.9);   // thin over the rag, so it shows through
  if(al<0.02)discard;
  float heat=clamp(m*1.25+(lay>0.5?0.28:0.0)-vu*0.15,0.0,1.0);
  vec3 c=mix(vec3(0.50,0.07,0.02),vec3(0.95,0.30,0.04),smoothstep(0.0,0.30,heat));
  c=mix(c,vec3(1.0,0.60,0.12),smoothstep(0.30,0.65,heat));c=mix(c,vec3(1.0,0.88,0.50),smoothstep(0.80,1.0,heat));
  c=floor(c*12.0+0.5)/12.0;                                     // a few flat bands of colour, not a smooth gradient
  al=floor(al*6.0+0.5)/6.0;
  gl_FragColor=vec4(c*al,al);}`;
function sh(t,s){const o=gl.createShader(t);gl.shaderSource(o,s);gl.compileShader(o);if(!gl.getShaderParameter(o,gl.COMPILE_STATUS))note='fire sheet: '+gl.getShaderInfoLog(o);return o}
const fp=gl.createProgram();gl.attachShader(fp,sh(gl.VERTEX_SHADER,VS));gl.attachShader(fp,sh(gl.FRAGMENT_SHADER,FS));gl.linkProgram(fp);
const U=n=>gl.getUniformLocation(fp,n),L={a:gl.getAttribLocation(fp,'a')};
for(const n of ['P','V','M','C','D','E1','E2','AX','h','r','H','T','K','off','lay'])L[n]=U(n);
// the sheet: 15 rings along, 16 corners round, two layers - four-sided panels, as two triangles each
const NS=15,NA=24,v=[];
for(const lay of [0,1])for(let i=0;i<NS-1;i++)for(let j=0;j<NA;j++){const q=[[i,j],[i+1,j],[i+1,j+1],[i,j+1]].map(([a,b])=>[a/(NS-1),b/NA,lay]);
  for(const k of [0,1,2,0,2,3])v.push(...q[k])}
const buf=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array(v),gl.STATIC_DRAW);const NV=v.length/3;
const t0=performance.now();
const hud=document.createElement('div');hud.style.cssText='position:fixed;right:10px;top:104px;font:12px system-ui;color:#ddd;background:rgba(0,0,0,.35);padding:4px 8px;border-radius:6px;display:none';document.body.appendChild(hud);
function basis(d){const a=Math.abs(d[0])<0.9?[1,0,0]:[0,1,0];let e1=[d[1]*a[2]-d[2]*a[1],d[2]*a[0]-d[0]*a[2],d[0]*a[1]-d[1]*a[0]];const m=Math.hypot(...e1);e1=e1.map(x=>x/m);
  return [e1,[d[1]*e1[2]-d[2]*e1[1],d[2]*e1[0]-d[0]*e1[2],d[0]*e1[1]-d[1]*e1[0]]]}
function flow(F,Mm){const now=performance.now(),dt=Math.min(0.1,(now-(F._last||now))/1000);F._last=now;
  const up=[Mm[1],Mm[5],Mm[9]];                                             // the world's up, in the model's frame
  const sp=F.fly?45*Math.max(0,Math.sin((now-t0)/1000*0.5))**2:0,v=F.fly?[sp,0,0]:(F.vel3||[0,0,0]);
  const k=F.perMps/F.height;let d=[up[0]-v[0]*k,up[1]-v[1]*k,up[2]-v[2]*k];const m=Math.hypot(...d)||1;d=d.map(x=>x/m);
  if(!F._d)F._d=d;
  if(F._d[0]*d[0]+F._d[1]*d[1]+F._d[2]*d[2]<-0.95){const e=basis(F._d)[0];F._d=F._d.map((x,i)=>x+0.3*e[i])}   // turning right round: swing it, never through nothing
  const a=1-Math.exp(-dt/F.lagS);F._d=F._d.map((x,i)=>x+(d[i]-x)*a);const mm=Math.hypot(...F._d)||1;F._d=F._d.map(x=>x/mm);
  if(F.fly){hud.style.display='block';hud.textContent='arrow at '+sp.toFixed(0)+' m/s - flame '+(Math.acos(Math.max(-1,Math.min(1,F._d[0]*up[0]+F._d[1]*up[1]+F._d[2]*up[2])))*57.3|0)+'° off straight up'}
  return F._d}
window.drawFire=function(Vm,Mm,w,h){const F=CF.find(c=>c.idx===cur);if(!F){hud.style.display='none';return}
  const d=flow(F,Mm),[e1,e2]=basis(d);
  gl.useProgram(fp);for(let k=0;k<8;k++)gl.disableVertexAttribArray(k);
  gl.uniformMatrix4fv(L.P,false,persp(0.6,w/h,0.005,20));gl.uniformMatrix4fv(L.V,false,Vm);gl.uniformMatrix4fv(L.M,false,Mm);
  gl.uniform3f(L.C,F.centre,0,0);gl.uniform3f(L.D,...d);gl.uniform3f(L.E1,...e1);gl.uniform3f(L.E2,...e2);gl.uniform3f(L.AX,1,0,0);
  gl.uniform1f(L.h,F.half);gl.uniform1f(L.r,F.radius);gl.uniform1f(L.H,F.height);gl.uniform1f(L.T,(performance.now()-t0)/1000);gl.uniform1f(L.off,0.004);
  gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.enableVertexAttribArray(L.a);gl.vertexAttribPointer(L.a,3,gl.FLOAT,false,12,0);
  gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);gl.depthMask(false);gl.disable(gl.CULL_FACE);
  gl.uniform1f(L.lay,1);gl.drawArrays(gl.TRIANGLES,NV/2,NV/2);                // the core first, then the outer sheet over it
  gl.uniform1f(L.lay,0);gl.drawArrays(gl.TRIANGLES,0,NV/2);
  gl.disableVertexAttribArray(L.a);gl.depthMask(true);gl.disable(gl.BLEND);gl.useProgram(pr)};
(function loop(){if(CF.some(c=>c.idx===cur))draw();requestAnimationFrame(loop)})();
})();
</script>
"""


def add_sheet_fire(html_path, fires):
	cfgs = []
	for f in fires:
		c = dict(height=0.26, perMps=0.0275, lagS=0.25, fly=False); c.update(f); cfgs.append(c)
	s = open(html_path, encoding="utf-8").read()
	hook = "  const er=gl.getError();"
	assert s.count(hook) == 1
	s = s.replace(hook, "  if(window.drawFire)window.drawFire(Vm,Mm,w,h);\n" + hook)
	s = s.replace("</body></html>", JS.replace("__CFG__", json.dumps(cfgs)) + "</body></html>")
	with open(html_path, "w", encoding="utf-8") as f:
		f.write(s)
