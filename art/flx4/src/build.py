"""Builds the DDJ-FLX4 in Blender from build/layout.json. Every control is its own named object with its
pivot where it really turns or slides, and its movement stored as custom properties (glTF extras).

  python3 src/build.py            (with the `bpy` 5.x wheel)   or
  blender -b --factory-startup -P src/build.py
"""
import bpy, bmesh, json, math, os
from mathutils import Matrix

ROOT = os.getcwd(); B = os.path.join(ROOT, 'build')
D = json.load(open(f'{B}/layout.json')); TOP, W, DP = D['size']['top'], D['size']['w'], D['size']['d']
MM = .001
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
root = bpy.data.objects.new('ddj_flx4', None); scene.collection.objects.link(root)
root['source'] = 'build/layout.json'; root['units'] = 'meters'

# ------------------------------------------------------------------ materials
def srgb(h): return [((c/12.92) if c <= .04045 else ((c+.055)/1.055)**2.4) for c in (int(h[i:i+2], 16)/255 for i in (1, 3, 5))] + [1]
def mat(name, col='#ffffff', rough=.5, metal=0, img=None, alpha=False, emit=0, coat=0):
    m = bpy.data.materials.new(name); m.use_nodes = True; n = m.node_tree.nodes; p = n['Principled BSDF']
    p.inputs['Base Color'].default_value = srgb(col); p.inputs['Roughness'].default_value = rough; p.inputs['Metallic'].default_value = metal
    if emit: p.inputs['Emission Color'].default_value = srgb(col); p.inputs['Emission Strength'].default_value = emit
    if coat: p.inputs['Coat Weight'].default_value = coat; p.inputs['Coat Roughness'].default_value = .15
    if img:
        t = n.new('ShaderNodeTexImage'); t.image = bpy.data.images.load(f'{B}/{img}.png', check_existing=True)
        m.node_tree.links.new(t.outputs['Color'], p.inputs['Base Color'])
        if alpha: m.node_tree.links.new(t.outputs['Alpha'], p.inputs['Alpha']); m.surface_render_method = 'BLENDED'
    return m
M = dict(panel=mat('panel_print', rough=.62, img='panel'), body=mat('body', '#1c1c1c', .6), dark=mat('recess', '#070707', .8),
         caps=mat('caps_print', rough=.5, img='caps'), gloss=mat('gloss_black', '#0d0d0d', .24), rubber=mat('jog_side', '#161616', .4),
         platter=mat('jog_top', '#222222', .58), hub=mat('jog_hub', rough=.42, img='caps'), white=mat('white_line', '#f2f2f0', .4),
         steel=mat('steel', '#c9c9c9', .28, 1), gold=mat('gold', '#d9a441', .25, 1), red=mat('rca_red', '#b3201d', .4), rcaw=mat('rca_white', '#e8e8e6', .4),
         rear=mat('rear_print', rough=.6, img='rear', alpha=True), front=mat('front_print', rough=.6, img='front', alpha=True), foot=mat('foot', '#101010', .9),
         led_orange=mat('led_orange', '#ff8a2a', .4), led_green=mat('led_green', '#a8f02c', .4), led_red=mat('led_red', '#ff3b30', .4), marker=mat('marker', '#f4f4f2', .7))

# ------------------------------------------------------------------ mesh helpers (mm in, metres out)
def circle(r, z, n=48, f=None):
    out = []
    for i in range(n):
        a = 2*math.pi*i/n; q = r - (f(a) if f else 0); out.append((q*math.cos(a), q*math.sin(a), z))
    return out
def rrect(w, h, r, z, seg=5):
    r = max(min(r, w/2-.001, h/2-.001), .001); out = []
    for cx, cy, a0 in ((w/2-r, h/2-r, 0), (-w/2+r, h/2-r, 90), (-w/2+r, -h/2+r, 180), (w/2-r, -h/2+r, 270)):
        for i in range(seg+1): a = math.radians(a0+90*i/seg); out.append((cx+r*math.cos(a), cy+r*math.sin(a), z))
    return out
def loft(loops, cap0=True, cap1=True):
    n = len(loops[0]); v = [p for l in loops for p in l]; f = []
    for k in range(len(loops)-1):
        for i in range(n): j = (i+1) % n; f.append((k*n+i, k*n+j, (k+1)*n+j, (k+1)*n+i))
    if cap0: f.append(tuple(reversed(range(n))))
    if cap1: f.append(tuple(range((len(loops)-1)*n, len(loops)*n)))
    return v, f
def box(w, d, z0, z1, x=0, y=0): return loft([[(x+a*w/2, y+b*d/2, z) for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1))] for z in (z0, z1)])
def move(vf, dx=0, dy=0, dz=0, m=None):
    v, f = vf; return [tuple((m @ __import__('mathutils').Vector(p)) if m else p) for p in v] if False else [(p[0]+dx, p[1]+dy, p[2]+dz) for p in v], f
def rot(vf, axis, deg):
    R = Matrix.Rotation(math.radians(deg), 3, axis); from mathutils import Vector
    return [tuple(R @ Vector(p)) for p in vf[0]], vf[1]
def bevel_block(w, h, r, z0, z1, b=.5, w2=None, h2=None):
    """Rounded block with a soft top edge, optionally tapering to w2 x h2."""
    w2, h2 = w2 or w, h2 or h; L = [rrect(w, h, r, z0), rrect(w2, h2, r, z1-b)]
    for a in (30, 60, 90): q = b*(1-math.cos(math.radians(a))); L.append(rrect(w2-2*q, h2-2*q, max(r-q, .05), z1-b+b*math.sin(math.radians(a))))
    return loft(L)
def disc(r, z0, z1, b=.5, n=64, dome=0):
    L = [circle(r, z0, n), circle(r, z1-b, n)]
    for a in (30, 60, 90): L.append(circle(r-b*(1-math.cos(math.radians(a))), z1-b+b*math.sin(math.radians(a)), n))
    if dome:
        for k in (.75, .45, .15): L.append(circle((r-b)*k, z1+dome*(1-k*k), n))
    return loft(L)

def obj(name, parts, pos=(0, 0, 0), parent=root, uv=False, angle=32, props=None):
    """parts: list of (verts, faces, material key). uv: planar print coordinates from above."""
    me = bpy.data.meshes.new(name); V, F, MI, mats = [], [], [], []
    for (v, f), key in parts:
        if key not in mats: mats.append(key)
        o = len(V); V += v; F += [tuple(i+o for i in q) for q in f]; MI += [mats.index(key)]*len(f)
    me.from_pydata([tuple(c*MM for c in p) for p in V], [], F); me.update()
    for k in mats: me.materials.append(M[k])
    me.polygons.foreach_set('material_index', MI)
    bm = bmesh.new(); bm.from_mesh(me); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bm.to_mesh(me); bm.free()
    if uv: planar(me, pos)
    me.shade_smooth(); me.set_sharp_from_angle(angle=math.radians(angle))
    ob = bpy.data.objects.new(name, me); scene.collection.objects.link(ob); ob.parent = parent; ob.location = [c*MM for c in pos]
    for k, val in (props or {}).items(): ob[k] = val
    return ob
def planar(me, pos):
    l = me.uv_layers.new(name='print').data; vs = me.vertices
    for lp in me.loops:
        p = vs[lp.vertex_index].co; l[lp.index].uv = ((p.x/MM+pos[0]+W/2)/W, (p.y/MM+pos[1]+DP/2)/DP)

# ------------------------------------------------------------------ body and panel
def outline(ins, z): return rrect(W-2*ins, DP-2*ins, 10-ins*.5, z, 10)
obj('body', [(loft([outline(5.5, 1.8), outline(5, 2.2), outline(0, 6.2), outline(0, 36.0)]), 'body')])
for i, (sx, sy) in enumerate(((-1, -1), (1, -1), (-1, 1), (1, 1))):
    obj(f'foot{i+1}', [(disc(8, 0, 2.2, .6, 32), 'foot')], (sx*219, sy*112, 0))
panel = obj('panel', [(loft([outline(0, 36.0-TOP), outline(0, -.7), outline(.2, -.2), outline(.7, 0)]), 'panel')], (0, 0, TOP))
cut, slots = [], []
def hole(vf, x, y): cut.append(move(vf, x, y))
for c in D['controls']:
    x, y, _ = c['pos']; k = c['kind']
    if k == 'jog': hole(loft([circle(71, -6, 144), circle(71, 6, 144)]), x, y)
    if k == 'button':
        if c['shape'] == 'round': hole(loft([circle(c['size'][0]+.55, -6, 64), circle(c['size'][0]+.55, 6, 64)]), x, y)
        else: hole(loft([rrect(c['size'][0]+1.1, c['size'][1]+1.1, 1.1, z) for z in (-6, 6)]), x, y)
    if k == 'encoder': hole(loft([circle(8.4, -6, 64), circle(8.4, 6, 64)]), x, y)
    if k == 'fader':
        a, b = c['move']['mm']; n = abs(a-b)+8; q = 3.0
        hole(loft([rrect(*((n, q) if c['move']['axis'] == 'x' else (q, n)), .6, z) for z in (-6, 6)]), x, y)
    if k == 'switch': hole(loft([rrect(17.7, 7, .8, z) for z in (-6, 6)]), x, y)
for l in D['leds']: hole(loft([rrect(l['size'][0]+.3, l['size'][1]+.3, .7, z) for z in (-6, 6)]), l['pos'][0], l['pos'][1])
cutter = obj('cutter', [(c, 'dark') for c in cut], (0, 0, TOP))
bo = panel.modifiers.new('holes', 'BOOLEAN'); bo.object = cutter; bo.operation = 'DIFFERENCE'; bo.solver = 'EXACT'
dg = bpy.context.evaluated_depsgraph_get(); me = bpy.data.meshes.new_from_object(panel.evaluated_get(dg)); panel.modifiers.clear(); panel.data = me
bpy.data.objects.remove(cutter)
for a in list(me.uv_layers): me.uv_layers.remove(a)
planar(me, (0, 0)); me.materials.clear(); me.materials.append(M['panel']); me.materials.append(M['dark'])
for p in me.polygons:                       # hole walls and floors stay dark
    p.material_index = 1 if (abs(p.normal.z) < .3 and max(abs(p.center.x/MM)-W/2, abs(p.center.y/MM)-DP/2) < -1.2) else 0
me.shade_smooth(); me.set_sharp_from_angle(angle=math.radians(32))
obj('panel_floor', [(loft([rrect(W-4, DP-4, 8, z, 6) for z in (0, .05)]), 'dark')], (0, 0, 36.02))

# ------------------------------------------------------------------ controls
def knob_mesh(style):
    s = {'main': (7.1, 5.75, 4.85, 19.4), 'small': (5.3, 4.5, 3.8, 18.4), 'browse': (7.6, 6.5, 6.0, 18.6)}[style]
    sk, r0, r1, h = s; n = 120
    fl = lambda a: .42*max(0, math.cos(12*a))**2.5
    L = [circle(sk, 0, n), circle(sk, 1.1, n), circle(sk-.35, 1.7, n), circle(r0+.75, 2.8, n), circle(r0+.15, 4.0, n), circle(r0, 4.6, n, fl)]
    for k in (.33, .66, 1): L.append(circle(r0+(r1-r0)*k, 4.6+(h-5.6)*k, n, fl))
    L += [circle(r1-.25, h-.35, n, lambda a: fl(a)*.8), circle(r1-.75, h, n), circle(r1-1.3, h-.12, n)]
    parts = [(loft(L), 'gloss')]
    if style != 'browse':                   # white pointer: along the top, then down the side facing 12 o'clock
        w = .85 if style == 'main' else .75
        path = [(1.3, h-.1), (r1-.7, h+.1), (r1+.08, h-.75), (r0+.1, 4.8)]
        inner = [(1.3, h-.8), (r1-1.2, h-.8), (r1-.9, h-1.2), (r0-1, 4.8)]
        pts = path + inner[::-1]; parts.append((loft([[(x, y, z) for y, z in pts] for x in (-w/2, w/2)]), 'white'))
    return parts
def fader_cap(w, h, z):                     # tall block that narrows to a ridge with a white line
    L = [rrect(w, h, 1.0, 1.2), rrect(w, h, 1.0, 3.2), rrect(w-.9, h-1.6, .9, z-1.4), rrect(w-1.4, h-2.3, .8, z-.5), rrect(w-2.4, h-3.3, .6, z)]
    ln = bevel_block(w-2.2, 1.05, .1, z-1, z+.12, .1)
    s1 = move(box(.12, 1.05, 3.4, z-1.3), 0, 0)
    side = []
    for sg in (-1, 1): side.append(loft([[(sg*(w/2-.3), -.52, 3.4), (sg*(w/2+.06), -.52, 3.4), (sg*(w/2+.06), .52, 3.4), (sg*(w/2-.3), .52, 3.4)],
                                          [(sg*(w/2-1.3), -.52, z-.3), (sg*(w/2-.55), -.52, z-.6), (sg*(w/2-.55), .52, z-.6), (sg*(w/2-1.3), .52, z-.3)]]))
    return [(loft(L), 'gloss'), (ln, 'white')] + [(q, 'white') for q in side]
def tempo_cap(w, d, z):                     # low cap, scooped on both sides of a raised centre bar
    prof = [(-d/2, 1), (-d/2, 6.6), (-d/2+.8, 7.4)]
    for i in range(9): a = i/8; prof.append((-d/2+1.6+(d/2-3.6)*a, 7.4-2.0*math.sin(math.pi*min(1, a*1.1))+(z-7.9)*a**5))
    prof += [(-1.5, z-.35), (-1.1, z)]; prof = prof + [(-y, q) for y, q in reversed(prof)]
    body = loft([[(x, y*s, 1+(q-1)*s2) for y, q in prof] for x, s, s2 in ((-w/2, .97, .97), (-w/2+.5, 1, 1), (w/2-.5, 1, 1), (w/2, .97, .97))])
    return [(body, 'gloss'), (bevel_block(w-1, .8, .1, z-.5, z+.1, .1), 'white')]
def jog_mesh():
    n, rows = 288, 18; Lp = [circle(65.2, -2.6, n), circle(66.0, -1.6, n)]
    for i in range(rows+1):
        t = i/rows; z = -1+12.6*t; r = 66.2-5.4*t**1.35
        def f(a, t=t):
            u = ((a*18/(2*math.pi)+.5) % 1-.5)*2/.74; v = (t-.5)/.40; q = 1-u*u-v*v
            return 2.5*math.sqrt(q) if q > 0 else 0
        Lp.append(circle(r, z, n, f))
    Lp += [circle(60.2, 12.5, n), circle(59.4, 13.1, n), circle(58.6, 13.2, n), circle(58.3, 12.8, n)]
    return [(loft(Lp), 'rubber'), (disc(58.0, 12.3, 13.3, .3, 144), 'platter')]

flat = lambda d: json.dumps(d, separators=(',', ':'))
for c in D['controls']:
    x, y, z = c['pos']; k = c['kind']; uv = False
    props = dict(id=c['id'], label=c['label'], kind=k, section=c['section'], help=c['help'], move=flat(c['move']), default=c['default'])
    for q in ('led', 'lit', 'toggle', 'detent', 'steps'):
        if c.get(q): props[q] = c[q]
    if k == 'button':
        uv = True; h = c['height']; s = c['size']
        if c['shape'] == 'round':
            parts = [(disc(s[0], -3, h, .5 if s[0] > 5 else .8, 64, dome=.5 if c['id'].endswith(('loop_in', 'loop_out', 'fx.on')) else 0), 'caps')]
        elif c['shape'] == 'pad': parts = [(bevel_block(s[0], s[1], 1.2, -3, h, .5), 'caps')]
        else: parts = [(bevel_block(s[0], s[1], .9, -3, h, .4), 'caps')]
    elif k == 'knob': parts = knob_mesh(c['style'])
    elif k == 'encoder': parts = [(p, 'gloss') for p, _ in knob_mesh('browse')]
    elif k == 'jog': parts = jog_mesh()
    elif k == 'switch': parts = [(bevel_block(9, 6.2, .5, -3, .4, .2), 'gloss'), (bevel_block(3, 5.6, .5, 0, 3.6, .5, 2.2, 4.8), 'gloss')]
    elif k == 'fader':
        parts = dict(channel=lambda: fader_cap(20.6, 9.4, 16.2), tempo=lambda: tempo_cap(17.6, 19.4, 13.2), cross=lambda: [(rot(p, 'Z', 90), m) for p, m in fader_cap(20.6, 9.4, 16.2)])[c['style']]()
        parts.append((box(1.6, 5, -3.3, 1.4) if c['move']['axis'] == 'y' else box(5, 1.6, -3.3, 1.4), 'steel'))
    # origin = control at its neutral pose (centre of travel, pointer at 12 o'clock); the viewer applies `default`
    ob = obj(c['node'], parts, (x, y, z), uv=uv, props=props)
    if k == 'jog':
        hub = obj(c['node']+'_hub', [(loft([circle(27.8, 13.3, 96), circle(27.8, 13.36, 96)]), 'hub')], (0, 0, 0), ob); planar(hub.data, (x, y))
        obj(c['node']+'_marker', [(bevel_block(3.2, 24, .4, 13.2, 13.5, .1), 'marker')], (0, 43, 0), ob)
    if k == 'encoder': me = obj(c['node']+'_top', [(loft([circle(5.2, 18.5, 48), circle(5.2, 18.62, 48)]), 'hub')], (0, 0, 0), ob); planar(me.data, (x, y))
for l in D['leds']:
    obj(l['node'], [(bevel_block(*l['size'], .5, -3, .25, .15), f"led_{l['color']}")], l['pos'], props=dict(id=l['id'], kind='led', color=l['color']))

# ------------------------------------------------------------------ rear and front sockets
back = DP/2
def cyl(r, y0, y1, n=40): return rot(loft([circle(r, -y0, n), circle(r, -y1, n)]), 'X', 90)      # along +y
def ring(r, ri, y0, y1, n=40): return rot(loft([circle(ri, -y0+3, n), circle(ri, -y1, n), circle(r, -y1, n), circle(r, -y0, n)], False, False), 'X', 90)
R = lambda px: (512-px)*.5183
for nm, px in (('usb_power', 363), ('usb_data', 402)):
    obj(nm, [(rot(loft([rrect(9.6, 3.6, 1.7, z) for z in (.5, -.05)]), 'X', 90), 'steel'), (rot(loft([rrect(8.6, 2.6, 1.25, z) for z in (.3, -.12)]), 'X', 90), 'dark')], (R(px), back, 11.6))
obj('android_switch', [(rot(loft([rrect(7, 5, .5, z) for z in (.5, -.05)]), 'X', 90), 'dark'), (box(2.6, 1.6, -1.8, 1.8, -1.5, .6), 'gloss')], (R(448), back, 15.6))
for nm, px, m in (('rca_master_r', 628, 'red'), ('rca_master_l', 655, 'rcaw')):
    obj(nm, [(cyl(6.4, -1, .8), 'gloss'), (ring(4.15, 3.5, 0, 6.5), 'steel'), (cyl(3.5, 0, 5.6), m), (cyl(1.5, 5.5, 5.75), 'dark')], (R(px), back, 16))
obj('mic_jack', [(cyl(6.6, -1, 1.0), 'gloss'), (ring(5.3, 3.4, 0, 2.6), 'gold'), (cyl(3.4, 0, 1.2), 'dark')], (R(720), back, 15.8))
obj('mic_att', [(cyl(4.6, -1, .4), 'dark'), (cyl(3.5, 0, 5.4), 'gloss'), (box(.7, .2, .4, 3.4, 0, 5.4), 'white')], (R(750), back, 15.8), props=dict(id='mic.att', label='MIC ATT.', kind='rear'))
obj('lock_slot', [(rot(loft([rrect(3.2, 7.2, .8, z) for z in (.5, -.05)]), 'X', 90), 'dark')], (R(795), back, 15.8))
obj('phones_jack', [(rot(ring(3.9, 2.2, 0, .7), 'Z', 180), 'gloss'), (rot(cyl(2.2, -.5, .15), 'Z', 180), 'dark')], ((401-512)*.5183, -back, 21.8))
def decal(name, m, sgn):                    # sgn 1 rear, -1 front
    v = [(-241, 0, 6.4), (241, 0, 6.4), (241, 0, 39.4), (-241, 0, 39.4)]; me = bpy.data.meshes.new(name)
    ins = 12; u0 = ins/482                  # keep off the rounded corners
    v = [(sgn*(-241+ins)*-1, 0, 6.4), (sgn*(241-ins)*-1, 0, 6.4), (sgn*(241-ins)*-1, 0, 36), (sgn*(-241+ins)*-1, 0, 36)]
    me.from_pydata([tuple(c*MM for c in p) for p in v], [], [(0, 1, 2, 3)]); me.materials.append(M[m]); uvl = me.uv_layers.new(name='print').data
    t1 = (36-6.4)/33
    for i, q in enumerate(((u0, 0), (1-u0, 0), (1-u0, t1), (u0, t1))): uvl[i].uv = q
    ob = bpy.data.objects.new(name, me); scene.collection.objects.link(ob); ob.parent = root; ob.location = (0, sgn*(back+.04)*MM, 0)
decal('print_rear', 'rear', 1); decal('print_front', 'front', -1)

# ------------------------------------------------------------------ save and export
bpy.context.view_layer.update()
for im in bpy.data.images: im.pack()
bpy.ops.wm.save_as_mainfile(filepath=f'{B}/ddj-flx4.blend', compress=True)
bpy.ops.export_scene.gltf(filepath=f'{B}/ddj-flx4.glb', export_format='GLB', export_extras=True, export_yup=True, export_apply=False,
                          export_animations=False, export_cameras=False, export_lights=False)
tri = sum(sum(len(p.vertices)-2 for p in o.data.polygons) for o in scene.objects if o.type == 'MESH')
print('objects', len(scene.objects), 'triangles', tri, 'glb MB', round(os.path.getsize(f'{B}/ddj-flx4.glb')/1e6, 2))
