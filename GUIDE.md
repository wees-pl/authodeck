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

A technique with `"trusted": false` is **new**. The program never uses it alone. The preflight offers one as the last version and marks it NEW. Once you have listened to it for at least 8 seconds and picked it, the program may use it in any set. That is remembered in `choices.jsonl`.

### Add your own

Put a new `.json` file with a list of techniques into `techniques/`. An example entry is any of the existing ones.

- Beat 0 is where the new track takes over. Deck and channel 1 are always the old track.
- `before` and `after` are the beats that both tracks play before and after beat 0. If both are 0, the tempo jumps.
- `style` is what it does to the energy: `blend`, `build` or `cut`. Sets prefer blends at the start and the end, build-ups while the energy rises, and cuts at the peak (`PartyEnergy.cs`).
- `base` is the starting cost. Lower means that the planner likes it more.
- `ride: true` moves both tempos to that of the new track during the overlap.
- `limit` is for moves that suit only a few pairs. The planner and the preflight offer them only when the whole cost stays below it.
- `sources` names entries of our notes on creators' mixes, which are not part of this repository. It stays empty for your own ideas.
- `moves` can use the faders, `eq_low`, `eq_mid`, `eq_hi` and `cfx` of `ch1` and `ch2`, the buttons `fx.on` and `fx.select`, `fx.depth`, and `loop_in`, `loop_4beat`, `loop_half`, `loop_out`, `jog` (spinback) and `play` (vinyl brake) of `deck1`. `beats` is the length of a `loop_in`, or how long the brake takes. `deck2` can use `loop_in` with `ends` and `loop_out`: a saved loop of the new track, whose last beat ends at `ends` and which is left there.
- `deck1.voice`, `deck1.music`, `deck2.voice` and `deck2.music` set the level of the voice and of everything else in a song, from 1 (normal) to 0 (silent). A new track always starts with both at 1. Such a deck cannot use a loop, a spin or a brake in the same technique.
- `voiceMoves` are extra moves for two voices at once. The planner uses them when they help.

| Need | Meaning |
| --- | --- |
| `voice` with `min` or `max` | Somebody should sing here, or nobody should |
| `word` | A singer should not be cut off at this beat |
| `bass` | The bassline should be there |
| `energy` | The music should not be quiet here |
| `drop` | The music should jump up here |
| `lift` | The same, as a bonus |
| `genre` with `is` | It belongs to these genres |
| `section` with `is` | This stretch should be one of `intro`, `verse`, `buildup`, `chorus`, `drop`, `break`, `outro` |
| `key` with `max` | The keys of the two tracks are at most this many steps apart (up to about 1.5 sounds right together) |
| `tempo` with `min` | The tempos differ by at least this much, for example 0.02 for 2% |

The program checks the library when it starts. It stops with a message if a technique uses a control it cannot play, plays two basslines at once, leaves an effect on, or does not return the knobs of the new track to the middle.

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
| `StemPlay.cs` | Plays the voice and the music of a deck at different levels, and makes a lonely voice loud enough for the other song. The 3D deck shows this on the pads as Serato DJ Lite lays them out, in the SAMPLER pad mode: 1 is the voice, and 2, 3 and 4 together are the music. A pad is lit while its part plays |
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
| `DeckMixer.cs` | Two decks with fader, EQ, low and high pass filter, loops, spinback, vinyl brake, echo and reverb |
| `DeckShow.cs`, `deck/` | The 3D deck in the browser |
| `LevelMeter.cs` | The level lamps of the two channels, measured from the sound |
| `Player.cs` | Plays the result without the 3D deck |

The files are in `src/AuthoDeck`. The section models are [All-In-One](https://github.com/mir-aidj/all-in-one): `sections-dance.onnx` learned from dance music and `sections-song.onnx` from pop and rock. Both run, and the surer one wins. They read the four parts of the sound made by `stem-*.onnx`.

A voice that plays alone comes from Mel-Band RoFormer. It is much cleaner than the voice model in `models/` but slower, about 40 seconds of work for 16 seconds of voice on four processor cores. The program downloads its 464 MB once, when a mix first needs it, and checks the file.

Where all the models come from is in [THIRD-PARTY.md](THIRD-PARTY.md).

## Limits

- Tracks without one steady tempo are skipped, such as loose lo-fi or live recordings.
- The phrase start is an estimate, so a swap can land in the wrong place.
- The key is right for about 7 of 10 songs, and in 8 of 10 it is right or fits just as well for mixing. Hip hop is the hardest. Nothing changes the key of a track yet.
- The voice model can mistake a lead synth for a voice.
- The numbers from the analysis (beats, voices and key) are kept between runs, so known tracks load faster.
- A set only uses the first five minutes of a track.
- The audio stays in memory and is never saved, because Audius only allows caching during a session.
- It is meant for private use. Playing in public or sharing a recorded mix could need extra permission from Audius and the artists.

## Checks

    dotnet run --project tests/AuthoDeck.Checks
    node tests/fit.mjs

The first plays every technique of the library on made-up tracks as a plan, without network or sound. The second compares the rules on the web page with the planner.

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
| `scores/` | Eleven of the transitions, written by the planner |

After a change to the planner or `tracks.json`:

    dotnet run --project tests/AuthoDeck.Checks -- --site

After a change to the 3D deck or the scores, make the pictures again. It needs Chrome and ffmpeg:

    cd scripts && npm install && npm run site
