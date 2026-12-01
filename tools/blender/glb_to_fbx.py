"""Converts a Meshy GLB prop to FBX + sibling PNG textures for Unity.

Usage:
  /Applications/Blender.app/Contents/MacOS/Blender -b --python tools/blender/glb_to_fbx.py -- <in.glb> <out_dir> <name>

Writes <out_dir>/<name>.fbx and the model's base-colour/normal/metal-rough textures as <name>.png,
<name>_n.png, <name>_ms.png (the sibling-texture convention RewardBarrel/WeaponCrate use). Export uses
bake_space_transform=False, axis_up=Y, axis_forward=-Z (see AGENTS.md gift-box gotchas).
"""
import bpy, sys, os

src, out_dir, name = sys.argv[sys.argv.index('--') + 1:][:3]
os.makedirs(out_dir, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=src)

# Pull each texture out of the first material's principled node.
mat = next((m for m in bpy.data.materials if m.use_nodes), None)
def save(img, suffix):
    if img is None: return
    p = os.path.join(out_dir, name + suffix + '.png')
    img.filepath_raw = p; img.file_format = 'PNG'; img.save()
    print("TEX", p)
if mat:
    bsdf = next((n for n in mat.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    def img_of(socket):
        if socket is None or not socket.is_linked: return None
        n = socket.links[0].from_node
        while n and n.type != 'TEX_IMAGE':
            ins = [i for i in n.inputs if i.is_linked]
            n = ins[0].links[0].from_node if ins else None
        return n.image if n else None
    if bsdf:
        save(img_of(bsdf.inputs['Base Color']), '')
        save(img_of(bsdf.inputs['Normal']), '_n')
        save(img_of(bsdf.inputs['Metallic']) or img_of(bsdf.inputs['Roughness']), '_ms')

tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in bpy.data.objects if o.type == 'MESH')
bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, name + '.fbx'), use_selection=False, object_types={'MESH'},
    bake_space_transform=False, axis_up='Y', axis_forward='-Z', path_mode='STRIP', embed_textures=False, mesh_smooth_type='FACE')
print("DONE", name, "tris", tris)
