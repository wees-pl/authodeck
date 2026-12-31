# AuthoDeck guide

This is about the terminal program and its engine. The desktop app uses the same engine and has [its own page](src/AuthoDeckApp/README.md).

Streams two tracks from Audius, finds their beats and voices, picks a transition for the pair and plays it. It can show every move on the 3D DDJ-FLX4 while the mix plays.

## Run it

You need the [.NET SDK](https://dotnet.microsoft.com/download), version 10 or newer.

    cd src/AuthoDeck
    dotnet run -c Release -- --genre Pop --to House --deck

A whole set in hip hop, pop and techno, where you hear up to three versions of every transition first and choose:

    dotnet run -c Release -- --set 5 --preflight --cue 0 --deck

`--cue` is the number of your headphones in the list from `--devices`, and `--device` is the output for the set itself.

Without options it picks two matching techno tracks. Other useful options:

| Option | What it does |
| --- | --- |
| `--set 5` | Builds a set. `--genres "Hip-Hop/Rap,Pop,Techno"` picks the genres |
| `--preflight` | Plays the versions of each transition before the mix starts. Keys: 1-3 hear, S stop, Enter take, A choose the rest for me |
| `--ids A,B,C` | Builds the set from these tracks |
| `--genre NAME --to NAME` | Genres of the first and the second track |
| `--bpm 90-100 --to-bpm 120-130` | Tempo ranges, for example to force a big jump |
| `--out ID --in ID` | Uses two specific tracks |
| `--trick NAME` | Forces one technique, also a new one |
| `--wordplay NUMBER` | Plays one of 5 pairs that share a phrase (`Wordplay.cs`): the new track sings what the old one was about to sing |
| `--loop` | With `--wordplay`: first repeats the words in a loop that gets shorter. The voice is louder and the music quieter while it loops (`VoiceBoost.cs`) |
| `--no-wordplay` | Sets normally get one pair of well-known songs that share a phrase, unless you choose `--genres` or `--ids`. This leaves the pair out of the selection |
| `--techniques` | Lists the techniques and shows which ones are still new |
| `--plain` | Plays a simple crossfade at the same place, to compare |
| `--deck` | Opens the 3D deck in the browser |
| `--shuffle` | Picks a different pair |
| `--keep-order` | Plays the `--ids` in the given order. The program chooses only the transitions |
| `--energy build` | The moment of the party. `party` (default) goes from warm-up through build and peak to the close. `warm-up`, `build`, `peak` or `close` keeps the whole set there, and `off` ignores it. It decides the kind of transitions, and also the order of the songs unless `--keep-order` or `--tricks` fixes it |
| `--no-sections` | Skips the search for song parts, which is faster for new tracks |
| `--sections A,B` | Lists the intro, verses, build-ups, drops, breaks and outro of these tracks |
| `--devices`, `--device 1` | Lists the outputs, or plays through one of them |
| `--score moves.json` | Saves the control moves without any audio |
| `--no-play` | Runs the checks without playing |

## The technique library

Every transition is data in `techniques/*.json`, not code. A technique says which controls move when, and what it needs from the two tracks. `dotnet run -c Release -- --techniques` lists them.

| File | What is in it |
| --- | --- |
| `1-common.json` | Bass swaps in three lengths, echo out, loop build-up and clean cut |
| `2-creators.json` | Three moves from creators' mixes: vocal loop into the drop, drop swap, reverb wash |
| `3-creators-new.json` | Ten more from creators' mixes, heard and approved |
| `4-viral-clips.json` | Three ideas from clips with many views, heard and approved |
| `5-flx4-creator.json` | Five moves that DJ Blakey shows on the DDJ-FLX4, heard and approved |
| `6-trending.json` | A loop of the new voice into its drop, heard and approved |
| `7-voices.json` | Two moves with a voice alone: the old voice over the new beat, and the new voice over the old beat. Heard and approved, so automatic sets use them |
| `8-bass-breaks.json` | Four moves heard in a one-hour Siangyoo set: a part without bass, one beat of silence, then the drop. Two of them hide a tempo change. Heard and approved. The jump and the drop after the old bass is out are offered only where they clearly fit |
| `9-hands.json` | Four moves played by hand: a scratch, a drum roll on the cue pads, crossfader chops, and one word that plays the next tune. Heard and approved, so automatic sets use them. The chops and the word are offered only where they clearly fit |

A technique with `"trusted": false` is **new**. The program never uses it alone. The preflight offers one as the last version and marks it NEW. Once you have listened to it for at least 8 seconds and picked it, the program may use it in any set. That is remembered in `choices.jsonl`.

### Add your own

Put a new `.json` file with a list of techniques into `techniques/`. An example entry is any of the existing ones.

- Beat 0 is where the new track takes over. Deck and channel 1 are always the old track.
- `before` and `after` are the beats that both tracks play before and after beat 0. If both are 0, the tempo jumps.
- `style` is what it does to the energy: `blend`, `build` or `cut`. Sets prefer blends at the start and the end, build-ups while the energy rises, and cuts at the peak (`PartyEnergy.cs`).
- `base` is the starting cost. Lower means that the planner likes it more.
- `ride: true` moves both tempos to that of the new track during the overlap.
- `lands` is the beat after the takeover where the big moment of the new track comes, if that is later than beat 0. The planner lines it up with a clear start of a drop or chorus.
- `limit` is for moves that suit only a few pairs. The planner and the preflight offer them only when the whole cost stays below it.
- `sources` names entries of our notes on creators' mixes, which are not part of this repository. It stays empty for your own ideas.
- `moves` can use the faders, `eq_low`, `eq_mid`, `eq_hi` and `cfx` of `ch1` and `ch2`, the buttons `fx.on` and `fx.select`, `fx.depth`, and `loop_in`, `loop_4beat`, `loop_half`, `loop_out`, `jog` (spinback) and `play` (vinyl brake) of `deck1`. `beats` is the length of a `loop_in`, or how long the brake takes. `deck2` can use `loop_in` with `ends` and `loop_out`: a saved loop of the new track, whose last beat ends at `ends` and which is left there.
- `crossfader` is 0 on the side of the old track, 1 on the side of the new one and 0.5 in the middle, where both are fully open. It has the sharp curve that chops need, and it has to end in the middle.
- `jog` with `beats` (beats of the new track) is a scratch: the hand moves the record by that many beats during `length`, and back when the number is negative. Moves follow recordings of DJs: the hand swings like a pendulum, so the pitch rises and falls in every move, and no two are quite the same. A move slower than 1.1 times the song gets an even speed, so that a word stays a word. When the old song is slower than 110 BPM, the whole scratch is played twice as fast, two times. Let the first `cue` lie just before the sound. The `crossfader` can stay open while the hand turns: the pitch that dives at each turn is what makes it a scratch. The planner looks for the clearest word of the new track close to where it starts, or for a clear hit when nobody sings, and the `cue` of the first move is measured from there. `{piece}` in a text becomes "word" or "hit". A word is played by the voice with a little of the music behind it. Without `beats`, `jog` is a spinback.
- `pad1` to `pad8` with `cue` jump to a saved place, given as a beat on the same scale as `beat`. Before the new track starts, a pad only sounds while it is held (`length`). `semitones` plays just the voice from that place, higher or lower.
- Scratches and pads of `deck2` must come before the new track starts. After a scratch the track is started with pad 1, because the word is rarely where it starts. A deck cannot use them together with loops, a spin, a brake, `voice` or `music`.
- `tune: true` adds the notes for a word of the old track by itself. The planner drops the technique when the old track has no clearly held note or the new one has no clear tune.
- `deck1.voice`, `deck1.music`, `deck2.voice` and `deck2.music` set the level of the voice and of everything else in a song, from 1 (normal) to 0 (silent). A new track always starts with both at 1. Such a deck cannot use a loop, a spin or a brake in the same technique.
- `voiceMoves` are extra moves for two voices at once. The planner uses them when they help.

| Need | Meaning |
| --- | --- |
| `voice` with `min` or `max` | Somebody should sing here, or nobody should |
| `word` | A singer should not be cut off at this beat |
| `bass` | The bassline should be there |
| `sound` | No gap here, because a brake or a spin would only bend the noise of the song |
| `energy` | The music should not be quiet here |
| `drop` | The music should jump up here |
| `lift` | The same, as a bonus |
| `genre` with `is` | It belongs to these genres |
| `section` with `is` | This stretch should be one of `intro`, `verse`, `buildup`, `chorus`, `drop`, `break`, `outro` |
| `key` with `max` | The keys of the two tracks are at most this many steps apart (up to about 1.5 sounds right together) |
| `tempo` with `min` | The tempos differ by at least this much, for example 0.02 for 2% |

The program checks the library when it starts. It stops with a message if a technique uses a control it cannot play, plays two basslines at once, leaves an effect on, or does not return the knobs of the new track to the middle.

## Real buttons

The names in `moves` are short. `StemPlay.ForDeck` turns some of them into what a hand does on a real DDJ-FLX4, only for the 3D deck. The sound does not change.

| In `moves` | On the deck | Why |
| --- | --- | --- |
| `loop_in` with `beats` | SHIFT + BEAT JUMP (BEAT LOOP mode), then the pad with that length: 1/4, 1/2, 1, 2, 4, 8, 16, 32 | IN alone only marks the start |
| `loop_in` with `ends` | A pad in HOT CUE mode, where the loop was saved before | Pioneer: hold 4 BEAT/EXIT and press a pad to save one |
| `loop_out` | 4 BEAT/EXIT | In a running loop, OUT moves its end |
| pads with `semitones` | KEYBOARD mode: pads 5 to 8 are 0 to +3, pads 1 to 4 are +4 to +7. SHIFT with pad 7 or 8 moves them all up or down | Pioneer's default layout |

Check new moves against both sources: [Pioneer's manual](https://downloads.support.alphatheta.com/manuals/dj-controllers/DDJ-FLX4/DDJ-FLX4_DRI1804A_manual.pdf) with its [diagram for rekordbox](https://www.pioneerdj.com/-/media/pioneerdj/software-info/controller/ddj-flx4/ddj-flx4_hardwarediagram_rekordbox_e1.pdf), and [Mixxx's FLX4 page](https://manual.mixxx.org/2.6/pl/hardware/controllers/pioneer_ddj_flx4). They describe different programs, so say which one a detail comes from.

Neither manual describes a vinyl brake on PLAY/PAUSE (`play` of `deck1`). On a real FLX4 that depends on the DJ program.

## How it chooses

A set can also use the wordplay loops of three approved pairs (`InSets` in `Wordplay.cs`). It does so whenever both songs are in the selection and the words come at a good time.

In a set, a repeated kind of transition costs extra, every genre you asked for gets its turn, and each track has the floor for about a minute. Neighbours with clashing keys cost extra too, even when they never play together.

The planner tries every sensible exit and entry with each of them. It counts what listeners notice: two voices at once, clashing keys, stretched sound, a missing bassline, loose drums and broken phrases. The lowest total wins, and the program prints the reason.

Tempos up to 8% apart are matched with key lock, also at half or double tempo (87 and 174 BPM). Afterwards track 2 slowly returns to its own tempo.

The program also finds the parts of the chosen songs, such as intro, build-up, drop and chorus. It then prefers to leave when a part has just ended and to bring the new track in exactly where one starts. Moves that need a drop look for a real one. Where the parts are not clear, the loudness decides. The first look at a new song takes a while and a few GB of memory, and the result is kept.

The program finds the key of each song itself and shows it with the Camelot number that DJs use, for example `B minor (10A), 70% sure`. An unsure key counts less than a sure one (`KeyFinder.cs`). The key listed by Audius only helps to choose which songs to load.

Every song in a set gets the same loudness while it plays alone, measured in LUFS as streaming services do (`LoudnessMeter.cs`). You see this on the deck: sixteen beats before a song enters, while its channel is still silent, the TRIM knob turns to the right place (`TrimKnob.cs`). Differences below 0.3 dB are left alone.

## How it works

| File | Job |
| --- | --- |
| `AudiusClient.cs` | Searches Audius and streams tracks |
| `Models.cs` | Runs the beat model and the voice model on this computer |
| `BeatGrid.cs` | Turns the beats into one exact tempo, with bars, phrases, bass and voices |
| `TechniqueLibrary.cs`, `techniques/` | The transitions as data, and the checks for them |
| `Sections.cs` | Finds the parts of a song, in whole beats, with a confidence |
| `Stems.cs`, `LogSpectrum.cs` | Prepare the sound for the section model: bass, drums, voice and the rest, as pitch bands |
| `VoiceSplitter.cs` | Takes the voice out of a stretch of a song, clean enough to play alone |
| `StemPlay.cs` | Plays the voice and the music of a deck at different levels, and makes a lonely voice loud enough for the other song. The 3D deck shows this on the pads as Serato DJ Lite lays them out, in the SAMPLER pad mode: 1 is the voice, and 2, 3 and 4 together are the music. It also decides the lamps of the pads on both decks: the button of the current pad mode stays lit, in HOT CUE only pads with a saved place are lit, in KEYBOARD all pads, in SAMPLER a pad while its part plays, and in BEAT LOOP the pad of the running loop. Some moves of the score are shown with the buttons that a real FLX4 needs for them, see [Real buttons](#real-buttons) |
| `HandPlay.cs` | Scratches, jumps to saved places and notes on the pads |
| `ScratchPiece.cs` | Finds the word or hit of a song that is worth scratching |
| `SlowScratch.cs` | Plays the scratches of a transition again with more time, for a slow lesson. Stretching a finished scratch would garble it |
| `TunePlay.cs` | Finds a word that holds one note, reads the tune of the next song and turns it into notes. The word is searched once for each song, about 10 seconds, and only its place, pitch and length are kept. Of the places where the new song could start, it takes one with a clear and lively tune |
| `KeyFinder.cs` | Finds the key of a song, or of a stretch of it, with the chance of all 24 keys. Can also say how many semitones make one song fit another |
| `LoudnessMeter.cs` | Measures loudness close to how people hear it (ITU-R BS.1770) |
| `TrimKnob.cs` | Turns the measured loudness into moves of the TRIM knobs, which the mixer then follows |
| `Planner.cs` | Finds the best technique and place for two tracks, and turns them into timed moves |
| `SetBuilder.cs` | Finds the best order of the tracks and joins the transitions into one score |
| `SongEnergy.cs` | Measures how energetic a song feels: tempo, hits per second, density and brightness |
| `PartyEnergy.cs` | The curve of the party: how energetic each song should be, and which transitions suit the moment |
| `Preflight.cs` | Plays the versions in the headphones and keeps your choices in `choices.jsonl`, with the seconds you listened to each version |
| `MixScore.cs` | The timed control moves and the tempo, using the control names of the 3D DDJ-FLX4 |
| `KeyLock.cs` | Changes the tempo without changing the pitch |
| `DeckMixer.cs` | Two decks with fader, EQ, crossfader, low and high pass filter, loops, spinback, vinyl brake, echo and reverb |
| `DeckShow.cs`, `deck/` | The 3D deck in the browser |
| `LevelMeter.cs` | The level lamps of the two channels, measured from the sound |
| `Player.cs` | Plays the result without the 3D deck |

The files are in `src/AuthoDeck`. The section models are [All-In-One](https://github.com/mir-aidj/all-in-one): `sections-dance.onnx` learned from dance music and `sections-song.onnx` from pop and rock. Both run, and the surer one wins. They read the four parts of the sound made by `stem-*.onnx`.

A voice that plays alone comes from Mel-Band RoFormer. It is much cleaner than the voice model in `models/` but slower, about 40 seconds of work for 16 seconds of voice on four processor cores. The program downloads its 464 MB once, when a mix first needs it, and checks the file.

Where all the models come from is in [THIRD-PARTY.md](THIRD-PARTY.md).

## Limits

- Tracks without one steady tempo are skipped, such as loose lo-fi or live recordings.
- The phrase start is an estimate, so a swap can land in the wrong place.
- The key is right for about 7 of 10 songs, and in 8 of 10 it is right or fits just as well for mixing. Hip hop is the hardest. Nothing changes the key of a whole track yet, only that of a single word (`TunePlay.cs`).
- The tune of a song is read from the whole mix, so a busy part can give wrong notes. A real FLX4 plays whole semitones in KEYBOARD mode, while the program also corrects small differences in tuning.
- The voice model can mistake a lead synth for a voice.
- The numbers from the analysis (beats, voices and key) are kept between runs, so known tracks load faster.
- A set only uses the first five minutes of a track.
- The audio stays in memory and is never saved, because Audius only allows caching during a session.
- It is meant for private use. Playing in public or sharing a recorded mix could need extra permission from Audius and the artists.

## Checks

    dotnet run --project tests/AuthoDeck.Checks
    node tests/fit.mjs

The first plays every technique of the library on made-up tracks as a plan, without network or sound. Only `word-tune` is left out, because it needs a real voice. The second compares the rules on the web page with the planner.

## The web page

`docs/` is plain HTML, CSS and JavaScript without a build step. To see it, serve the folder, for example with `python3 -m http.server -d docs`.

| File | Job |
| --- | --- |
| `page.js` | Plays a score, and everything you can click |
| `deck.js` | Light, camera and moving a control by hand |
| `deck-rig.js`, `score.js`, `actions.js`, `ddj-flx4.glb` | Copies from `art/flx4/viewer` |
| `sound.js` | The three songs, calculated in the browser, and the mixer |
| `fit.js` | The planner's rules for tempo, key and voices |
| `tracks.json` | The songs as the planner sees them |
| `scores/` | Fifteen of the transitions, written by the planner |

After a change to the planner or `tracks.json`:

    dotnet run --project tests/AuthoDeck.Checks -- --site

After a change to the 3D deck or the scores, make the pictures again. It needs Chrome and ffmpeg:

    cd scripts && npm install && npm run site
