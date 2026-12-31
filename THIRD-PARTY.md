# Third-party parts

AuthoDeck itself is under the [MIT licence](LICENSE). These parts come with the repository and keep their own terms.

| Part | Where | Licence |
|---|---|---|
| Beat This! by the Institute of Computational Perception, JKU Linz | `src/AuthoDeck/models/beats.onnx`, converted to ONNX | MIT, below |
| Spleeter by Deezer | `src/AuthoDeck/models/vocals.onnx`, `backing.onnx`, converted to ONNX | MIT, below |
| All-In-One by Taejun Kim | `src/AuthoDeck/models/sections-dance.onnx` and `sections-song.onnx`, converted to ONNX from the [published weights](https://huggingface.co/taejunkim/allinone) `raveform-fold3` and `harmonix-fold0` | MIT, below |
| Spleeter 4 stems by Deezer, [ONNX version](https://huggingface.co/Best-Practice/spleeter-4stems-onnx) by Best-Practice | `src/AuthoDeck/models/stem-*.onnx` | Spleeter: MIT, below. The conversion: [Apache 2.0](licences/Apache-2.0.txt), files unchanged except for their names |
| drone-v2 by lvndry | `src/AuthoDeck/models/key.onnx`, unchanged from [weights/drone-v2.onnx](https://github.com/lvndry/drone) | MIT, below |
| three.js | `docs/lib/three.js`, `src/AuthoDeck/deck/index.html` | MIT, `docs/lib/three-LICENSE.txt` |
| Geist by the Geist Project Authors | `docs/lib/geist*.woff2`, `src/AuthoDeckApp/ui/Geist.woff2` | SIL Open Font License 1.1, `docs/lib/geist-LICENSE.txt` |

The names Pioneer DJ, DDJ-FLX4, rekordbox, Serato and Audius, and the look of the DDJ-FLX4 on the 3D deck, belong to their owners and are **not covered by the MIT licence**. They are here to show how the program works. No music is included. Anything beyond private use needs your own agreements with those owners and with the owners of the music.

Spleeter's README names only its code as MIT. Its authors' [paper](https://joss.theoj.org/papers/10.21105/joss.02154) says the same licence covers the pre-trained models.

NuGet downloads ONNX Runtime, NLayer and SoundFlow when the program is built. All three are under the MIT licence. The desktop app also gets Photino.NET, under [Apache 2.0](licences/Apache-2.0.txt), and DryWetMIDI by Melanchall, under the MIT licence. The MIDI numbers of the DDJ-FLX4 were looked up in the open [Mixxx](https://github.com/mixxxdj/mixxx) driver. No code of Mixxx is included.

The first time a mix needs a voice alone, the program downloads Mel-Band RoFormer with the weights of [Kimberley Jensen](https://huggingface.co/KimberleyJSN/melbandroformer), [converted by audiojs](https://huggingface.co/audiojs/mel-roformer). Both pages say MIT. It is not part of this repository.

## Beat This!

MIT License

Copyright (c) 2024 Institute of Computational Perception, JKU Linz, Austria

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Spleeter

MIT License

Copyright (c) 2019-present, Deezer SA.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## All-In-One

MIT License

Copyright (c) 2023 Taejun Kim

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## drone-v2

MIT License

Copyright (c) 2026 lvndry

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
