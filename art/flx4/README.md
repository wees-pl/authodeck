# DDJ-FLX4 in 3D

One layout file drives everything: `src/layout.py` lists the 77 controls with position, size and movement.
Blender builds the model from it, and three.js moves the parts.

| File | What it is |
|---|---|
| `viewer/ddj-flx4.glb` | The model, in metres, y up. 124,120 triangles, 3.4 MB |
| `build/ddj-flx4.blend` | The same model for Blender 5.3 |
| `viewer/deck-rig.js` | Moves, lights and highlights controls. No UI, meant to be reused |
| `viewer/moves.js` | Sample moves as timed data |
| `dist/ddj-flx4-offline.html` | The whole viewer in one file, works without a network |

## Use the rig

```js
const rig = new DeckRig(gltf.scene);
rig.setControl('ch1.eq_low', 0);      // 0..1
rig.setControl('deck1.jog', 0.25);    // jog wheels take turns
rig.setLight('deck1.play', true);
rig.setHighlight(['ch1.eq_low']);
```

In the GLB a control's node is its id with `_` for `.` (`ch1_eq_low`), and its id, label, section and
movement are in the node's extras. Knobs: 0 is fully left. Channel faders: 1 is up. Crossfader: 0 is left.
Tempo: 0 is the minus end, away from the DJ.

## Rebuild

```
npm install && pip install bpy==5.3.1     # Python 3.13
npm run print && npm run model && npm run offline
```

The legends are rendered with Chrome and the Inter font. Set `CHROME` if Chrome is not at `/usr/bin/google-chrome`.

## Sources and limits

- What each control does, and which lamps flash: `flx4-reference.md`, from Pioneer's manual and Mixxx's.
- Positions: measured on the DDJ-FLX4 top view in the Mixxx manual, checked against the official product photos.
- Heights: measured on the official front and rear photos. Undersides and hidden shapes are guesses.
- Brand names are plain text, and the jog wheel centre has no logo.
- Pioneer DJ, rekordbox and serato are trademarks of their owners.

## Guide mode of the desktop app

`viewer/live.js` also plays lessons: the score has `lesson.steps`, `/events` has `speed` and `practise`, `/hands` sends what a person moves, and `POST /app/touch` takes moves made with the mouse. Checks, with the app running (`--silent --no-window`) and a set open: `node src/guide_check.mjs <folder for pictures> <number of the transition, from 0>` and `node src/practice_check.mjs` with the same arguments.

CUE, PLAY and pad mode lamps, also in Practise: `node src/cue_check.mjs dist/live.html <a saved /score>`.
`src/keys_check.mjs <folder> <transitions> view|hands|keys` checks the view, the change between deck and person, and plays whole lessons with the keys. `FRESH=1` takes the pages from the sources.
