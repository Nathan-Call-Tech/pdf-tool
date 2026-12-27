# Third-party parts

All of these allow commercial use, and passing them on as part of this program. None are GPL or AGPL. The full license texts are in [THIRD-PARTY-LICENSES.txt](THIRD-PARTY-LICENSES.txt). The installer includes that file, and `pdftool licenses` prints it.

**When you update a package,** update its text in that file too.

| Part | Used for | License |
| --- | --- | --- |
| [PDFium](https://pdfium.googlesource.com/pdfium/) | Reading, drawing and changing PDFs | Apache-2.0 / BSD-3-Clause |
| [bblanchon.PDFium](https://github.com/bblanchon/pdfium-binaries) | Ready-built PDFium | Apache-2.0 (package), MIT (build scripts) |
| [PDFsharp 6.2.4](https://github.com/empira/PDFsharp) | Removing text from page content | MIT (**6.5 and later are not**) |
| [.NET and WPF](https://github.com/dotnet) | Runtime and window | MIT, except a few Microsoft files (below) |
| [Liberation Sans, Serif, Mono](https://github.com/liberationfonts) | Text | SIL OFL 1.1 |
| Great Vibes, Allura, Sacramento, Nothing You Could Do | Signatures | SIL OFL 1.1 |

The finished `.exe` contains some Microsoft files that aren't open source. Microsoft allows passing them on inside an application. The .NET runtime itself, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll` and `wpfgfx_cor3.dll` are under the [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm), and `D3DCompiler_47_cor3.dll` is under the [Windows SDK License](https://learn.microsoft.com/legal/windows-sdk/license). Microsoft lists them [here](https://github.com/dotnet/core/blob/main/license-information-windows.md).

The font licenses are also next to the fonts in `src/PdfTool.Core/Fonts`.
