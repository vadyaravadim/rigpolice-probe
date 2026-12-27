# Third-party notices

## uefi-mirror

The firmware image and menu parser follows the approach of
[uefi-mirror](https://github.com/chadcox/uefi-mirror).

```
MIT License

Copyright (c) 2026 Chad Cox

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

## LibreHardwareMonitor

Used as an unmodified NuGet package to read sensors. Mozilla Public License 2.0,
[LibreHardwareMonitor/LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor).

It brings these unmodified packages with it:

- [BlackSharp.Core](https://github.com/Blacktempel/BlackSharp),
  [DiskInfoToolkit](https://github.com/Blacktempel/DiskInfoToolkit) and
  [RAMSPDToolkit](https://github.com/Blacktempel/RAMSPDToolkit), Florian K. Mozilla Public License 2.0.
- [HidSharp](https://software.seekye.com/hidsharp), Copyright 2010-2025 James F. Bellinger. Apache License 2.0,
  the same text as in [LICENSE](LICENSE).
- Mono.Posix.NETStandard, Microsoft Corporation, under the
  [license named in its package](https://go.microsoft.com/fwlink/?linkid=869050).

The Mozilla Public License 2.0 is at [mozilla.org/MPL/2.0](https://www.mozilla.org/MPL/2.0/).
The source code of each package is at the link above.

## PawnIO modules

LibreHardwareMonitor contains compiled [PawnIO modules](https://github.com/namazso/PawnIO.Modules) by namazso,
unmodified, in the versions that
[LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/3d331e3370efb858411f19511373eff65a218701) ships.
GNU Lesser General Public License 2.1, see [licenses/LGPL-2.1.txt](licenses/LGPL-2.1.txt).

## PawnIO driver

Not included. Users install this driver themselves, or `rigprobe init` or `rigprobe snapshot` starts winget to install it if they agree.
See [pawnio.eu](https://pawnio.eu).

## Model Context Protocol C# SDK

Used as an unmodified NuGet package for `rigprobe mcp`. Apache License 2.0, the same text as in [LICENSE](LICENSE),
[modelcontextprotocol/csharp-sdk](https://github.com/modelcontextprotocol/csharp-sdk).
It brings Microsoft.Extensions.AI.Abstractions and Microsoft.Extensions.Logging.Abstractions with it, MIT license,
Copyright (c) .NET Foundation and Contributors.

## SharpCompress

Used as a NuGet package for LZMA decompression,
[adamhathcock/sharpcompress](https://github.com/adamhathcock/sharpcompress).

```
MIT License

Copyright (c) 2025 Adam Hathcock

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

## .NET

The release contains the .NET runtime and libraries, [dotnet/dotnet](https://github.com/dotnet/dotnet).
Their license and notices are in `licenses/dotnet` of the release archive.
