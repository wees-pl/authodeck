# AuthoDeck

**It mixes the set. You stay its author.** Automatic DJ mixing in C#, where a 3D DJ controller shows every move.

[![The 3D deck performing a bass swap](docs/img/readme.webp)](https://apps.wees.pl/authodeck/)

**[Play a mix in your browser](https://apps.wees.pl/authodeck/)**

- **Picks one of 38 transitions** for each pair, from a long bass swap to a loop that runs into the drop, and says why. They are data files, so you can add your own
- **Listens first:** finds the beat, the bass, the places where somebody sings, and parts such as the build-up and the drop, on your own computer
- **Knows when songs should not overlap,** and jumps between tempos such as 130 and 93 BPM instead
- **Builds whole sets** that rise and calm down like a party, and finds the best order of the tracks
- **Plays with voices:** the old singer goes on over the new beat, or the new one starts over the old beat
- **Matches keys and loudness:** it finds the key of each song itself, and turns the TRIM knobs so that every song is equally loud
- **Plays by hand:** scratches a song in, drums the drop on the pads, chops between two songs with the crossfader, or lets one sung word play the next tune
- **Hides tempo changes** in a part without bass, then lets the drop land after one beat of silence
- **Plays with words:** where two songs share a phrase, the new one can sing what the old one was about to sing
- **Lets you choose:** hear up to three versions of a transition in your headphones first
- **Shows the work** on a 3D Pioneer DDJ-FLX4, as moves a person could copy
- **Teaches the moves:** open a transition, press "Show me how", and make the same moves with keys or the mouse. A real DDJ-FLX4 should work too, but nobody has tried it yet

It is an early prototype: a desktop app, and a terminal program with more options.

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). So far it has been tried on a Mac only.

```bash
git clone https://github.com/wees-pl/authodeck.git
cd authodeck/src/AuthoDeckApp
./make-mac-app.sh
open AuthoDeck.app
```

That is the [desktop app](src/AuthoDeckApp/README.md): build a set, hear other versions of a transition, and save it. Press the heart on a transition you like, and it can come back when those two songs meet again. Warmup plays while a set is being made, and Background fills a break. **Show me how** turns a transition into a lesson, slower if you want.

![The desktop app with a set and the 3D deck. The song names in the picture are made up](docs/img/app.webp)

![A lesson in the app: the steps on the left, marks on the knobs, and cards with the keys to hold](docs/img/lesson.webp)

The terminal program finds a pop and a house song that fit, plays them and opens the deck:

```bash
cd ../AuthoDeck
dotnet run -c Release -- --genre Pop --to House --deck
```

A set of five, where you choose each transition:

```bash
dotnet run -c Release -- --set 5 --preflight --deck
```

A pair that shares a phrase, with the words looped first:

```bash
dotnet run -c Release -- --wordplay 1 --loop --deck
```

All options, and how to add a transition, are in the [guide](GUIDE.md).

> [!IMPORTANT]
> The music is streamed from [Audius](https://audius.co). AuthoDeck is meant for private use. Anything beyond that, such as playing in public or sharing a recorded mix, could need extra permission from Audius and the artists.

## How it works

```mermaid
flowchart LR
  A[Audius] -->|stream, in memory| L[BeatGrid and Sections<br/>beats, bass, voices, parts]
  L --> P[Planner<br/>lowest cost wins]
  T[techniques/*.json] --> P
  P --> S[MixScore<br/>timed moves on real controls]
  H[You, in Preflight] -->|choose| P
  S --> M[DeckMixer<br/>sound]
  S --> D[3D deck<br/>motion]
```

| Folder | What is in it |
|---|---|
| `src/AuthoDeck` | The engine and the terminal program: listening, planning, mixing and playing |
| `src/AuthoDeckApp` | The desktop app: its window, saved sets, liked transitions, lessons, Warmup and Background |
| `art/flx4` | The 3D deck: a Python list of 77 controls, the Blender script and the three.js viewer |
| `tests` | `dotnet run --project tests/AuthoDeck.Checks` and `node tests/fit.mjs` |
| `docs` | The web page |
| `scripts` | Makes the pictures for the web page |

## Privacy

Tracks stay in memory and are never saved. The models run on your computer. Kept on disk are the numbers from the analysis, so that known tracks load faster, the transitions you chose or liked, and the sets you save as a list of songs and moves.

## Licence

Made by&nbsp; <a href="https://www.linkedin.com/in/micha%C5%82-weso%C5%82owski-wees-pl"><picture><source media="(prefers-color-scheme: dark)" srcset="docs/hum4n-on-dark.svg"><img src="docs/hum4n-on-light.svg" width="164" height="32" align="center" alt="hum4n.ai.lab"></picture></a>

[MIT](LICENSE) licence. The models, three.js and the font keep [their own terms](THIRD-PARTY.md).

An independent showcase, made to learn and to show how it works. It is not connected with, or approved by, Audius, AlphaTheta or Serato. Pioneer DJ, DDJ-FLX4, rekordbox, Serato and Audius are trademarks of their owners.

> [!NOTE]
> **For anything beyond private use**, such as playing in public, sharing mixes, building it into a product or selling it, make your own agreements with the owners of the music, the Audius service and the brands, or replace those parts. MIT covers this code only. It gives you no rights to the music, to Audius, or to the brand names and the look of the DDJ-FLX4 on the 3D deck.
