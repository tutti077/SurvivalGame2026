"""A shader flame for the viewer (Mark 2026-12-09: the sprite fire "just looks like pictures of fire flashing... full
fire is the best so far but not great"). No pictures and no frames: each flame layer is one upright card that always
faces the camera, and the flame on it is computed every frame - a soft flame shape, tapering to the top, eaten into
by warped noise that scrolls upward, coloured from a white-yellow heart through orange to a dark red edge. Two layers
at different speeds and offsets give it depth (the back one hidden by the torch head where the head is in front, the
front one faint, so the head sits inside the fire), plus a soft glow at the bed. Sizes are the 'full fire' look's. Shape (Mark 2026-12-09, a photo of a burning torch): no billowing at the
base - the fire clings to the head as a thin sheet, curves out slowly from about 10 % up, and is widest above the
head, breaking into wispy tongues."""
import json

JS = r"""
<script>
(function(){
const CF=__CFG__;
const VS='attribute vec3 p;attribute vec2 t;uniform mat4 P;varying vec2 vt;void main(){vt=t;gl_Position=P*vec4(p,1.0);}';
const FS=`#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#else
precision mediump float;
#endif
varying vec2 vt;uniform float T;uniform float seed;uniform float A;uniform float mode;uniform vec3 V;
float hash(vec2 p){return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);}
float noise(vec2 p){vec2 i=floor(p),f=fract(p);vec2 u=f*f*(3.0-2.0*f);
  return mix(mix(hash(i),hash(i+vec2(1.0,0.0)),u.x),mix(hash(i+vec2(0.0,1.0)),hash(i+vec2(1.0,1.0)),u.x),u.y);}
// The flame flows upward and speeds up as it climbs (Mark 2026-12-09: base 1-2x, middle 4x, tip 6x): speed V.x at the
// bed, V.y half way, V.z at the tip, straight lines between. G(y) is the time a bit of flame takes to rise from the bed
// to y; sampling the noise at G(y) - T makes the pattern rise at exactly that speed everywhere, with no shearing however
// long it runs, and stretches the tongues as they accelerate, as real flames do.
float G(float y){float a=V.x,b=(V.y-V.x)/0.5;float y1=min(y,0.5);float g=abs(b)<1e-4?y1/a:log((a+b*y1)/a)/b;
  if(y>0.5){float c=(V.z-V.y)/0.5,y2=y-0.5;g+=abs(c)<1e-4?y2/V.y:log((V.y+c*y2)/V.y)/c;}return g;}
float fbm(vec2 p){float v=0.0,a=0.5;for(int k=0;k<5;k++){v+=a*noise(p);p=p*2.03+vec2(1.7,9.2);a*=0.5;}return v;}
void main(){
  if(mode>0.5){float r=length(vt-vec2(0.5));float g=pow(max(0.0,1.0-r*2.0),2.2)*A*(0.85+0.15*sin(T*3.1)*sin(T*4.7));gl_FragColor=vec4(vec3(1.0,0.5,0.15)*g,g*0.5);return;}
  float y=vt.y*1.35, x=(vt.x-0.5)*1.3;                                           // the card has room above and beside the flame
  x+=(0.07*sin(T*1.3+seed+y*2.5)+0.04*sin(T*2.3+seed*1.7))*y*y;                 // the tip sways, the base stays put
  float g=G(max(y,0.0))*1.5;                                                       // rise time, in the old pace's units
  vec2 q=vec2(fbm(vec2(x*3.0,g*2.0-T*1.35)+seed),fbm(vec2(x*3.0+5.2,g*2.0-T*1.575)+seed));   // x1.5 on the clock: the flame then rises at exactly V times the old pace
  float n=fbm(vec2(x*4.0+q.x*1.3,g*3.0-T*2.25+q.y*1.3)+seed*1.3);
  float w=0.225+0.17*pow(smoothstep(0.04,0.60,y),1.4);                          // hugs the head low down, curves out slowly as it climbs (Mark 2026-12-09)
  w*=1.0-0.9*smoothstep(0.55,1.0,y);                                             // and narrows into tongues that thin out to nothing by the top
  float body=1.0-abs(x)/max(w,0.001);
  float f=clamp(body*1.2-(n-0.42)*(0.9+3.2*y),0.0,1.0)*smoothstep(0.0,0.07,y);   // a thin clinging sheet at the bed, torn into wisps up top
  vec3 c=mix(vec3(0.45,0.06,0.02),vec3(1.0,0.42,0.06),smoothstep(0.0,0.30,f));
  c=mix(c,vec3(1.0,0.78,0.30),smoothstep(0.30,0.62,f));
  c=mix(c,vec3(1.0,0.96,0.82),smoothstep(0.70,1.0,f));
  float a=smoothstep(0.03,0.28,f)*A*(1.0-smoothstep(0.80,1.02,y));             // ends on its own, well inside the card
  gl_FragColor=vec4(c*a,a);
}`;
function sh(t,s){const o=gl.createShader(t);gl.shaderSource(o,s);gl.compileShader(o);if(!gl.getShaderParameter(o,gl.COMPILE_STATUS))note='flame shader: '+gl.getShaderInfoLog(o);return o}
const fp=gl.createProgram();gl.attachShader(fp,sh(gl.VERTEX_SHADER,VS));gl.attachShader(fp,sh(gl.FRAGMENT_SHADER,FS));gl.linkProgram(fp);
const L={V:gl.getUniformLocation(fp,'V'),p:gl.getAttribLocation(fp,'p'),t:gl.getAttribLocation(fp,'t'),P:gl.getUniformLocation(fp,'P'),T:gl.getUniformLocation(fp,'T'),seed:gl.getUniformLocation(fp,'seed'),A:gl.getUniformLocation(fp,'A'),mode:gl.getUniformLocation(fp,'mode')};
const buf=gl.createBuffer(),t0=performance.now();
const mul=(M,v,w)=>[M[0]*v[0]+M[4]*v[1]+M[8]*v[2]+M[12]*w,M[1]*v[0]+M[5]*v[1]+M[9]*v[2]+M[13]*w,M[2]*v[0]+M[6]*v[1]+M[10]*v[2]+M[14]*w];
const norm=v=>{const l=Math.hypot(v[0],v[1],v[2])||1;return v.map(x=>x/l)};
function card(Vm,Mm,base,width,height,upright){
  const b=mul(Vm,mul(Mm,base,1),1);let up=norm(mul(Vm,mul(Mm,[1,0,0],0),0));
  if(!upright)up=[0,1,0];
  let r=norm([up[1]*b[2]-up[2]*b[1],up[2]*b[0]-up[0]*b[2],up[0]*b[1]-up[1]*b[0]]);   // across: perpendicular to the flame's axis and the line of sight
  height*=1.35;const hw=width*1.3/2,P=(s,u)=>[b[0]+r[0]*hw*s+up[0]*height*u,b[1]+r[1]*hw*s+up[1]*height*u,b[2]+r[2]*hw*s+up[2]*height*u];
  const a=P(-1,0),c=P(1,0),d=P(1,1),e=P(-1,1);
  return new Float32Array([...a,0,0,...c,1,0,...d,1,1,...a,0,0,...d,1,1,...e,0,1])}
window.drawFire=function(Vm,Mm,w,h){const F=CF.find(c=>c.idx===cur);if(!F)return;
  const time=(performance.now()-t0)/1000*F.speed;
  gl.useProgram(fp);for(let k=0;k<8;k++)gl.disableVertexAttribArray(k);
  gl.uniformMatrix4fv(L.P,false,persp(0.6,w/h,0.005,20));gl.uniform1f(L.T,time);gl.uniform3f(L.V,F.v[0],F.v[1],F.v[2]);
  gl.enable(gl.BLEND);gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);gl.depthMask(false);gl.bindBuffer(gl.ARRAY_BUFFER,buf);
  gl.enableVertexAttribArray(L.p);gl.enableVertexAttribArray(L.t);
  const layer=(base,wd,ht,seed,alpha,mode,depth,upright)=>{if(depth)gl.enable(gl.DEPTH_TEST);else gl.disable(gl.DEPTH_TEST);
    gl.bufferData(gl.ARRAY_BUFFER,card(Vm,Mm,base,wd,ht,upright),gl.DYNAMIC_DRAW);gl.vertexAttribPointer(L.p,3,gl.FLOAT,false,20,0);gl.vertexAttribPointer(L.t,2,gl.FLOAT,false,20,12);
    gl.uniform1f(L.seed,seed);gl.uniform1f(L.A,alpha);gl.uniform1f(L.mode,mode);gl.drawArrays(gl.TRIANGLES,0,6)};
  const B=[F.bed,0,0],G=[F.bed-F.width*0.9,0,0];
  layer(G,F.width*4,F.width*4,0,F.glow,1,true,true);                                    // the glow round the bed
  layer(B,F.width*1.9,F.height,0.0,1.0,0,true,true);                                    // the main flame, the head in front of it hides it
  layer(B,F.width*1.5,F.height*0.82,3.7,F.front,0,false,true);                          // a faint flame in front, so the head sits inside the fire
  gl.disableVertexAttribArray(L.p);gl.disableVertexAttribArray(L.t);gl.depthMask(true);gl.enable(gl.DEPTH_TEST);gl.disable(gl.BLEND);gl.useProgram(pr)};
(function loop(){if(CF.some(c=>c.idx===cur))draw();requestAnimationFrame(loop)})();
})();
</script>
"""


def add_shader_fire(html_path, fires):
	cfgs = []
	for f in fires:
		c = dict(speed=1.0, glow=0.5, front=0.24, v=[1.0, 1.0, 1.0]); c.update(f); cfgs.append(c)
	s = open(html_path, encoding="utf-8").read()
	hook = "  const er=gl.getError();"
	assert s.count(hook) == 1
	s = s.replace(hook, "  if(window.drawFire)window.drawFire(Vm,Mm,w,h);\n" + hook)
	s = s.replace("</body></html>", JS.replace("__CFG__", json.dumps(cfgs)) + "</body></html>")
	with open(html_path, "w", encoding="utf-8") as f:
		f.write(s)
