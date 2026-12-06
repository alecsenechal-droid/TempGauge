# Finition de l'avatar genere par Tripo (alec_memoji.glb) : materiaux peau douce, eclairage studio, rendus.
# Usage : blender --background --factory-startup --python finition.py -- <glb> <dossier_sortie>
import bpy, sys, os, math
from mathutils import Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
GLB, OUT = ARGS[0], ARGS[1]
os.makedirs(OUT, exist_ok=True)
SAT, VAL, HUE = 0.78, 1.1, 0.495
IRIS = [(250, 402), (380, 402)]   # centres des iris dans la vue "tete" d'origine (cible z 1.45, distance 5.2)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
bpy.ops.import_scene.gltf(filepath=GLB)
meshes = [o for o in scene.objects if o.type == "MESH"]
print("OBJETS", [(o.name, len(o.data.polygons), [m.name for m in o.data.materials]) for o in meshes])

# Normaliser : hauteur 2, base a z=0, centre en x/y
bpy.ops.object.select_all(action="DESELECT")
for o in meshes: o.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1: bpy.ops.object.join()
av = bpy.context.view_layer.objects.active; av.name = "Avatar"
bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
pts = [av.matrix_world @ v.co for v in av.data.vertices]
mn = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
mx = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
s = 2.0 / (mx.z - mn.z)
av.location = (-(mn.x + mx.x) / 2 * s, -(mn.y + mx.y) / 2 * s, -mn.z * s); av.scale = (s, s, s)
bpy.ops.object.transform_apply(location=True, scale=True)
print("BOITE", [round(v, 3) for v in mn], [round(v, 3) for v in mx])
for p in av.data.polygons: p.use_smooth = True

# Materiau : garder la texture, adoucir (look Memoji : peu de brillance, legere diffusion sous la surface)
for m in av.data.materials:
    p = m.node_tree.nodes.get("Principled BSDF")
    if not p: continue
    for k, v in (("Roughness", 0.45), ("Subsurface Weight", 0.12), ("Subsurface Scale", 0.02),
                 ("Specular IOR Level", 0.35), ("Metallic", 0.0)):
        if k in p.inputs and not p.inputs[k].is_linked: p.inputs[k].default_value = v
    # la carte de rugosite/metal PBR de Tripo rend la peau trop plastique : on la debranche
    for k in ("Roughness", "Metallic"):
        if k in p.inputs:
            for l in list(p.inputs[k].links): m.node_tree.links.remove(l)
    p.inputs["Roughness"].default_value = 0.45; p.inputs["Metallic"].default_value = 0.0
    # Correction de couleur : peau moins orangee, un peu plus claire (comme le portrait Memoji)
    bc = p.inputs["Base Color"]
    if bc.is_linked:
        src = bc.links[0].from_socket
        hs = m.node_tree.nodes.new("ShaderNodeHueSaturation")
        hs.inputs["Saturation"].default_value = SAT; hs.inputs["Value"].default_value = VAL
        hs.inputs["Hue"].default_value = HUE
        nt = m.node_tree; L = nt.links.new
        L(src, hs.inputs["Color"])
        # masque : seulement les teintes orangees (peau), pas le rouge du chandail ni les cheveux tres sombres
        sep = nt.nodes.new("ShaderNodeSeparateColor"); sep.mode = "HSV"; L(src, sep.inputs["Color"])
        def ramp(sock, a, b):
            mr = nt.nodes.new("ShaderNodeMapRange"); mr.interpolation_type = "SMOOTHSTEP"; mr.clamp = True
            mr.inputs["From Min"].default_value = a; mr.inputs["From Max"].default_value = b
            L(sock, mr.inputs["Value"]); return mr.outputs["Result"]
        def mul(a, b):
            mm = nt.nodes.new("ShaderNodeMath"); mm.operation = "MULTIPLY"; L(a, mm.inputs[0]); L(b, mm.inputs[1]); return mm.outputs[0]
        up = ramp(sep.outputs["Red"], 0.025, 0.05)        # au-dessus du rouge
        down = ramp(sep.outputs["Red"], 0.16, 0.12)       # en dessous du jaune
        bright = ramp(sep.outputs["Blue"], 0.25, 0.4)     # pas les zones sombres
        mask = mul(mul(up, down), bright)
        mix = nt.nodes.new("ShaderNodeMix"); mix.data_type = "RGBA"
        L(mask, mix.inputs[0]); L(src, mix.inputs[6]); L(hs.outputs["Color"], mix.inputs[7])
        L(mix.outputs[2], bc)

# Lumiere studio douce
world = bpy.data.worlds.new("Monde"); scene.world = world; world.use_nodes = True
bg = world.node_tree.nodes["Background"]; bg.inputs[1].default_value = 0.6
HEAD = Vector((0, 0, 1.45))
def light(name, loc, energy, size):
    ld = bpy.data.lights.new(name, "AREA"); ld.energy = energy; ld.size = size
    o = bpy.data.objects.new(name, ld); scene.collection.objects.link(o); o.location = loc
    o.rotation_euler = (HEAD - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
light("Cle", (-2.5, -4, 3.5), 500, 4)
light("Remplissage", (3, -3.5, 1.5), 180, 5)
light("Contour", (1, 3.5, 3.5), 400, 3)

engines = [e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
scene.render.engine = "BLENDER_EEVEE" if "BLENDER_EEVEE" in engines else "BLENDER_EEVEE_NEXT"
for attr, val in (("taa_render_samples", 64), ("use_raytracing", True)):
    try: setattr(scene.eevee, attr, val)
    except Exception: pass
scene.render.film_transparent = True
scene.render.resolution_x = scene.render.resolution_y = 640
scene.render.image_settings.file_format = "PNG"; scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "Standard"

tgt = bpy.data.objects.new("Cible", None); scene.collection.objects.link(tgt)
cd = bpy.data.cameras.new("Camera"); cd.lens = 85
cam = bpy.data.objects.new("Camera", cd); scene.collection.objects.link(cam); scene.camera = cam
tc = cam.constraints.new("TRACK_TO"); tc.target = tgt; tc.track_axis = "TRACK_NEGATIVE_Z"; tc.up_axis = "UP_Y"

def aim(yaw, tz, dist):
    tgt.location = (0, 0, tz); a = math.radians(yaw)
    cam.location = (dist * math.sin(a), -dist * math.cos(a), tz + 0.1)
    bpy.context.view_layer.update()

# Reflets dans les yeux (signature Memoji) : rayon lance depuis la camera "tete" sur les iris reperes a l'image.
aim(0, 1.45, 5.2)
fr = [cam.matrix_world @ c for c in cam.data.view_frame(scene=scene)]  # haut-droite, bas-droite, bas-gauche, haut-gauche
def ray_px(px, py):
    u, v = px / 640, py / 640
    p = fr[3] + (fr[0] - fr[3]) * u + (fr[2] - fr[3]) * v
    d = (p - cam.location).normalized()
    hit, loc, nor, *_ = scene.ray_cast(bpy.context.evaluated_depsgraph_get(), cam.location, d)
    return loc if hit else None, nor
shine = bpy.data.materials.new("Reflet"); shine.use_nodes = True
sp = shine.node_tree.nodes["Principled BSDF"]
sp.inputs["Base Color"].default_value = (1, 1, 1, 1); sp.inputs["Emission Color"].default_value = (1, 1, 1, 1)
sp.inputs["Emission Strength"].default_value = 4.0
for (ix, iy) in IRIS:
    for dx, dy, r in ((7, -8, 0.016), (-6, 7, 0.007)):
        loc, nor = ray_px(ix + dx, iy + dy)
        if loc is None: continue
        bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=loc + nor * 0.004, segments=24, ring_count=12)
        o = bpy.context.active_object; o.scale = (1, 0.35, 1); o.data.materials.append(shine)
        for pl in o.data.polygons: pl.use_smooth = True

# Le modele de Tripo regarde vers -Y (convention glTF importee). Vues : buste face, trois-quarts, tete seule (icone).
VIEWS = [("face", 0, 1.1, 8.0), ("34", 30, 1.1, 8.0), ("tete", 0, 1.4, 6.2)]
for name, yaw, tz, dist in VIEWS:
    aim(yaw, tz, dist)
    scene.render.filepath = os.path.join(OUT, f"fin_{name}.png")
    bpy.ops.render.render(write_still=True); print("RENDU", name)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, "alec_memoji.blend"))
print("BLEND OK")
