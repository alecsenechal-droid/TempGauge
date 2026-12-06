# Etats animes de la mascotte, a partir de la scene finie (alec_memoji.blend).
# Usage : blender --background --factory-startup --python etats.py -- <blend> <dossier_sortie> [etats] [taille] [icone]
# icone : cadrage serre sur le visage pour la zone de notification (accessoires rapproches).
# Sortie : <etat>_<n>.png (fond transparent), cadre carre sur la tete.
import bpy, sys, os, math
from mathutils import Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
BLEND, OUT = ARGS[0], ARGS[1]
ALL = ["ok", "effort", "charge", "chaud", "alerte", "dodo"]
STATES = ARGS[2].split(",") if len(ARGS) > 2 and ARGS[2] else ALL
SIZE = int(ARGS[3]) if len(ARGS) > 3 else 256
NF = 24
ICON = len(ARGS) > 4 and ARGS[4] == "icone"
STEP = int(ARGS[5]) if len(ARGS) > 5 else 1   # apercu rapide : une image sur STEP
os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=BLEND)
scene = bpy.context.scene
av = bpy.data.objects["Avatar"]
cam = scene.camera
for c in list(cam.constraints): cam.constraints.remove(c)

def lin(c):
    c = c / 255
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
def col(r, g, b, a=1.0): return (lin(r), lin(g), lin(b), a)
def mat(name, rgb, rough=0.4, emit=0.0, alpha=1.0, transm=0.0, coat=0.0):
    m = bpy.data.materials.new(name); m.use_nodes = True
    p = m.node_tree.nodes["Principled BSDF"]
    p.inputs["Base Color"].default_value = col(*rgb); p.inputs["Roughness"].default_value = rough
    p.inputs["Coat Weight"].default_value = coat; p.inputs["Transmission Weight"].default_value = transm
    if emit:
        p.inputs["Emission Color"].default_value = col(*rgb); p.inputs["Emission Strength"].default_value = emit
    if alpha < 1:
        p.inputs["Alpha"].default_value = alpha
        try: m.surface_render_method = "BLENDED"
        except Exception: pass
    return m

# ---------------------------------------------------------------- reperes : yeux (meme methode que finition.py)
def aim_persp(tz, dist):
    cam.data.type = "PERSP"; cam.location = (0, -dist, tz + 0.1)
    cam.rotation_euler = (Vector((0, 0, tz)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    bpy.context.view_layer.update()
aim_persp(1.45, 5.2)
fr = [cam.matrix_world @ c for c in cam.data.view_frame(scene=scene)]
def ray_px(px, py):
    u, v = px / 640, py / 640
    p = fr[3] + (fr[0] - fr[3]) * u + (fr[2] - fr[3]) * v
    d = (p - cam.location).normalized()
    hit, loc, nor, *_ = scene.ray_cast(bpy.context.evaluated_depsgraph_get(), cam.location, d)
    return loc, nor
EYES = [ray_px(250, 402), ray_px(380, 402)]
TEMPLE = ray_px(470, 330)       # tempe gauche de l'avatar (a droite a l'ecran)
HEAD_C = Vector((0, 0, 1.45))

# Tout ce qui bouge avec la tete est parente a un pivot place au cou.
piv = bpy.data.objects.new("Pivot", None); scene.collection.objects.link(piv); piv.location = (0, 0.05, 1.0)
bpy.context.view_layer.update()
for o in list(scene.objects):
    if o.type == "MESH":
        mw = o.matrix_world.copy(); o.parent = piv; o.matrix_parent_inverse = piv.matrix_world.inverted(); o.matrix_world = mw

# ---------------------------------------------------------------- materiaux
M = {
    "sweat": mat("Sueur", (110, 190, 255), 0.05, emit=0.4, coat=1.0),
    "steam": mat("Vapeur", (175, 190, 210), 0.6, emit=0.2, alpha=0.9),
    "win":   mat("Fenetre", (250, 250, 252), 0.35, emit=0.3),
    "bar":   mat("Barre", (40, 120, 255), 0.35, emit=0.6),
    "bar2":  mat("Barre2", (255, 70, 60), 0.35, emit=0.6),
    "bar3":  mat("Barre3", (40, 190, 90), 0.35, emit=0.6),
    "warn":  mat("Panneau", (255, 196, 0), 0.3, emit=0.6),
    "ink":   mat("Encre", (25, 25, 30), 0.5),
    "zzz":   mat("Zzz", (30, 90, 230), 0.3, emit=0.5),
    "lid":   mat("Paupiere", (214, 160, 124), 0.7),
    "lash":  mat("Cils", (45, 30, 25), 0.6),
    "flush": mat("Rougeur", (255, 70, 60), 0.6, alpha=0.55),
}

def sphere(name, loc, r, scale, m, parent=None):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=r, location=loc, segments=32, ring_count=16)
    o = bpy.context.active_object; o.name = name; o.scale = scale
    for pl in o.data.polygons: pl.use_smooth = True
    o.data.materials.append(M[m])
    if parent: o.parent = parent; o.matrix_parent_inverse = parent.matrix_world.inverted()
    return o

def rbox(name, loc, dims, m, bevel=0.03):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
    o = bpy.context.active_object; o.name = name; o.scale = dims
    bpy.ops.object.transform_apply(scale=True)
    b = o.modifiers.new("Bev", "BEVEL"); b.width = bevel; b.segments = 4
    o.data.materials.append(M[m]); return o

def text(name, body, loc, size, m, rot=(math.radians(90), 0, 0)):
    cu = bpy.data.curves.new(name, "FONT"); cu.body = body; cu.size = size; cu.extrude = 0.02
    cu.align_x = "CENTER"; cu.align_y = "CENTER"; cu.bevel_depth = 0.006
    o = bpy.data.objects.new(name, cu); scene.collection.objects.link(o)
    o.location = loc; o.rotation_euler = rot; o.data.materials.append(M[m]); return o

GROUPS = {s: [] for s in ALL}
def grp(s, *objs):
    GROUPS[s].extend(objs); return objs[0] if len(objs) == 1 else objs

# effort : deux gouttes de sueur sur la tempe
for i, (x, z, r) in enumerate(((0.4, 1.66, 0.075), (-0.43, 1.5, 0.055))):
    p = Vector((x, -0.5, z))
    d = sphere(f"Goutte{i}", p, r, (0.8, 0.6, 1.0), "sweat", piv)
    bpy.ops.mesh.primitive_cone_add(radius1=r * 0.78, radius2=0, depth=r * 1.5, location=p + Vector((0, 0, r * 1.05)))
    t = bpy.context.active_object; t.scale = (1, 0.75, 1); t.data.materials.append(M["sweat"])
    t.parent = d; t.matrix_parent_inverse = d.matrix_world.inverted()
    grp("effort", d, t)

# charge : trois petites fenetres qui tournent autour de la tete
WINS = []
for i, bm in enumerate(("bar", "bar2", "bar3")):
    body = rbox(f"Fen{i}", (0, 0, 0), (0.44, 0.03, 0.34), "win", 0.035)
    bar = rbox(f"FenBarre{i}", (0, -0.02, 0.12), (0.44, 0.035, 0.1), bm, 0.025)
    bar.parent = body
    WINS.append(body); grp("charge", body, bar)

# chaud : vapeur au-dessus de la tete + joues rouges
STEAM = [sphere(f"Vapeur{i}", (0, 0, 0), 0.09, (1, 1, 1), "steam") for i in range(4)]
grp("chaud", *STEAM)
for s in (-1, 1):
    p, n = ray_px(315 + s * 95, 470)
    f = sphere(f"Joue{s}", p + n * 0.012, 0.09, (1.25, 0.35, 0.8), "flush", piv)
    f.rotation_euler = (0, 0, s * math.radians(-10))
    grp("chaud", f)

SIGN_AT = Vector((0.36, -0.62, 1.80)) if ICON else Vector((0.56, -0.5, 1.92))
# alerte : panneau triangulaire jaune avec un point d'exclamation
bpy.ops.mesh.primitive_cone_add(vertices=3, radius1=0.3, radius2=0.3, depth=0.05, location=SIGN_AT)
sign = bpy.context.active_object; sign.name = "Panneau"; sign.rotation_euler = (math.radians(90), 0, 0)
b = sign.modifiers.new("Bev", "BEVEL"); b.width = 0.04; b.segments = 5; b.affect = "EDGES"
sign.data.materials.append(M["warn"])
exc = text("Excl", "!", SIGN_AT + Vector((0, -0.03, -0.03)), 0.36, "ink")
exc.data.body_format[0].use_bold = True
grp("alerte", sign, exc)

# dodo : paupieres fermees (courbe "sourire" endormi) + Z qui montent
for i, (loc, nor) in enumerate(EYES):
    lid = sphere(f"Paup{i}", loc + nor * 0.012, 0.12, (1.3, 0.35, 0.8), "lid", piv)
    cu = bpy.data.curves.new(f"CilsDodo{i}", "CURVE"); cu.dimensions = "3D"; cu.bevel_depth = 0.012; cu.use_fill_caps = True
    sp = cu.splines.new("BEZIER"); sp.bezier_points.add(2)
    for k, (dx, dz) in enumerate(((-0.11, 0.01), (0.0, -0.035), (0.11, 0.01))):
        bp = sp.bezier_points[k]; bp.co = loc + nor * 0.05 + Vector((dx, 0, dz)); bp.handle_left_type = bp.handle_right_type = "AUTO"
    lo = bpy.data.objects.new(f"CilsDodo{i}", cu); scene.collection.objects.link(lo); lo.data.materials.append(M["lash"])
    lo.parent = piv; lo.matrix_parent_inverse = piv.matrix_world.inverted()
    grp("dodo", lid, lo)
ZS = [text(f"Z{i}", "Z", (0, 0, 0), 0.22 - i * 0.04, "zzz") for i in range(3)]
for z in ZS: z.data.body_format[0].use_bold = True
grp("dodo", *ZS)

# ---------------------------------------------------------------- camera orthographique carree sur la tete
cam.data.type = "ORTHO"; cam.data.ortho_scale = 1.34 if ICON else 1.9
cam.location = (0, -6, 1.42 if ICON else 1.52); cam.rotation_euler = (math.radians(90), 0, 0)
scene.render.resolution_x = scene.render.resolution_y = SIZE
for attr, val in (("taa_render_samples", 32),):
    try: setattr(scene.eevee, attr, val)
    except Exception: pass
skin_mix = None  # pas de teinte globale : les joues rouges suffisent et gardent le chandail rouge

def pose(state, f):
    t = f / NF; w = 2 * math.pi * t
    piv.rotation_euler = (0, 0, 0); piv.location = (0, 0.05, 1.0); piv.scale = (1, 1, 1)
    if state == "ok":          # respiration lente
        piv.location.z = 1.0 + 0.012 * math.sin(w); piv.rotation_euler.y = math.radians(1.5 * math.sin(w))
    elif state == "effort":    # bouge plus vite, la sueur coule
        piv.location.z = 1.0 + 0.02 * abs(math.sin(2 * w)); piv.rotation_euler.y = math.radians(3 * math.sin(2 * w))
        for i, o in enumerate(g for g in GROUPS["effort"] if g.name.startswith("Goutte")):
            o.location.z = o["z0"] - 0.12 * ((t + i * 0.5) % 1.0)
    elif state == "charge":    # fenetres en orbite
        for i, o in enumerate(WINS):
            a = w + i * 2 * math.pi / 3
            R = 0.5 if ICON else 0.7
            o.location = (R * math.cos(a), -R * math.sin(a) - 0.2, (1.80 if ICON else 1.55) + (0.08 if ICON else 0.32) * math.sin(a + 1.0))
            o.rotation_euler = (math.radians(8), 0, -a * 0.15)
            hid = math.sin(a) < -0.55               # cachee quand elle passe derriere la tete
            o.hide_render = hid
            for ch in o.children: ch.hide_render = hid
        piv.rotation_euler.y = math.radians(2 * math.sin(w))
    elif state == "chaud":     # vapeur qui monte et grossit
        for i, o in enumerate(STEAM):
            k = (t + i / len(STEAM)) % 1.0
            o.location = (-0.3 + 0.2 * i + 0.05 * math.sin(w + i), -0.25 if not ICON else -0.75, (1.86 if ICON else 2.0) + (0.24 if ICON else 0.32) * k)
            s = (0.8 + 1.0 * k) if ICON else (0.6 + 0.9 * k); o.scale = (s, s, s)
            o.hide_render = k > 0.92
        piv.location.z = 1.0 + 0.01 * math.sin(w)
    elif state == "alerte":    # le panneau clignote / pulse, la tete tremble un peu
        s = 1.0 + 0.12 * math.sin(w)
        for o in GROUPS["alerte"]: o.scale = (s, s, s)
        piv.rotation_euler.y = math.radians(2.5 * math.sin(3 * w))
    elif state == "dodo":      # tete penchee, Z qui montent
        piv.rotation_euler.y = math.radians(-9 + 1.5 * math.sin(w)); piv.location.z = 1.0 + 0.008 * math.sin(w)
        for i, z in enumerate(ZS):
            k = (t + i / 3) % 1.0
            z.location = (0.30 + 0.2 * k, -0.6, 1.66 + 0.3 * k) if ICON else (0.42 + 0.22 * k, -0.6, 1.88 + 0.35 * k)
            z.hide_render = k > 0.9

for g in GROUPS["effort"]:
    if g.name.startswith("Goutte"): g["z0"] = g.location.z

for state in STATES:
    for s, objs in GROUPS.items():
        for o in objs: o.hide_render = (s != state)
    for f in range(0, NF, STEP):
        pose(state, f)
        bpy.context.view_layer.update()
        scene.render.filepath = os.path.join(OUT, f"{state}_{f}.png")
        bpy.ops.render.render(write_still=True)
    print("ETAT", state)
print("FINI")
