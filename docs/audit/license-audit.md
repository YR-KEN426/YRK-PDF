# ตรวจสัญญาอนุญาต YRK PDF · ขั้น 9b

ตรวจเมื่อ 3 ธันวาคม 2569 ด้วย .NET SDK 10.0.402 สำหรับ GitHub ค่าเริ่มต้นและ Microsoft Store แบบ self-contained `win-x64` ตามสคริปต์ปล่อยรุ่น ตรวจกราฟทั้ง App และ Core ด้วย `dotnet list <project> package --include-transitive` และเทียบกับรายการไฟล์ที่ MSBuild คำนวณสำหรับ publish โดยใช้ `_ComputeResolvedCopyLocalPublishAssets` รุ่น Store restore ด้วย `-p:YrkStore=true` แล้ว list ด้วย `--no-restore` และส่งค่าเดียวกันผ่านตัวแปรสภาพแวดล้อม เพราะคำสั่ง list รับ `-p:` โดยตรงไม่ได้ การตรวจนี้อ้างอิงการ resolve และต้นฉบับการจัดแพ็กเกจ

## ตาราง A · NuGet

เลขรุ่นและ license มาจาก `<id>/<version>/<id>.nuspec` ใน NuGet global-packages ของเครื่อง ใช้ `license type="expression"` เมื่อมี และบันทึก `licenseUrl` ตามหลักฐานเมื่อไม่มี SPDX มาตรฐาน สถานะ notices เทียบกับ [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md) รายตัว คำว่า «ต้องแสดง notice» สำหรับ MIT และ Apache-2.0 หมายถึงต้องเก็บข้อความลิขสิทธิ์และสัญญาอนุญาตที่เกี่ยวข้องไปกับการแจกจ่าย

| ชื่อ | รุ่น | ตรง/transitive | รุ่นที่ส่ง | License จาก nuspec | ต้องแสดง notice ไหม | อยู่ใน notices ไหม |
|---|---|---|---|---|---|---|
| ACadSharp | 3.8.35 | Core ตรง · App transitive | ทั้งสอง | MIT | ใช่ | รุ่นเก่า 3.8.0 |
| bblanchon.PDFium.Win32 | 159.0.8152 | Core ตรง · App transitive | ทั้งสอง | Apache-2.0 | ใช่ | รุ่นเก่า 157.0.8100 / chromium/8100 |
| CommunityToolkit.Mvvm | 8.4.2 | App ตรง | ทั้งสอง | MIT | ใช่ | รุ่นเก่า 8.4.0 |
| Microsoft.Extensions.DependencyInjection.Abstractions | 8.0.2 | Core และ App transitive | ทั้งสอง | MIT | ใช่ | มี 8.0.2 |
| Microsoft.Extensions.Logging.Abstractions | 8.0.3 | Core และ App transitive | ทั้งสอง | MIT | ใช่ | มี 8.0.3 |
| Microsoft.NETCore.App.Runtime.win-x64 | 10.0.13 | App framework pack ทาง SDK | ทั้งสอง | MIT | ใช่ | มี กลุ่ม .NET runtime 10.0.13 |
| Microsoft.Windows.SDK.NET.Ref | 10.0.19041.57 | App framework pack ทาง SDK | ทั้งสอง | `LicenseRef-Microsoft-Windows-SDK` จาก [licenseUrl ของ Microsoft](https://aka.ms/WinSDKLicenseURL) | ใช่ (ให้เก็บที่มาและตรวจเงื่อนไขก่อนแจก) | ไม่มี |
| Microsoft.WindowsDesktop.App.Runtime.win-x64 | 10.0.13 | App framework pack ทาง SDK | ทั้งสอง | MIT | ใช่ | มี กลุ่ม .NET 10.0.13 และ WPF |
| PDFsharp | 6.2.4 | Core ตรง · App transitive | ทั้งสอง | MIT | ใช่ | มี 6.2.4 |
| Tesseract | 5.2.0 | Core ตรง · App transitive | ทั้งสอง | Apache-2.0 | ใช่ | มี 5.2.0 |
| Velopack | 1.2.161 | App ตรง | GitHub เท่านั้น | MIT | ใช่ | มี 1.2.161 |
| vpk | 1.2.161 | เครื่องมือ packaging ตรงใน `dotnet-tools.json` · ส่งเฉพาะไบนารีติดตั้งและอัปเดตจาก `vendor` | GitHub เท่านั้น | MIT | ใช่ | มี ในแถว Velopack สำหรับ Setup/Update โดยยังขาดชื่อแพ็กเกจ vpk |

รวม **12 แพ็กเกจต้นทางของไฟล์ที่ส่ง** (GitHub 12, Store 10) ไม่มีแพ็กเกจเฉพาะ Store ทั้งสองสายใช้ Windows SDK pack ที่นำ `Microsoft.Windows.SDK.NET.dll` และ `WinRT.Runtime.dll` ไปด้วย ชื่อ `LicenseRef-Microsoft-Windows-SDK` ใช้แทน URL จาก nuspec เฉพาะแพ็กเกจนี้ใน allow-list เพราะไม่มี SPDX มาตรฐาน การผ่านสคริปต์ยืนยันว่า ID รุ่น และค่าที่บันทึกตรงกัน ส่วนเงื่อนไขการแจกสอง DLL ยังต้องยืนยันจาก Microsoft

กราฟ Core ยังมี **`System.Security.Cryptography.Pkcs` 10.0.15** (ตรง, MIT จาก nuspec, ต้องเก็บ notice หากแจกตัวแพ็กเกจ) ทั้งสองสาย ส่วน App ตัดแพ็กเกจนี้ออกและรายการ publish ระบุ DLL ชื่อเดียวกันจาก WPF runtime pack **10.0.13** ตาราง notices ระบุ 10.0.13 ตรงกับที่มาของ DLL ใน App แต่เก่ากว่ารุ่น PackageReference ของ Core สคริปต์ตรวจทั้งสองระดับ จึงตรวจ **13 ID/รุ่นที่ไม่ซ้ำ** (GitHub 13, Store 11)

### เครื่องมือ build และ analyzer

- `Microsoft.NETCore.App.Crossgen2.win-x64` 10.0.13 (MIT จาก nuspec) ใช้สร้าง ReadyToRun ทั้งสองสาย และ `Microsoft.AspNetCore.App.Runtime.win-x64` 10.0.13 (MIT จาก nuspec) ถูก resolve เป็น download dependency สำหรับงาน publish แต่ไม่มีไฟล์ในรายการ copy ของโปรแกรม
- Reference assemblies ของ SDK และ source generator ของ Windows SDK ใช้ขณะ build ส่วน analyzer/source generator ของ CommunityToolkit.Mvvm อยู่ในแพ็กเกจเดียวกับ DLL ที่ส่ง ไม่มีแพ็กเกจ analyzer โดยเฉพาะในผล list
- `vpk` CLI และเครื่องมือใน `vendor` เช่น `zstd.exe` และ WiX ใช้ตอน packaging ข้อมูลรุ่นและ license อยู่ใน `vpk/1.2.161/vendor/THIRD_PARTY_NOTICES.md` ส่วน launcher, updater และตัวติดตั้งที่เกี่ยวข้องอยู่ในตาราง B
- `dotnet-stryker` 5.1.0 เป็นเครื่องมือทดสอบใน manifest (Apache-2.0 จากไฟล์ `LICENSE` ที่ nuspec ชี้ไป)

## ตาราง B · ไบนารี native ฟอนต์ ข้อมูล และภาพ

หลักฐานการรวมไฟล์มาจาก [App.csproj](../../src/Yrk.PdfStudio.App/Yrk.PdfStudio.App.csproj), [Core.csproj](../../src/Yrk.PdfStudio.Core/Yrk.PdfStudio.Core.csproj), cache NuGet, รายการ copy ของ MSBuild, [release.ps1](../../build/release.ps1), [make-store-msix.ps1](../../build/make-store-msix.ps1) และ [licenses](../../licenses) สถานะคอลัมน์สุดท้ายอ้างถึง THIRD-PARTY-NOTICES.md

| รายการ | ที่มา | License | ต้องแสดง notice ไหม | อยู่ใน notices ไหม |
|---|---|---|---|---|
| `pdfium.dll` | bblanchon.PDFium.Win32 159.0.8152 · ทั้งสองสาย | PDFium BSD-3-Clause / Apache-2.0 · แพ็กเกจ Apache-2.0 | ใช่ | รุ่นเก่า 157.0.8100 |
| โค้ดที่รวมใน `pdfium.dll` | notices เดิมและ `licenses/pdfium/` ระบุ Abseil, AGG 2.3, BigInt, Dragonbox, fast_float, FreeType, ICU, Little CMS, libc++, libjpeg-turbo, OpenJPEG, libpng, LLVM libc, simdutf และ zlib | Apache-2.0, Apache-2.0 WITH LLVM-exception, BSD, BSL-1.0, FTL, IJG, Unicode, MIT, Zlib และเงื่อนไขเฉพาะตามไฟล์แต่ละชิ้น · รายการของไบนารี 159 ยังต้องเทียบกับต้นทาง | ใช่ | มี รายการจากรุ่นเดิม |
| `tesseract50.dll` | Tesseract 5.0.0 ผ่านแพ็กเกจ Tesseract 5.2.0 · ทั้งสองสาย | Apache-2.0 | ใช่ | มี |
| `leptonica-1.82.0.dll` และโค้ดภายใน | Tesseract 5.2.0 · ทั้งสองสาย · notices ระบุ libpng 1.6.37, zlib 1.2.13, libjpeg-turbo 2.1.4 และ libtiff 4.4.0 | Leptonica แบบ BSD-2-Clause, libpng, Zlib, IJG/BSD-3-Clause และ libtiff ตาม `licenses/leptonica/` | ใช่ | มี |
| DLL native ของ .NET runtime `coreclr.dll`, `clrjit.dll`, `hostfxr.dll`, `hostpolicy.dll`, `msquic.dll`, `Microsoft.DiaSymReader.Native.amd64.dll`, `System.IO.Compression.Native.dll`, `clretwrc.dll`, `clrgc.dll`, `clrgcexp.dll`, `mscordaccore.dll`, `mscordaccore_amd64_amd64_10.0.1326.50504.dll`, `mscordbi.dll`, `mscorrc.dll` และ `createdump.exe` | .NET runtime pack 10.0.13 · ทั้งสองสาย | MIT ของแพ็กเกจและเงื่อนไขของส่วนประกอบตาม Microsoft notices | ใช่ | มี กลุ่ม .NET runtime |
| DLL native ของ WPF `D3DCompiler_47_cor3.dll`, `PenImc_cor3.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll` | WindowsDesktop runtime pack 10.0.13 · ทั้งสองสาย | MIT ของแพ็กเกจและเงื่อนไขของส่วนประกอบ Microsoft ตาม WPF notices | ใช่ | มี กลุ่ม WPF |
| `YrkEasyPdf.exe` ส่วน apphost | `apphost.exe` จาก SDK pack `Microsoft.NETCore.App.Host.win-x64/10.0.13` ที่ติดตั้งพร้อม SDK · ทั้งสองสาย | MIT ตามซอร์ส apphost · เครื่องนี้ใช้ SDK pack โดยตรง จึงไม่มี nuspec ในแคชสำหรับรายการนี้ ([dotnet/runtime](https://github.com/dotnet/runtime/blob/main/src/native/corehost/apphost/apphost.c)) | ใช่ | มี กลุ่ม .NET โดยยังไม่ได้แจกแจง apphost |
| `Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll` | Windows SDK for .NET 10.0.19041.57 · ทั้งสองสาย | [Microsoft Windows SDK terms](https://aka.ms/WinSDKLicenseURL) ตาม nuspec ต้องยืนยันเงื่อนไขแจกจ่ายของไฟล์ที่ส่ง | ใช่ (ให้เก็บที่มาและยืนยันข้อกำหนดจริง) | ไม่มี |
| ตัวติดตั้ง `Setup.exe`, `Update.exe` และ launcher stub | ไบนารี Windows ใน `vpk/1.2.161/vendor/` · GitHub เท่านั้น | MIT ของ vpk · รายการ license ของ Rust crates ในไบนารีรุ่นนี้ยังไม่ได้ยืนยันรายตัว | ใช่ | มี Setup/Update · ไม่มี stub หรือรายการ crates |
| Visual C++ Redistributable (`msvcp140`, `vcruntime140`, `vcruntime140_1`) | แจกแบบ app-local ข้าง exe ทุกรุ่น (ตั้งแต่ 1.2.8, B-052) แทนการให้ Setup ติดตั้ง `vcredist143-x64` | Microsoft Visual Studio license ส่วน "Distributable Code" (ไฟล์จากโฟลเดอร์ Redist ของ VS ไม่แก้ไข ลายเซ็น Microsoft) | ใช่ แจกพร้อมโปรแกรม | มี |
| Sarabun Regular, Light, Bold | `Assets/Fonts/Sarabun-*.ttf` จาก Cadson Demak / Google Fonts · ทั้งสองสาย | OFL-1.1 (`licenses/sarabun/OFL.txt`) | ใช่ | มีครบทั้ง 3 น้ำหนัก |
| ฟอนต์ Segoe WP ใน `PdfSharp.WPFonts.dll` | อยู่ในแพ็กเกจ PDFsharp 6.2.4 · ตัดออกจากผลลัพธ์ทั้ง GitHub และ Store | เงื่อนไขฟอนต์ที่ฝังอยู่ในข้อ (b) | ไม่ส่งฟอนต์นี้กับโปรแกรม | `THIRD-PARTY-NOTICES.md` ระบุว่าตัดออกแล้ว |
| `thai-areas.txt` | Resource ฝังใน Core · กรมสรรพากร XMLSchemaV2 จากชุดรหัส TIS 1099 / ISO 3166-2:TH ใน UN/CEFACT | ข้ออนุญาต UN/CEFACT ให้ทำสำเนาและทำอนุพันธ์ตาม notices · **ยังไม่พบข้อความต้นฉบับฉบับเต็มใน repo/cache ที่ตรวจ** | ใช่ (เก็บ copyright UN/CEFACT และที่มา) | มี หัวข้อ Thai area codes |
| `thai-postcodes.txt` | Resource ฝังใน Core · สร้างจาก `third-party-data/thailand-geography-json/subdistricts.json` 1.3.0 commit `021d18e9a481bc141ea87de4ddeebe843cff2f12` และข้อมูลเสริมของไปรษณีย์ไทย 2 รายการ | MIT สำหรับชุดข้อมูลที่ fork/derive · ที่มาข้อมูลเสริมระบุแล้วแต่ **ยังไม่พบเงื่อนไขเฉพาะสำหรับข้อมูลเสริม** | ใช่ | มี หัวข้อ Thai postal codes และ `licenses/thailand-geography-json-MIT.txt` |
| `*.traineddata` รวม `osd.traineddata` | tessdata_fast commit `87416418657359cb625c412a48b6e1d6d41c29bd` ตาม `Core/Pdf/Ocr/OcrLanguageData.cs` · ดาวน์โหลดภายหลัง | Apache-2.0 ตาม notices | ไม่ สำหรับไฟล์ที่ต้นทางแจกโดยตรง | มี |
| `Assets/app.ico`, `Assets/file-pdf.ico`, `Assets/file-ai.ico`, `Assets/file-dwg.ico`, `Assets/file-dxf.ico`, PNG เว็บ และ PNG ไทล์ Store 4 ขนาด | ภาพต้นฉบับของ YRK เองจาก `build/icon-source.png` · Store สร้าง `Square44x44.png`, `Square150x150.png`, `Wide310x150.png`, `StoreLogo.png` จาก `app.ico` | สงวนสิทธิ์แบรนด์ตาม `NOTICE` | ใช่ ข้อความสงวนสิทธิ์ใน NOTICE | ไม่มีใน THIRD-PARTY มีใน NOTICE |
| `Assets/yrk-lab-slogan.png`, `Assets/promptpay.jpg` | ภาพแบรนด์ YRK LAB และ QR สนับสนุนของโครงการ ฝังเป็น WPF resource | ชื่อแบรนด์ YRK LAB สงวนสิทธิ์ตาม `NOTICE` · **ยังไม่พบ license กำกับภาพ/QR แยก** | ไม่พบข้อกำหนด notice เพิ่มจากหลักฐานที่ตรวจ | ไม่มี |
| GitHub Invertocat และ Ko-fi | `Views/SupportBrands.xaml` ฝัง DrawingImage · ต้นฉบับ SVG อ้างอิงที่ `Assets/Brands/README.md` | เครื่องหมายการค้าตามกติกาแบรนด์ของ GitHub และ Ko-fi | ใช่ เก็บที่มาและข้อความเครื่องหมายการค้า | มี |
| `privacy.th.txt`, `privacy.en.txt`, `Localization/th.json` | ต้นฉบับข้อความฝังของ YRK PDF · ทั้งสองสาย | ข้อความของโครงการ ไม่มี license แยกในไฟล์ | ไม่ สำหรับ third-party notice | ไม่มี |
| `update-public-key.pem` | กุญแจสาธารณะของ YRK ฝังตามเงื่อนไขใน App.csproj · GitHub เท่านั้น | ข้อมูลกุญแจของโครงการ | ไม่ | ไม่มี |
| `LICENSE.txt`, `NOTICE.txt`, `THIRD-PARTY-NOTICES.md` และ `licenses/**` | App.csproj คัดลอกข้อความสิทธิ์ไปกับโปรแกรมทั้งสองสาย | Apache-2.0 ของโครงการและสัญญาตามแต่ละไฟล์ | ใช่ | มี |
| คู่มือ PDF ไทยและอังกฤษและภาพประกอบ | App.csproj คัดลอกจากผลสร้างคู่มือ · `docs/guide/th.html` และ `en.html` ใช้ไอคอนจากต้นฉบับเว็บและภาพหน้าจอจากคู่มือ | เนื้อหาของ YRK · ไอคอน YRK PDF สงวนสิทธิ์ตาม `NOTICE` · สิทธิ์ฟอนต์ระบุด้านล่าง | ใช่ สำหรับส่วนประกอบที่มีเงื่อนไข | ไม่มี |
| IBM Plex Sans Thai Regular, Medium, SemiBold, Bold (`.woff2`) | `docs/release-repo/site-src/fonts/` · ฝังในหน้าเว็บไทยและอังกฤษผ่าน `build/build-site.ps1` และใช้ในต้นฉบับคู่มือทั้งสองภาษาตาม `docs/guide/guide.css:2–5` | OFL-1.1 · Reserved Font Name “Plex” ตาม `IBM-Plex-OFL.txt` | ใช่ สำหรับฟอนต์ที่แจกทางเว็บ | ไม่มี มีข้อความ OFL ในต้นฉบับเว็บ |
| Leelawadee UI และ Segoe UI ในต้นฉบับคู่มือ | ฟอนต์ระบบที่ CSS ระบุ (`docs/guide/guide.css:24,72`) · ฟอนต์ที่ฝังจริงขึ้นกับเครื่องที่สร้าง PDF | เงื่อนไขฟอนต์ Microsoft · **ยังไม่ยืนยันฟอนต์ที่ฝังและสิทธิ์ของ PDF ที่สร้างแล้ว** | ยังต้องตรวจตามฟอนต์ที่ฝังจริง | ไม่มี |

### ธง

- **ไม่พบ GPL, AGPL, LGPL หรือ SSPL ใน nuspec ของแพ็กเกจที่ resolve สำหรับ App/Core และแพ็กเกจที่เป็นต้นทางของไฟล์ที่ส่ง** พบ GPL-2.0 คู่กับ BSD 3 ใน vendor notices ของ `zstd.exe` 1.5.5 ซึ่งใช้ตอน packaging ส่วน **PDFsharp 6.5.0 เป็น AGPL-3.0-only** ทั้งจาก nuspec ที่มีในเครื่องและ THIRD-PARTY-NOTICES.md โครงการล็อก `[6.2.4]` ซึ่งเป็น MIT
- **ยังยืนยันสิทธิ์หรือรายการส่วนประกอบไม่ครบ** สำหรับฟอนต์ระบบที่อาจฝังในคู่มือ PDF, DLL จาก Windows SDK, ข้ออนุญาต UN/CEFACT ฉบับเต็ม, ข้อมูลเสริมของไปรษณีย์ไทย, ภาพแบรนด์/QR ที่ไม่มีไฟล์สิทธิ์กำกับ, รายการ crates ในไบนารีติดตั้งของ Velopack และรายการชิ้นส่วนภายใน PDFium 159

## ตาราง C · ข้อความนี้อยู่ที่ไหนบ้าง

«มี» หมายถึงพบถ้อยคำตามหัวข้อ «ไม่มี» ชี้บรรทัดหรือช่วงของส่วนที่ตรวจหรือที่พบข้อความใกล้เคียง การระบุ e-Tax นับคำเตือนเรื่องการส่งจริงหรือความรับผิดชอบ ส่วนการปิดทับนับเมื่อบอกผลหรือข้อจำกัดที่ผู้ใช้ต้องทราบเพิ่มเติมจากชื่อฟีเจอร์ หัวข้อไม่รับประกันนับคำเตือนของผลิตภัณฑ์ที่แสดงแก่ผู้ใช้โดยตรง โปรแกรมเปิดอ่านข้อความ Apache-2.0 ฉบับอังกฤษที่มีข้อ 7 ได้ผ่าน About ทั้งสองภาษา และเว็บมีถ้อยคำเรื่องความโปร่งใสเฉพาะนโยบายความเป็นส่วนตัว

ชื่อย่อในตารางเป็นไฟล์ต้นฉบับ

- **TH** = [src/Yrk.PdfStudio.App/Localization/th.json](../../src/Yrk.PdfStudio.App/Localization/th.json) · **About** = [src/Yrk.PdfStudio.App/Views/AboutDialog.xaml.cs](../../src/Yrk.PdfStudio.App/Views/AboutDialog.xaml.cs) · **ID** = [src/Yrk.PdfStudio.App/Views/CreateDigitalIdDialog.xaml](../../src/Yrk.PdfStudio.App/Views/CreateDigitalIdDialog.xaml)
- **Tax** = [src/Yrk.PdfStudio.App/Views/ETaxInvoiceDialog.xaml](../../src/Yrk.PdfStudio.App/Views/ETaxInvoiceDialog.xaml) · **Redact** = [src/Yrk.PdfStudio.App/ViewModels/MainViewModel.Redaction.cs](../../src/Yrk.PdfStudio.App/ViewModels/MainViewModel.Redaction.cs) · **OCR** = [src/Yrk.PdfStudio.App/Views/OcrDialog.xaml](../../src/Yrk.PdfStudio.App/Views/OcrDialog.xaml)
- **PTH/PEN** = [src/Yrk.PdfStudio.App/Assets/Privacy/privacy.th.txt](../../src/Yrk.PdfStudio.App/Assets/Privacy/privacy.th.txt) / [privacy.en.txt](../../src/Yrk.PdfStudio.App/Assets/Privacy/privacy.en.txt)
- **WTH/WEN** = [docs/release-repo/site-src/index.html](../release-repo/site-src/index.html) / [en/index.html](../release-repo/site-src/en/index.html) · **GTH/GEN** = [docs/guide/th.html](../guide/th.html) / [en.html](../guide/en.html)
- **R** = [README.md](../../README.md) · **RR** = [docs/release-repo/README.md](../release-repo/README.md) · **S** = [docs/store/listing.md](../store/listing.md) · **NOTICE** = [NOTICE](../../NOTICE) · **LICENSE** = [LICENSE](../../LICENSE)

| หัวข้อ | โปรแกรม th | โปรแกรม en | เว็บ th | เว็บ en | คู่มือ th | คู่มือ en | README | หน้า Store |
|---|---|---|---|---|---|---|---|---|
| ไม่รับประกัน | ไม่มีคำเตือนเฉพาะ · About:59–61 / LICENSE:144–151 | ไม่มีคำเตือนเฉพาะ · About:59–61 / LICENSE:144–151 | ไม่มี · WTH:398, 418–433 | ไม่มี · WEN:397, 417–432 | ไม่มี · GTH:492 | ไม่มี · GEN:487 | ไม่มี · R:481–493 / RR:53–56 | ไม่มี · S:27–51, 82–106 |
| ลิงก์ license/notices | มี เปิดอ่านจาก About:49–68 · TH:966 | มี เปิดอ่านจาก About:49–68 | ไม่มีลิงก์ตรง · WTH:431 ชี้ไปที่ About | ไม่มีลิงก์ตรง · WEN:430 ชี้ไปที่ About | ไม่มีลิงก์ · GTH:492 ระบุ Apache-2.0 | ไม่มีลิงก์ · GEN:487 ระบุ Apache-2.0 | มี R:485–489 · ไม่มีใน RR:31, 55–56 (ชี้ซอร์สและ About) | ไม่มี · S:17–19 |
| เครื่องหมายการค้า | มีใน NOTICE อังกฤษที่ About:55–57 เปิดอ่าน · NOTICE:6–7 | มี · About:55–57 / NOTICE:6–7 | ไม่มี · WTH:418–431 | ไม่มี · WEN:417–430 | ไม่มี · GTH:492 | ไม่มี · GEN:487 | มี R:486–493 · ไม่มีใน RR:53–56 | ไม่มี · S:76, 131 เป็นคำค้น |
| ผลทางกฎหมายของลายเซ็นอิเล็กทรอนิกส์ | มีบางส่วน · TH:731 คำแนะนำเรื่องใบรับรองในหน้าสร้าง Digital ID | มีบางส่วน · ID:18 คำแนะนำเรื่องใบรับรองในหน้าสร้าง Digital ID | ไม่มี · WTH:234–235 อธิบายความต่างเชิงเทคนิค | ไม่มี · WEN:233–234 อธิบายความต่างเชิงเทคนิค | ไม่มี · GTH:203–204 อธิบายความเชื่อถือ | ไม่มี · GEN:201–202 อธิบายความเชื่อถือ | ไม่มี · R:147–155 / RR:3–13 | ไม่มี · S:40, 95 |
| e-Tax | มี · TH:1565–1569 | มี · Tax:59–64 | มี · WTH:237–239 | มี · WEN:236–238 | มี · GTH:336–345 | มี · GEN:332–341 | ไม่มีคำเตือน · R:22–23 / RR:7, 12 | ไม่มีคำเตือน · S:37, 51, 92, 106 |
| ข้อจำกัดการปิดทับข้อมูล | มี · TH:497–498 | มี · Redact:144–145 | มีบางส่วน เรื่องไฟล์ต้นฉบับ · WTH:240–241 | มีบางส่วน เรื่องไฟล์ต้นฉบับ · WEN:239–240 | มี · GTH:381–395 | มี · GEN:377–391 | มี R:427–431 · ไม่มีใน RR:3–13 | ไม่มี · S:43, 98 ระบุความสามารถ |
| ความแม่นยำ OCR | มี · TH:34–35 | มี · OCR:53 | ไม่มี · WTH:230–231 | ไม่มี · WEN:229–230 | มี · GTH:293–295 | มี · GEN:290–292 | มี R:424–426 · ไม่มีใน RR:6, 12 | ไม่มี · S:27, 82 |
| ลิขสิทธิ์เอกสารของผู้ใช้ | ไม่มี · PTH:5 เป็นต้นไป / TH:969 เป็นลิขสิทธิ์โปรแกรม | ไม่มี · PEN:5 เป็นต้นไป / About:55–61 เป็นสิทธิ์โปรแกรม | ไม่มี · WTH:311–398 | ไม่มี · WEN:310–397 | ไม่มี · GTH:403–405, 492 | ไม่มี · GEN:399–401, 487 | ไม่มี · R:481–493 / RR:53–56 | ไม่มี · S:49–51, 104–106 |
| แหล่งดาวน์โหลดทางการ | มีลิงก์เว็บไซต์ · TH:1293 / About:18 | มีลิงก์เว็บไซต์ · About:18 | มี · WTH:212 | มี · WEN:211 | มี · GTH:477 | มี · GEN:472 | มี · R:491–493 / RR:16–22 | มีลิงก์เว็บไซต์ในข้อมูลรายการ · S:17 |
| นโยบายความเป็นส่วนตัว | มี · TH:1082–1083 / PTH:1 | มี · PEN:1 / TH:1082–1083 มีคีย์อังกฤษ | มี · WTH:311, 423 | มี · WEN:310, 422 | มี · GTH:403–405 | มี · GEN:399–401 | มี R:289–293 · ไม่มีใน RR:33–56 | มี · S:19, 180 |

## การเปลี่ยนแปลงที่ต้องทำกับ notices

1. อัปเดต ACadSharp **3.8.0 → 3.8.35**, CommunityToolkit.Mvvm **8.4.0 → 8.4.2** และ bblanchon.PDFium.Win32 **157.0.8100 → 159.0.8152** รวมถึงเลข Chromium branch และไฟล์ประกาศของชิ้นส่วนที่อยู่ใน PDFium 159 เทียบประกาศของ ACadSharp และ CommunityToolkit รุ่นใหม่กับไฟล์ใน `licenses/`
2. แยก PKCS ที่ Core อ้าง **10.0.15** จาก `System.Security.Cryptography.Pkcs.dll` ที่ App รับจาก WindowsDesktop runtime **10.0.13** และแก้คำอธิบาย `Microsoft.Extensions.*.Abstractions` ให้ตรงกับกราฟ Core/PDFsharp สองตัวนี้อยู่ทั้งสองสายแม้ Store ไม่มี Velopack
3. เพิ่ม **Microsoft.Windows.SDK.NET.Ref 10.0.19041.57** พร้อมชื่อ DLL และ license URL หลังยืนยันเงื่อนไขการแจกจ่าย แจกแจง ID และรุ่นของ .NET/WPF runtime packs กับ apphost ภายใต้แถว .NET เดิม
4. ระบุ **Velopack และ vpk 1.2.161 เฉพาะ GitHub** รวม launcher stub และประกาศของ Rust crates ที่อยู่ในไบนารีซึ่งแจกจริง
5. เพิ่ม IBM Plex Sans Thai **OFL-1.1** ให้เห็นว่าใช้ทั้งเว็บและคู่มือ พร้อมให้ฉบับเว็บที่เผยแพร่เข้าถึง copyright และข้อความ OFL ได้ ไฟล์ต้นฉบับอยู่ใน `site-src/fonts/IBM-Plex-OFL.txt` และตรวจฟอนต์ระบบที่ฝังจริงในคู่มือ PDF ก่อนเพิ่มข้อความสิทธิ์ที่เกี่ยวข้อง
6. เติมที่มาและข้อความสิทธิ์ที่ยืนยันแล้วของ UN/CEFACT และข้อมูลเสริมของไปรษณีย์ไทย รวบรวมหลักฐานที่มาและสิทธิ์ของภาพแบรนด์/QR สำหรับรายการทรัพย์สิน ส่วนไอคอน YRK PDF ให้ชี้ไปที่ `NOTICE` ของโครงการ
7. คงหมายเหตุ PDFsharp **6.2.4 MIT / 6.5.0 AGPL-3.0-only** และระบุว่า `osd.traineddata` สำหรับปรับแนวสแกนอยู่ในกลุ่มข้อมูล Tesseract ที่ดาวน์โหลดภายหลัง

## ผลตรวจต่อ (ขั้น 9b ข้อ 6, 2026-12-03)

### (a) `Microsoft.Windows.SDK.NET.dll` และ `WinRT.Runtime.dll` แจกไปกับโปรแกรมได้หรือไม่

- **ยืนยันแล้ว:** ทั้งสองไฟล์มาจากแพ็กเกจเดียว `Microsoft.Windows.SDK.NET.Ref 10.0.19041.57` (`lib/net8.0/` ในแคช NuGet) ที่ App ดึงเพราะ `TargetFramework` เป็น `net10.0-windows10.0.19041.0` และโค้ดใช้ WinRT จริง (`Scanning/WinRtFeederScanner.cs` ใช้ `Windows.Devices.Scanners`) จึงถอดออกไม่ได้
- **ยืนยันแล้ว:** แพ็กเกจ**ไม่มีไฟล์ license** ในโฟลเดอร์ (`~/.nuget/packages/microsoft.windows.sdk.net.ref/10.0.19041.57/` มีแค่ nuspec, lib, winmd, analyzers, data) nuspec ระบุ `<requireLicenseAcceptance>true</requireLicenseAcceptance>` และ `<licenseUrl>https://aka.ms/WinSDKLicenseURL</licenseUrl>` ซึ่งเปลี่ยนเส้นทางไป `https://download.microsoft.com/download/0/F/F/0FF2B061-47DD-4F55-89B6-FD1D8C44F14D/sdk_license.rtf` (สัญญา Windows SDK ทั่วไป ไม่ใช่ MIT)
- **ยืนยันแล้ว:** ข้อ 2.a "Distributable Code" ของสัญญานั้นเขียนว่า "The software contains code that you are permitted to distribute in programs you develop if you comply with the terms below." ให้แจกได้เฉพาะ "code listed in REDIST.TXT files plus the files listed on the REDIST.TXT list" ตามเงื่อนไข: ต้อง "Add significant primary functionality to it in your programs", "Require distributors and external end users to agree to terms that protect it at least as much as this agreement", "Display your valid copyright notice on your programs" และ "Indemnify, defend, and hold harmless Microsoft from any claims" (เงื่อนไขชุดมาตรฐานของ Microsoft)
- **ต้องให้ Ken ตัดสิน:** ไม่พบหลักฐานในเครื่องว่าสองไฟล์นี้อยู่ในรายการ REDIST.TXT ของ Windows SDK (REDIST.TXT ไม่อยู่ในแพ็กเกจและเราไม่ได้ติดตั้ง SDK ฉบับเต็มเพื่อเทียบ) และเงื่อนไขข้อสุดท้ายเรื่องการชดใช้ Microsoft เป็นภาระทางกฎหมายที่ Ken ต้องรับรู้ ไฟล์ไม่ได้ระบุ license ของตัวเองในไบนารี (ไม่มีข้อความ copyright/license ใน `WinRT.Runtime.dll`)
- **แนะนำ:** (1) ถือว่าใช้ได้ตามวิธีที่ Microsoft ออกแบบ (แพ็กเกจนี้คือทางการสำหรับให้แอป .NET ใช้ WinRT และ SDK ฝั่ง .NET จะ copy สองไฟล์นี้ไปกับแอปเสมอ) แต่ให้เพิ่ม notice ตามการเปลี่ยนแปลงข้อ 3 ข้างบน ระบุ license URL และระบุว่า CsWinRT (ต้นทางของ `WinRT.Runtime`) เผยแพร่เป็น MIT ที่ github.com/microsoft/CsWinRT (ข้อนี้อ้างจากความรู้ทั่วไป ยังไม่ได้ยืนยันกับ commit ของรุ่นนี้) (2) ให้ Ken หรือผู้รู้กฎหมายอ่านข้อ 2.a ของ `sdk_license.rtf` ก่อนส่ง Store และถ้ากังวลเรื่องการชดใช้ ให้พิจารณาทางเลือกอื่น เช่น ตัดการสแกนแบบ WinRT ออกจากรุ่น Store (ไม่แนะนำ เพราะเป็นฟังก์ชันสแกน)

### (b) `PdfSharp.WPFonts.dll` (ฟอนต์ Segoe WP)

- **ยืนยันแล้ว:** ไฟล์นี้อยู่ใน `lib/net10.0/` ของ PDFsharp 6.2.4 และเคยถูกส่งไปกับ App เพราะ restore ดึง runtime asset ทุกไฟล์ในแพ็กเกจ
- **ยืนยันแล้ว:** โค้ดของเราไม่ได้ลงทะเบียน font resolver (ค้น `FontResolver` และ `GlobalFontSettings` ใน `src/` ไม่พบ) และใช้ PDFsharp แค่ 3 จุด (`PdfCompressor.cs`, `ScanPdfBuilder.cs`, `ScanViewModel.cs`) ซึ่งใช้ `XImage`/`DrawImage` และอ่าน/เขียนวัตถุ PDF ไม่มีการสร้าง `XFont` หรือ `DrawString` ฟอนต์ในไฟล์ PDF ที่โปรแกรมเขียนมาจาก Sarabun/ฟอนต์ของเอกสารผ่านโค้ดของเราเอง
- **ยืนยันแล้ว:** ในแพ็กเกจ 6.2.4 มีเพียง `PdfSharp.Quality.dll` และ `PdfSharp.Snippets.dll` (ชุดตัวอย่างและเครื่องมือทดสอบของ PDFsharp) ที่อ้างถึง `PdfSharp.WPFonts` ส่วน `PdfSharp.dll` เอง (ที่ Core อ้าง) ไม่มีข้อความอ้างถึงเลย
- **ยืนยันแล้ว:** ข้อความสิทธิ์ที่ฝังในฟอนต์ (อ่านจากไบนารี) คือ "© 2010 Microsoft Corporation. All Rights Reserved... You may use this font as permitted by the EULA for the product in which this font is included to display and print content. You may only (i) embed this font in content as permitted by the embedding restrictions included in this font; and (ii) temporarily download this font to a printer or other output device to help print content." ส่วน nuspec ของ PDFsharp ระบุ MIT ระดับแพ็กเกจเท่านั้น README ของแพ็กเกจไม่กล่าวถึงฟอนต์ จึง**ไม่มีหลักฐานว่า MIT ครอบคลุมฟอนต์ Segoe WP** และเงื่อนไข "EULA ของผลิตภัณฑ์ที่ฟอนต์อยู่" ไม่ใช่สิทธิ์แจกจ่ายฟอนต์เป็นไฟล์ต่างหาก
- **ทำแล้ว** · `Directory.Build.targets` กรอง `PdfSharp.WPFonts.dll`, `PdfSharp.Quality.dll` และ `PdfSharp.Snippets.dll` จากรายการ assembly ที่ SDK ใช้สร้างผลลัพธ์ build, publish และ `deps.json` ทั้ง GitHub และ Store อัปเดต `THIRD-PARTY-NOTICES.md` แล้ว และคง PDFsharp 6.2.4 ในรายการตรวจไลเซนส์

### การตัดสินใจของ Ken (2026-12-03)

- **(a) Windows SDK DLL:** คง `Microsoft.Windows.SDK.NET.dll` และ `WinRT.Runtime.dll` ไว้ (สแกน WinRT ต้องใช้) งานที่ต้องทำอยู่ใน plan.md ขั้น 16: เพิ่มรายการใน `THIRD-PARTY-NOTICES.md` (สัญญา Windows SDK ข้อ 2.a) และให้ผู้รู้กฎหมายอ่านข้อ 2.a ก่อนขั้น 17 ถ้า Ken สะดวก
- **(b) PdfSharp.WPFonts.dll:** ตัดออก (พร้อม `PdfSharp.Quality.dll`, `PdfSharp.Snippets.dll`) ทั้ง GitHub และ Store — ทำแล้ว ดูหัวข้อ (b) ข้างบน; เทสต์ `PdfSharpOutputTests` ล้มถ้ามีไฟล์เหล่านี้กลับมาใน output
