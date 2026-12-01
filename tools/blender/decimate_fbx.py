"""Decimates a skinned FBX's meshes to a target triangle count and re-exports it with its baked animations.

Usage:
  /Applications/Blender.app/Contents/MacOS/Blender -b --python tools/blender/decimate_fbx.py -- <in.fbx> <out.fbx> <target_tris>

Used for Meshy enemy exports that come in far heavier than the crowd budget (~6-10k tris per zombie).
The Decimate modifier is moved ABOVE the Armature modifier before applying, so only the mesh is reduced
and the bind pose/weights are kept. Round-trips with Blender's default FBX axes (-Z forward, +Y up), which
is what Unity's importer expects, so the exported model keeps facing +Z in Unity like the original.
"""
import bpy, sys

args = sys.argv[sys.argv.index('--') + 1:]
src, dst, target = args[0], args[1], int(args[2])

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)

def tris(o): return sum(len(p.vertices) - 2 for p in o.data.polygons)

for o in [o for o in bpy.data.objects if o.type == 'MESH']:
    before = tris(o)
    if before <= target: continue
    bpy.context.view_layer.objects.active = o
    o.select_set(True)
    m = o.modifiers.new('Decimate', 'DECIMATE')
    m.ratio = target / before
    while o.modifiers.find('Decimate') != 0:
        bpy.ops.object.modifier_move_up(modifier='Decimate')
    bpy.ops.object.modifier_apply(modifier='Decimate')
    print(f"DECIMATE {o.name}: {before} -> {tris(o)} tris")

bpy.ops.object.select_all(action='SELECT')
bpy.ops.export_scene.fbx(
    filepath=dst, use_selection=False, object_types={'ARMATURE', 'MESH'},
    add_leaf_bones=False, bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
    bake_anim_force_startend_keying=True, path_mode='STRIP', embed_textures=False,
)
print("EXPORTED", dst)
