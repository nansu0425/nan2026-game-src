"""Pull the baked textures out of a generated model, for Unity.

The texture does NOT travel with the mesh through Blender and UE. UE needs only
geometry for the weight transfer and does not carry materials, so a mesh that has
been round-tripped arrives in Unity with a bare `Fbx Default Material 0` and no
base map -- which looks like an untextured white character and is easy to mistake
for a generation problem.

The UV set survives the whole chain, so the fix is to take the image straight from
the generator's output and pair it with the skinned mesh in Unity
(CHARACTER_PIPELINE.md section 3).

Run headless:
    blender -b --factory-startup --python extract_texture.py -- <src.glb> <outdir> [name]

Set `maxTextureSize` when importing the result, per rule 10 -- the source stays at
whatever the generator produced.
"""
import bpy
import os
import sys


def main():
    argv = sys.argv
    if "--" not in argv:
        raise SystemExit(
            "usage: blender -b --python extract_texture.py -- <src.glb> <outdir> [name]")
    i = argv.index("--")
    src, outdir = argv[i + 1], argv[i + 2]
    stem = argv[i + 3] if len(argv) > i + 3 else "BaseColor"

    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(src)[1].lower()
    if ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=src)
    else:
        bpy.ops.import_scene.fbx(filepath=src)

    if not os.path.isdir(outdir):
        os.makedirs(outdir)

    n = 0
    for im in bpy.data.images:
        if im.size[0] == 0:
            continue  # render result and other placeholders
        name = ("%s.png" % stem) if n == 0 else ("%s_%d.png" % (stem, n))
        path = os.path.join(outdir, name)
        im.file_format = "PNG"
        im.save(filepath=path)
        print("TEX %s %dx%d ch=%d" % (path, im.size[0], im.size[1], im.channels))
        n += 1

    print("TEX_COUNT %d" % n)
    if n == 0:
        print("TEX_NONE the source carries no image -- check that texture:true was set")


main()
