# เทียบ THIRD-PARTY-NOTICES กับแพ็กเกจจริง (1.2.7 ขั้น 7, 2026-12-01)

เทียบจาก `PackageReference` ใน `src/**/*.csproj` กับตารางใน `THIRD-PARTY-NOTICES.md` ยังไม่ได้เทียบกับโฟลเดอร์ publish จริง (ทำตอน build รุ่นในขั้น 16–17 ตามวิธีในหัวข้อ "Maintaining this list")
แก้ข้อความใน `THIRD-PARTY-NOTICES.md` ในขั้น 16 ทีเดียว หลังโค้ดนิ่ง เผื่อ Dependabot เปลี่ยนรุ่นอีก

| ส่วนประกอบ | ในไฟล์ notices | ใน csproj ตอนนี้ | ต้องทำ |
|---|---|---|---|
| PDFium (`bblanchon.PDFium.Win32`) | chromium/8100 | 159.0.8152 | แก้เป็น chromium/8152; เช็กรายชื่อโค้ดที่อยู่ใน `pdfium.dll` และไฟล์ LICENSE ของรุ่นนี้ว่ามีส่วนใหม่ไหม |
| CommunityToolkit.Mvvm | 8.4.0 | 8.4.2 | แก้เลขรุ่น (สัญญาเดิม MIT) |
| ACadSharp | 3.8.0 | 3.8.35 | แก้เลขรุ่น; เช็กว่า CSUtilities/CSMath ยังเป็นสัญญาเดิม |
| System.Security.Cryptography.Pkcs | 10.0.13 | 10.0.15 | แก้เลขรุ่น |
| .NET runtime / WPF | 10.0.13 | ตามรุ่น SDK ตอน build | ใส่รุ่น runtime ที่ publish จริง |
| PDFsharp | 6.2.4 | [6.2.4] | ตรง (ล็อกไว้เพราะ 6.5.0 เป็น AGPL) |
| Tesseract | 5.2.0 | 5.2.0 | ตรง |
| Velopack | 1.2.161 | 1.2.161 | ตรง; รุ่น Store ไม่มี Velopack → เขียนในหมายเหตุว่า `Update.exe`/`Setup.exe` มีเฉพาะรุ่นติดตั้งจาก GitHub |

ไฟล์ใน `Assets` ที่ต้องดูว่าอยู่ใน notices หรือเป็นของ YRK เอง: `Fonts` (Sarabun อยู่แล้ว), `Brands` (เครื่องหมายการค้าของบริการสนับสนุน อยู่ในหัวข้อ "Support service trademarks"), `promptpay.jpg` และ `yrk-lab-slogan.png` (ของ YRK เอง; รุ่น Store ไม่แสดงหน้าต่าง QR แต่ไฟล์อาจยังอยู่ในแพ็กเกจ — ถ้าตัดออกจากรุ่น Store ได้ง่ายให้ดูในขั้น 2b)

## ผลการแก้ (H1, 2026-12-05)
- [x] แก้เลขรุ่นใน `THIRD-PARTY-NOTICES.md` แล้ว: PDFium chromium/8152 (159.0.8152), CommunityToolkit.Mvvm 8.4.2, ACadSharp 3.8.35, System.Security.Cryptography.Pkcs 10.0.15 (ยืนยันกับ `PackageReference` ใน csproj และ nuspec ในแคช NuGet: สัญญาเป็น Apache-2.0 / MIT / MIT / MIT ตามเดิม)
- [ ] ค้าง: เช็กรายชื่อโค้ดใน `pdfium.dll` รุ่น 8152 กับไฟล์ LICENSE ของรุ่นนี้ แพ็กเกจ NuGet `bblanchon.PDFium.Win32` 159.0.8152 ไม่มีไฟล์ LICENSE ในแพ็กเกจ (มีแต่ README และ nuspec) ต้องเทียบกับรุ่นปล่อยของ pdfium-binaries ตอนขั้น 16
- [ ] ค้าง: เช็กว่า CSUtilities/CSMath ยังเป็นสัญญาเดิม แพ็กเกจ ACadSharp 3.8.35 ไม่มีไฟล์ license ของ CSUtilities/CSMath (nuspec ระบุ MIT สำหรับ ACadSharp เท่านั้น) ต้องเทียบกับ repo ต้นทางตอนขั้น 16
- [ ] ค้าง: เลขรุ่น .NET runtime / WPF ให้ใส่ตอน publish จริง (ขั้น 16–17)

## ผลตรวจ 1.2.8 ขั้น 3d (Claude, 2026-12-05 ผ่าน GitHub API)
- [x] **CSUtilities/CSMath:** ACadSharp tag `v3.8.35` ดึง submodule `src/CSUtilities` ที่ commit `a6505ab24bb45eac91e912179b2049136b7e88af` (มีแค่ submodule เดียวใน `.gitmodules`); CSMath อยู่ใน repo CSUtilities เดียวกัน (โฟลเดอร์ `CSMath`, `CSMath.Lib`) ไม่ใช่ repo แยก (repo `DomCR/CSMath` เปิดไม่ได้ 404); LICENSE ที่ commit นั้น = **MIT, Copyright (c) 2020 Albert Domenech** → ตรงกับแถวใน `THIRD-PARTY-NOTICES.md` และไฟล์ `licenses/csutilities.txt` ไม่ต้องแก้
- [x] **PDFium 8152 (ตรวจจากสคริปต์ build):** pdfium-binaries สร้างโฟลเดอร์ `licenses/` ในแพ็กด้วย `steps/08-licenses.sh` ซึ่งดึงรายชื่อไลบรารีจาก `build.ninja` ของ build จริง; เทียบ tag `chromium/8100...chromium/8152` สคริปต์นี้เปลี่ยนแค่ path ของต้นฉบับ (lcms, openjpeg, libtiff ย้ายไป `src/`) **ไม่มีไลบรารีใหม่ในรายการ** และค่า configure ของ Windows ไม่เปลี่ยน (เปลี่ยนเฉพาะ iOS/Linux) → ชุด license เดิมใน `licenses/pdfium/` น่าจะยังครบ; ทุกตัวในรายการของสคริปต์เป็นสัญญา permissive (Apache-2.0, Apache-2.0 WITH LLVM-exception, BSD, Boost, FTL, IJG, ICU/Unicode, MIT, zlib, libpng) ไม่มี GPL/LGPL/AGPL (FreeType ใช้ FTL ตามไฟล์ `FTL.TXT`)
- [x] **ยืนยันขั้นสุดท้าย (ทำแล้ว 2026-12-12 ดูหัวข้อ "ขั้น 10" ด้านล่าง; ขั้น 10, ต้องให้ Ken อนุญาตดาวน์โหลด):** แตก `pdfium-win-x86.tgz` จาก release `chromium/8152` แล้วเทียบโฟลเดอร์ `licenses/` กับ `licenses/pdfium/` ใน repo ทีละไฟล์; ข้อสังเกต: สคริปต์คัดลอก dragonbox ทั้ง `dragonbox-Apache2-LLVM.txt` และ `dragonbox-Boost.txt` แต่ใน repo มีแค่ `dragonbox-Boost.txt` (notices พูดถึง Apache-2.0 WITH LLVM-exception อยู่แล้ว) — ถ้าแพ็กมีไฟล์ Apache2-LLVM ให้เพิ่มเข้า `licenses/pdfium/`

## ผลตรวจ 1.2.8 ขั้น 10 (Claude, 2026-12-12)
- [x] **PDFium 8152 เทียบกับแพ็กจริง** (Ken อนุญาตให้ดาวน์โหลด): `pdfium-win-x64.tgz` ของ `chromium/8152` มี SHA-256 ตรงกับที่ GitHub แจ้ง และ `pdfium.dll` ในแพ็กตรงกับตัวใน NuGet 159.0.8152 ทุกไบต์ โฟลเดอร์ `licenses/` ในแพ็กมี 3 ไฟล์ที่เรายังไม่มี: `harfbuzz.txt` (Old MIT), `highway.txt` (Apache-2.0), `dragonbox-Apache2-LLVM.txt` → เพิ่มใน `licenses/pdfium/` และเพิ่มชื่อ HarfBuzz กับ Highway ใน `THIRD-PARTY-NOTICES.md` แล้ว ไฟล์ที่เหลือข้อความเหมือนกัน (`freetype.txt` ต่างแค่ตัว © ที่ในแพ็กอ่านไม่ออก; `bigint.txt` และ `libcxx.txt` ไม่อยู่ในแพ็กรุ่นนี้ เก็บไว้ตามเดิม) ไม่มีส่วนที่เป็น GPL/LGPL/AGPL; หมายเหตุใน 3d ที่ว่า "ไม่มีไลบรารีใหม่" จึงไม่ครบ
- [x] **.NET runtime / WPF:** 10.0.13 ตรงกับ `LatestRuntimeFrameworkVersion` ของ SDK 10.0.402 และ runtime pack win-x64 ในแคช NuGet; เช็กซ้ำตอน publish ขั้น 11
- [x] **Windows SDK (`Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`) 10.0.19041.57:** เพิ่มข้อความสิทธิ์ตามข้อ 2.a แล้ว
- [x] **IBM Plex Sans Thai (OFL 1.1):** คู่มือ PDF ฝังฟอนต์นี้ เพิ่มแถวและ `licenses/ibm-plex-sans-thai/OFL.txt` แล้ว
- [x] Velopack ระบุว่ามีเฉพาะรุ่นเว็บ/GitHub; `osd.traineddata` อยู่ในแถว Tesseract; NOTICE จัดบรรทัดใหม่ให้อ่านใน About ได้

## ผลตรวจ 2.0.2 ขั้น 7 (Claude, 2026-12-23)
- [x] **PDFium 8218 เทียบกับแพ็กจริง** (Ken อนุญาตให้ดาวน์โหลด): `pdfium-win-x64.tgz` ของ `chromium/8218` มี SHA-256 ตรงกับที่ GitHub แจ้ง และ `pdfium.dll` ในแพ็กตรงกับตัวใน NuGet 161.0.8218 ทุกไบต์
- [x] ไลบรารีใหม่ 2 ตัว: Brotli (MIT) และ libyuv (BSD-3-Clause) → เพิ่มไฟล์ใน `licenses/pdfium/` และชื่อใน `THIRD-PARTY-NOTICES.md` แล้ว; `zlib.txt` เปลี่ยนเลขรุ่นในหัวไฟล์เป็น 1.4; ไฟล์อื่นในแพ็กข้อความเหมือนเดิม
- [x] แพ็กมี `rust-library.html` (2.6 MB) แต่ไม่ได้แนบ: build นี้ปิด XFA, Skia, Fontations และตัวถอด JPEG/BMP แบบ Rust ส่วน PNG แบบ Rust ใช้เฉพาะเมื่อเปิด XFA และไม่พบข้อความของโค้ด Rust ใน `pdfium.dll` ถ้ารุ่นหน้าเปิดตัวเลือกใดตัวเลือกหนึ่ง ต้องแนบสัญญาของ Rust และ crate ที่ใช้
- [x] คงไฟล์ BigInt, libpng และ libc++ ไว้ แม้แพ็กนี้ไม่ได้แนบมา (แนบเกินไม่เสียหาย)

## ผลตรวจ 2.1.0 ขั้น 8 (Claude, 2026-12-27)
- [x] **PDFium 8230 เทียบกับแพ็กจริง** (Ken อนุญาตให้ดาวน์โหลด): `pdfium-win-x64.tgz` ของ `chromium/8230` มี SHA-256 ตรงกับที่ GitHub แจ้ง และ `pdfium.dll` ในแพ็กตรงกับตัวใน NuGet 162.0.8230 ทุกไบต์
- [x] ไฟล์สัญญาเดิมในแพ็กข้อความเหมือนเดิมทุกไฟล์
- [x] แพ็กนี้เปิด `enable_rust = true` จึงแนบประกาศของ Rust standard library: `licenses/pdfium/rust-standard-library.txt` แปลงจาก `rust-library.html` ในแพ็กเป็นข้อความ เก็บครบ 232 แพ็กเกจ ข้อความสัญญาที่ซ้ำพิมพ์ครั้งเดียวแล้วอ้างถึง (ค้นข้อความของโค้ด Rust ใน `pdfium.dll` ไม่พบ จึงแนบเผื่อไว้)
- [x] ประกาศช่องโหว่ PDFium ที่ค้นพบล่าสุดแก้ใน Chrome 159 แล้ว ไม่พบประกาศที่กระทบ 161 หรือ 162; 162.0.8230 เป็นรุ่นล่าสุดบน NuGet
