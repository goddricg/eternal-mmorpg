"""blender --background --factory-startup --python-exit-code 1 --python lod.py -- folder height lod0.glb"""
import bpy, bmesh, sys, json
from pathlib import Path
from mathutils import Matrix, Vector

if not bpy.app.background:
    raise RuntimeError('Offline conversion only')
folder, height, *files = sys.argv[sys.argv.index('--')+1:]
limit=int(files.pop()) if len(files)==2 else None
assert len(files)==1 and float(height)>0
root=Path(folder).resolve()
ratios=json.loads(Path(__file__).with_name('budgets.json').read_text())['lod']
report=[]
for i,file in enumerate(files*3):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(Path(file).resolve()))
    meshes=[o for o in bpy.context.scene.objects if o.type=='MESH']
    assert len(meshes)==1 and meshes[0].data.uv_layers.active
    o=meshes[0]
    fraction=min(1.0,limit*.995/len(o.data.polygons)) if limit else 1.0
    if i or fraction<1:
        bpy.context.view_layer.objects.active=o
        dec=o.modifiers.new("LOD","DECIMATE")
        dec.ratio=ratios[i]*fraction
        dec.use_collapse_triangulate=True
        bpy.ops.object.modifier_apply(modifier=dec.name)
    m=o.data
    if i or fraction<1:
        bm=bmesh.new()
        bm.from_mesh(m)
        bmesh.ops.delete(bm,geom=[v for v in bm.verts if not v.link_faces],context='VERTS')
        bm.to_mesh(m)
        bm.free()
    m.transform(o.matrix_world)
    o.parent=None
    o.matrix_world=Matrix.Identity(4)
    m.update()
    bpy.context.view_layer.update()
    corners=[Vector(c) for c in o.bound_box]
    # Refit simplified levels to the reference envelope to avoid ground penetration.
    size=o.dimensions.copy()
    if i==0:
        reference=size.copy()
    pivot=sum(corners,Vector())/8
    pivot.z=min(c.z for c in corners)
    scales=[float(height)*a/(reference.z*b) for a,b in zip(reference,size)]
    matrix=Matrix.Diagonal(Vector([*scales,1.0])) @ Matrix.Translation(-pivot)
    m.transform(matrix)
    m.update()
    m.calc_loop_triangles()
    slots=[s.name for s in m.materials]
    if len(slots)==1:
        m.materials.clear()
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active=o
    bpy.context.view_layer.update()
    report.append(dict(lod=i,triangles=len(m.loop_triangles),dimensions=list(o.dimensions),slots=slots))
    bpy.ops.export_scene.fbx(filepath=str(root/f'LOD{i}.fbx'),use_selection=True,object_types={'MESH'},bake_anim=False,add_leaf_bones=False,apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y')
(root/'lod.json').write_text(json.dumps(report,indent=2))
