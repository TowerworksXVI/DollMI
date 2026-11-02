# Third-party notices

DollMI is distributed under the MIT license (see `LICENSE`). It redistributes the components listed
below. Each remains under its own license and copyright.

Package versions are the ones pinned in `src/DollMI.App/DollMI.App.csproj` at the time of the release
this file ships with. `DollMI.Core` references no packages.

**Not redistributed:** the game itself. DollMI ships no game content and modifies no game file.

The release is a self-contained build, so it also carries the **.NET runtime** (Microsoft, MIT,
<https://github.com/dotnet/runtime>).

---

## The bundled 3DMigoto

`3dmigoto\` in the release (`host\` in this repository) carries the components that are not MIT: the
3Dmigoto loader and proxy DLL (**GPL v3**, shipped byte-identical from official upstream releases,
not linked into the app) and Microsoft's HLSL compiler redistributable (Microsoft's terms, not GPL).
Per-file sources, licenses, and SHA-256 hashes: [host/NOTICE.md](host/NOTICE.md). The GPL text ships
as `host/LICENSE.GPL.txt`.

---

## UI

| Component | Version | License | Upstream |
| --- | --- | --- | --- |
| Avalonia (incl. `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Win32`, `Avalonia.X11`, `Avalonia.Native`, `Avalonia.FreeDesktop`, `Avalonia.Skia`, `Avalonia.Remote.Protocol`) | 11.3.20 | MIT | <https://github.com/AvaloniaUI/Avalonia> |
| Avalonia.Fonts.Inter | 11.3.20 | MIT (package); the embedded **Inter** typeface is SIL OFL 1.1 | <https://github.com/AvaloniaUI/Avalonia> · <https://github.com/rsms/inter> |
| Avalonia.Angle.Windows.Natives (Google ANGLE) | 2.1.25547.20250602 | BSD-3-Clause | <https://github.com/AvaloniaUI/angle> |
| SkiaSharp + `SkiaSharp.NativeAssets.Win32` | 2.88.9 | MIT | <https://github.com/mono/SkiaSharp> |
| HarfBuzzSharp + `HarfBuzzSharp.NativeAssets.Win32` | 8.3.1.1 | MIT | <https://github.com/mono/SkiaSharp> |
| MicroCom.Runtime | 0.11.0 | MIT | <https://github.com/kekekeks/MicroCom> |
| CommunityToolkit.Mvvm | 8.3.2 | MIT | <https://github.com/CommunityToolkit/dotnet> |
| Tmds.DBus.Protocol | 0.21.3 | MIT | <https://github.com/tmds/Tmds.DBus> |

`Avalonia.BuildServices` (11.3.2) is a build-time dependency only and is not redistributed.

---

## License texts

### MIT License

Applies to every component marked MIT above, each under its own copyright holder (see the linked
upstream repository for the exact notice).

```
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
```

### GNU General Public License v3

Applies to the bundled 3DMigoto described above. Full text ships as `host/LICENSE.GPL.txt` and is at
<https://www.gnu.org/licenses/gpl-3.0.html>.

### BSD-3-Clause (ANGLE)

Copyright 2018 The ANGLE Project Authors. All rights reserved.

```
Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

    Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

    Redistributions in binary form must reproduce the above
    copyright notice, this list of conditions and the following
    disclaimer in the documentation and/or other materials provided
    with the distribution.

    Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
    Ltd., nor the names of their contributors may be used to endorse
    or promote products derived from this software without specific
    prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```

### SIL Open Font License 1.1

The Inter typeface, embedded in `Avalonia.Fonts.Inter`. Copyright (c) 2016 The Inter Project
Authors. Full text: <https://openfontlicense.org/>
