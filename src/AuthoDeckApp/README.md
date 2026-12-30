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
- **What was used** lists the models that ran on this computer and for how long. AuthoDeck does not call Claude or any other paid AI.

## What is where

| File | What it does |
| --- | --- |
| `Studio.cs` | The set, the jobs, the sound and the previews. All state lives here |
| `Studio.Break.cs` | The background mode: prepares calm music ahead and fades between it and the set |
| `Studio.Likes.cs` | The transitions you liked, and when they come back |
| `Fader.cs` | A player with a volume slider |
| `AppServer.cs` | Serves the pages on localhost and takes the clicks. Other websites cannot reach it |
| `Program.cs` | Opens the window (Photino, which uses the web view of the system) |
| `ui/` | The window: plain HTML, CSS and JavaScript, no build step |
| `ui/deck.css` | The colours of the app for the shared 3D deck page. The page itself comes from `AuthoDeck/deck` |

The app keeps your wishes, your last set, your saved sets, the transitions you liked and your choices of transitions in `~/Library/Application Support/AuthoDeck`. Errors are in `errors.log` there. It never writes music to disk.

Songs come from Audius. The font is Geist (SIL Open Font License, `ui/Geist-LICENSE.txt`), the window is Photino.NET (Apache 2.0).
