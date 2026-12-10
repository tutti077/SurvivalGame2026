"""Write a self-contained WebGL viewer (one .html, no libraries) for generated item meshes: drag to rotate,
pinch / wheel to zoom, two fingers to pan. Flat lit, point sampled - the pixel_lit look.
write_viewer(path, title, [(label, mesh, texture_image), ...]); meshes must already have uvs (texture.assign_uvs)."""
import base64, io, json
import numpy as np

HTML = r"""<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>__TITLE__</title>
<style>
html,body{margin:0;height:100%;background:#2b2b2f;color:#e8e6e1;font:15px/1.3 system-ui,sans-serif;overflow:hidden}
canvas{position:fixed;inset:0;width:100%;height:100%;touch-action:none;display:block}
#bar{position:fixed;left:0;right:0;top:0;display:flex;flex-wrap:wrap;gap:8px;padding:10px;align-items:center}
button{font:inherit;color:#e8e6e1;background:#3d3d44;border:1px solid #55555e;border-radius:8px;padding:8px 12px}
button.on{background:#b9482f;border-color:#b9482f}
#info{position:fixed;left:10px;right:10px;bottom:10px;color:#b9b6ae;font-size:13px}
</style></head><body>
<canvas id="c"></canvas>
<div id="bar"><span id="models"></span><button id="stand">Upright</button><button id="spin">Spin</button><button id="bg">Background</button><button id="wire">Wireframe</button><button id="reset">Reset view</button></div>
<div id="info"></div>
<script>
const MODELS = __MODELS__;
const cv = document.getElementById('c'), gl = cv.getContext('webgl', {antialias: true});
const info = document.getElementById('info');
if(!gl){info.textContent='This browser could not start the 3D view. Try reloading the page.';throw new Error('no webgl')}
function f32(b64){const s=atob(b64),u=new Uint8Array(s.length);for(let i=0;i<s.length;i++)u[i]=s.charCodeAt(i);return new Float32Array(u.buffer)}
const VS=`attribute vec3 p;attribute vec3 n;attribute vec2 t;uniform mat4 P,V,M;uniform mat3 N;varying vec3 vn;varying vec2 vt;
void main(){vn=N*n;vt=vec2(t.x,1.0-t.y);gl_Position=P*V*M*vec4(p,1.0);}`;
const FS=`#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#else
precision mediump float;
#endif
varying vec3 vn;varying vec2 vt;uniform sampler2D tex;uniform float A;uniform float S;
void main(){vec3 n=vn;float l=length(n);n=l>0.0001?n/l:vec3(0.0,0.0,1.0);if(n.z<0.0)n=-n;
float d=max(dot(n,normalize(vec3(-0.45,0.7,0.6))),0.0);
vec3 c=texture2D(tex,vt).rgb*(0.45+0.62*d);float a=A<0.999?A+(1.0-A)*0.9*pow(1.0-n.z,1.6):1.0;if(A<0.999)c*=1.12;
if(S>0.0){vec3 h=normalize(normalize(vec3(-0.45,0.7,0.6))+vec3(0.0,0.0,1.0));float sp=S*pow(max(dot(n,h),0.0),90.0)+0.25*S*pow(max(dot(n,h),0.0),12.0);c+=vec3(sp);a=max(a,min(sp,1.0));}
gl_FragColor=vec4(c,a);}`;
function sh(type,src){const s=gl.createShader(type);gl.shaderSource(s,src);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))info.textContent=gl.getShaderInfoLog(s);return s}
const pr=gl.createProgram();gl.attachShader(pr,sh(gl.VERTEX_SHADER,VS));gl.attachShader(pr,sh(gl.FRAGMENT_SHADER,FS));gl.linkProgram(pr);if(!gl.getProgramParameter(pr,gl.LINK_STATUS))info.textContent='Shader problem: '+gl.getProgramInfoLog(pr);gl.useProgram(pr);
const loc={p:gl.getAttribLocation(pr,'p'),n:gl.getAttribLocation(pr,'n'),t:gl.getAttribLocation(pr,'t'),P:gl.getUniformLocation(pr,'P'),V:gl.getUniformLocation(pr,'V'),M:gl.getUniformLocation(pr,'M'),N:gl.getUniformLocation(pr,'N'),tex:gl.getUniformLocation(pr,'tex'),A:gl.getUniformLocation(pr,'A'),S:gl.getUniformLocation(pr,'S')};
gl.enable(gl.DEPTH_TEST);
// wireframe: the panels' own edges (a four-sided panel's inner diagonal left out), drawn over the model
const WP=gl.createProgram();gl.attachShader(WP,sh(gl.VERTEX_SHADER,'attribute vec3 p;uniform mat4 P,V,M;void main(){gl_Position=P*V*M*vec4(p,1.0);}'));
gl.attachShader(WP,sh(gl.FRAGMENT_SHADER,'precision mediump float;uniform vec3 C;void main(){gl_FragColor=vec4(C,1.0);}'));gl.linkProgram(WP);
const WL={p:gl.getAttribLocation(WP,'p'),P:gl.getUniformLocation(WP,'P'),V:gl.getUniformLocation(WP,'V'),M:gl.getUniformLocation(WP,'M'),C:gl.getUniformLocation(WP,'C')};
let wire=false;
for(const m of MODELS){
  const d=f32(m.data);m.count=d.length/8;m.buf=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,m.buf);gl.bufferData(gl.ARRAY_BUFFER,d,gl.STATIC_DRAW);
  if(m.wire){const w=f32(m.wire);m.wcount=w.length/3;m.wbuf=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,m.wbuf);gl.bufferData(gl.ARRAY_BUFFER,w,gl.STATIC_DRAW)}
  // A 1x1 bone-coloured stand-in first, so the model is never sampled from an empty (black) texture.
  m.tex=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,m.tex);
  gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([226,206,172,255]));
  const params=()=>{gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MIN_FILTER,gl.NEAREST);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_MAG_FILTER,gl.NEAREST);
    gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE);gl.texParameteri(gl.TEXTURE_2D,gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE)};
  params();m.ready=true;m.painted=false;
  const im=new Image();
  im.onload=()=>{try{gl.bindTexture(gl.TEXTURE_2D,m.tex);gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL,false);gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,false);
    gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,im);params();m.painted=true}catch(e){note='texture: '+e}ui();draw()};
  im.onerror=()=>{note='texture image failed to load';ui()};im.src=m.png;
}
let note='';
let upright=true;  // held weapons are judged standing, tip up (Mark 2026-12-04)
const UP=new Float32Array([0,1,0,0,-1,0,0,0,0,0,1,0,0,0,0,1]),FLAT=new Float32Array([1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1]);
const fit=()=>{const a=cv.clientWidth/Math.max(cv.clientHeight,1),k=(MODELS[cur]&&MODELS[cur].fit||0.75)/0.75;return k*(upright?Math.max(1.75,0.62/a):Math.max(1.3,1.45/a))};  // framed to the model's own size
let cur=0,yaw=0.5,pitch=0.12,dist=fit(),tx=0,ty=0,spin=false,light=false;
const mb=document.getElementById('models');
MODELS.forEach((m,i)=>{const b=document.createElement('button');b.textContent=m.label;b.onclick=()=>{const was=MODELS[cur].fit;cur=i;if(MODELS[cur].fit!==was){dist=fit();tx=ty=0}ui();draw()};mb.appendChild(b);mb.appendChild(document.createTextNode(' '))});
function ui(){[...mb.querySelectorAll('button')].forEach((b,i)=>b.classList.toggle('on',i===cur));document.getElementById('spin').classList.toggle('on',spin);document.getElementById('stand').classList.toggle('on',upright);document.getElementById('wire').classList.toggle('on',wire);
  const m=MODELS[cur];info.textContent=m.label+' - '+m.count/3+' triangles, '+m.size+' m long. Drag to rotate, pinch or scroll to zoom, two fingers to pan. [build __BUILD__'+(m.painted?'':', plain colour')+(note?', '+note:'')+']'}
function persp(fov,a,n,f){const t=1/Math.tan(fov/2);return new Float32Array([t/a,0,0,0,0,t,0,0,0,0,(f+n)/(n-f),-1,0,0,2*f*n/(n-f),0])}
function view(){const cp=Math.cos(pitch),e=[dist*cp*Math.sin(yaw),dist*Math.sin(pitch),dist*cp*Math.cos(yaw)];
  const z=e.map(v=>v/dist),x=[Math.cos(yaw),0,-Math.sin(yaw)],y=[z[1]*x[2]-z[2]*x[1],z[2]*x[0]-z[0]*x[2],z[0]*x[1]-z[1]*x[0]];
  const d=a=>-(a[0]*e[0]+a[1]*e[1]+a[2]*e[2]);
  return new Float32Array([x[0],y[0],z[0],0,x[1],y[1],z[1],0,x[2],y[2],z[2],0,d(x)+tx,d(y)+ty,d(z),1])}
function draw(){const r=Math.min(window.devicePixelRatio||1,2),w=Math.round(cv.clientWidth*r),h=Math.round(cv.clientHeight*r);
  if(!w||!h)return;if(cv.width!==w||cv.height!==h){cv.width=w;cv.height=h}
  gl.viewport(0,0,w,h);const g=light?0.78:0.17;gl.clearColor(g,g,g+0.015,1);gl.clear(gl.COLOR_BUFFER_BIT|gl.DEPTH_BUFFER_BIT);
  const m=MODELS[cur];if(!m.ready)return;
  gl.uniformMatrix4fv(loc.P,false,persp(0.6,w/h,0.005,20));const Vm=view(),Mm=upright?UP:FLAT;gl.uniformMatrix4fv(loc.V,false,Vm);gl.uniformMatrix4fv(loc.M,false,Mm);
  const A=[Vm[0],Vm[1],Vm[2],Vm[4],Vm[5],Vm[6],Vm[8],Vm[9],Vm[10]],B=[Mm[0],Mm[1],Mm[2],Mm[4],Mm[5],Mm[6],Mm[8],Mm[9],Mm[10]],C=new Float32Array(9);
  for(let c=0;c<3;c++)for(let r=0;r<3;r++)C[c*3+r]=A[r]*B[c*3]+A[3+r]*B[c*3+1]+A[6+r]*B[c*3+2];
  gl.uniformMatrix3fv(loc.N,false,C);gl.activeTexture(gl.TEXTURE0);gl.uniform1i(loc.tex,0);
  gl.bindBuffer(gl.ARRAY_BUFFER,m.buf);gl.bindTexture(gl.TEXTURE_2D,m.tex);
  gl.enableVertexAttribArray(loc.p);gl.vertexAttribPointer(loc.p,3,gl.FLOAT,false,32,0);
  gl.enableVertexAttribArray(loc.n);gl.vertexAttribPointer(loc.n,3,gl.FLOAT,false,32,12);
  gl.enableVertexAttribArray(loc.t);gl.vertexAttribPointer(loc.t,2,gl.FLOAT,false,32,24);
  const al=m.alpha||1;gl.uniform1f(loc.A,al);gl.uniform1f(loc.S,m.shine||0);   // shine: a highlight from the light itself (glossy things)
  if(al<0.999){gl.enable(gl.BLEND);gl.blendFuncSeparate(gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA,gl.ONE,gl.ONE);gl.enable(gl.CULL_FACE);gl.cullFace(gl.FRONT);gl.drawArrays(gl.TRIANGLES,0,m.count);gl.cullFace(gl.BACK);gl.drawArrays(gl.TRIANGLES,0,m.count);gl.disable(gl.CULL_FACE);gl.disable(gl.BLEND)}   // see-through: far side first, then the near side over it
  else{if(wire&&m.wbuf){gl.enable(gl.POLYGON_OFFSET_FILL);gl.polygonOffset(1.0,1.0)}gl.drawArrays(gl.TRIANGLES,0,m.count);gl.disable(gl.POLYGON_OFFSET_FILL)}
  if(wire&&m.wbuf){gl.disableVertexAttribArray(loc.n);gl.disableVertexAttribArray(loc.t);gl.useProgram(WP);gl.uniformMatrix4fv(WL.P,false,persp(0.6,w/h,0.005,20));gl.uniformMatrix4fv(WL.V,false,Vm);gl.uniformMatrix4fv(WL.M,false,Mm);
    gl.uniform3f(WL.C,light?0.1:0.95,light?0.1:0.95,light?0.12:0.9);gl.bindBuffer(gl.ARRAY_BUFFER,m.wbuf);gl.enableVertexAttribArray(WL.p);gl.vertexAttribPointer(WL.p,3,gl.FLOAT,false,12,0);gl.drawArrays(gl.LINES,0,m.wcount);gl.useProgram(pr)}
  const er=gl.getError();if(er&&!note){note='GL error '+er;ui()}}
const pts=new Map();let pd=0,pm=null;
cv.addEventListener('pointerdown',e=>{cv.setPointerCapture(e.pointerId);pts.set(e.pointerId,[e.clientX,e.clientY]);pd=0;pm=null});
cv.addEventListener('pointermove',e=>{if(!pts.has(e.pointerId))return;const o=pts.get(e.pointerId);pts.set(e.pointerId,[e.clientX,e.clientY]);
  if(pts.size===1){yaw-=(e.clientX-o[0])*0.008;pitch=Math.max(-1.5,Math.min(1.5,pitch+(e.clientY-o[1])*0.008))}
  else if(pts.size===2){const [a,b]=[...pts.values()],d=Math.hypot(a[0]-b[0],a[1]-b[1]),mid=[(a[0]+b[0])/2,(a[1]+b[1])/2];
    if(pd){dist=Math.max(0.03,Math.min(6,dist*pd/d));const k=dist*0.0011;tx+=(mid[0]-pm[0])*k;ty-=(mid[1]-pm[1])*k}pd=d;pm=mid}
  draw()});
const up=e=>{pts.delete(e.pointerId);pd=0;pm=null};cv.addEventListener('pointerup',up);cv.addEventListener('pointercancel',up);
cv.addEventListener('wheel',e=>{e.preventDefault();dist=Math.max(0.03,Math.min(6,dist*Math.exp(e.deltaY*0.0012)));draw()},{passive:false});
document.getElementById('reset').onclick=()=>{yaw=0.5;pitch=0.12;dist=fit();tx=ty=0;draw()};
document.getElementById('stand').onclick=()=>{upright=!upright;dist=fit();tx=ty=0;ui();draw()};
document.getElementById('bg').onclick=()=>{light=!light;draw()};
document.getElementById('wire').onclick=()=>{wire=!wire;ui();draw()};
document.getElementById('spin').onclick=()=>{spin=!spin;ui();if(spin)tick()};
function tick(){if(!spin)return;yaw+=0.01;draw();requestAnimationFrame(tick)}
window.addEventListener('resize',draw);ui();draw();
// A page opened inside an app can be laid out, hidden or paused after the first draw, which left a blank view.
if(window.ResizeObserver)new ResizeObserver(draw).observe(cv);
document.addEventListener('visibilitychange',draw);window.addEventListener('pageshow',draw);window.addEventListener('focus',draw);
cv.addEventListener('webglcontextlost',e=>{e.preventDefault();info.textContent='The browser paused the 3D view. Reload the page to bring it back.'});
cv.addEventListener('webglcontextrestored',()=>location.reload());
let warm=0;(function w(){draw();if(++warm<120)requestAnimationFrame(w)})();
</script></body></html>
"""


def panel_edges(T):
	"""The edges a person would see in the model: every triangle edge, except a four-sided panel's inner diagonal (the
	longest edge of a triangle whose neighbour across it lies in the same plane)."""
	q = np.round(T / 1e-5).astype(np.int64)
	n = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0]); n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-15)
	owner, out = {}, []
	for t in range(len(T)):
		for a, b in ((0, 1), (1, 2), (2, 0)):
			k = tuple(sorted((tuple(q[t, a]), tuple(q[t, b]))))
			owner.setdefault(k, []).append((t, a, b))
	for k, lst in owner.items():
		t, a, b = lst[0]
		if len(lst) == 2:
			u = lst[1][0]
			L = [np.linalg.norm(T[t, i] - T[t, (i + 1) % 3]) for i in range(3)]
			longest = abs(np.linalg.norm(T[t, a] - T[t, b]) - max(L)) < 1e-9
			if longest and n[t] @ n[u] > 0.985: continue
		out += [T[t, a], T[t, b]]
	return np.array(out, float).reshape(-1, 3) if out else np.zeros((0, 3))


def write_viewer(path, title, models):
	out = []
	for label, mesh, tex, *more in models:                 # optional 4th value = opacity (below 1 draws see-through), 5th = shine (0..1, a glossy highlight)
		lo, hi = mesh.bounds()
		c = (lo + hi) / 2
		p = mesh.tris - c                                   # item frame: x along the handle, z up
		pos = np.stack([p[..., 0], p[..., 2], -p[..., 1]], -1)   # -> GL: y up
		n = getattr(mesh, "face_normals", None)                # quadkit.panelize: both halves of a panel share one normal
		if n is None:
			n = mesh.normals()
		nrm = np.repeat(np.stack([n[:, 0], n[:, 2], -n[:, 1]], -1)[:, None, :], 3, axis=1)
		vn = getattr(mesh, "vertex_normals", None)              # quadkit.smooth: a normal per corner, for rounded things that should not look faceted
		if vn is not None:
			nrm = np.stack([vn[..., 0], vn[..., 2], -vn[..., 1]], -1)
		data = np.concatenate([pos, nrm, mesh.uv], -1).astype("<f4").tobytes()
		wire = base64.b64encode(panel_edges(pos).astype("<f4").tobytes()).decode()
		buf = io.BytesIO()
		tex.convert("RGB").save(buf, "PNG")
		ext = hi - lo
		# 'fit': the size the camera frames - the length, or the width if the thing is squat (a phone screen is narrow)
		out.append(dict(label=label, alpha=float(more[0]) if more else 1.0, shine=float(more[1]) if len(more) > 1 else 0.0, size=round(float(ext.max()), 2), fit=round(float(max(ext[0], 2.4 * max(ext[1], ext[2]))), 3), data=base64.b64encode(data).decode(), wire=wire,
						png="data:image/png;base64," + base64.b64encode(buf.getvalue()).decode()))
	with open(path, "w", newline="\n") as f:
		import time
		f.write(HTML.replace("__BUILD__", time.strftime("%m%d-%H%M")).replace("__TITLE__", title).replace("__MODELS__", json.dumps(out)))
