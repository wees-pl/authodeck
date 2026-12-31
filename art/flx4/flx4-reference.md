# What the DDJ-FLX4 controls do, by two manuals

Checked on 2026-12-29. Use both for every new move or lamp, and say which one a detail comes from.

- **P**: Pioneer's [instruction manual](https://downloads.support.alphatheta.com/manuals/dj-controllers/DDJ-FLX4/DDJ-FLX4_DRI1804A_manual.pdf) (rekordbox and Serato DJ Lite), its [diagram for rekordbox](https://www.pioneerdj.com/-/media/pioneerdj/software-info/controller/ddj-flx4/ddj-flx4_hardwarediagram_rekordbox_e1.pdf) and its [MIDI list](https://www.pioneerdj.com/-/media/pioneerdj/software-info/controller/ddj-flx4/ddj-flx4_midi_message_list_e1.pdf).
- **M**: [Mixxx 2.6 page](https://manual.mixxx.org/2.6/pl/hardware/controllers/pioneer_ddj_flx4), source in github.com/mixxxdj/manual. It describes Mixxx's own mapping. "driver" is res/controllers/Pioneer-DDJ-FLX4-script.js in github.com/mixxxdj/mixxx.

| Control | P (rekordbox) | M | Our deck |
| --- | --- | --- | --- |
| IN | Marks the loop start. In a loop: hold and turn the jog wheel to move it | Same mark. In a loop: SHIFT + IN to adjust | Never used alone |
| OUT | Marks the end and starts the loop. In a loop: moves the end | Same | Never used to leave a loop |
| 4 BEAT/EXIT | Starts a 4 beat loop, or leaves the running one | Switches the set loop on or off | As P |
| CUE/LOOP CALL left, right | In a loop: half, double. Else: calls saved points | Half, double. SHIFT: 32 beats back, forward | As P |
| BEAT LOOP pads (SHIFT + BEAT JUMP) | 1/4, 1/2, 1, 2, 4, 8, 16, 32 | Same | Same |
| BEAT JUMP pads | 1 back, 1 forward, 2, 2, 4, 4, 8, 8 | Same | Not used yet |
| HOT CUE pads | Jump and play. Hold 4 BEAT/EXIT + pad saves a loop | On a stopped deck a pad plays only while held | As M on a stopped deck |
| KEYBOARD pads (SHIFT + HOT CUE) | 1 to 4: +4 to +7 semitones. 5 to 8: 0 to +3. SHIFT + 7 up, + 8 down | Not there: the mode switches stems, pads 1 to 4 | As P |
| KEY SHIFT pads (SHIFT + SAMPLER) | Same numbers as KEYBOARD, for the whole track | 1 to 4: 0 to +3. 5 to 8: -3 to 0 | Not used yet |
| SAMPLER pads | Sample slots | Sample slots | Song parts, as in Serato DJ Lite. In neither manual |
| Beat FX ON/OFF | Flashes while on. SHIFT: Release FX | SHIFT: all effects off | Flashes |
| Beat FX channel | 1, 2, 1&2 | Same | Same |
| CFX | Sound Color FX, off in the middle. Serato: left low pass, right high pass | Filter by default | Filter |
| SMART FADER | Tempo, bass and echo follow the faders. BEAT SYNC stays on | Not there | Text only |
| TEMPO | Down is faster. Range 6, 10, 16 % or WIDE (SHIFT + BEAT SYNC) | 6, 10, 16, 25 % | 10 % range |
| Level lamps | Sound before the channel fader. Set TRIM so the loudest part is orange | Before the fader | Before the fader |
| MIDI lamp | Bluetooth only. Dark over USB | Not described | Dark |
| IN and OUT lamps | Not described | driver: flash every half second in a loop | As the driver |
| Pad lamps | Not described | HOT CUE: lit when saved. BEAT LOOP: the running loop (driver) | As M |
| Headphone CUE and MASTER CUE lamps | Not described. A press sends that sound to the headphones | Lit only while turned on (driver, `pfl`). MASTER CUE works inside the hardware | Dark, because no mix uses them |
| Deck CUE lamp | Not described | Lit while stopped at the cue point, dark while playing, flashes when stopped elsewhere | Lit while a song waits, dark while it plays and after it has ended |
| SHIFT lamp | None in the MIDI list | None | None |

Open: neither manual describes a vinyl brake on PLAY/PAUSE. Pioneer's Release FX (SHIFT + Beat FX ON/OFF) may offer one, but its manual does not name the effects.
