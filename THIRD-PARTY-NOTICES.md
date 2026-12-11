# Third-party notices

Beam by Wouter Planet includes or depends on the following third-party components. Each component remains under its
own license. Full license texts that are not reproduced below are shipped in the `licenses` folder next to `Beam.exe`
and are also shown under "Third-party notices" in Beam's About window.

| Component | Version | License | Copyright |
|---|---|---|---|
| Avalonia, Avalonia.Desktop, Avalonia.Win32, Avalonia.Skia, Avalonia.Themes.Fluent, Avalonia.Remote.Protocol, Avalonia.FreeDesktop, Avalonia.Native, Avalonia.X11 | 11.3.23 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |
| Avalonia.Angle.Windows.Natives (ANGLE) | 2.1.25547.20250602 | BSD-3-Clause (`licenses/ANGLE-LICENSE.txt`) | Copyright 2018 The ANGLE Project Authors |
| SkiaSharp and native assets | 2.88.9 | MIT; bundled native Skia and dependencies listed in `licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt` | © Microsoft Corporation |
| HarfBuzzSharp and native assets | 8.3.1.1 | MIT; bundled native HarfBuzz notices listed in `licenses/SkiaSharp-THIRD-PARTY-NOTICES.txt` | © Microsoft Corporation |
| MicroCom.Runtime | 0.11.0 | MIT | Copyright 2021 © Nikita Tsukanov |
| Tmds.DBus.Protocol | 0.21.3 | MIT | Copyright Tom Deseyn |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | © .NET Foundation and Contributors |
| Microsoft.Extensions.DependencyInjection, .Abstractions, Logging, Logging.Abstractions, Options, Primitives | 10.0.16 | MIT | © Microsoft Corporation |
| Interop.UIAutomationClient | 10.19041.0 | MIT (`licenses/Interop.UIAutomationClient-LICENSE.txt`) | Copyright (c) 2019 Roman |
| Material Design Icons (adapted toolbar glyphs: copy, save, share, upload, undo, redo, history, timer, window, monitor) | — | Apache License 2.0 (`licenses/Apache-2.0.txt`) | Copyright Google LLC |

The Beam name, logo, mark and approved visual assets are owned by Wouter Planet and are not licensed under the terms
above.

## MIT License

The MIT-licensed components above are provided under the following terms, with the copyright notice listed in the
table:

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

## Material Design Icons

Some toolbar glyphs are adapted from Material Design Icons by Google, licensed under the Apache License, Version 2.0.
The glyph paths were redrawn or modified for Beam's 24×24 toolbar grid. You may obtain a copy of the license at
<https://www.apache.org/licenses/LICENSE-2.0>; a copy is shipped as `licenses/Apache-2.0.txt`.

## Updating this file

Regenerate the component table from `project.assets.json` of `src/Beam.UI` whenever package versions change
(Dependabot updates). The CI dependency review and `dotnet list package --vulnerable` checks cover security; this
file covers attribution.
