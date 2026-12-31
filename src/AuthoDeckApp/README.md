# AuthoDeck desktop app

One window with the 3D deck, the songs of the set and its controls. The engine is the `AuthoDeck` project next to this folder, so every change there is in the app after the next build.

## Start it

You need the [.NET SDK](https://dotnet.microsoft.com/download), version 10 or newer, and macOS 14.5 or newer.

    cd src/AuthoDeckApp
    ./make-mac-app.sh
    open AuthoDeck.app

While you work on the code, `dotnet run -c Release` is faster. Its window library also supports Windows, but nobody has tried the app there yet.

The app is signed only for the Mac that built it, so build it yourself instead of passing it on.

| Option | What it does |
| --- | --- |
| `--silent` | A clock instead of sound. Audius does not count the plays |
| `--no-window` | Only prints the address, to open the app in a browser |
| `--dev` | Turns on the web inspector |

## Save, like, warmup, background, what was used

- **Save set** keeps the songs and every transition with its exact place, so the same mix comes back. Saved sets are under "New set". The songs come from Audius again, so opening a set needs the internet.
- **Background** is for a break. The set fades out and calm music (Lo-Fi, Downtempo, Deep House, Jazz) mixes itself, a little quieter. **Back to the set** goes on from the place where the set stopped. Pause pauses whatever plays.
- **The heart** next to a transition likes it. AuthoDeck remembers its exact place in both songs in `liked.json`. With **Use transitions you liked** in the form of a new set, some liked pairs from your genres are offered to the new set. Wherever two such songs follow each other again, also after a change of the order, they get the same transition. When there is no room for exactly the same one, the same kind is used at another place. What you choose yourself in a set comes first.
- **Warmup** is music that plays by itself from the moment the app opens and while a set is being made. It never ends: new calm songs come in, or the same ones again. It stops when you press Play on a set, and the switch **Warmup: on / off** is remembered. Switched on again, it goes on from where it stopped. It is quieter than the background.
- **Volume** is for everything on the speakers. The slider next to **Warmup / Background** is only for that music, on top of the first one. Both are remembered.
- During the background, **Add a song** puts a song into the set that waits. "As the next song" changes only what nobody has heard yet.
- **Listen** next to a song that you searched for plays it in the headphones, before you add it. It starts after the first quarter, and the slider goes to any other place. The speakers keep playing. When speakers and headphones are the same output, the other music waits until you stop.
- **When Audius is slow or down**, every request gets three tries of a minute each. A song that does not come is replaced by another one in a new set, and the songs that arrived stay in memory, so a second try is quicker. The warmup tries again by itself. The message says if the problem is Audius or the internet connection.
- **What was used** lists the models that ran on this computer and for how long. AuthoDeck does not call Claude or any other paid AI.

## Guide mode: show me how

Open a transition in the list of songs and press **Show me how**. That part of the set becomes a lesson. The set waits where it is, and **Back to the set** returns to it.

- **The deck makes the moves** at 50, 75 or 100% of the speed, at the same pitch. The list on the left says what happens and why. **Stop before each step** waits until you press Play or the space bar, or make the move. A click on a step plays it again.
- **Your turn**: the first key, mouse drag or touch of a DDJ-FLX4 makes the moves yours, and **Let the deck do it** gives them back. The cards above the deck show the keys of the next moves by their place: W/S and E/D for deck 1, T/G and Y/H for the middle, I/K and O/L for deck 2. A held key moves the control at the right pace and stops at the target, so the timing is up to you. On the deck a white mark shows where a control should be, and an outline closes in until it is time. Every step gets a score with a hint. Steps that you skip are not scored.
- **View locked** keeps a drag beside a knob from turning the deck. After a lesson the set has its earlier view back.
- The sound stays the finished mix. Your own moves do not change it yet.
- The MIDI numbers of the FLX4 come from the open Mixxx driver, compared with Pioneer's MIDI list. They were tested with made-up messages, not with a real device yet.

## What is where

| File | What it does |
| --- | --- |
| `Studio.cs` | The set, the jobs, the sound and the previews. All state lives here |
| `Studio.Break.cs` | The background mode: prepares calm music ahead and fades between it and the set |
| `Studio.Sample.cs` | Plays a searched song in the headphones |
| `Studio.Likes.cs` | The transitions you liked, and when they come back |
| `Studio.Guide.cs` | Guide mode: opens a lesson, stops before the steps, listens to the hands |
| `Lesson.cs` | Cuts a lesson out of the finished mix, groups its moves into steps with a reason, slows the sound down |
| `Practice.cs` | Compares what a person did with the moves of the lesson |
| `Flx4.cs` | Finds a DDJ-FLX4 and translates its MIDI messages |
| `Fader.cs` | A player with a volume slider |
| `AppServer.cs` | Serves the pages on localhost and takes the clicks. Other websites cannot reach it |
| `Program.cs` | Opens the window (Photino, which uses the web view of the system) |
| `ui/` | The window: plain HTML, CSS and JavaScript, no build step |
| `ui/deck.css` | The colours of the app for the shared 3D deck page. The page itself comes from `AuthoDeck/deck` |

The app keeps your wishes, your last set, your saved sets, the transitions you liked and your choices of transitions in `~/Library/Application Support/AuthoDeck`. Errors are in `errors.log` there. It never writes music to disk.

Songs come from Audius. The font is Geist (SIL Open Font License, `ui/Geist-LICENSE.txt`), the window is Photino.NET (Apache 2.0), MIDI is DryWetMIDI (MIT).
