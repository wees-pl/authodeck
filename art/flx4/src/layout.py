"""Single source of truth for the DDJ-FLX4 model: every control, where it sits, how it moves.

Positions were measured on the official top view (1 unit = K mm, body 482 mm wide) and heights on the
official front and rear views. Run: python3 src/layout.py  -> build/layout.json
Axes in the output (mm): x right, y away from the DJ (back), z up. Origin: panel centre, z=0 at the table.
"""
import json, os

K = 482.0 / 1958          # mm per drawing unit
CX, CY = 980, 562.5       # drawing centre
TOP = 39.4                # panel height above the table, mm
def X(px): return round((px - CX) * K, 3)
def Y(py): return round((CY - py) * K, 3)
def L(u): return round(u * K, 3)

controls = []
def add(id, label, kind, px, py, *, section, help, **kw):
    controls.append(dict(id=id, node=id.replace('.', '_'), label=label, kind=kind, section=section,
                         help=help, px=[px, py], pos=[X(px), Y(py), TOP], **kw))

def button(id, label, px, py, shape, size, h=2.2, travel=0.9, led=None, toggle=False, lit=False, **kw):
    add(id, label, 'button', px, py, shape=shape, size=[L(s) for s in size], height=h,
        move=dict(type='press', mm=travel), led=led, toggle=toggle, lit=lit, default=0, **kw)

def knob(id, label, px, py, style, default=0.5, detent=False, **kw):
    add(id, label, 'knob', px, py, style=style, default=default, detent=detent,
        move=dict(type='rotate', deg=[-150, 150]), **kw)

OR, GR = 'orange', 'green'
for n, dx in ((1, 0), (2, 1279.5)):
    d, s = f'deck{n}', f'Deck {n}'
    button(f'{d}.loop_in', 'IN', 93+dx, 131, 'round', [27], 2.6, led=OR, lit=True, section=s, help='Marks the loop start at the playhead. In a loop, hold it and turn the jog wheel to move the start.')
    button(f'{d}.loop_out', 'OUT', 197+dx, 131, 'round', [27], 2.6, led=OR, lit=True, section=s, help='Sets the loop end and starts looping. In a loop, hold it and turn the jog wheel to move the end.')
    button(f'{d}.loop_4beat', '4 BEAT/EXIT', 300+dx, 131, 'round', [18], section=s, help='Starts a 4 beat loop, or leaves the loop that is running.')
    button(f'{d}.loop_half', 'CUE/LOOP CALL left, 1/2X', 403+dx, 131, 'round', [15], section=s, help='Halves the loop, or calls the previous saved cue.')
    button(f'{d}.loop_double', 'CUE/LOOP CALL right, 2X', 489+dx, 131, 'round', [15], section=s, help='Doubles the loop, or calls the next saved cue.')
    button(f'{d}.sync', 'BEAT SYNC', 587+dx, 131, 'round', [23], 2.6, led=OR, toggle=True, section=s, help="Matches this track's tempo and beats to the other deck.")
    add(f'{d}.jog', 'Jog wheel', 'jog', 340+dx, 476, section=s, radius=66.0, height=13.5, default=0,
        move=dict(type='spin', turns=1), help='Touch the top to scratch, turn the side to nudge the beat.')
    button(f'{d}.shift', 'SHIFT', 93+dx, 759, 'rect', [29, 29], section=s, help='Hold for the second function printed in a box.')
    button(f'{d}.cue', 'CUE', 93+dx, 868, 'round', [45], 2.4, led=OR, lit=True, section=s, help='Returns to the cue point. Hold to preview from it.')
    button(f'{d}.play', 'PLAY/PAUSE', 93+dx, 983, 'round', [45], 2.4, led=GR, toggle=True, section=s, help='Starts or stops the track.')
    for i, (k, lab, h) in enumerate((('hotcue', 'HOT CUE', 'Pads jump to saved points.'), ('padfx', 'PAD FX 1', 'Pads fire effects while held.'),
                                  ('beatjump', 'BEAT JUMP', 'Pads skip by a number of beats.'), ('sampler', 'SAMPLER', 'Pads play samples.'))):
        button(f'{d}.mode_{k}', lab, 205+90.2*i+dx, 821, 'rect', [70, 25], 2.4, led=OR, lit=(i == 0), section=s, help=h)
    for i in range(8):
        button(f'{d}.pad{i+1}', f'Pad {i+1}', 205+90.2*(i % 4)+dx, 914+90*(i//4), 'pad', [74, 74], 2.6, 0.8, led=OR, section=s,
               help='Performance pad. What it does depends on the pad mode.')
    add(f'{d}.tempo', 'TEMPO', 'fader', 587+dx, 881, section=s, style='tempo', default=0.5, detent=True,
        move=dict(type='slide', axis='y', mm=[L(122), -L(122)]), help='Changes the track speed. Toward you is faster.')

for n, px in ((1, 898.5), (2, 1061)):
    c, s = f'ch{n}', f'Channel {n}'
    knob(f'{c}.trim', 'TRIM', px, 175, 'small', section=s, help='Sets the input gain before the EQ.')
    knob(f'{c}.eq_hi', 'HI', px, 274, 'main', detent=True, section=s, help='Cuts or boosts the highs.')
    knob(f'{c}.eq_mid', 'MID', px, 374, 'main', detent=True, section=s, help='Cuts or boosts the mids.')
    knob(f'{c}.eq_low', 'LOW', px, 474, 'main', detent=True, section=s, help='Cuts or boosts the bass.')
    knob(f'{c}.cfx', 'CFX', px, 573, 'main', detent=True, section=s, help='Filter by default. Left is low pass, right is high pass, centre is off.')
    button(f'{c}.cue', 'Headphone CUE', px, 675, 'rect', [60, 28], 2.4, led=OR, toggle=True, lit=(n == 1), section=s, help='Sends this channel to the headphones.')
    add(f'{c}.fader', f'Channel fader {n}', 'fader', px, 838, section=s, style='channel', default=1 if n == 1 else 0,
        move=dict(type='slide', axis='y', mm=[-L(79), L(79)]), help='Channel volume. Up is louder.')

M = 'Mixer'
button('browse.load1', 'LOAD deck 1', 848, 90, 'rect', [58, 25], section=M, help='Loads the selected track to deck 1.')
button('browse.load2', 'LOAD deck 2', 1112, 90, 'rect', [58, 25], section=M, help='Loads the selected track to deck 2.')
add('browse.select', 'Browse', 'encoder', 980, 76, section=M, style='browse', default=0,
    move=dict(type='spin', turns=1, press_mm=0.8), help='Turn to move through the library, press to open.')
knob('master.level', 'MASTER LEVEL', 1211, 174, 'main', 0.7, section=M, help='Main output volume.')
button('master.cue', 'MASTER CUE', 1211, 275, 'rect', [60, 28], 2.4, led=OR, toggle=True, section=M, help='Sends the main mix to the headphones.')
knob('mic.level', 'MIC LEVEL', 748, 374, 'main', 0.0, section=M, help='Microphone volume.')
button('smart.cfx', 'SMART CFX', 748, 573, 'round', [23], 2.6, led=OR, toggle=True, section=M, help='Turns the CFX knobs into combined effects.')
knob('phones.mix', 'Headphones MIX', 748, 695, 'main', section=M, help='Balances cued channels against the main mix in the headphones.')
knob('phones.level', 'Headphones LEVEL', 748, 801, 'main', 0.6, section=M, help='Headphone volume.')
button('smart.fader', 'SMART FADER', 748, 918, 'round', [23], 2.6, led=OR, toggle=True, section=M, help='Lets the faders blend the tracks: they also move the tempo and the bass and add an echo.')
add('crossfader', 'Crossfader', 'fader', 980, 1031, section=M, style='cross', default=0.5,
    move=dict(type='slide', axis='x', mm=[-L(79), L(79)]), help='Blends channel 1 on the left into channel 2 on the right.')

F = 'Beat FX'
add('fx.channel', 'FX channel 1, 2, 1&2', 'switch', 1211, 474, section=F, style='switch', default=0, steps=3,
    move=dict(type='slide', axis='x', mm=[-L(14), L(14)]), help='Picks which channel gets the Beat FX.')
button('fx.select', 'FX SELECT', 1211, 573, 'rect', [60, 28], section=F, help='Steps to the next effect.')
button('fx.beat_down', 'BEAT left', 1181, 675, 'rect', [41, 27], section=F, help='Shorter effect timing.')
button('fx.beat_up', 'BEAT right', 1241, 675, 'rect', [41, 27], section=F, help='Longer effect timing.')
knob('fx.depth', 'LEVEL/DEPTH', 1211, 801, 'main', 0.5, section=F, help='How strong the effect is.')
button('fx.on', 'Beat FX ON/OFF', 1211, 918, 'round', [28], 2.8, led=OR, toggle=True, section=F, help='Switches the Beat FX on or off. It flashes while the effect is on.')

leds = [dict(id='led.midi', px=[980, 241], size=[L(20), L(6)], color=GR)]
for n, px in ((1, 962), (2, 998)):
    for i, (py, col) in enumerate(((443, GR), (408, GR), (374, OR), (339, OR), (305, 'red'))):
        leds.append(dict(id=f'ch{n}.meter{i+1}', px=[px, py], size=[L(6), L(26)], color=col))
for l in leds:
    l['node'] = l['id'].replace('.', '_'); l['pos'] = [X(l['px'][0]), Y(l['px'][1]), TOP]

out = dict(name='DDJ-FLX4', units='mm', size=dict(w=482.0, d=267.1, top=TOP, h=59.2), K=K, cx=CX, cy=CY,
           controls=controls, leds=leds)
if __name__ == '__main__':
    assert len({c['id'] for c in controls}) == len(controls)
    os.makedirs('build', exist_ok=True)
    json.dump(out, open('build/layout.json', 'w'), indent=1)
    print(len(controls), 'controls', len(leds), 'leds')
