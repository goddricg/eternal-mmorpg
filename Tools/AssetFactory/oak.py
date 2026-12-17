"""Offline Redweir oak fallback. Run with Blender --background --factory-startup --python oak.py -- output.glb"""
import bpy,random,sys,math
from mathutils import Vector
from pathlib import Path
assert bpy.app.background
target=Path(sys.argv[-1])
assert target.suffix=='.glb' and not target.exists()
bpy.ops.wm.read_factory_settings(use_empty=True)
rng=random.Random(801)
u=rng.uniform
verts=[]
faces=[]
tones=[]
def face(v,i):
    faces.append(v)
    tones.append(i)
def radial(angle,r,h):
    return Vector((math.cos(angle)*r,math.sin(angle)*r,h))
def limb(points,sides):
    for j,(p,r) in enumerate(points):
        direction=(points[min(j+1,len(points)-1)][0]-points[max(j-1,0)][0]).normalized()
        a=direction.cross(Vector((0,1,0))).normalized()
        b=direction.cross(a)
        base=len(verts)
        for i in range(sides):
            t=i*math.tau/sides
            v=p+(math.cos(t)*a+math.sin(t)*b)*r*(1+.09*math.cos(t*5))
            v.z=max(0,v.z)
            verts.append(v)
        for i in range(sides):
            x=base+i
            y=base+(i+1)%sides
            if j:face((x-sides,y-sides,y,x),i%3)
        if j==0:face(tuple(reversed(range(base,base+sides))),0)
    face(tuple(range(base,base+sides)),2)
def crown(center,scale,tone,detail):
    import bmesh
    bm=bmesh.new()
    bmesh.ops.create_icosphere(bm,subdivisions=detail,radius=1)
    bm.verts.index_update()
    base=len(verts)
    for v in bm.verts:verts.append(center+Vector((v.co.x,v.co.y,v.co.z*.78))*scale*u(.88,1.13))
    for f in bm.faces:face(tuple(base+v.index for v in f.verts),max(3,min(9,tone+round(f.calc_center_median().z*1.65+u(-.65,.65)))))
    bm.free()
limb([(Vector(v),r) for v,r in [((0,0,0),.86),((.04,0,.46),.63),((-.1,.08,1.28),.48),((0,0,2.1),.52),((.12,0,3.15),.29),((0,0,4.7),.12)]],14)
for i in range(9):
    a=i*math.tau/9
    limb([(Vector((0,0,1.3)),.34),(radial(a,.5,.51),.34),(radial(a+.12,1,.17),.21),(radial(a+.17,1.43,.045),.06)],6)
for i in range(13):
    a=i*2.39996
    top=i>=8
    z=(4.5 if top else 3.36)+u(-.22,.22)
    p=radial(a,1.16 if top else 2.08,z)
    limb([(Vector((0,0,z-1.93)),.27),(radial(a+.1,.81,z-1.11),.21),(radial(a-.07,math.hypot(p.x,p.y)*.88,z-.77),.15),(p,.07)],7)
    tone=7 if top else 5
    crown(p,1.18,tone,2)
    for j in range(6):crown(p+radial(j*math.tau/6,.86,u(-.23,.37)),u(.43,.64),tone,1)
crown(Vector((0,0,5.16)),1.26,8,2)
mesh=bpy.data.meshes.new('Oak')
mesh.from_pydata(verts,[],faces)
mesh.update()
uv=mesh.uv_layers.new()
for f,k in zip(mesh.polygons,tones):
    for j,idx in enumerate(f.loop_indices):
        t=j*math.tau/len(f.loop_indices)
        uv.data[idx].uv=((k+.5+.36*math.cos(t))/10,.5+.4*math.sin(t))
o=bpy.data.objects.new('Oak',mesh)
bpy.context.scene.collection.objects.link(o)
mat=bpy.data.materials.new('Oak')
mat.use_nodes=True
tex=mat.node_tree.nodes.new('ShaderNodeTexImage')
tex.image=bpy.data.images.load(str(target.with_name('Base.png')))
mat.node_tree.links.new(tex.outputs[0],mat.node_tree.nodes.get('Principled BSDF').inputs['Base Color'])
mesh.materials.append(mat)
bpy.ops.export_scene.gltf(filepath=str(target),export_format='GLB')