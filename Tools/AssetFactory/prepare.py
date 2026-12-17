import bpy,bmesh,mathutils,json
from pathlib import Path

def prepare(name,folder,height=1.0):
    root=Path(folder)
    root.mkdir(parents=True,exist_ok=True)
    src=bpy.data.objects[name+'.glb']
    assert src.type=='MESH' and len(src.data.materials)==1 and src.data.uv_layers.active
    obj=src.copy()
    obj.data=src.data.copy()
    bpy.context.collection.objects.link(obj)
    old=[o for o in bpy.context.selected_objects if o!=obj]
    active=bpy.context.view_layer.objects.active
    try:
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True)
        bpy.context.view_layer.objects.active=obj
        obj.data.transform(src.matrix_world)
        obj.parent=None
        obj.matrix_world=mathutils.Matrix.Identity(4)
        bm=bmesh.new()
        bm.from_mesh(obj.data)
        bmesh.ops.dissolve_degenerate(bm,edges=list(bm.edges),dist=1e-7)
        bmesh.ops.delete(bm,geom=[v for v in bm.verts if not v.link_faces],context='VERTS')
        bm.to_mesh(obj.data)
        bm.free()
        obj.data.validate()
        obj.data.update()
        bpy.context.view_layer.update()
        v=[mathutils.Vector(c) for c in obj.bound_box]
        center=sum(v,mathutils.Vector())/8
        center.z=min(a.z for a in v)
        obj.data.transform(mathutils.Matrix.Scale(height/obj.dimensions.z,4) @ mathutils.Matrix.Translation(-center))
        obj.data.update()
        tex={}
        for node in obj.data.materials[0].node_tree.nodes:
            if node.type!='TEX_IMAGE' or not node.image: continue
            im=node.image
            key='Base' if im.colorspace_settings.name=='sRGB' else ('Normal' if 'normal' in im.name.lower() else 'RM')
            assert key not in tex and im.has_data
            tmp=im.copy()
            tmp.scale(2048,2048)
            tmp.file_format='PNG'
            tmp.filepath_raw=str(root/(key+'.png'))
            tmp.save()
            bpy.data.images.remove(tmp)
            tex[key]=im.name
        assert len(tex)==3
        obj.data.materials.clear()
        bpy.ops.export_scene.fbx(filepath=str(root/(name+'.fbx')),use_selection=True,object_types={'MESH'},bake_anim=False,add_leaf_bones=False,apply_scale_options='FBX_SCALE_UNITS',axis_forward='-Z',axis_up='Y')
        obj.data.calc_loop_triangles()
        report=dict(triangles=len(obj.data.loop_triangles),textures=tex,height=height,pivot='bottom center')
        (root/'blender.json').write_text(json.dumps(report,indent=2))
        print(report)
    finally:
        mesh=obj.data
        bpy.data.objects.remove(obj,do_unlink=True)
        bpy.data.meshes.remove(mesh)
        for o in old:o.select_set(True)
        bpy.context.view_layer.objects.active=active
