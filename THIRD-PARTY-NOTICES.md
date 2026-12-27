# Third-party notices

YRK PDF includes the open-source components listed below. The full copyright notices and license
texts are in the `licenses` folder, which ships with the program (installer and portable package) and is
shown in **? Help ▸ About YRK PDF**. YRK PDF's own code is under the Apache License 2.0 (`LICENSE`, `NOTICE`).

| Component (version shipped) | Used for | License | Full text |
|---|---|---|---|
| [PDFium](https://pdfium.googlesource.com/pdfium/) chromium/8230, built by [bblanchon/pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) 162.0.8230 (`pdfium.dll`) | Opening, rendering and editing PDF | BSD-3-Clause and Apache-2.0 (PDFium); MIT (build scripts; the NuGet package declares Apache-2.0) | `licenses/pdfium/pdfium.txt`, `pdfium-binaries.txt` |
| Code inside `pdfium.dll`: Abseil, Anti-Grain Geometry 2.3, BigInt, Brotli, Dragonbox, fast_float, FreeType, HarfBuzz, Highway, ICU, Little CMS, libc++, libjpeg-turbo, OpenJPEG, libpng, libyuv, LLVM libc, Rust standard library, simdutf, zlib | Parts of PDFium | Apache-2.0, Apache-2.0 WITH LLVM-exception, BSD, Boost, FreeType (FTL), IJG, Unicode, MIT, zlib and similar permissive licenses | `licenses/pdfium/*.txt` |
| [PDFsharp](https://github.com/empira/PDFsharp) **6.2.4** (`PdfSharp*.dll`) | Compress PDF | MIT | `licenses/pdfsharp.txt` |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) 8.4.2 | MVVM helpers | MIT | `licenses/communitytoolkit-mvvm.txt`, `communitytoolkit-mvvm-notices.txt` |
| [Velopack](https://github.com/velopack/velopack) 1.2.161 (`Velopack.dll`, `Update.exe`, `Setup.exe`) | Installer, portable package and updates of the version from the website and GitHub; not in the Microsoft Store version | MIT; the Rust components built into `Update.exe` and `Setup.exe` are under MIT, Apache-2.0, BSD-3-Clause, ISC, Zlib, Unicode-3.0 and CDLA-Permissive-2.0 | `licenses/velopack.txt`, `velopack-rust/*.txt` |
| [ACadSharp](https://github.com/DomCR/ACadSharp) 3.8.67, with [CSUtilities and CSMath](https://github.com/DomCR/CSUtilities) built in | Reading AutoCAD drawings (.dwg, .dxf) | MIT | `licenses/acadsharp.txt`, `csutilities.txt` |
| [.NET](https://github.com/dotnet/runtime) 10.0.13 runtime and [WPF](https://github.com/dotnet/wpf) (self-contained) | Application runtime | MIT, with the third-party notices listed by Microsoft | `licenses/dotnet/*.txt` |
| System.Security.Cryptography.Pkcs 10.0.16, Microsoft.Extensions.DependencyInjection.Abstractions 8.0.2, Microsoft.Extensions.Logging.Abstractions 8.0.3 | Digital signatures and timestamps; used by Velopack | MIT | `licenses/dotnet/LICENSE.txt`, `runtime-notices.txt`, `extensions-8.0-notices.txt` |
| [Tesseract for .NET](https://github.com/charlesw/tesseract) 5.2.0 (`Tesseract.dll`) with [Tesseract OCR](https://github.com/tesseract-ocr/tesseract) 5.0.0 (`x64/tesseract50.dll`) | Text recognition (OCR) | Apache-2.0 | `licenses/tesseract-apache-2.0.txt` |
| [Leptonica](http://www.leptonica.org/) 1.82.0 (`x64/leptonica-1.82.0.dll`), with libpng 1.6.37, zlib 1.2.13, libjpeg-turbo 2.1.4 and libtiff 4.4.0 built in | Image input for Tesseract | Leptonica (BSD-2-Clause style), libpng, zlib, IJG/BSD-3-Clause, libtiff | `licenses/leptonica/*.txt` |
| [tessdata_fast](https://github.com/tesseract-ocr/tessdata_fast) language files | OCR language data, and `osd.traineddata` for automatic page rotation, downloaded when first needed (not shipped) | Apache-2.0 | `licenses/tesseract-apache-2.0.txt` |
| [thailand-geography-json](https://github.com/thailand-geography-data/thailand-geography-json) 1.3.0, commit `021d18e9a481bc141ea87de4ddeebe843cff2f12` | Offline Thai postal code suggestions | MIT | `licenses/thailand-geography-json-MIT.txt` |
| [Sarabun](https://github.com/cadsondemak/Sarabun) Regular, Light and Bold (`Assets/Fonts/Sarabun-*.ttf`, from [google/fonts](https://github.com/google/fonts/tree/main/ofl/sarabun)) | Thai font put in forms with Thai fields, for viewers that redraw them; used for edited Sarabun text and to name Thai marks in Sarabun PDFs | SIL Open Font License 1.1 | `licenses/sarabun/OFL.txt` |
| [IBM Plex Sans Thai](https://github.com/IBM/plex) Regular, Medium, SemiBold and Bold | Font of the user guide (subsets embedded in the guide PDFs) and of the website | SIL Open Font License 1.1 | `licenses/ibm-plex-sans-thai/OFL.txt` |

The program also includes the **Microsoft Visual C++ Redistributable** runtime files `msvcp140.dll`,
`vcruntime140.dll` and `vcruntime140_1.dll` (needed by the OCR libraries), next to `YrkEasyPdf.exe`.
They are © Microsoft Corporation, unmodified and signed by Microsoft, and are distributed as
"Distributable Code" under the Microsoft Visual Studio license terms; they are not open source and are
not covered by YRK PDF's Apache License. They are version 14.44, copied from the Visual Studio 2022
`VC\Redist\MSVC\<version>\x64\Microsoft.VC143.CRT` folder that Microsoft lists as redistributable in
[Distributable Code for Visual Studio 2022](https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution).
If the build machine or Visual Studio edition changes, recheck that its license still allows this.

The program also includes `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll` from the package
`Microsoft.Windows.SDK.NET.Ref` 10.0.19041.57 (Windows scanner access). They are © Microsoft Corporation,
unmodified, and are distributed as "Distributable Code" under section 2.a of the
[Microsoft Windows SDK license terms](https://aka.ms/WinSDKLicenseURL); they are not open source and are
not covered by YRK PDF's Apache License.

## Support service trademarks

GitHub and the Invertocat logo are trademarks of GitHub, Inc. The Ko-fi name and logo are
trademarks of Ko-fi Labs Limited. They are used only to link to the developer's pages on these services.

## Maintaining this list

- Run a release build and compare the files in the publish folder with this table before each release;
  add the license text of anything new to `licenses`.
- **PDFsharp is pinned to 6.2.4.** On nuget.org, 6.2.4 is MIT and 6.5.0 is `AGPL-3.0-only`; the
  `LICENSE` file in empira's repository now says "AGPL Dual License" (checked October 2026). Check the
  license of any newer version on nuget.org and in the repository before upgrading.
- MuPDF and Poppler were not used (AGPL / GPL). LibreDWG (GPL-3.0) and the ODA Drawings SDK (paid
  membership) were not used for DWG files. iText and other AGPL signing libraries were avoided: PDF
  signing uses our own incremental writer (`Pdf/Cos`) and .NET's cryptography.
- Prefer MIT, BSD, Apache-2.0 and SIL OFL for new packages.
- Text editing embeds subsets of fonts installed on the user's computer into the user's own documents.
  The font's embedding permission (OS/2 fsType) is checked first: "restricted" fonts are never embedded
  (Leelawadee UI is used instead) and "no subsetting" fonts are embedded whole. The program ships one font family,
  Sarabun in three weights (SIL OFL, which allows embedding and redistribution with its license).
  Both the GitHub and Microsoft Store builds exclude `PdfSharp.WPFonts.dll` and its embedded Segoe WP fonts.
- Velopack's `Update.exe` and `Setup.exe` are written in Rust. `licenses/velopack-rust/rust-crates.txt` lists the
  222 crates that Velopack 1.2.161's `Cargo.lock` resolves for them on Windows, with their license texts;
  `rust-standard-library.txt` has the notices of the Rust standard library. Regenerate both when Velopack is
  updated. All of them are permissive; `self_cell` is used under Apache-2.0 and zstd under BSD-3-Clause.

## Thai area codes

`src/Yrk.PdfStudio.Core/Pdf/ETax/thai-areas.txt` is taken from the code lists in the Revenue Department's XMLSchemaV2 package (TIS 1099 and ISO 3166-2:TH, in UN/CEFACT code list modules, Copyright (C) UN/CEFACT, which allow copies and derivative works).

## Thai postal codes

`src/Yrk.PdfStudio.Core/Pdf/ETax/thai-postcodes.txt` is derived from `src/subdistricts.json` in
[thailand-geography-data/thailand-geography-json](https://github.com/thailand-geography-data/thailand-geography-json/tree/021d18e9a481bc141ea87de4ddeebe843cff2f12),
commit `021d18e9a481bc141ea87de4ddeebe843cff2f12` (1.3.0), under the MIT License,
Copyright (c) 2023-Present Joe Takara. The full license is in `licenses/thailand-geography-json-MIT.txt`.
The dataset attributes its postal codes to Thailand Post's nationwide postal code poster, May 2018
(B.E. 2561). We include subdistrict/postcode pairs and short Thai and English area details for areas
in our Thai area list. These are form-filling suggestions, may be outdated, and can be overridden
by typing a postcode. This data and YRK PDF are not endorsed or certified by Thailand Post or the
Revenue Department. The program uses embedded data offline and does not download postal code updates.
Two supplementary entries (104701, 105001) come from the Thailand Post website rather than that dataset,
checked by the maintainer 2026-11-06.
