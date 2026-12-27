"""Draws the printed legends as two SVGs in panel coordinates: panel.svg (silkscreen) and caps.svg (button faces)."""
import json, math
D = json.load(open('build/layout.json')); C = {c['id']: c for c in D['controls']}
X0, Y0 = D['cx']-979, D['cy']-542.5; W, H = 1958, 1085
W1, G, OR, GN = '#d6d6d4', '#8d8d8b', '#ff8a2a', '#b6f02c'
o = []
def t(x, y, s, z=15, f=W1, w=500, a='middle', ls=0, fit=0):
    est = len(s) * z * .66                      # squeeze text that would leave its box
    sq = f' textLength="{fit}" lengthAdjust="spacingAndGlyphs"' if fit and est > fit else ''
    o.append(f'<text x="{x}" y="{y}" font-size="{z}" fill="{f}" font-weight="{w}" text-anchor="{a}" letter-spacing="{ls}"{sq}>{s}</text>')
def ln(x1, y1, x2, y2, w=2, c=W1): o.append(f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="{c}" stroke-width="{w}"/>')
def box(x, y, s, w, z=12):
    o.append(f'<rect x="{x-w/2}" y="{y-7}" width="{w}" height="14" rx="2.5" fill="none" stroke="{W1}" stroke-width="1.3"/>'); t(x, y+4.4, s, z, fit=w-7)
def inv(x, y, s, w, z=12):
    o.append(f'<rect x="{x-w/2}" y="{y-8}" width="{w}" height="16" rx="3" fill="{W1}"/>'); t(x, y+4.4, s, z, '#1b1b1b', 700, fit=w-7)
def rr(x, y, w, h, r=6, c=G, sw=1.4): o.append(f'<rect x="{x-w/2}" y="{y-h/2}" width="{w}" height="{h}" rx="{r}" fill="none" stroke="{c}" stroke-width="{sw}"/>')
def circ(x, y, r, c=G, sw=1.6, f='none'): o.append(f'<circle cx="{x}" cy="{y}" r="{r}" fill="{f}" stroke="{c}" stroke-width="{sw}"/>')
def pt(x, y, r, deg): a = math.radians(deg-90); return x+r*math.cos(a), y+r*math.sin(a)
def arc(x, y, r, a, b, w=2, c=W1):
    p, q = pt(x, y, r, a), pt(x, y, r, b)
    o.append(f'<path d="M{p[0]:.2f} {p[1]:.2f}A{r} {r} 0 {int(b-a>180)} 1 {q[0]:.2f} {q[1]:.2f}" fill="none" stroke="{c}" stroke-width="{w}"/>')
def tick(x, y, r1, r2, deg, w=2.4): ln(*pt(x, y, r1, deg), *pt(x, y, r2, deg), w)
def tri(x, y, dir, s=6, c=W1):
    p = {'l': [(-s, 0), (s*.8, -s*.85), (s*.8, s*.85)], 'r': [(s, 0), (-s*.8, -s*.85), (-s*.8, s*.85)], 'd': [(0, s*.8), (-s, -s*.6), (s, -s*.6)], 'u': [(0, -s*.8), (-s, s*.6), (s, s*.6)]}[dir]
    o.append(f'<path d="M' + 'L'.join(f'{x+a:.2f} {y+b:.2f}' for a, b in p) + f'Z" fill="{c}"/>')
def phones(x, y): o.append(f'<path d="M{x-5} {y+4}v-5a5 5.5 0 0 1 10 0v5" fill="none" stroke="{W1}" stroke-width="1.6"/><rect x="{x-6.4}" y="{y}" width="3.4" height="6" rx="1" fill="{W1}"/><rect x="{x+3}" y="{y}" width="3.4" height="6" rx="1" fill="{W1}"/>')

# ---------------------------------------------------------------- panel
for x in (668, 1292): ln(x, 20, x, 1106, 3.2, '#060606'); ln(x+2.4, 20, x+2.4, 1106, 1, '#3c3c3c')
for x in (823.5, 1136.5): ln(x, 148, x, 967, 2.2, '#0a0a0a'); ln(x+1.6, 148, x+1.6, 967, .8, '#393939')
for dx in (0, 1279.5):
    for a, b in ((128, 164), (232, 274), (422, 470)): ln(a+dx, 131, b+dx, 131, 1.6, G)
    t(93+dx, 88, 'IN'); t(197+dx, 88, 'OUT'); t(300+dx, 96, '4 BEAT/EXIT'); t(446+dx, 96, 'CUE/LOOP'); t(446+dx, 116, 'CALL'); t(587+dx, 96, '&#8211; MASTER')
    inv(93+dx, 183, 'IN ADJ', 40); inv(197+dx, 183, 'OUT ADJ', 56); box(300+dx, 173, 'ACTIVE', 46)
    t(404+dx, 163, '1/2X', 12); t(489+dx, 163, '2X', 12); inv(446.5+dx, 155, 'LOOP', 40); box(403+dx, 174, 'DEL', 36); box(489+dx, 174, 'MEMORY', 46, 11); box(587+dx, 174, 'TEMPO RANGE', 70, 10.5)
    cx, cy = 128+dx, 263
    o.append(f'<g transform="translate({cx} {cy}) rotate(-45)"><path d="M-36 -8H30L38 0L30 8H-30L-38 0Z" fill="none" stroke="{W1}" stroke-width="1.4"/>'); t(0, 4.6, '&#8211; SEARCH +', 12); o.append('</g>')
    box(93+dx, 723, 'SHIFT', 48, 14)
    circ(93+dx, 868, 52.5, W1, 2); circ(93+dx, 983, 52.5, W1, 2); t(93+dx, 1054, 'PLAY/PAUSE')
    for i, s in enumerate(('KEYBOARD', 'PAD FX2', 'BEAT LOOP', 'KEY SHIFT')): box(205+90.2*i+dx, 848, s, 64, 11.5)
    for i in range(8): rr(205+90.2*(i % 4)+dx, 914+90*(i//4), 83, 83)
    for i in range(13):
        y = 759+244*i/12; major = i in (0, 12); 
        ln(550+dx, y, 576+dx, y, 3.4 if major else 1.3, W1 if major else G); ln(598+dx, y, 624+dx, y, 3.4 if major else 1.3, W1 if major else G)
    t(533+dx, 764, '&#8211;', 17); t(533+dx, 1009, '+', 17); t(533+dx, 886, '0', 13); t(587+dx, 1054, 'TEMPO')
# mixer
t(848, 69, 'LOAD'); t(1112, 69, 'LOAD'); box(848, 119, '', 42); box(1112, 119, 'VIEW', 40); box(980, 126, 'BACK', 42)
o.append(f'<path d="M842 123L854 115M842 123v-4M842 123h4M854 115v4M854 115h-4" stroke="{W1}" stroke-width="1.5" fill="none"/>')
t(748, 146, 'PERFORMANCE', 12); t(748, 161, 'DJ CONTROLLER', 12); t(748, 186, 'DDJ-FLX4', 21, W1, 600)
t(748, 224, 'rekordbox', 19, W1, 500); t(748, 256, 'serato', 20, W1, 800)
def scale(x, y, lo, hi, r=37, ends=True):
    tick(x, y, r-7, r+2, -150); tick(x, y, r-7, r+2, 150)
    t(x-36, y+42, lo, 12); t(x+34, y+42, hi, 12)
for x in (898.5, 1061):
    t(x, 141, 'TRIM'); tick(x, 175, 25, 33, -150); tick(x, 175, 25, 33, 150); t(x-32, 212, '&#8211;&#8734;', 13); t(x+29, 212, '+9', 12)
    for y, s in ((274, 'HI'), (374, 'MID'), (474, 'LOW')):
        t(x, y-46, s); arc(x, y, 36, -148, -2.5); arc(x, y, 36, 2.5, 148); t(x-36, y+42, '&#8211;26', 12); t(x+34, y+42, '+6', 12)
    t(x, 531, 'CFX'); arc(x, 573, 36.5, -120, -2.5, 1.6); arc(x, 573, 36.5, 2.5, 120, 1.6)
    for s in (-1, 1): arc(x, 573, 38, *sorted((s*95, s*148)), 5)
    t(x-36, 620, 'LOW', 12); t(x+33, 620, 'HI', 12)
    for i in range(11):
        y = 759+158*i/10; m = i in (0, 10)
        ln(x-47, y, x-12, y, 3.4 if m else 1.3, W1 if m else G); ln(x+12, y, x+47, y, 3.4 if m else 1.3, W1 if m else G)
t(898.5, 722, '1', 25); t(1061, 722, '2', 25)
t(980, 229, 'MIDI', 11); o.append(f'<path d="M976.4 200.6L983.4 207.6L980 211V199L983.4 202.4L976.4 209.4" fill="none" stroke="{W1}" stroke-width="1.3"/>')
ln(786, 573, 818, 573, 1.6, G); ln(829, 573, 853, 573, 1.6, G); ln(944, 573, 1016, 573, 1.6, G)
def plain(x, y, title, lo, hi, dy=46, zero=False):
    if title: t(x, y-dy, title)
    tick(x, y, 32, 41, -150); tick(x, y, 32, 41, 150); t(x-36, y+42, lo, 12.5); t(x+32, y+42, hi, 12.5)
    if zero: tick(x, y, 31, 40, 0)
plain(748, 374, 'MIC LEVEL', '&#8211;&#8734;', '0'); plain(748, 695, '', 'CUE', 'MST', zero=True); plain(748, 801, '', '&#8211;&#8734;', '0')
phones(732, 641); t(756, 647, 'MIX', 14.5); phones(724, 756); t(756, 762, 'LEVEL', 14.5); box(748, 615, 'FX SELECT', 56, 10.5)
t(1211, 130, 'MASTER LEVEL'); arc(1211, 174, 37, -148, 148); t(1175, 216, '&#8211;&#8734;', 13); t(1241, 216, '0', 12.5); ln(1211, 220, 1211, 250, 1.6, G)
t(1211, 381, 'BEAT FX', 18.5)
t(1194, 446, '1', 13); t(1211, 446, '2', 13); t(1236, 446, '1&amp;2', 13)
for x in (1199, 1211, 1224): o.append(f'<circle cx="{x}" cy="453" r="2.2" fill="{W1}"/>')
t(1211, 552, 'FX SELECT', 13); box(1211, 602, '', 36); tri(1211, 602, 'u', 4.5); t(1211, 653, 'BEAT', 14.5)
box(1182, 701, 'AUTO', 38, 11.5); box(1241, 701, 'TAP', 36, 11.5)
t(1211, 756, 'LEVEL/DEPTH'); arc(1211, 801, 36, -148, 148); t(1173, 843, 'MIN', 12.5); t(1251, 843, 'MAX', 12.5)
t(1211, 876, 'ON/OFF'); box(1211, 966, 'RELEASE FX', 76, 12)
for x in (901, 1059): ln(x, 986, x, 1077, 3.2)
t(980, 966, 'Pioneer DJ', 23, W1, 600)
def svg(bg, body): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{X0} {Y0} {W} {H}" width="4096" height="{round(4096*H/W)}" font-family="Inter,Helvetica,Arial,sans-serif"><rect x="{X0}" y="{Y0}" width="{W}" height="{H}" fill="{bg}"/>{"".join(body)}</svg>'
open('build/panel.svg', 'w').write(svg('#1c1c1c', o))

# ---------------------------------------------------------------- button faces
o = []
def rect(x, y, w, h, c, r=0): o.append(f'<rect x="{x-w/2:.2f}" y="{y-h/2:.2f}" width="{w}" height="{h}" rx="{r}" fill="{c}"/>')
def spun(x, y, r):  # spun metal faces: narrow wedges of slightly different grey
    for i in range(120):
        a, b = 3*i, 3*i+3.3; v = 24+22*max(0, math.cos(math.radians(2*a-50)))**6+5*math.sin(i*7.3)
        p, q = pt(x, y, r, a), pt(x, y, r, b); c = f'rgb({v:.0f},{v:.0f},{v:.0f})'
        o.append(f'<path d="M{x} {y}L{p[0]:.2f} {p[1]:.2f}L{q[0]:.2f} {q[1]:.2f}Z" fill="{c}"/>')
for c in D['controls']:
    x, y = c['px']; k = c['id'].split('.')[-1]
    if c['kind'] == 'button':
        if c['shape'] == 'pad': rect(x, y, 84, 84, OR); rect(x, y, 63, 63, '#141414', 3)
        elif k.startswith('mode_'):
            rect(x, y, 80, 34, OR); rect(x, y, 63, 18, '#171310', 2); s = {'hotcue': 'HOT CUE', 'padfx': 'PAD FX1', 'beatjump': 'BEAT JUMP', 'sampler': 'SAMPLER'}[k[5:]]; t(x, y+4.7, s, 12.6, OR, 700, fit=57)
        elif k == 'cue' and c['shape'] == 'rect': rect(x, y, 70, 37, OR); rect(x, y, 53, 21, '#171310', 2); t(x, y+5.4, 'CUE', 15, OR, 700)
        elif k in ('sync',) or c['id'].startswith('smart.'):
            a, b = {'sync': ('BEAT', 'SYNC'), 'cfx': ('SMART', 'CFX'), 'fader': ('SMART', 'FADER')}[k]
            circ(x, y, 27, OR, 2, OR); circ(x, y, 18.6, 'none', 0, '#171310'); t(x, y-1.5, a, 9.6, OR, 700, fit=29); t(x, y+8.5, b, 9.6, OR, 700, fit=26)
        elif k in ('loop_in', 'loop_out') or c['id'] == 'fx.on': circ(x, y, 34, OR, 1, OR)
        elif k == 'cue': spun(x, y, 50); t(x, y+5.8, 'CUE', 16, OR, 500)
        elif k == 'play': spun(x, y, 50); tri(x-8, y, 'r', 7, GN); rect(x+6, y, 3.6, 12, GN); rect(x+13, y, 3.6, 12, GN)
        else:
            rect(x, y, c['size'][0]/D['K']+36, 60, '#1a1a1a')
            if k in ('loop_half', 'beat_down'): tri(x, y, 'l', 5)
            if k in ('loop_double', 'beat_up'): tri(x, y, 'r', 5)
            if k == 'select': tri(x, y, 'd', 6)
    if c['kind'] == 'jog':
        circ(x, y, 116, 'none', 0, '#161616'); circ(x, y, 74, '#b9b9b7', 7)
        for i in range(120): ln(*pt(x, y, 86, 3*i), *pt(x, y, 97, 3*i), 1.7, '#b9b9b7')
    if c['kind'] == 'encoder': spun(x, y, 32)
open('build/caps.svg', 'w').write(svg('#141414', o))

# ---------------------------------------------------------------- rear and front print (transparent), 1 unit = 1 mm
def strip(body): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="-241 -39.4 482 33" width="4096" height="280" font-family="Inter,Helvetica,Arial,sans-serif">{"".join(body)}</svg>'
o = []; r = lambda px: (px-512)*.5183
t(r(208), -18, 'Pioneer DJ', 11, W1, 600)
t(r(641), -28.4, 'MASTER', 3.4); t(r(620), -23.4, 'R', 2.8); t(r(662), -23.4, 'L', 2.8); t(r(735), -28.4, 'MIC', 3.4); t(r(720), -23.6, 'UNBALANCED', 2.1); t(r(750), -23.6, 'ATT.', 2.6)
t(r(449), -23.6, 'Android', 3.3); t(r(460), -19.2, 'MONO &#160;STEREO (Default)', 2.2); t(r(402), -4.2-1.6, '', 2); t(r(402), -17.6, 'USB', 3); t(r(363), -17.6, 'POWER', 2.6)
t(r(739), -7.2, '&#8211;&#8734;', 2.4); t(r(759), -7.2, '0', 2.2)
open('build/rear.svg', 'w').write(strip(o))
o = []; o.append(f'<g transform="translate({r(401)} -30.6) scale(.3)">'); phones(0, 0); o.append('</g>')
open('build/front.svg', 'w').write(strip(o))
