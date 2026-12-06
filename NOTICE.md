# Notice

## Ownership of Xargon

**Xargon** (the game, its graphics, levels, text, sound and music, and its original source code) is the intellectual property of **Allen Pilgrim**. Copyright 1992-1994 Allen Pilgrim.

Xargon.NET is an unofficial fan port. It is not affiliated with or endorsed by Allen Pilgrim.

## Basis of this port

Xargon.NET was written by studying and translating the original source code that Allen Pilgrim published, at:

<https://github.com/dos-games/vanilla-xargon>

That repository includes the file `Kiloblaster_and_Xargon_Freeware_License.txt` (dated August 4, 2008). Please read the full original file there; it is the authoritative text. The part of it that sets out the terms reads:

> Finally, I included the source code for "Kiloblaster" and "Xargon." My intent is to allow people to use this in any way they choose, including to create a commercial product. The two limitations are: 1) They can't release a game that in any way resembles either of my games and, 2) They can't use it for anything pornographic, illegal or in any way immoral. Those are my only requirements.
>
> Allen Pilgrim

Because Xargon.NET is derived from that source code, those terms apply to it.

## Game data is not included

This repository contains only the port's code. None of Xargon's data files (graphics, levels, text, sound, music) are included, and none may be committed here. Users supply their own copy of the original data files; see the README.

## Third-party code: Opal

The OPL2 chip emulator in `XargonNET/Audio/Opl2Chip.cs` and `XargonNET/Audio/Opl2Tables.cs` is a C# port of the emulation core of **Opal** by RealBitdancer (<https://github.com/RealBitdancer/opal>, `src/opal.c`), trimmed from OPL3 to OPL2. Opal is licensed under the MIT License, reproduced here:

> MIT License
>
> Copyright (c) 2026 Bitdancer (github.com/RealBitdancer)
>
> Permission is hereby granted, free of charge, to any person obtaining a copy
> of this software and associated documentation files (the "Software"), to deal
> in the Software without restriction, including without limitation the rights
> to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
> copies of the Software, and to permit persons to whom the Software is
> furnished to do so, subject to the following conditions:
>
> The above copyright notice and this permission notice shall be included in all
> copies or substantial portions of the Software.
>
> THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
> IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
> FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
> AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
> LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
> OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
> SOFTWARE.

Opal's own notes (its `THIRD_PARTY_LICENSES.md`, `PUBLIC_DOMAIN_PROOF.txt`, and the header of `opal.c`) describe its provenance this way: the original core is the public-domain Opal by Shayde of Reality (Reality Adlib Tracker), whose author confirmed that the source code supplied with RAD is in the public domain; the output resampler follows that public-domain Opal, and the rest of Opal's current code is by RealBitdancer under the MIT License above. The numeric tables (log-sine and exponent) are values from the Yamaha OPL2/OPL3 chip ROM, i.e. hardware constants. The resampler is not part of this port; the chip core here outputs at the chip's native rate.

## License of the port's code

No license has been chosen yet for the code in this repository. Until one is, nothing in this repository grants permission to use or redistribute it beyond what the terms above allow for the original source code and works derived from it.
