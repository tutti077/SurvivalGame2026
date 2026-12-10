"""A 3D flame for the viewer (Mark 2026-12-09: "shader isnt 3d either, its just 2d. should be able to look down at and
it should engulf the torch not be in the middle of it"). The fire is a volume, not cards: a box round the head, and for
every pixel the shader marches its ray through a 3D flame field - a sheet clinging round the head low down that curves
out as it climbs and is widest above the head, narrowing into tongues, eaten into by 3D noise that rises and speeds up
as it climbs (bed 1.5x, middle 4x, tip 6x the old pace: the 'flow' of torch_flame_shader.py). A ray that reaches the
torch head or stick stops there, so the fire wraps the head from every side, looking down on it too. Colour from the
heat: white-yellow where it is thick, through orange, to a dark red edge."""
import json

JS = r"""
<script>
(function(){
const CF=__CFG__;
const VS='attribute vec3 p;uniform mat4 P,V,M;varying vec3 mp;void main(){mp=p;gl_Position=P*V*M*vec4(p,1.0);}';
const FS=`#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#else
precision mediump float;
#endif
varying vec3 mp;uniform vec3 cam;uniform float T;uniform vec3 V3;uniform float bed,H,headLo,headHi,headR,stickR,Rmax;uniform vec2 lean;uniform float free,hs;uniform vec3 O;uniform mat3 Rf;
float hash(vec3 p){p=fract(p*0.3183099+vec3(0.1,0.2,0.3));p*=17.0;return fract(p.x*p.y*p.z*(p.x+p.y+p.z));}
float noise(vec3 x){vec3 i=floor(x),f=fract(x);f=f*f*(3.0-2.0*f);
  return mix(mix(mix(hash(i),hash(i+vec3(1,0,0)),f.x),mix(hash(i+vec3(0,1,0)),hash(i+vec3(1,1,0)),f.x),f.y),
             mix(mix(hash(i+vec3(0,0,1)),hash(i+vec3(1,0,1)),f.x),mix(hash(i+vec3(0,1,1)),hash(i+vec3(1,1,1)),f.x),f.y),f.z);}
float fbm(vec3 p){float v=0.0,a=0.5;for(int k=0;k<4;k++){v+=a*noise(p);p=p*2.07+vec3(3.1,1.7,5.3);a*=0.5;}return v;}
float G(float y){float a=V3.x,b=(V3.y-V3.x)/0.5;float y1=min(y,0.5);float g=abs(b)<1e-4?y1/a:log((a+b*y1)/a)/b;
  if(y>0.5){float c=(V3.z-V3.y)/0.5,y2=y-0.5;g+=abs(c)<1e-4?y2/V3.y:log((V3.y+c*y2)/V3.y)/c;}return g;}
float headRad(float x){                        // the torch's radius at height x (head: a rounded bundle; below it the stick)
  if(x>headHi)return 0.0;
  if(x>headHi-headR){float d=x-(headHi-headR);return sqrt(max(headR*headR-d*d,0.0));}
  if(x>headLo)return headR;
  return stickR;}
float density(vec3 q){
  float u=q.x-bed; if(u<0.0||u>H)return 0.0;
  float y=u/H;
  vec2 c=q.yz-lean*pow(y,1.6);                                             // running: the flame streams back, more the higher it is
  float rr=length(c);
  float grow=smoothstep(0.03,0.55,y);
  float R=(headR+0.006+0.018*pow(grow,1.5))*pow(max(1.0-smoothstep(0.40,1.0,y),0.0),0.7);   // clings low, curves out a little, then narrows to the tips (thinner above the head: Mark 2026-12-09)
  if(rr>R)return 0.0;
  float e=1.0-rr/max(R,1e-4);
  float s=G(y)*1.5;                                                        // rise time: the noise rises and speeds up with height
  vec3 w=vec3(c.x*18.0,c.y*18.0,s*2.2-T*1.6);
  vec3 wq=vec3(fbm(w),fbm(w+vec3(5.2,1.3,2.8)),0.0);
  float n=fbm(vec3(c.x*26.0+wq.x*1.4,c.y*26.0+wq.y*1.4,s*3.4-T*2.4));
  return clamp(e*1.35-(n-0.40)*(1.1+3.0*y),0.0,1.0)*smoothstep(0.0,0.04,y);}
void main(){
  vec3 ro=cam,rd=normalize(mp-cam);
  float Rb=Rmax+length(lean)*1.3+0.002;vec3 lo=vec3(bed,-Rb,-Rb),hi=vec3(bed+H,Rb,Rb);
  if(free>0.5){lo=O-vec3(hs);hi=O+vec3(hs);}
  vec3 t0=(lo-ro)/rd,t1=(hi-ro)/rd;vec3 tn=min(t0,t1),tf=max(t0,t1);
  float a0=max(max(max(tn.x,tn.y),tn.z),0.0),a1=min(min(tf.x,tf.y),tf.z);
  if(a1<=a0){discard;}
  const int N=104;float dt=(a1-a0)/float(N);
  vec3 col=vec3(0.0);float al=0.0;
  float jit=fract(sin(dot(gl_FragCoord.xy,vec2(12.9898,78.233)))*43758.5453);   // each pixel starts its steps at its own offset: no contour rings
  for(int i=0;i<N;i++){
    float t=a0+(float(i)+jit)*dt;vec3 q=ro+rd*t;
    if(length(q.yz)<headRad(q.x))break;                                     // the torch is solid: the ray stops on it
    float d=density(free>0.5?O+Rf*(q-O):q);                                   // free: the flame's own frame, its axis wherever the physics points it
    if(d>0.001){
      float a=1.0-exp(-d*110.0*dt);
      vec3 c=mix(vec3(0.45,0.06,0.02),vec3(1.0,0.42,0.06),smoothstep(0.0,0.30,d));
      c=mix(c,vec3(1.0,0.78,0.30),smoothstep(0.30,0.62,d));c=mix(c,vec3(1.0,0.96,0.82),smoothstep(0.70,1.0,d));
      col+=(1.0-al)*a*c*1.25;al+=(1.0-al)*a;if(al>0.98)break;}
  }
  if(al<0.004)discard;
  gl_FragColor=vec4(col,al);}`;
function sh(t,s){const o=gl.createShader(t);gl.shaderSource(o,s);gl.compileShader(o);if(!gl.getShaderParameter(o,gl.COMPILE_STATUS))note='flame shader: '+gl.getShaderInfoLog(o);return o}
const fp=gl.createProgram();gl.attachShader(fp,sh(gl.VERTEX_SHADER,VS));gl.attachShader(fp,sh(gl.FRAGMENT_SHADER,FS));gl.linkProgram(fp);
const U=n=>gl.getUniformLocation(fp,n);
const L={free:U('free'),hs:U('hs'),O:U('O'),Rf:U('Rf'),lean:U('lean'),p:gl.getAttribLocation(fp,'p'),P:U('P'),V:U('V'),M:U('M'),cam:U('cam'),T:U('T'),V3:U('V3'),bed:U('bed'),H:U('H'),headLo:U('headLo'),headHi:U('headHi'),headR:U('headR'),stickR:U('stickR'),Rmax:U('Rmax')};
const buf=gl.createBuffer(),t0=performance.now();
// Momentum (Mark 2026-12-09: "should respond to players momentum ... scale with speed ... but have a max bend"): the tip
// streams opposite the player's horizontal velocity, perMps metres per m/s, capped at maxBend, and follows it with a lag
// (lagS seconds) so a turn or a stop swings the flame and lets it settle. In game the velocity is the player's own.
let lean=[0,0],last=performance.now(),vel=[0,0];
const hud=document.createElement('div');hud.style.cssText='position:fixed;right:10px;top:104px;font:12px system-ui;color:#ddd;background:rgba(0,0,0,.35);padding:4px 8px;border-radius:6px;display:none';document.body.appendChild(hud);
function demoVel(t){const sp=Math.max(0,3.6+3.4*Math.sin(t*0.55)+1.2*Math.sin(t*1.31)),th=t*0.42+0.9*Math.sin(t*0.27);return [sp*Math.cos(th),sp*Math.sin(th)]}
function leanNow(F){const now=performance.now(),dt=Math.min(0.1,(now-last)/1000);last=now;
  vel=F.demo?demoVel((now-t0)/1000):(F.vel||[0,0]);
  let tg=[-vel[0]*F.perMps,-vel[1]*F.perMps];const m=Math.hypot(tg[0],tg[1]);if(m>F.maxBend){tg=[tg[0]*F.maxBend/m,tg[1]*F.maxBend/m]}
  const k=1-Math.exp(-dt/F.lagS);lean=[lean[0]+(tg[0]-lean[0])*k,lean[1]+(tg[1]-lean[1])*k];
  hud.style.display=F.demo?'block':'none';if(F.demo){const sp=Math.hypot(vel[0],vel[1]);hud.textContent='moving '+sp.toFixed(1)+' m/s, '+(Math.atan2(vel[1],vel[0])*57.3|0)+'\u00b0 - bend '+(Math.hypot(lean[0],lean[1])*100).toFixed(0)+' cm (max '+(F.maxBend*100|0)+')'}
  return lean}
// Free flames (Mark 2026-12-10, the fire arrow: "same physics as the torch but ... full 360 degrees anywhere it needs to"):
// the flame always rises toward the world's up, and the air streaming past (opposite the thing's velocity, perMps metres of
// push per m/s over the flame's height) bends it - with no cap, so a fast arrow streams its fire straight back, whichever
// way it flies, even downward. The direction follows with the same lag as the torch. vel is in the model's own frame
// (an arrow flies along its +x); fly: a demo that speeds an arrow up from rest to 45 m/s and back.
let fdir=null;
function freeDir(F,Mm){const now=performance.now(),dt=Math.min(0.1,(now-(F._last||now))/1000);F._last=now;
  const up=[Mm[1],Mm[5],Mm[9]];                                              // the world's up, in the model's frame
  let sp=F.fly?45*Math.max(0,Math.sin((now-t0)/1000*0.5))**2:0, v=F.fly?[sp,0,0]:(F.vel3||[0,0,0]);
  const k=F.perMps/F.height;let d=[up[0]-v[0]*k,up[1]-v[1]*k,up[2]-v[2]*k];const m=Math.hypot(...d)||1;d=d.map(x=>x/m);
  if(!F._d)F._d=d;if(F._d[0]*d[0]+F._d[1]*d[1]+F._d[2]*d[2]<-0.95)F._d=[F._d[0]+0.3*frameOf(F._d)[1],F._d[1]+0.3*frameOf(F._d)[4],F._d[2]+0.3*frameOf(F._d)[7]];   // turning right round: swing it, never shrink it through nothing
  const a=1-Math.exp(-dt/F.lagS);F._d=F._d.map((x,i)=>x+(d[i]-x)*a);const mm=Math.hypot(...F._d)||1;F._d=F._d.map(x=>x/mm);
  hud.style.display='block';hud.textContent=F.fly?('arrow at '+sp.toFixed(0)+' m/s - flame '+(Math.acos(Math.max(-1,Math.min(1,F._d[0]*up[0]+F._d[1]*up[1]+F._d[2]*up[2])))*57.3|0)+'\u00b0 off straight up'):'at rest - the flame rises straight up';
  return F._d}
function frameOf(d){const a=Math.abs(d[0])<0.9?[1,0,0]:[0,1,0];let e1=[d[1]*a[2]-d[2]*a[1],d[2]*a[0]-d[0]*a[2],d[0]*a[1]-d[1]*a[0]];const m=Math.hypot(...e1);e1=e1.map(x=>x/m);
  const e2=[d[1]*e1[2]-d[2]*e1[1],d[2]*e1[0]-d[0]*e1[2],d[0]*e1[1]-d[1]*e1[0]];return [d[0],e1[0],e2[0],d[1],e1[1],e2[1],d[2],e1[2],e2[2]]}
// the pivot is the middle of the rag (Mark 2026-12-10: "it should pivot on the center of that oval thing and not the bottom"):
// the flame starts half a rag back from it along its own axis, so whichever way it points the rag sits in its foot
const pivot=F=>[(F.headLo+F.headHi)/2,0,0],half=F=>(F.headHi-F.headLo)/2;
function freeBox(F){const o=pivot(F),r=F.height+F.rmax+half(F)+0.02,c=[];for(const z of [-r,r])for(const y of [-r,r])for(const x of [-r,r])c.push([o[0]+x,o[1]+y,o[2]+z]);
  const f=[[0,1,3,2],[4,6,7,5],[0,4,5,1],[2,3,7,6],[0,2,6,4],[1,5,7,3]],out=[];for(const [a,b,cc,d] of f)for(const k of [a,b,cc,a,cc,d])out.push(...c[k]);return new Float32Array(out)}
function box(F){const x0=F.bed,x1=F.bed+F.height,r=F.rmax+(F.demo?F.maxBend:Math.hypot(F.lean[0],F.lean[1]))*1.3,c=[[x0,-r,-r],[x1,-r,-r],[x1,r,-r],[x0,r,-r],[x0,-r,r],[x1,-r,r],[x1,r,r],[x0,r,r]];
  const f=[[0,1,2,3],[4,7,6,5],[0,4,5,1],[3,2,6,7],[0,3,7,4],[1,5,6,2]],out=[];
  for(const [a,b,cc,d] of f)for(const k of [a,b,cc,a,cc,d])out.push(...c[k]);return new Float32Array(out)}
window.drawFire=function(Vm,Mm,w,h){const F=CF.find(c=>c.idx===cur);if(!F)return;
  // the camera in the model's own frame: invert V*M (both rotations plus a shift)
  const VM=new Float32Array(16);for(let c=0;c<4;c++)for(let r=0;r<4;r++){let s=0;for(let k=0;k<4;k++)s+=Vm[k*4+r]*Mm[c*4+k];VM[c*4+r]=s}
  const tx=VM[12],ty=VM[13],tz=VM[14],cam=[-(VM[0]*tx+VM[1]*ty+VM[2]*tz),-(VM[4]*tx+VM[5]*ty+VM[6]*tz),-(VM[8]*tx+VM[9]*ty+VM[10]*tz)];
  gl.useProgram(fp);for(let k=0;k<8;k++)gl.disableVertexAttribArray(k);
  gl.uniformMatrix4fv(L.P,false,persp(0.6,w/h,0.005,20));gl.uniformMatrix4fv(L.V,false,Vm);gl.uniformMatrix4fv(L.M,false,Mm);
  gl.uniform3f(L.cam,cam[0],cam[1],cam[2]);gl.uniform1f(L.T,(performance.now()-t0)/1000);gl.uniform3f(L.V3,F.v[0],F.v[1],F.v[2]);
  gl.uniform1f(L.bed,F.bed);gl.uniform1f(L.H,F.height);gl.uniform1f(L.headLo,F.headLo);gl.uniform1f(L.headHi,F.headHi);gl.uniform1f(L.headR,F.headR);gl.uniform1f(L.stickR,F.stickR);gl.uniform1f(L.Rmax,F.rmax);
  if(F.free){const d=freeDir(F,Mm),o=pivot(F);gl.uniform1f(L.free,1);gl.uniform1f(L.hs,F.height+F.rmax+half(F)+0.02);gl.uniform3f(L.O,o[0],o[1],o[2]);gl.uniform1f(L.bed,o[0]-0.85*Math.hypot(half(F)*d[0],F.headR*Math.hypot(d[1],d[2])));/* back to the rag's own surface along the flame's axis: under a level arrow the foot stays inside the rag */gl.uniformMatrix3fv(L.Rf,false,new Float32Array(frameOf(d)));gl.uniform2f(L.lean,0,0)}
  else{gl.uniform1f(L.free,0);const ln=leanNow(F);gl.uniform2f(L.lean,ln[0],ln[1])}
  gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.bufferData(gl.ARRAY_BUFFER,F.free?freeBox(F):box(F),gl.DYNAMIC_DRAW);gl.enableVertexAttribArray(L.p);gl.vertexAttribPointer(L.p,3,gl.FLOAT,false,12,0);
  // draw the box's far side, unhidden: every pixel the box covers marches once, and the ray finds the head itself
  gl.enable(gl.CULL_FACE);gl.cullFace(gl.FRONT);gl.disable(gl.DEPTH_TEST);gl.depthMask(false);gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
  gl.drawArrays(gl.TRIANGLES,0,36);
  gl.disableVertexAttribArray(L.p);gl.cullFace(gl.BACK);gl.disable(gl.CULL_FACE);gl.enable(gl.DEPTH_TEST);gl.depthMask(true);gl.disable(gl.BLEND);gl.useProgram(pr)};
(function loop(){if(CF.some(c=>c.idx===cur))draw();else hud.style.display='none';requestAnimationFrame(loop)})();
})();
</script>
"""


def add_volume_fire(html_path, fires):
	cfgs = []
	for f in fires:
		c = dict(v=[2.0, 4.0, 6.0], height=0.46, rmax=0.07, lean=[0.0, 0.0], vel=[0.0, 0.0], demo=False, perMps=0.0275, maxBend=0.18, lagS=0.25); c.update(f); cfgs.append(c)
	s = open(html_path, encoding="utf-8").read()
	hook = "  const er=gl.getError();"
	assert s.count(hook) == 1
	s = s.replace(hook, "  if(window.drawFire)window.drawFire(Vm,Mm,w,h);\n" + hook)
	s = s.replace("</body></html>", JS.replace("__CFG__", json.dumps(cfgs)) + "</body></html>")
	with open(html_path, "w", encoding="utf-8") as f:
		f.write(s)
